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
[assembly: AssemblyVersion("1.6.1.0")]

namespace ChatGPTQuotaSetup
{
    internal sealed class Setup : Form
    {
        const string Product = "{15657FE8-F8CB-4C4E-B55B-C8B6A622D1CF}";
        const string LegacyComponent = "{CE0DD975-BFCE-4889-BDC6-97E959EB290F}";
        const string AppComponent = "{401AFB17-18CD-4994-8F1F-FD7707907603}";
        const string Release = "1.6.1";
        const string DisplayName = "ChatGPT Quota";
        const string AppId = "ChatGPT-Quota";
        const string AppName = AppId+".exe";
        const string LegacyName = "CodexQuota.exe";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string LegacySetting = "CodexQuotaTray";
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
        // Keep this boundary fixed when the release number changes.
        internal static bool NeedsMigration(string version)
        {
            return version!=null && new Version(version)<new Version(1,6,0);
        }
        static string DefaultFolder()
        {
            return Path.Combine(Directory.Exists(@"D:\") ? @"D:\" :
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),AppId);
        }
        internal static string MigrationFolder(string location)
        {
            string parent=Path.GetDirectoryName(location.TrimEnd(Path.DirectorySeparatorChar));
            return String.IsNullOrEmpty(parent) ? DefaultFolder() : Path.Combine(parent,AppId);
        }
        static string InstalledFolder(bool legacy)
        {
            int len=1024;
            var text=new StringBuilder(len);
            if(MsiGetComponentPath(Product,legacy ? LegacyComponent : AppComponent,text,ref len)!=3 ||
                !String.Equals(Path.GetFileName(text.ToString()),legacy ? LegacyName : AppName,StringComparison.OrdinalIgnoreCase))
                throw new IOException("无法定位已安装的程序，请从 Windows 设置中卸载后重试。");
            return Path.GetDirectoryName(text.ToString());
        }

