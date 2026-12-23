using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("ChatGPT Quota 安装程序")]

namespace ChatGPTQuotaSetup
{
    internal sealed partial class Setup : Form
    {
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
        readonly TextBox path = new TextBox();
        readonly ToolTip pathTip = new ToolTip();
        readonly CheckBox startup = new CheckBox(), desktop = new CheckBox(), launch = new CheckBox();
        readonly Button action = new Button(), cancel = new Button(), browse = new Button(), remove = new Button();
        readonly Color accent = Color.FromArgb(0,116,90);
        readonly Color muted = Color.FromArgb(86,99,112);
        readonly bool installed;
        readonly bool legacy;
        readonly string previousVersion;
        readonly string actionName;
        readonly string desktopFolder;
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
        Setup(string version,string location,string folder)
        {
            installed=version!=null;
            previousVersion=version;
            legacy=IsLegacy(version);
            bool chooseFolder=!installed || legacy;
            desktopFolder=folder;
            var links=new DesktopLinks(folder,installed ? Path.Combine(location,legacy ? LegacyName : AppName) : null);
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
            Add(new Label {Name="VersionLine",ForeColor=muted,TextAlign=ContentAlignment.MiddleLeft},
                "任务栏额度小组件   ·   "+versions,81,54,380,22,9);
            Caption("安装位置",Edge-4,103,432,24,10,true,ForeColor);
            Add(path,legacy ? MigrationFolder(location) : location,Edge,137,chooseFolder?344:RightEdge-Edge,29);
            path.AutoSize=false;
            path.Height=Pixels(29);
            path.ReadOnly=!chooseFolder;
            path.TextChanged+=delegate { UpdatePathTip(); };
            UpdatePathTip();
            if (chooseFolder) {
                Add(browse,"浏览…",RightEdge-79,136,79,31,9);
                Style(browse,false);
                browse.Click+=Browse;
                Add(startup,"开机自启",Edge,174,RightEdge-Edge,24);
                startup.Checked=!legacy || StartupEnabled(RunKey,LegacySetting,Path.Combine(location,LegacyName));
            }
            if (canInstall) {
                Add(desktop,links.Conflict?"无法创建桌面快捷方式，已有文件会保留":"创建桌面快捷方式",Edge,(chooseFolder?201:182),RightEdge-Edge,24);
                desktop.Enabled=!links.Conflict;
                desktop.Checked=desktop.Enabled && links.Selected;
                Add(launch,upgrade?"更新后启动":"安装后启动",Edge,(chooseFolder?228:213),RightEdge-Edge,24);
                launch.Checked=true;
                Note(legacy ? "本次更新会自动卸载旧版，保留原有设置。" :
                     installed ? actionName+"时自动退出，保留原有设置。" :
                     "仅为当前用户安装，沿用 ChatGPT 登录状态。",(chooseFolder?254:247));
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

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            // CreateGraphics creates the handle before the final scaled size is known.
            CenterToScreen();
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
            if(IsLegacy(previousVersion)) return ReplaceProduct(product,file,options);
            bool existing=previousVersion!=null;
            int result=WindowsInstaller("/i \""+file+"\" "+options+
                (existing ? " REINSTALL=ALL REINSTALLMODE=vaus" : ""));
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
        internal static void MigrateSettings(string oldKey,string newKey)
        {
            using(var source=Registry.CurrentUser.OpenSubKey(oldKey))
            using(var target=Registry.CurrentUser.CreateSubKey(newKey)) {
                object minutes=source==null ? null : source.GetValue("RefreshMinutes");
                if(minutes is int && Array.IndexOf(new[]{1,2,5,10},(int)minutes)>=0)
                    target.SetValue("RefreshMinutes",minutes,RegistryValueKind.DWord);
                else target.DeleteValue("RefreshMinutes",false);
                target.DeleteValue("UpdateCheckDays",false);
                target.DeleteValue("LastUpdateCheck",false);
                target.DeleteValue("UpdateRetryAt",false);
                target.DeleteValue("LatestVersion",false);
                target.DeleteValue("LatestNotes",false);
            }
            ClearSettings(oldKey);
        }

        internal static void FinishSettings(string oldKey,string newKey,bool migrate)
        {
            if(migrate) MigrateSettings(oldKey,newKey);
            else {
                using(var key=Registry.CurrentUser.OpenSubKey(newKey,true)) {
                    if(key==null) return;
                    key.DeleteValue("LatestNotes",false);
                    key.DeleteValue("UpdateCheckDays",false);
                }
            }
        }

        void Execute(object sender,EventArgs e)
        {
            if(busy) return;
            bool uninstall=sender==remove;
            bool clearSettings=false;
            if(uninstall) {
                CheckBox clear;
                using(var dialog=UninstallDialog(out clear,true)) {
                    if(dialog.ShowDialog(this)!=DialogResult.OK) return;
                    clearSettings=clear.Checked;
                }
            }
            ExecuteChange(uninstall,clearSettings);
        }

        async void ExecuteChange(bool uninstall,bool clearSettings)
        {
            if(busy) return;
            string operation=uninstall ? "卸载" : actionName;
            bool allowShortcut=desktop.Enabled,committed=false;
            string warning="";
            try {
                if(InstalledVersion()!=previousVersion) throw new IOException("已安装的版本有变化，请重新打开安装程序。");
                string oldDir=installed ? InstalledFolder(legacy) : null;
                string previousExe=installed ? Path.Combine(oldDir,legacy ? LegacyName : AppName) : null;
                string dir=uninstall || (installed && !legacy) ? oldDir : ValidateDirectory(path.Text);
                bool start=startup.Checked;
                if(installed && !legacy && !uninstall) start=StartupEnabled(RunKey,AppId,previousExe);
                bool launchAfter=launch.Checked;
                // The user may have replaced the shortcut while the installer was open.
                var links=new DesktopLinks(desktopFolder,previousExe);
                bool selected=desktop.Checked;
                string linkOption=links.Options(uninstall,selected);
                busy=true;
                remove.Enabled=action.Enabled=cancel.Enabled=browse.Enabled=path.Enabled=startup.Enabled=desktop.Enabled=launch.Enabled=false;
                if (uninstall) remove.Text="卸载中…"; else action.Text=actionName+"中…";
                int status=await Task.Run(()=>ApplyChange(dir,previousExe,uninstall,launchAfter,()=>
                    uninstall ? RemoveProduct(linkOption) : Install(dir,start,previousVersion,linkOption),delegate {
                    committed=true;
                    if(uninstall) {
                        warning+=FinishRemoval(links,previousExe,legacy,clearSettings);
                        return;
                    }
                    try { links.Finish(false,selected); }
                    catch(Exception) { warning+="\n未能清理旧的桌面快捷方式。"; }
                    try { FinishSettings(@"Software\"+LegacySetting,PreferencesKey,legacy); }
                    catch(Exception) { warning+="\n部分小组件设置未能同步。"; }
                    try {
                        if(legacy) SyncStartup(RunKey,LegacySetting,previousExe,false);
                        SyncStartup(RunKey,StartupName,Path.Combine(dir,AppName),start);
                    } catch(Exception) { warning+="\n未能同步开机自启设置，请在 Windows 启动应用中检查。"; }
                }));
                busy=false;
                ShowCompletion(this,operation,clearSettings,launchAfter,status,warning);
            } catch(Exception ex) {
                busy=false;
                // A launch failure after the MSI commit must not offer to install twice.
                if(committed) {
                    ShowCompletion(this,operation,clearSettings,false,0,warning+"\n"+ex.Message);
                    return;
                }
                cancel.Enabled=browse.Enabled=path.Enabled=startup.Enabled=launch.Enabled=true;
                action.Enabled=canInstall;
                remove.Enabled=installed;
                desktop.Enabled=allowShortcut;
                remove.Text="卸载";
                action.Text=actionName;
                ShowResult(this,operation+"失败",ex.Message,()=>ExecuteChange(uninstall,clearSettings));
            }
        }

#if PREVIEW
        static void Snapshot(Form form,string name)
        {
            using(var bmp=new Bitmap(form.Width,form.Height)) {
                form.DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));
                bmp.Save("build\\"+name+".png",System.Drawing.Imaging.ImageFormat.Png);
            }
        }
#endif

        [STAThread]
        static int Main()
        {
            try {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
#if PREVIEW
                foreach(string state in new[]{null,"1.7.2",Release}) {
                    using (var f=new Setup(state,DefaultFolder(),Path.GetFullPath(@"build\preview-desktop"))) {
                        f.Opacity=0;
                        f.ShowInTaskbar=false;
                        f.Show();
                        string name=state==null ? "install" : state==Release ? "maintenance" : "upgrade";
                        Snapshot(f,name);
                        ShowResult(f,f.actionName+"失败",ErrorText(1618),delegate {});
                        Snapshot(f,name+"-failed");
                        ((Button)f.Controls["Result"].Controls["Back"]).PerformClick();
                        ShowCompletion(f,f.actionName,false,true,0,"");
                        Snapshot(f,name+"-done");
                        if(state==Release) {
                            CheckBox clear;
                            using(var dialog=UninstallDialog(out clear,false)) {
                                if(!clear.Checked || dialog.CancelButton==null) throw new InvalidOperationException();
                                dialog.Opacity=0;
                                dialog.ShowInTaskbar=false;
                                dialog.Show();
                                Snapshot(dialog,"uninstall");
                                ShowCompletion(dialog,"卸载",true,false,0,"",true);
                                Snapshot(dialog,"uninstall-local");
                            }
                        }
                    }
                }
                using(var f=new Setup(Release,DefaultFolder(),Path.GetFullPath(@"build\preview-desktop"))) {
                    f.Opacity=0;
                    f.ShowInTaskbar=false;
                    f.Show();
                    ShowCompletion(f,"卸载",true,false,0,"");
                    Snapshot(f,"uninstall-done");
                }
#else
                string version=InstalledVersion();
                string dir=version==null ? DefaultFolder() : InstalledFolder(IsLegacy(version));
                bool owner;
                using(var gate=new Mutex(true,SetupGate,out owner)) {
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
