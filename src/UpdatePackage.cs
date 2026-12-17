using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ChatGPTQuota
{
    internal sealed class UpdatePackage : IDisposable
    {
        internal readonly Uri Source;
        internal readonly int Length;
        readonly Version version;
        readonly byte[] signature;
        string folder;
        const string FileName="ChatGPT-Quota-Setup.exe";
        static string Root { get { return Path.Combine(Path.GetTempPath(),"ChatGPT-Quota"); } }
        internal string PathName { get { return Path.Combine(folder,FileName); } }

        internal UpdatePackage(Version target,long id,int size,byte[] sig)
        {
            version=target;
            Length=size;
            signature=sig;
            Source=new Uri("https://api.github.com/repositories/1495769106/releases/assets/"+
                id.ToString(CultureInfo.InvariantCulture));
        }

        internal static bool Configured {
            get { return typeof(UpdatePackage).Assembly.GetManifestResourceInfo("update.pub")!=null; }
        }
        internal static byte[] PublicKey()
        {
            using(var resource=typeof(UpdatePackage).Assembly.GetManifestResourceStream("update.pub")) {
                if(resource==null || resource.Length!=384) throw new CryptographicException();
                using(var reader=new BinaryReader(resource)) return reader.ReadBytes(384);
            }
        }

        // This format is shared with the release signer. Bind the version to the bytes
        // so an older, correctly signed installer cannot be relabelled as a new update.
        internal static byte[] Message(Stream file,Version version)
        {
            file.Position=0;
            using(var sha=SHA256.Create()) {
                string hash=Convert.ToBase64String(sha.ComputeHash(file));
                string length=file.Length.ToString(CultureInfo.InvariantCulture);
                return Encoding.ASCII.GetBytes("ChatGPTQuota/v1\n"+version.ToString(3)+"\n"+length+"\n"+hash);
            }
        }

        internal static bool Verify(Stream file,Version version,byte[] signature,byte[] modulus)
        {
            if(signature==null || signature.Length!=384 || modulus==null || modulus.Length!=384 ||
               version==null || version.Build<0 || version.Revision!=-1 || file.Length==0) return false;
            using(var rsa=new RSACng()) {
                rsa.ImportParameters(new RSAParameters { Modulus=modulus, Exponent=new byte[]{1,0,1} });
                return rsa.VerifyData(Message(file,version),signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            }
        }

        internal void Stage(Stream input,CancellationToken token,Action<int> progress)
        {
            if(folder!=null || version<=Updates.Current || Length<1 || Length>Updates.MaxBytes)
                throw new InvalidDataException();
            Directory.CreateDirectory(Root);
            if(IsLink(Root)) throw new IOException();
            folder=Path.Combine(Root,Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            if(IsLink(folder)) throw new IOException();
            using(var file=new FileStream(PathName,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)) {
                var buffer=new byte[32768];
                int count=0, last=0;
                for(;;) {
                    token.ThrowIfCancellationRequested();
                    int n=input.Read(buffer,0,buffer.Length);
                    if(n==0) break;
                    count+=n;
                    if(count>Length) throw new InvalidDataException();
                    file.Write(buffer,0,n);
                    int percent=100*count/Length;
                    if(percent!=last) {progress(percent);last=percent;}
                }
                if(count!=Length) throw new InvalidDataException();
                progress(-1);
                token.ThrowIfCancellationRequested();
                if(!Verify(file,version,signature,PublicKey())) throw new CryptographicException();
            }
        }

        // Windows Attachment Services retains origin information and applies system policy.
        [ComImport, Guid("73DB1241-1E85-4581-8E4F-A81E1D0F8C57"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAttachmentExecute
        {
            void SetClientTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetClientGuid(ref Guid id);
            void SetLocalPath([MarshalAs(UnmanagedType.LPWStr)] string path);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void SetSource([MarshalAs(UnmanagedType.LPWStr)] string url);
            void SetReferrer([MarshalAs(UnmanagedType.LPWStr)] string url);
            void CheckPolicy();
            void Prompt(IntPtr window,int prompt,out int action);
            [PreserveSig] int Save();
        }
        // Attachment Services requires an STA. Avoid blocking the tray or keeping an
        // extra thread alive between updates.
        internal Task CheckAttachmentAsync()
        {
            var completion=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var scan=new Thread(delegate() {
                try { CheckAttachment(); completion.SetResult(true); }
                catch(Exception ex) { completion.SetException(ex); }
            }) { IsBackground=true, Name="Attachment check" };
            scan.SetApartmentState(ApartmentState.STA);
            scan.Start();
            return completion.Task;
        }

        void CheckAttachment()
        {
            var type=Type.GetTypeFromCLSID(new Guid("4125DD96-E03A-4103-8F70-E0597D803B9C"),true);
            object manager=Activator.CreateInstance(type);
            try {
                var attachment=(IAttachmentExecute)manager;
                attachment.SetLocalPath(PathName);
                attachment.SetSource(Source.AbsoluteUri);
                if(attachment.Save()!=0) throw new UnauthorizedAccessException();
            } finally { Marshal.ReleaseComObject(manager); }
        }

        internal FileStream OpenVerified()
        {
            // Verify after the OS scan. Hold the read-only handle through ShellExecute.
            if(IsLink(Root) || IsLink(folder) || IsLink(PathName)) throw new IOException();
            var locked=new FileStream(PathName,FileMode.Open,FileAccess.Read,FileShare.Read);
            try {
                if(locked.Length!=Length || !Verify(locked,version,signature,PublicKey()))
                    throw new CryptographicException();
                return locked;
            } catch {
                locked.Dispose();
                throw;
            }
        }

        internal bool Matches(UpdatePackage other)
        {
            return other!=null && version==other.version && Source==other.Source && Length==other.Length &&
                Convert.ToBase64String(signature)==Convert.ToBase64String(other.signature);
        }

        internal static ProcessStartInfo InstallerStartInfo(string path)
        {
            // ShellExecute can return ERROR_CANCELLED without ever showing a prompt
            // when the framework suppresses the shell UI.
            return new ProcessStartInfo(path) {
                WorkingDirectory=Path.GetDirectoryName(path), UseShellExecute=true, Verb="open", ErrorDialog=true
            };
        }

        internal Process Launch()
        {
            using(OpenVerified()) {
                return Process.Start(InstallerStartInfo(PathName));
            }
        }

        static bool IsLink(string path)
        {
            return (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;
        }
        static bool Remove(string dir)
        {
            try {
                if(IsLink(Root) || IsLink(dir)) return true;
                var path=Path.Combine(dir,FileName);
                if(File.Exists(path) && !IsLink(path)) File.Delete(path);
                Directory.Delete(dir,false);
                return true;
            } catch(IOException) { return false; }
              catch(UnauthorizedAccessException) { return false; }
        }
        public void Dispose()
        {
            if(folder!=null) Remove(folder);
            folder=null;
        }

        // A successful setup restarts the widget before setup itself exits. Retry locked
        // files on the existing refresh timer, never delete unrelated temp content.
        internal static bool CleanupPending()
        {
            bool retry=false;
            try {
                if(!Directory.Exists(Root) || IsLink(Root)) return false;
                foreach(string dir in Directory.EnumerateDirectories(Root)) {
                    Guid id;
                    if(Guid.TryParseExact(Path.GetFileName(dir),"N",out id) && !Remove(dir)) retry=true;
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
            return retry;
        }
    }
}