        // Only read the target. Never resolve or launch a link during setup.
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int count,IntPtr data,uint flags);
        }
        internal static bool TargetsWidget(string link,string exe)
        {
            object shortcut=null;
            try {
                if(String.IsNullOrEmpty(exe) || !File.Exists(link) ||
                   (File.GetAttributes(link)&FileAttributes.ReparsePoint)!=0) return false;
                shortcut=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)shortcut).Load(link,0);
                var target=new StringBuilder(1024);
                ((IShellLinkW)shortcut).GetPath(target,target.Capacity,IntPtr.Zero,4);
                return String.Equals(target.ToString(),exe,StringComparison.OrdinalIgnoreCase);
            } catch(COMException) { return false; }
              catch(IOException) { return false; }
              catch(UnauthorizedAccessException) { return false; }
            finally { if(shortcut!=null) Marshal.ReleaseComObject(shortcut); }
        }

        internal sealed class DesktopLinks
        {
            readonly string current,legacy,preview,previousExe;
            readonly bool ownsCurrent,ownsLegacy,ownsPreview,otherConflict;
            internal readonly bool Conflict;
            internal bool Selected { get { return ownsCurrent || ownsLegacy || ownsPreview; } }

            static bool Occupied(string link,bool owned)
            {
                return Directory.Exists(link) || (File.Exists(link) && !owned);
            }

            internal DesktopLinks(string folder,string installedExe)
            {
                if(String.IsNullOrEmpty(folder)) { Conflict=true; return; }
                previousExe=installedExe;
                current=Path.Combine(folder,DisplayName+".lnk");
                legacy=Path.Combine(folder,"CodexQuota.lnk");
                preview=Path.Combine(folder,"ChatGPT 额度.lnk");
                ownsCurrent=TargetsWidget(current,previousExe);
                ownsLegacy=TargetsWidget(legacy,previousExe);
                ownsPreview=TargetsWidget(preview,previousExe);
                Conflict=Occupied(current,ownsCurrent);
                otherConflict=Occupied(legacy,ownsLegacy) || Occupied(preview,ownsPreview);
            }

            internal string Options(bool uninstall,bool selected)
            {
                if(Conflict || (uninstall && otherConflict)) return KeepLink;
                return " DESKTOPSHORTCUT="+(!uninstall && selected ? "1" : "0");
            }

            // The previous target may be in a different folder. Never match by link name alone.
            internal void Finish(bool uninstall,bool selected)
            {
                if(ownsLegacy && TargetsWidget(legacy,previousExe)) File.Delete(legacy);
                // Keep a working preview shortcut if a different file occupies the new name.
                if(ownsPreview && (uninstall || !Conflict) && TargetsWidget(preview,previousExe)) File.Delete(preview);
                if((uninstall || !selected) && ownsCurrent && TargetsWidget(current,previousExe)) File.Delete(current);
            }
        }
        readonly TextBox path = new TextBox();
        readonly ToolTip pathTip = new ToolTip();
        readonly CheckBox startup = new CheckBox(), desktop = new CheckBox(), launch = new CheckBox();
        readonly Button action = new Button(), cancel = new Button(), browse = new Button(), remove = new Button();
        readonly Color accent = Color.FromArgb(0,116,90);
        readonly Color muted = Color.FromArgb(86,99,112);
        readonly bool installed;
        readonly bool migrate;
        readonly string previousVersion;
        readonly string actionName;
        readonly string desktopFolder;
        readonly bool canInstall;
        readonly float scale;
        readonly int notesHeight;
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
        int AddReleaseNotes()
        {
            string notes=ChatGPTQuota.ReleaseNotes.Embedded();
            if(String.IsNullOrWhiteSpace(notes)) return 0;
            Caption("更新日志",Edge-4,103,RightEdge-Edge,24,10,true,ForeColor);
            int available=Math.Min(Pixels(100),Screen.FromControl(this).WorkingArea.Height-Height-Pixels(64));
            var body=ChatGPTQuota.ReleaseNotes.AddBody(this,notes,Pixels(Edge),Pixels(131),
                ClientSize.Width-2*Pixels(Edge),Math.Max(1,available),new Font("Microsoft YaHei UI",9.5f));
            return 50+(int)Math.Ceiling(body.Height/scale);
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
        Setup(string version,string location,string folder)
        {
            installed=version!=null;
            previousVersion=version;
            migrate=NeedsMigration(version);
            bool chooseFolder=!installed || migrate;
            desktopFolder=folder;
            var links=new DesktopLinks(folder,installed ? Path.Combine(location,migrate ? LegacyName : AppName) : null);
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
            notesHeight=canInstall ? AddReleaseNotes() : 0;
            if(notesHeight>0) ClientSize=new Size(Pixels(Wide),Pixels(348+notesHeight));
            Caption("安装位置",Edge-4,103+notesHeight,432,24,10,true,ForeColor);
            Add(path,migrate ? MigrationFolder(location) : location,Edge,137+notesHeight,chooseFolder?344:RightEdge-Edge,29);
            path.AutoSize=false;
            path.Height=Pixels(29);
            path.ReadOnly=!chooseFolder;
            path.TextChanged+=delegate { UpdatePathTip(); };
            UpdatePathTip();
            if (chooseFolder) {
                Add(browse,"浏览…",RightEdge-79,136+notesHeight,79,31,9);
                Style(browse,false);
                browse.Click+=Browse;
                Add(startup,"开机自启",Edge,174+notesHeight,RightEdge-Edge,24);
                startup.Checked=!migrate || StartupEnabled(RunKey,LegacySetting,Path.Combine(location,LegacyName));
            }
            if (canInstall) {
                Add(desktop,links.Conflict?"无法创建桌面快捷方式，已有文件会保留":"创建桌面快捷方式",Edge,(chooseFolder?201:182)+notesHeight,RightEdge-Edge,24);
                desktop.Enabled=!links.Conflict;
                desktop.Checked=desktop.Enabled && links.Selected;
                Add(launch,upgrade?"更新后启动":"安装后启动",Edge,(chooseFolder?228:213)+notesHeight,RightEdge-Edge,24);
                launch.Checked=true;
                Note(migrate ? "本次更新会自动卸载旧版，保留原有设置。" :
                     installed ? actionName+"时自动退出，保留原有设置。" :
                     "仅为当前用户安装，沿用 ChatGPT 登录状态。",(chooseFolder?254:247)+notesHeight);
            } else {
                Note("已安装 v"+version+"，请使用对应版本的安装包。",189);
                Note("卸载时会自动退出小组件。",220);
            }
            if (installed) {
                Add(remove,"卸载",Edge,298+notesHeight,76,34);
                Style(remove,false);
                remove.ForeColor=Color.FromArgb(169,50,54);
                remove.Click+=Execute;
            }
            Add(cancel,"取消",RightEdge-(canInstall?212:94),298+notesHeight,94,34);
            Style(cancel,false);
            cancel.Click+=delegate {Close();};
            if (canInstall) {
                Add(action,actionName,RightEdge-108,298+notesHeight,108,34,10,true);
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
                if(notesHeight>0) g.FillRectangle(rule,Pixels(Edge),Pixels(93+notesHeight),width,Pixels(1));
                g.FillRectangle(rule,Pixels(Edge),Pixels(283+notesHeight),width,Pixels(1));
            }
            g.ScaleTransform(scale,scale);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using (var symbol=SetupArt.Draw(Math.Max(24,Pixels(50)),true))
                g.DrawImage(symbol,new Rectangle(Edge-2,22,50,50));
        }

        Form UninstallDialog(out CheckBox clear)
        {
            var dialog=new Form {
                Text="卸载 "+DisplayName,ShowInTaskbar=false,ShowIcon=false,AutoScaleMode=AutoScaleMode.None,
                BackColor=BackColor,ForeColor=ForeColor,FormBorderStyle=FormBorderStyle.FixedDialog,
                StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false,
                ClientSize=new Size(Pixels(356),Pixels(188))
            };
            var title=new Label {Text="确定卸载 "+DisplayName+"？",AutoSize=true,
                Font=new Font("Microsoft YaHei UI",11,FontStyle.Bold),Location=new Point(Pixels(19),Pixels(18))};
            clear=new CheckBox {Text="同时删除小组件设置",Checked=true,AutoSize=true,
                Font=new Font("Microsoft YaHei UI",10),Location=new Point(Pixels(23),Pixels(58))};
            var note=new Label {Text="不影响 ChatGPT 登录状态。",AutoSize=true,ForeColor=muted,
                Font=new Font("Microsoft YaHei UI",9),Location=new Point(Pixels(19),Pixels(90))};
            var back=new Button {Text="取消",DialogResult=DialogResult.Cancel,TabIndex=0};
            var confirm=new Button {Text="卸载",DialogResult=DialogResult.OK,TabIndex=2};
            clear.TabIndex=1;
            back.SetBounds(Pixels(144),Pixels(134),Pixels(90),Pixels(34));
            confirm.SetBounds(Pixels(244),Pixels(134),Pixels(90),Pixels(34));
            back.Font=confirm.Font=new Font("Microsoft YaHei UI",10);
            Style(back,false);
            Style(confirm,true);
            confirm.BackColor=remove.ForeColor;
            dialog.Controls.AddRange(new Control[]{title,clear,note,back,confirm});
            dialog.CancelButton=back;
            dialog.ActiveControl=back;
            return dialog;
        }

        void Browse(object sender,EventArgs e)
        {
            using (var picker=new FolderBrowserDialog()) {
                picker.Description="选择安装位置。若选择上级文件夹，会自动添加 ChatGPT-Quota 子目录。";
                if (Directory.Exists(path.Text)) picker.SelectedPath=path.Text;
                if (picker.ShowDialog(this)!=DialogResult.OK) return;
                string selected=picker.SelectedPath;
                path.Text=String.Equals(Path.GetFileName(selected),AppId,StringComparison.OrdinalIgnoreCase) ?
                    selected : Path.Combine(selected,AppId);
            }
        }

        static string ValidateDirectory(string input)
        {
            string dir=input.Trim();
            if (dir.Length<3 || !Char.IsLetter(dir[0]) || dir[1]!=':' || dir[2]!='\\' || dir.IndexOf('"')>=0 ||
                dir.IndexOfAny(Path.GetInvalidPathChars())>=0)
                throw new IOException(@"请输入本地完整目录，例如 D:\ChatGPT-Quota。");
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
                int status=MsiBeginTransaction(AppId+"-"+Guid.NewGuid().ToString("N"),0,out handle,out evt);
                if(status!=0) return status;
                pending=true;
                // The cached MSI may still own the previous shortcut name.
                status=MsiConfigureProductEx(product,0,2,"REMOVE=ALL REBOOT=ReallySuppress"+KeepLink);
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

        internal static int InstallPackage(string product,string file,string options,string previousVersion)
        {
            if(NeedsMigration(previousVersion)) return ReplaceProduct(product,file,options);
            bool existing=previousVersion!=null;
            int result=WindowsInstaller("/i \""+file+"\" "+options+
                (existing ? " REINSTALL=ALL REINSTALLMODE=vas" : ""));
            // Windows Installer can reject a recache from a different source directory.
            if(existing && result==1603 && MsiQueryProductState(product)==5)
                return ReplaceProduct(product,file,options);
            return result;
        }

        static int Install(string dir,bool start,string previousVersion,string linkOption)
        {
            string folder=Path.Combine(Path.GetTempPath(),AppId+"-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,AppId+".msi");
            try {
                using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream(AppId+".msi"))
                using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write)) {
                    if(source==null) throw new IOException("安装包不完整。");
                    source.CopyTo(output);
                }
                string options="INSTALLDIR=\""+dir+"\" AUTOSTART="+(start?"1":"0")+linkOption;
                return InstallPackage(Product,file,options,previousVersion);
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
                        var channel=Path.GetFileName(exe)==LegacyName ? @"Local\CodexQuota.Exit." : @"Local\ChatGPTQuota.Exit.";
                        if (EventWaitHandle.TryOpenExisting(channel+p.Id,out signal)) {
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

        internal static int ApplyChange(string dir,string previousExe,bool uninstall,bool launchAfter,Func<int> change,Action committed=null)
        {
            string exe=Path.Combine(dir,AppName);
            bool stopped=previousExe!=null && StopInstalled(previousExe);
            int status;
            try {
                status=change();
                if(status!=0 && status!=3010) throw new IOException(ErrorText(status));
            } catch(Exception error) {
                if (stopped && File.Exists(previousExe)) {
                    try { StartWidget(previousExe); }
                    catch(Exception) { throw new IOException(error.Message+"\n未能恢复小组件，请手动启动。"); }
                }
                throw;
            }
            if(committed!=null) committed();
            if(status==0 && !uninstall && launchAfter) {
                try { StartWidget(exe); }
                catch(Exception) { throw new IOException("安装已完成，请手动启动 "+exe); }
            }
            return status;
        }
        static bool StartupMatches(string value,string exe)
        {
            return String.Equals(value,exe,StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(value,"\""+exe+"\"",StringComparison.OrdinalIgnoreCase);
        }

        internal static bool StartupEnabled(string key,string name,string exe)
        {
            using(var run=Registry.CurrentUser.OpenSubKey(key))
                return run!=null && StartupMatches(run.GetValue(name) as string,exe);
        }

        internal static void SyncStartup(string key,string name,string exe,bool enabled)
        {
            string command="\""+exe+"\"";
            using(var run=Registry.CurrentUser.CreateSubKey(key)) {
                string value=run.GetValue(name) as string;
                bool present=StartupMatches(value,exe);
                if(enabled && !present) run.SetValue(name,command);
                if(!enabled && present) run.DeleteValue(name,false);
            }
        }
        // Copy only validated preferences. Never import a cached update offer or a startup command.
        internal static void MigrateSettings(string oldKey,string newKey)
        {
            using(var source=Registry.CurrentUser.OpenSubKey(oldKey))
            using(var target=Registry.CurrentUser.CreateSubKey(newKey)) {
                CopyPreference(source,target,"RefreshMinutes",new[]{1,2,5,10,15,30});
                CopyPreference(source,target,"UpdateCheckDays",new[]{0,1,7});
                target.DeleteValue("LastUpdateCheck",false);
                target.DeleteValue("LatestVersion",false);
                target.DeleteValue("LatestNotes",false);
            }
            ClearSettings(oldKey);
        }

        static void CopyPreference(RegistryKey source,RegistryKey target,string name,int[] choices)
        {
            object value=source==null ? null : source.GetValue(name);
            if(value is int && Array.IndexOf(choices,(int)value)>=0)
                target.SetValue(name,value,RegistryValueKind.DWord);
            else target.DeleteValue(name,false);
        }

        internal static void FinishSettings(string oldKey,string newKey,bool migrate,bool uninstall,bool clear)
        {
            if(uninstall && clear) {
                ClearSettings(newKey);
                ClearSettings(oldKey);
            } else if(migrate) MigrateSettings(oldKey,newKey);
        }

        internal static void ClearSettings(string subkey)
        {
            // Only remove preferences owned by the widget, after Windows Installer commits.
            using(var settings=Registry.CurrentUser.OpenSubKey(subkey,true)) {
                if(settings==null) return;
                foreach(string value in new[]{"RefreshMinutes","TrayWindowMinutes","UpdateCheckDays","LastUpdateCheck","LatestVersion","LatestNotes","DesktopShortcut"})
                    settings.DeleteValue(value,false);
                if(settings.ValueCount!=0 || settings.SubKeyCount!=0) return;
            }
            Registry.CurrentUser.DeleteSubKey(subkey,false);
        }
        async void Execute(object sender,EventArgs e)
        {
            if(busy) return;
            bool allowShortcut=desktop.Enabled;
            bool uninstall=sender==remove;
            bool clearSettings=false;
            if(uninstall) {
                CheckBox clear;
                using(var dialog=UninstallDialog(out clear)) {
                    if(dialog.ShowDialog(this)!=DialogResult.OK) return;
                    clearSettings=clear.Checked;
                }
            }
            try {
                if(InstalledVersion()!=previousVersion) throw new IOException("已安装的版本有变化，请重新打开安装程序。");
                string oldDir=installed ? InstalledFolder(migrate) : null;
                string previousExe=installed ? Path.Combine(oldDir,migrate ? LegacyName : AppName) : null;
                string dir=uninstall || (installed && !migrate) ? oldDir : ValidateDirectory(path.Text);
                if(migrate && !uninstall && MessageBox.Show(this,
                    "将卸载 v"+previousVersion+" 并安装到 "+dir+"。\n保留刷新间隔和检查更新频率，自启和快捷方式按本次选择设置。\n不影响 ChatGPT 登录状态。是否继续？",
                    "确认更新",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                bool start=startup.Checked;
                if(installed && !migrate && !uninstall) start=StartupEnabled(RunKey,AppId,previousExe);
                bool launchAfter=launch.Checked;
                // The user may have replaced the shortcut while the installer was open.
                var links=new DesktopLinks(desktopFolder,previousExe);
                bool selected=desktop.Checked;
                string linkOption=links.Options(uninstall,selected);
                busy=true;
                remove.Enabled=action.Enabled=cancel.Enabled=browse.Enabled=path.Enabled=startup.Enabled=desktop.Enabled=launch.Enabled=false;
                if (uninstall) remove.Text="卸载中…"; else action.Text=actionName+"中…";
                string message=uninstall ? DisplayName+" 已卸载。" : DisplayName+" "+Release+" 已安装到 "+dir+"。";
                int status=await Task.Run(()=>ApplyChange(dir,previousExe,uninstall,launchAfter,()=>
                    uninstall ? WindowsInstaller("/x "+Product+linkOption) : Install(dir,start,previousVersion,linkOption),delegate {
                    try { links.Finish(uninstall,selected); }
                    catch(Exception) { message+="\n未能清理旧的桌面快捷方式。"; }
                    try { FinishSettings(@"Software\"+LegacySetting,@"Software\"+AppId,migrate,uninstall,clearSettings); }
                    catch(Exception) {
                        message+=uninstall && clearSettings ? "\n部分小组件设置未能清除。" : "\n设置未能完整迁移，请检查刷新和更新频率。";
                    }
                    try {
                        if(migrate) SyncStartup(RunKey,LegacySetting,previousExe,false);
                        if(!migrate || !uninstall) SyncStartup(RunKey,AppId,Path.Combine(dir,AppName),!uninstall && start);
                    } catch(Exception) { message+="\n未能同步开机自启设置，请在 Windows 启动应用中检查。"; }
                }));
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
                    if (current!=null) Console.WriteLine("Detected directory: "+InstalledFolder(NeedsMigration(current)));
                    return 0;
                }
                foreach(string state in new[]{null,"1.5.1","1.6.0",Release}) {
                    using (var f=new Setup(state,NeedsMigration(state)?@"D:\CodexQuota":DefaultFolder(),Path.GetFullPath(@"build\preview-desktop"))) {
                        f.CreateControl();
                        foreach(Control child in f.Controls) {var handle=child.Handle;}
                        if(state==Release) {
                            CheckBox clear;
                            using(var dialog=f.UninstallDialog(out clear)) {
                                if(!clear.Checked || dialog.CancelButton==null) throw new InvalidOperationException();
                                // The secondary form needs a layout pass for its controls to render.
                                dialog.Opacity=0;
                                dialog.Show();
                                foreach(Control child in dialog.Controls) {var handle=child.Handle;}
                                using(var image=new Bitmap(dialog.Width,dialog.Height)) {
                                    dialog.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
                                    image.Save(@"build\uninstall.png",System.Drawing.Imaging.ImageFormat.Png);
                                }
                            }
                        }
                        using(var bmp=new Bitmap(f.Width,f.Height)) {
                            f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));
                            string name=state==null ? "install" : state==Release ? "maintenance" :
                                NeedsMigration(state) ? "update" : "upgrade";
                            bmp.Save("build\\"+name+".png",System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                }
#else
                string version=InstalledVersion();
                string dir=version==null ? DefaultFolder() : InstalledFolder(NeedsMigration(version));
                bool owner;
                using(var gate=new Mutex(true,@"Local\ChatGPTQuota.Setup",out owner)) {
                if(!owner) {MessageBox.Show("安装程序已在运行。",DisplayName);return 1;}
                    using(var form=new Setup(version,dir,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory))) Application.Run(form);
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
