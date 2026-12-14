using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("CodexQuota 安装程序")]
[assembly: AssemblyProduct("CodexQuota")]
[assembly: AssemblyVersion("1.3.0.0")]

namespace CodexQuotaSetup
{
    internal sealed class Setup : Form
    {
        const string Product = "{15657FE8-F8CB-4C4E-B55B-C8B6A622D1CF}";
        const string AppComponent = "{CE0DD975-BFCE-4889-BDC6-97E959EB290F}";
        const string Release = "1.3.0";
        const string AppName = "CodexQuota.exe";
        [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern int MsiQueryProductState(string product);
        [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern int MsiGetProductInfo(string product,string property,StringBuilder value,ref int length);
        [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern int MsiGetComponentPath(string product,string component,StringBuilder path,ref int length);
        static string InstalledVersion()
        {
            if (MsiQueryProductState(Product)!=5) return null;
            int len=128;
            var text=new StringBuilder(len);
            if(MsiGetProductInfo(Product,"VersionString",text,ref len)!=0)
                throw new IOException("无法读取已安装的版本。");
            return text.ToString();
        }
        static string InstalledFolder()
        {
            int len=1024;
            var text=new StringBuilder(len);
            if(MsiGetComponentPath(Product,AppComponent,text,ref len)!=3 ||
                !String.Equals(Path.GetFileName(text.ToString()),AppName,StringComparison.OrdinalIgnoreCase))
                throw new IOException("无法定位已安装的程序。可先卸载，再重新安装。");
            return Path.GetDirectoryName(text.ToString());
        }
        readonly TextBox path = new TextBox();
        readonly CheckBox startup = new CheckBox(), launch = new CheckBox();
        readonly Button action = new Button(), cancel = new Button(), browse = new Button(), remove = new Button(), replace = new Button();
        readonly Color accent = Color.FromArgb(0,116,90);
        readonly Color muted = Color.FromArgb(86,99,112);
        readonly bool installed;
        readonly string actionName;
        readonly bool canInstall;
        readonly float scale;
        bool busy;

        int Pixels(int x) { return (int)Math.Round(x*scale); }
        T Add<T>(T c,string text,int x,int y,int width,int height,float fontSize=10,bool bold=false) where T:Control
        {
            c.Text=text;
            c.Font=new Font("Microsoft YaHei UI",fontSize,bold ? FontStyle.Bold : FontStyle.Regular);
            c.SetBounds(Pixels(x),Pixels(y),Pixels(width),Pixels(height));
            Controls.Add(c);
            return c;
        }
        void Caption(string s,int x,int y,int w,int h,float size,bool bold,Color color)
        {
            Add(new Label {ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,BackColor=Color.Transparent},s,x,y,w,h,size,bold);
        }
        void Style(Button b, bool primary)
        {
            b.FlatStyle=FlatStyle.Flat;
            b.BackColor=primary ? accent : Color.White;
            b.ForeColor=primary ? Color.White : ForeColor;
            b.FlatAppearance.BorderColor=primary ? accent : Color.FromArgb(200,208,213);
            b.Cursor=Cursors.Hand;
        }
        Setup(string version,string location)
        {
            installed=version!=null;
            bool upgrade=installed && new Version(version)<new Version(Release);
            canInstall=!installed || upgrade || version==Release;
            actionName=!installed ? "安装" : upgrade ? "更新安装" : "重新安装";
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.CenterScreen;
            MaximizeBox=false;
            MinimizeBox=false;
            DoubleBuffered=true;
            BackColor=Color.White;
            ForeColor=Color.FromArgb(23,35,46);
            Text="CodexQuota  ·  安装与卸载";
            using(var g=CreateGraphics()) scale=g.DpiX/96f;
            ClientSize=new Size(Pixels(484),Pixels(348));
            Caption("CodexQuota",80,20,364,34,15,true,ForeColor);
            var license=Add(new LinkLabel {LinkColor=accent,LinkBehavior=LinkBehavior.HoverUnderline},
                "GPL-3.0",399,32,72,26,9);
            license.LinkClicked+=delegate {
                using(var dialog=new Form {Text="CodexQuota  ·  GPL-3.0",StartPosition=FormStartPosition.CenterParent,
                    ClientSize=new Size(Pixels(650),Pixels(440))})
                using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("LICENSE"))
                using(var reader=new StreamReader(stream)) {
                    dialog.Controls.Add(new TextBox {Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
                        Dock=DockStyle.Fill,Text=reader.ReadToEnd().Replace("\r\n","\n").Replace("\n",Environment.NewLine)});
                    dialog.ShowDialog(this);
                }
            };
            Caption("Codex 额度小组件   ·   "+Release+(upgrade ? "      已安装 "+version : installed ? "      已安装" : ""),81,54,390,22,9,false,muted);
            Caption("安装位置",23,103,430,24,10,true,ForeColor);
            Add(path,location,26,137,installed?432:344,29);
            path.AutoSize=false;
            path.Height=Pixels(29);
            path.ReadOnly=installed;
            if (!installed) {
                Add(browse,"浏览…",379,136,79,31,9);
                Style(browse,false);
                browse.Click+=Browse;
                Add(startup,"登录 Windows 时启动",26,184,425,24);
                Add(launch,"安装后立即运行",26,214,425,24);
                startup.Checked=launch.Checked=true;
                Caption("仅为当前用户安装，使用本机 Codex 的登录状态。",24,248,440,24,9,false,muted);
            } else {
                Add(launch,"安装完成后运行小组件",26,183,425,24);
                launch.Checked=true;
                Caption(canInstall?"安装将保留刷新间隔和登录启动设置。":"已安装的版本更新，请使用对应版本的安装包。",24,215,440,25,9,false,muted);
                Caption(canInstall?"小组件将自动退出。覆盖安装受限时将自动卸载并重装。":"卸载时会自动退出小组件。",24,245,442,26,9,false,muted);
            }
            if (upgrade) {
                Add(replace,"卸载并更新",111,298,116,34);
                Style(replace,false);
                replace.Click+=Execute;
            }
            Add(remove,"卸载",25,298,76,34);
            Style(remove,false);
            remove.ForeColor=installed ? Color.FromArgb(169,50,54) : Color.Gray;
            if(!installed) {
                remove.BackColor=Color.FromArgb(242,244,246);
                remove.FlatAppearance.BorderColor=remove.BackColor;
            }
            remove.Enabled=installed;
            remove.Click+=Execute;
            Add(cancel,"取消",246,298,94,34);
            Style(cancel,false);
            cancel.Click+=delegate {Close();};
            Add(action,actionName,350,298,108,34,10,true);
            Style(action,true);
            action.Enabled=canInstall;
            action.Click+=Execute;
            CancelButton=cancel;
            FormClosing+=delegate(object s,FormClosingEventArgs e){if(busy) e.Cancel=true;};
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            g.ScaleTransform(scale,scale);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using (var symbol=SetupArt.Draw(Math.Max(24,Pixels(50)),true))
                g.DrawImage(symbol,new Rectangle(22,22,50,50));
            using (var pen=new Pen(Color.FromArgb(226,231,235),1)) {
                g.DrawLine(pen,24,93,460,93);
                g.DrawLine(pen,24,283,460,283);
            }
        }

        void Browse(object sender,EventArgs e)
        {
            using (var picker=new FolderBrowserDialog()) {
                picker.Description="选择安装位置。若选择上级文件夹，会自动添加 CodexQuota 子目录。";
                if (Directory.Exists(path.Text)) picker.SelectedPath=path.Text;
                if (picker.ShowDialog(this)!=DialogResult.OK) return;
                string selected=picker.SelectedPath;
                path.Text=String.Equals(Path.GetFileName(selected),"CodexQuota",StringComparison.OrdinalIgnoreCase) ?
                    selected : Path.Combine(selected,"CodexQuota");
            }
        }

        static string ValidateDirectory(string input)
        {
            string dir=input.Trim();
            if (dir.Length<3 || !Char.IsLetter(dir[0]) || dir[1]!=':' || dir[2]!='\\' || dir.IndexOf('"')>=0 ||
                dir.IndexOfAny(Path.GetInvalidPathChars())>=0)
                throw new IOException(@"请输入本地完整目录，例如 D:\CodexQuota。");
            dir=Path.GetFullPath(dir).TrimEnd('\\');
            if (dir.Length<4 || dir.Length>215 || File.Exists(dir)) throw new IOException("请选择有效的安装文件夹。");
            if (Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length>0)
                throw new IOException("所选文件夹不是空目录，请选一个空目录或新目录，避免影响已有文件。");
            return dir;
        }

        static int WindowsInstaller(string arguments)
        {
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),arguments+" /qn /norestart") {
                UseShellExecute=false, CreateNoWindow=true
            };
            using (var proc=Process.Start(info)) {
                proc.WaitForExit();
                return proc.ExitCode;
            }
        }

