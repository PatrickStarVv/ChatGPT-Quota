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

[assembly: AssemblyTitle("ChatGPT Quota 安装程序")]
[assembly: AssemblyProduct("ChatGPT Quota")]
[assembly: AssemblyVersion("1.5.0.0")]

namespace CodexQuotaSetup
{
    internal sealed class Setup : Form
    {
        const string Product = "{15657FE8-F8CB-4C4E-B55B-C8B6A622D1CF}";
        const string AppComponent = "{CE0DD975-BFCE-4889-BDC6-97E959EB290F}";
        const string Release = "1.5.0";
        const string DisplayName = "ChatGPT Quota";
        const string AppName = "CodexQuota.exe";
        internal const string KeepLink = " DESKTOPSHORTCUT=keep";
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

        // Only read the target. Never resolve or launch a link during setup.
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int count,IntPtr data,uint flags);
        }
        internal static bool TargetsWidget(string link,string dir)
        {
            object shortcut=null;
            try {
                shortcut=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)shortcut).Load(link,0);
                var target=new StringBuilder(1024);
                ((IShellLinkW)shortcut).GetPath(target,target.Capacity,IntPtr.Zero,4);
                return String.Equals(target.ToString(),Path.Combine(dir,AppName),StringComparison.OrdinalIgnoreCase);
            } catch(COMException) { return false; }
              catch(IOException) { return false; }
              catch(UnauthorizedAccessException) { return false; }
            finally { if(shortcut!=null) Marshal.ReleaseComObject(shortcut); }
        }
        readonly TextBox path = new TextBox();
        readonly ToolTip pathTip = new ToolTip();
        readonly CheckBox startup = new CheckBox(), desktop = new CheckBox(), launch = new CheckBox();
        readonly Button action = new Button(), cancel = new Button(), browse = new Button(), remove = new Button();
        readonly Color accent = Color.FromArgb(0,116,90);
        readonly Color muted = Color.FromArgb(86,99,112);
        readonly bool installed;
        readonly string actionName;
        readonly string linkPath;
        readonly bool canInstall;
        readonly float scale;
        bool busy;

        const int Edge=26, Wide=484, RightEdge=Wide-Edge;
        int Pixels(int x) { return (int)Math.Round(x*scale); }
        int Horizontal(int x) { return x<=Wide/2 ? Pixels(x) : ClientSize.Width-Pixels(Wide-x); }
        T Add<T>(T c,string text,int x,int y,int width,int height,float fontSize=10,bool bold=false) where T:Control
        {
            c.Text=text;
            c.Font=new Font("Microsoft YaHei UI",fontSize,bold ? FontStyle.Bold : FontStyle.Regular);
            // Round the endpoints, so controls sharing an edge stay aligned at fractional DPI.
            c.SetBounds(Horizontal(x),Pixels(y),Horizontal(x+width)-Horizontal(x),Pixels(height));
            Controls.Add(c);
            return c;
        }
        void Caption(string s,int x,int y,int w,int h,float size,bool bold,Color color)
        {
            Add(new Label {ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,BackColor=Color.Transparent},s,x,y,w,h,size,bold);
        }
        void Note(string text,int y)
        {
            // Leave room for the label's built-in text padding.
            var note=Add(new Label {ForeColor=muted,TextAlign=ContentAlignment.MiddleLeft},text,Edge,y,RightEdge-Edge,22,9);
            note.Left-=Pixels(3);
        }
        void UpdatePathTip()
        {
            var flags=TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            bool clipped=TextRenderer.MeasureText(path.Text,path.Font,Size.Empty,flags).Width>path.ClientSize.Width;
            pathTip.SetToolTip(path,clipped ? path.Text : null);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing) pathTip.Dispose();
            base.Dispose(disposing);
        }
        void Style(Button b, bool primary)
        {
            b.FlatStyle=FlatStyle.Flat;
            b.BackColor=primary ? accent : Color.White;
            b.ForeColor=primary ? Color.White : ForeColor;
            b.FlatAppearance.BorderColor=primary ? accent : Color.FromArgb(200,208,213);
            b.Cursor=Cursors.Hand;
        }
        Setup(string version,string location,string shortcutPath=null)
        {
            installed=version!=null;
            linkPath=shortcutPath;
            bool linkExists=File.Exists(linkPath);
            bool hasShortcut=linkExists && installed && TargetsWidget(linkPath,location);
            bool linkConflict=linkExists && !hasShortcut;
            bool upgrade=installed && new Version(version)<new Version(Release);
            canInstall=!installed || upgrade || version==Release;
            actionName=!installed ? "安装" : upgrade ? "更新" : "重新安装";
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.CenterScreen;
            MaximizeBox=false;
            MinimizeBox=false;
            DoubleBuffered=true;
            BackColor=Color.White;
            ForeColor=Color.FromArgb(23,35,46);
            Text=DisplayName+"  ·  安装与卸载";
            using(var g=CreateGraphics()) scale=g.DpiX/96f;
            ClientSize=new Size(Pixels(Wide),Pixels(348));
            Caption(DisplayName,79,20,300,34,15,true,ForeColor);
            var license=Add(new LinkLabel {LinkColor=accent,LinkBehavior=LinkBehavior.HoverUnderline,TextAlign=ContentAlignment.TopRight},
                "GPL-3.0",RightEdge-72,32,72,22,9);
            license.Left+=Math.Max(5,Pixels(4)); // LinkLabel includes trailing text padding.
            license.LinkClicked+=delegate {
                using(var dialog=new Form {Text=DisplayName+"  ·  GPL-3.0",StartPosition=FormStartPosition.CenterParent,
                    ClientSize=new Size(Pixels(650),Pixels(440))})
                using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("LICENSE"))
                using(var reader=new StreamReader(stream)) {
                    dialog.Controls.Add(new TextBox {Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
                        Dock=DockStyle.Fill,Text=reader.ReadToEnd().Replace("\r\n","\n").Replace("\n",Environment.NewLine)});
                    dialog.ShowDialog(this);
                }
            };
            string versions=upgrade ? "v"+version+" → v"+Release : "v"+Release+(installed && canInstall ? "   已安装" : "");
            Caption("任务栏额度小组件   ·   "+versions,81,54,380,22,9,false,muted);
            Caption("安装位置",Edge-4,103,432,24,10,true,ForeColor);
            Add(path,location,Edge,137,installed?RightEdge-Edge:344,29);
            path.AutoSize=false;
            path.Height=Pixels(29);
            path.ReadOnly=installed;
            path.TextChanged+=delegate { UpdatePathTip(); };
            UpdatePathTip();
            if (!installed) {
                Add(browse,"浏览…",RightEdge-79,136,79,31,9);
                Style(browse,false);
                browse.Click+=Browse;
                Add(startup,"开机自启",Edge,174,RightEdge-Edge,24);
                startup.Checked=true;
            }
            if (canInstall) {
                Add(desktop,linkConflict?"桌面已有同名快捷方式，将保留原文件":"创建桌面快捷方式",Edge,installed?182:201,RightEdge-Edge,24);
                desktop.Enabled=!linkConflict;
                desktop.Checked=hasShortcut;
                Add(launch,upgrade?"更新后启动":"安装后启动",Edge,installed?213:228,RightEdge-Edge,24);
                launch.Checked=true;
                Note(installed ? actionName+"时自动退出，保留原有设置。" :
                        "仅为当前用户安装，沿用 ChatGPT 登录状态。",installed?247:254);
            } else {
                Note("已安装 v"+version+"，请使用对应版本的安装包。",189);
                Note("卸载时会自动退出小组件。",220);
            }
            if (installed) {
                Add(remove,"卸载",Edge,298,76,34);
                Style(remove,false);
                remove.ForeColor=Color.FromArgb(169,50,54);
                remove.Click+=Execute;
            }
            Add(cancel,"取消",RightEdge-(canInstall?212:94),298,94,34);
            Style(cancel,false);
            cancel.Click+=delegate {Close();};
            if (canInstall) {
                Add(action,actionName,RightEdge-108,298,108,34,10,true);
                Style(action,true);
                action.Click+=Execute;
            }
            CancelButton=cancel;
            FormClosing+=delegate(object s,FormClosingEventArgs e){if(busy) e.Cancel=true;};
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            using (var rule=new SolidBrush(Color.FromArgb(226,231,235))) {
                int width=ClientSize.Width-2*Pixels(Edge);
                g.FillRectangle(rule,Pixels(Edge),Pixels(93),width,Pixels(1));
                g.FillRectangle(rule,Pixels(Edge),Pixels(283),width,Pixels(1));
            }
            g.ScaleTransform(scale,scale);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using (var symbol=SetupArt.Draw(Math.Max(24,Pixels(50)),true))
                g.DrawImage(symbol,new Rectangle(Edge-2,22,50,50));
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
                status=MsiConfigureProductEx(product,0,2,"REMOVE=ALL REBOOT=ReallySuppress"+
                    (options.EndsWith(KeepLink,StringComparison.Ordinal) ? KeepLink : ""));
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

        internal static int InstallPackage(string product,string file,string options,bool existing)
        {
            int result=WindowsInstaller("/i \""+file+"\" "+options+
                (existing ? " REINSTALL=ALL REINSTALLMODE=vas" : ""));
            // Windows Installer can reject a recache from a different source directory.
            if(existing && result==1603 && MsiQueryProductState(product)==5)
                return ReplaceProduct(product,file,options);
            return result;
        }

        static int Install(string dir,bool start,bool upgrade,string linkOption)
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
                string options="INSTALLDIR=\""+dir+"\" AUTOSTART="+(start?"1":"0")+linkOption;
                return InstallPackage(Product,file,options,upgrade);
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
            bool allowShortcut=desktop.Enabled;
            bool uninstall=sender==remove;
            if(uninstall && MessageBox.Show(this,"确定卸载 "+DisplayName+"？\nChatGPT 桌面版和登录信息会保留。","卸载 "+DisplayName,
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            try {
                string dir=installed ? InstalledFolder() : ValidateDirectory(path.Text);
                bool start=startup.Checked;
                if(installed && !uninstall) {
                    string command=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run","CodexQuotaTray",null) as string;
                    start=String.Equals(command,"\""+Path.Combine(dir,AppName)+"\"",StringComparison.OrdinalIgnoreCase);
                }
                bool launchAfter=launch.Checked;
                // The user may have replaced the shortcut while the installer was open.
                bool keep=File.Exists(linkPath) && (!installed || !TargetsWidget(linkPath,dir));
                string linkOption=keep ? KeepLink : " DESKTOPSHORTCUT="+(desktop.Checked?"1":"0");
                busy=true;
                remove.Enabled=action.Enabled=cancel.Enabled=browse.Enabled=path.Enabled=startup.Enabled=desktop.Enabled=launch.Enabled=false;
                if (uninstall) remove.Text="卸载中…"; else action.Text=actionName+"中…";
                int status=await Task.Run(()=>ApplyChange(dir,installed,uninstall,launchAfter,()=>
                    uninstall ? WindowsInstaller("/x "+Product+(keep?KeepLink:"")) : Install(dir,start,installed,linkOption)));
                string message=uninstall ? DisplayName+" 已卸载。" : DisplayName+" "+Release+" 已安装到 "+dir+"。";
                try {
                    SyncStartup(@"Software\Microsoft\Windows\CurrentVersion\Run","CodexQuotaTray",Path.Combine(dir,AppName),!uninstall && start);
                } catch(Exception) { message+="\n未能同步开机自启设置，请在 Windows 启动应用中检查。"; }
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
                desktop.Enabled=allowShortcut;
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
                foreach(string state in new[]{null,"1.4.4",Release}) {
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
                if(!owner) {MessageBox.Show("安装程序已在运行。",DisplayName);return 1;}
                    string link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"CodexQuota.lnk");
                    using(var form=new Setup(version,dir,link)) Application.Run(form);
                }
#endif
                return 0;
            } catch(Exception error) {
#if PREVIEW
                Console.Error.WriteLine(error.Message);
#else
                MessageBox.Show(error.Message,DisplayName);
#endif
                return 1;
            }
        }
    }
}