        [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern int MsiBeginTransaction(string name,int flags,out uint handle,out IntPtr evt);
        [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern int MsiVerifyPackage(string file);
        [DllImport("msi.dll")] static extern int MsiEndTransaction(int state);
        [DllImport("msi.dll")] static extern int MsiCloseHandle(uint handle);
        [DllImport("msi.dll")] static extern int MsiSetInternalUI(int level,IntPtr owner);
        [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern int MsiConfigureProductEx(string product,int level,int state,string options);
        [DllImport("msi.dll",CharSet=CharSet.Unicode)] static extern int MsiInstallProduct(string file,string options);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        // Keep removal and installation on the same thread in one MSI transaction.
        internal static int ReplaceProduct(string product,string file,string options)
        {
            if(!File.Exists(file) || MsiVerifyPackage(file)!=0)
                throw new IOException("新版安装包不完整，已保留原版本。");
            uint handle=0;
            IntPtr evt=IntPtr.Zero;
            int previous=MsiSetInternalUI(2,IntPtr.Zero);
            bool pending=false;
            try {
                int status=MsiBeginTransaction("CodexQuota-"+Guid.NewGuid().ToString("N"),0,out handle,out evt);
                if(status!=0) return status;
                pending=true;
                status=MsiConfigureProductEx(product,0,2,"REMOVE=ALL REBOOT=ReallySuppress");
                if(status!=0) return status==3010 ? 1603 : status;
                status=MsiInstallProduct(file,options+" REBOOT=ReallySuppress");
                if(status!=0 && status!=3010) return status;
                int commit=MsiEndTransaction(1);
                pending=false;
                return commit==0 ? status : commit;
            } finally {
                if(pending) MsiEndTransaction(0);
                if(handle!=0) MsiCloseHandle(handle);
                if(evt!=IntPtr.Zero) CloseHandle(evt);
                MsiSetInternalUI(previous,IntPtr.Zero);
            }
        }

        internal static int InstallPackage(string product,string file,string options,bool existing,bool clean)
        {
            if(clean) return ReplaceProduct(product,file,options);
            int result=WindowsInstaller("/i \""+file+"\" "+options+
                (existing ? " REINSTALL=ALL REINSTALLMODE=va" : ""));
            // Windows Installer can reject a recache from a different source directory.
            if(existing && result==1603 && MsiQueryProductState(product)==5)
                return ReplaceProduct(product,file,options);
            return result;
        }

        static int Install(string dir,bool start,bool upgrade,bool clean)
        {
            string folder=Path.Combine(Path.GetTempPath(),"CodexQuota-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,"CodexQuota.msi");
            try {
                using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("CodexQuota.msi"))
                using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write)) {
                    if(source==null) throw new IOException("安装包不完整。");
                    source.CopyTo(output);
                }
                string options="INSTALLDIR=\""+dir+"\" AUTOSTART="+(start?"1":"0");
                return InstallPackage(Product,file,options,upgrade,clean);
            } finally {
                try { File.Delete(file); Directory.Delete(folder,false); } catch(IOException) {} catch(UnauthorizedAccessException) {}
            }
        }
        static string ErrorText(int code)
        {
            if (code==1618) return "Windows 正在安装其他软件，请稍后重试。";
            if (code==1603) return "请检查目录的写入权限，并确认小组件已经退出。";
            if (code==1625) return "系统策略阻止了本次安装。";
            return "Windows Installer 返回错误码 "+code+"。";
        }
        static bool StopInstalled(string exe)
        {
            int session;
            using (var self=Process.GetCurrentProcess()) session=self.SessionId;
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe))) {
                using(p) {
                    try {
                        if(p.HasExited || p.SessionId!=session ||
                           !String.Equals(p.MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase)) continue;
                        EventWaitHandle signal;
                        if (EventWaitHandle.TryOpenExisting(@"Local\CodexQuota.Exit."+p.Id,out signal)) {
                            using(signal) signal.Set();
                            if (!p.WaitForExit(35000)) throw new IOException("小组件未能及时退出，本次操作已停止。");
                        } else {
                            // Legacy versions have no control channel or visible main window.
                            if (!p.HasExited && (!p.CloseMainWindow() || !p.WaitForExit(1500))) {
                                if (!p.HasExited) p.Kill();
                                if (!p.WaitForExit(5000)) throw new IOException("旧版小组件未能退出。");
                            }
                        }
                        return true;
                    } catch(InvalidOperationException) { if (!p.HasExited) throw; }
                }
            }
            return false;
        }

        static void StartWidget(string exe)
        {
            using(var p=Process.Start(new ProcessStartInfo(exe) {
                WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false
            })) {
                if (p==null || p.WaitForExit(900)) throw new IOException("小组件未能保持运行。");
            }
        }

        internal static int ApplyChange(string dir,bool existing,bool uninstall,bool launchAfter,Func<int> change)
        {
            string exe=Path.Combine(dir,AppName);
            bool stopped=existing && StopInstalled(exe);
            int status;
            try {
                status=change();
                if(status!=0 && status!=3010) throw new IOException(ErrorText(status));
            } catch(Exception error) {
                if (stopped && File.Exists(exe)) {
                    try { StartWidget(exe); }
                    catch(Exception) { throw new IOException(error.Message+"\n未能恢复小组件，请手动启动。"); }
                }
                throw;
            }
            if(status==0 && !uninstall && launchAfter) {
                try { StartWidget(exe); }
                catch(Exception) { throw new IOException("安装已完成，请手动启动 "+exe); }
            }
            return status;
        }
        internal static void SyncStartup(string key,string name,string exe,bool enabled)
        {
            string command="\""+exe+"\"";
            using(var run=Registry.CurrentUser.CreateSubKey(key)) {
                string value=run.GetValue(name) as string;
                bool present=String.Equals(value,command,StringComparison.OrdinalIgnoreCase);
                if(enabled && !present) run.SetValue(name,command);
                if(!enabled && present) run.DeleteValue(name,false);
            }
        }
        async void Execute(object sender,EventArgs e)
        {
            if(busy) return;
            bool uninstall=sender==remove;
            bool clean=sender==replace;
            if(clean && MessageBox.Show(this,"将卸载旧版并在原目录安装新版，保留刷新间隔和登录启动设置。继续吗？","卸载并更新",
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            if(uninstall && MessageBox.Show(this,"确认卸载 CodexQuota 额度小组件？\nCodex 桌面版和登录信息会保留。","卸载 CodexQuota",
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            try {
                string dir=installed ? InstalledFolder() : ValidateDirectory(path.Text);
                bool start=startup.Checked;
                if(installed && !uninstall) {
                    string command=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run","CodexQuotaTray",null) as string;
                    start=String.Equals(command,"\""+Path.Combine(dir,AppName)+"\"",StringComparison.OrdinalIgnoreCase);
                }
                bool launchAfter=launch.Checked;
                busy=true;
                replace.Enabled=remove.Enabled=action.Enabled=cancel.Enabled=browse.Enabled=path.Enabled=startup.Enabled=launch.Enabled=false;
                if (uninstall) remove.Text="卸载中…"; else if(clean) replace.Text="正在更新…"; else action.Text="正在安装…";
                int status=await Task.Run(()=>ApplyChange(dir,installed,uninstall,launchAfter,()=>
                    uninstall ? WindowsInstaller("/x "+Product) : Install(dir,start,installed,clean)));
                string message=uninstall ? "CodexQuota 已卸载。" : "CodexQuota "+Release+" 已安装到 "+dir+"。";
                try {
                    SyncStartup(@"Software\Microsoft\Windows\CurrentVersion\Run","CodexQuotaTray",Path.Combine(dir,AppName),!uninstall && start);
                } catch(Exception) { message+="\n未能同步登录启动设置，请在 Windows 启动应用中检查。"; }
                if (status==3010) message+="\n请稍后重启 Windows 以完成操作。";
                else if (!uninstall && launchAfter)
                    message+="\n\n小组件已启动，可在任务栏右下角查看额度。";
                MessageBox.Show(this,message,Text,MessageBoxButtons.OK,MessageBoxIcon.Information);
                busy=false;
                Close();
            } catch(Exception ex) {
                busy=false;
                cancel.Enabled=browse.Enabled=path.Enabled=startup.Enabled=launch.Enabled=true;
                action.Enabled=canInstall;
                remove.Enabled=installed;
                replace.Enabled=true;
                replace.Text="卸载并更新";
                remove.Text="卸载";
                action.Text=actionName;
                MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            try {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
#if PREVIEW
                if(args.Length==1 && args[0]=="--detect") {
                    string current=InstalledVersion();
                    Console.WriteLine("Detected version: "+current);
                    if (current!=null) Console.WriteLine("Detected directory: "+InstalledFolder());
                    return 0;
                }
                foreach(string state in new[]{null,"1.2.0",Release}) {
                    using (var f=new Setup(state,@"D:\CodexQuota")) {
                        f.CreateControl();
                        foreach(Control child in f.Controls) {var handle=child.Handle;}
                        using(var bmp=new Bitmap(f.Width,f.Height)) {
                            f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));
                            bmp.Save(state==null?"build\\install.png":state==Release?"build\\maintenance.png":"build\\update.png",System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                }
#else
                string version=InstalledVersion();
                string dir=Directory.Exists(@"D:\") ? @"D:\CodexQuota" :
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexQuota");
                if (version!=null) {
                    try {dir=InstalledFolder();} catch(IOException) {dir="未找到原程序，可先卸载再安装";}
                }
                bool owner;
                using(var gate=new Mutex(true,@"Local\CodexQuota.Setup",out owner)) {
                    if(!owner) {MessageBox.Show("已有一个安装程序正在运行。","CodexQuota");return 1;}
                    using(var form=new Setup(version,dir)) Application.Run(form);
                }
#endif
                return 0;
            } catch(Exception error) {
#if PREVIEW
                Console.Error.WriteLine(error.Message);
#else
                MessageBox.Show(error.Message,"CodexQuota");
#endif
                return 1;
            }
        }
    }
}
