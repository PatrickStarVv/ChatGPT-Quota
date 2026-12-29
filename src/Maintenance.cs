using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.IO;
using System.Threading;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyProduct("ChatGPT Quota")]
[assembly: System.Reflection.AssemblyVersion("1.7.4.0")]

namespace ChatGPTQuotaSetup
{
    internal sealed partial class Setup
    {
        const string LegacyName = "CodexQuota.exe";
        const string SetupGate=@"Local\ChatGPTQuota.Setup";
        const string Product = "{15657FE8-F8CB-4C4E-B55B-C8B6A622D1CF}";
        const string LegacyComponent = "{CE0DD975-BFCE-4889-BDC6-97E959EB290F}";
        const string AppComponent = "{401AFB17-18CD-4994-8F1F-FD7707907603}";
        static readonly string Release = typeof(Setup).Assembly.GetName().Version.ToString(3);
        static readonly Color Accent = NewYear.Accent;
        const string DisplayName = "ChatGPT Quota";
        const string AppId = "ChatGPT-Quota";
        const string AppName = AppId+".exe";
        const string StartupName = "ChatGPT-Quota";
        const string PreferencesKey = @"Software\ChatGPT-Quota";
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
        internal static bool IsLegacy(string version)
        {
            return version!=null && new Version(version)<new Version(1,6,0);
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
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text,int length);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text,int length);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text,int length);
        }
        internal static bool TargetsWidget(string link,string exe,string arguments="")
        {
            object shortcut=null;
            try {
                if(String.IsNullOrEmpty(exe) || !File.Exists(link) ||
                   (File.GetAttributes(link)&FileAttributes.ReparsePoint)!=0) return false;
                shortcut=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046")));
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)shortcut).Load(link,0);
                var target=new StringBuilder(1024);
                ((IShellLinkW)shortcut).GetPath(target,target.Capacity,IntPtr.Zero,4);
                if(!String.Equals(target.ToString(),exe,StringComparison.OrdinalIgnoreCase)) return false;
                var args=new StringBuilder(512);
                ((IShellLinkW)shortcut).GetArguments(args,args.Capacity);
                return args.ToString()==arguments;
            } catch(COMException) { return false; }
              catch(IOException) { return false; }
              catch(UnauthorizedAccessException) { return false; }
            finally { if(shortcut!=null) Marshal.ReleaseComObject(shortcut); }
        }

        internal sealed class DesktopLinks
        {
            readonly string current,previous,previousExe,localLink;
            readonly bool ownsCurrent,ownsPrevious,localConflict;
            internal readonly bool Conflict;
            internal bool Selected { get { return ownsCurrent || ownsPrevious; } }

            static bool Occupied(string link,bool owned)
            {
                return Directory.Exists(link) || (File.Exists(link) && !owned);
            }

            internal DesktopLinks(string folder,string installedExe)
            {
                previousExe=installedExe;
                bool legacy=String.Equals(Path.GetFileName(installedExe),LegacyName,StringComparison.OrdinalIgnoreCase);
                if(!String.IsNullOrEmpty(installedExe) && !legacy) {
                    localLink=Path.Combine(Path.GetDirectoryName(installedExe),"Uninstall.lnk");
                    localConflict=Occupied(localLink,TargetsWidget(localLink,installedExe,"--uninstall"));
                }
                if(String.IsNullOrEmpty(folder)) { Conflict=true; return; }
                current=Path.Combine(folder,DisplayName+".lnk");
                ownsCurrent=TargetsWidget(current,previousExe);
                Conflict=Occupied(current,ownsCurrent);
                if(legacy) {
                    previous=Path.Combine(folder,"CodexQuota.lnk");
                    ownsPrevious=TargetsWidget(previous,previousExe);
                }
            }

            internal string Options(bool uninstall,bool selected)
            {
                // On removal, let Finish verify targets instead of deleting by cached MSI names.
                if(uninstall) return KeepLink;
                if(localConflict) throw new IOException("安装目录中的 Uninstall.lnk 已被占用，请移走该文件后重试。");
                return Conflict ? KeepLink : " DESKTOPSHORTCUT="+(selected ? "1" : "0");
            }

            // The previous target may be in a different folder. Never match by link name alone.
            internal void Finish(bool uninstall,bool selected)
            {
                if(uninstall && localLink!=null && TargetsWidget(localLink,previousExe,"--uninstall")) File.Delete(localLink);
                if(ownsPrevious && TargetsWidget(previous,previousExe)) File.Delete(previous);
                if((uninstall || !selected) && ownsCurrent && TargetsWidget(current,previousExe)) File.Delete(current);
                if(uninstall && localLink!=null) {
                    string dir=Path.GetDirectoryName(localLink);
                    if(Directory.Exists(dir) && (File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0 &&
                       Directory.GetFileSystemEntries(dir).Length==0) Directory.Delete(dir,false);
                }
            }
        }

        static string ErrorText(int code)
        {
            if (code==1618) return "Windows 正在安装其他软件，请稍后重试。";
            if (code==1603) return "请检查目录的写入权限，并确认小组件已经退出。";
            if (code==1625) return "系统策略阻止了本次安装。";
            return "Windows Installer 返回错误码 "+code+"。";
        }

        internal static Form UninstallDialog(out CheckBox clear,bool owned)
        {
            var dialog=new Form {
                Text="卸载 "+DisplayName,ShowInTaskbar=!owned,ShowIcon=false,AutoScaleMode=AutoScaleMode.None,
                BackColor=Color.White,ForeColor=Color.FromArgb(23,35,46),FormBorderStyle=FormBorderStyle.FixedDialog,
                StartPosition=owned ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen,MinimizeBox=false,MaximizeBox=false
            };
            float dpi;
            using(var g=dialog.CreateGraphics()) dpi=g.DpiX/96f;
            Func<int,int> px=n=>(int)Math.Round(n*dpi);
            dialog.ClientSize=new Size(px(356),px(188));
            var title=new Label {Text="确定卸载 "+DisplayName+"？",AutoSize=true,
                Font=new Font("Microsoft YaHei UI",11,FontStyle.Bold),Location=new Point(px(19),px(18))};
            clear=new CheckBox {Text="同时删除小组件设置",Checked=true,AutoSize=true,
                Font=new Font("Microsoft YaHei UI",10),Location=new Point(px(23),px(58))};
            var note=new Label {Text="不影响 ChatGPT 登录状态。",AutoSize=true,ForeColor=Color.FromArgb(86,99,112),
                Font=new Font("Microsoft YaHei UI",9),Location=new Point(px(19),px(90))};
            var back=new Button {Text="取消",DialogResult=DialogResult.Cancel,TabIndex=0};
            var confirm=new Button {Name="Confirm",Text="卸载",DialogResult=owned ? DialogResult.OK : DialogResult.None,TabIndex=2};
            clear.TabIndex=1;
            back.SetBounds(px(144),px(134),px(90),px(34));
            confirm.SetBounds(px(244),px(134),px(90),px(34));
            back.Font=confirm.Font=new Font("Microsoft YaHei UI",10);
            back.Cursor=confirm.Cursor=Cursors.Hand;
            back.FlatStyle=confirm.FlatStyle=FlatStyle.Flat;
            back.FlatAppearance.BorderColor=Color.FromArgb(200,208,213);
            confirm.ForeColor=Color.White;
            confirm.FlatAppearance.BorderSize=0;
            confirm.BackColor=Color.FromArgb(186,47,47);
            dialog.Controls.AddRange(new Control[]{title,clear,note,back,confirm});
            dialog.CancelButton=back;
            dialog.ActiveControl=back;
            dialog.Load+=delegate {
                Rectangle area=owned && dialog.Owner!=null ? dialog.Owner.Bounds : Screen.FromPoint(Cursor.Position).WorkingArea;
                dialog.Location=new Point(area.Left+(area.Width-dialog.Width)/2,area.Top+(area.Height-dialog.Height)/2);
            };
            return dialog;
        }

        static void Style(Button button,bool primary)
        {
            button.Cursor=Cursors.Hand;
            button.FlatStyle=FlatStyle.Flat;
            button.BackColor=primary ? Accent : Color.White;
            button.FlatAppearance.BorderColor=primary ? Accent : Color.FromArgb(200,208,213);
            if(!primary) return;
            button.ForeColor=Color.White;
            button.FlatAppearance.MouseOverBackColor=NewYear.Shade(Accent,90);
            button.FlatAppearance.MouseDownBackColor=NewYear.Shade(Accent,76);
        }

        // Keep the window (and, on failure, the original controls and choices) in place.
        static void ShowResult(Form host,string heading,string message,Action retry=null,bool warning=false,bool compact=false,bool challenge=false)
        {
            bool failed=retry!=null;
            float scale=host.ClientSize.Width/(compact ? 356f : 484f);
            Func<int,int> px=n=>(int)Math.Round(n*scale);
            int top=compact ? 0 : px(94), edge=px(compact ? 22 : 26);
            int width=host.ClientSize.Width, height=host.ClientSize.Height-top;
            int footer=height-px(65), y=height-px(compact ? 54 : 50), w=px(compact ? 90 : 108);
            var ink=failed ? Color.FromArgb(183,52,54) : warning ? Color.FromArgb(167,97,10) : Accent;
            var tint=failed ? Color.FromArgb(255,237,236) : warning ? Color.FromArgb(255,245,220) : Color.FromArgb(237,241,255);
            var page=new Panel {Name="Result",BackColor=Color.White,Bounds=new Rectangle(0,top,width,height)};
            int radius=px(compact ? 16 : 25),centerX=width/2,centerY=px(compact ? 10 : 24)+radius;
            page.Paint+=delegate(object sender,PaintEventArgs e) {
                var g=e.Graphics;
                using(var rule=new SolidBrush(Color.FromArgb(226,231,235)))
                    g.FillRectangle(rule,edge,footer,width-2*edge,px(1));
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TranslateTransform(centerX,centerY);
                g.ScaleTransform(radius/24f,radius/24f);
                using(var fill=new SolidBrush(tint))
                using(var pen=new Pen(ink,3.3f)) {
                    g.FillEllipse(fill,-24,-24,48,48);
                    pen.StartCap=pen.EndCap=System.Drawing.Drawing2D.LineCap.Round;
                    pen.LineJoin=System.Drawing.Drawing2D.LineJoin.Round;
                    if(failed || warning) {
                        g.DrawLine(pen,0,-10,0,2);
                        g.DrawLine(pen,0,9,0,9.5f);
                    } else g.DrawLines(pen,new[]{new Point(-10,0),new Point(-3,7),new Point(11,-7)});
                }
            };
            var title=new Label {Name="Heading",Text=heading,TextAlign=ContentAlignment.MiddleCenter,
                Font=new Font("Microsoft YaHei UI",compact ? 12 : 15,FontStyle.Bold)};
            title.SetBounds(edge,px(compact ? 45 : 82),width-2*edge,px(compact ? 25 : 32));
            if(challenge) {
                int labelWidth=title.PreferredWidth+px(4);
                radius=px(15);
                centerX=(width-labelWidth-px(8))/2;
                centerY=px(26);
                title.SetBounds(centerX+radius+px(8),px(9),labelWidth,px(34));
            }
            var detail=new Label {Name="Message",Text=message,UseMnemonic=false,AutoEllipsis=true,
                TextAlign=ContentAlignment.TopCenter,ForeColor=Color.FromArgb(86,99,112),
                Font=new Font("Microsoft YaHei UI",compact ? 9 : 10)};
            int textY=px(compact ? 76 : 124);
            detail.SetBounds(edge,textY,width-2*edge,footer-textY-px(3));
            var primary=new Button {Name="Primary",Text=failed ? "重试" : "完成",
                Font=new Font("Microsoft YaHei UI",10,FontStyle.Bold)};
            Style(primary,true);
            primary.SetBounds(width-edge-w,y,w,px(34));
            page.Controls.AddRange(new Control[]{title,detail,primary});
            var originalCancel=host.CancelButton;
            host.SuspendLayout();
            foreach(Control child in host.Controls) if(child.Top>=top) child.Hide();
            if(failed) {
                var back=new Button {Name="Back",Text="返回",Font=new Font("Microsoft YaHei UI",10)};
                Style(back,false);
                back.SetBounds(primary.Left-px(compact ? 100 : 104),y,px(compact ? 90 : 94),px(34));
                page.Controls.Add(back);
                Action restore=delegate {
                    host.SuspendLayout();
                    host.CancelButton=originalCancel;
                    page.Dispose();
                    foreach(Control child in host.Controls) if(child.Top>=top) child.Show();
                    host.ResumeLayout();
                };
                back.Click+=delegate { restore(); };
                primary.Click+=delegate { restore(); retry(); };
                host.CancelButton=back;
                back.DialogResult=DialogResult.None;
            } else {
                primary.Click+=delegate {host.Close();};
                host.AcceptButton=host.CancelButton=primary;
            }
            host.Controls.Add(page);
            page.BringToFront();
            host.ResumeLayout();
            primary.Focus();
        }

        static void ShowCompletion(Form host,string operation,bool clear,bool launch,int status,string warning,bool compact=false)
        {
            if(!compact && operation=="卸载") host.Controls["VersionLine"].Text="任务栏额度小组件";
            if(status==3010) warning+="\n请重启 Windows 以完成"+operation+"。";
            string detail=operation=="卸载" ? (clear ? "小组件设置已清除。" : "小组件设置已保留。") :
                launch ? "小组件已启动，可在任务栏右下角查看额度。" : "可从安装目录启动小组件。";
            bool attention=!String.IsNullOrWhiteSpace(warning);
            // TODO(v1.7.5): 去掉 challenge 布局和活动入口，重新显示上方的正常启动说明。
            bool challenge=!compact && !attention && status==0 && operation!="卸载";
            ShowResult(host,operation+"完成",attention ? warning.Trim() : detail,null,attention,compact,challenge);
#if !TRAY
            if(challenge) ShowChallenge(host.Controls["Result"]);
#endif
        }

        static int WindowsInstaller(string arguments)
        {
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),arguments+" /qn /norestart") {
                UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=Environment.SystemDirectory
            };
            using (var proc=Process.Start(info)) {
                proc.WaitForExit();
                return proc.ExitCode;
            }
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
                catch(Exception) { throw new IOException("小组件未能启动，请从安装目录手动启动。"); }
            }
            return status;
        }

        static int RemoveProduct(string linkOption)
        {
            int status=WindowsInstaller("/x "+Product+linkOption);
            if(status==0 && MsiQueryProductState(Product)==5)
                throw new IOException("卸载未完成，请重试。");
            return status;
        }

        static string FinishRemoval(DesktopLinks links,string exe,bool legacy,bool erase)
        {
            string warning="";
            try { SyncStartup(RunKey,legacy ? LegacySetting : StartupName,exe,false); }
            catch(Exception) { warning+="\n未能清理开机自启项。"; }
            if(erase) {
                foreach(string key in new[]{PreferencesKey,@"Software\"+LegacySetting}) {
                    try { ClearSettings(key); }
                    catch(Exception) { warning+="\n未能清理设置 "+key+"。"; }
                }
            }
            try { links.Finish(true,false); }
            catch(Exception) { warning+="\n未能清理全部快捷方式或空目录。"; }
            return warning;
        }

#if TRAY
        // Windows locks the mapped image. Run confirmation and removal from a temporary copy.
        const string WorkerId="ChatGPTQuotaUninstallId";
        static string WorkerPath(Guid id)
        {
            return Path.Combine(Path.GetTempPath(),"ChatGPTQuota-Uninstall-"+id.ToString("N")+".exe");
        }

        static void LaunchWorker(string exe)
        {
            Guid id=Guid.NewGuid();
            string copy=WorkerPath(id);
            var info=new ProcessStartInfo(copy,"--uninstall") {
                UseShellExecute=false,WorkingDirectory=Environment.SystemDirectory
            };
            info.EnvironmentVariables[WorkerId]=id.ToString("N");
            File.Copy(exe,copy,false);
            try {
                using(var p=Process.Start(info)) {
                    if(p==null) throw new IOException("未能启动卸载程序。");
                }
            } catch { File.Delete(copy); throw; }
        }

        static void RemoveWorker()
        {
            // Only the random ID is passed to this fixed command, never an installation path.
            const string cleanup=@"$id=$env:ChatGPTQuotaUninstallId; if($id -cnotmatch '^[0-9a-f]{32}$'){exit 1};
                $file=[IO.Path]::Combine([IO.Path]::GetTempPath(),('ChatGPTQuota-Uninstall-'+$id+'.exe'));
                for($i=0; $i -lt 40; $i++){try{[IO.File]::Delete($file); exit 0}catch{Start-Sleep -Milliseconds 100}}
                exit 1";
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoLogo -NonInteractive -NoProfile -Command \""+cleanup+"\"") {
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory
            };
            using(var p=Process.Start(info)) {}
        }

        internal static int Uninstall()
        {
            Guid id;
            bool worker=Guid.TryParseExact(Environment.GetEnvironmentVariable(WorkerId),"N",out id) &&
                String.Equals(Application.ExecutablePath,WorkerPath(id),StringComparison.OrdinalIgnoreCase);
            try {
                if(InstalledVersion()!=Release) throw new IOException("请使用当前版本的卸载快捷方式。");
                string dir=InstalledFolder(false);
                string exe=Path.Combine(dir,AppName);
                if(!worker) {
                    if(!String.Equals(Application.ExecutablePath,exe,StringComparison.OrdinalIgnoreCase))
                        throw new IOException("请使用当前安装目录中的卸载快捷方式。");
                    LaunchWorker(exe);
                    return 0;
                }
                bool owner;
                using(var gate=new Mutex(true,SetupGate,out owner)) {
                    if(!owner) throw new IOException("安装程序已在运行。");
                    CheckBox clear;
                    using(var dialog=UninstallDialog(out clear,false)) {
                        var confirm=(Button)dialog.Controls["Confirm"];
                        var cancel=(Button)dialog.CancelButton;
                        bool running=false;
                        dialog.FormClosing+=delegate(object sender,FormClosingEventArgs e){if(running) e.Cancel=true;};
                        confirm.Click+=async delegate {
                            if(running) return;
                            bool erase=clear.Checked;
                            running=true;
                            confirm.Enabled=cancel.Enabled=clear.Enabled=false;
                            confirm.Text="卸载中…";
                            string warning="";
                            try {
                                int status=await System.Threading.Tasks.Task.Run(delegate {
                                    if(InstalledVersion()!=Release || !String.Equals(dir,InstalledFolder(false),StringComparison.OrdinalIgnoreCase))
                                        throw new IOException("已安装的版本有变化，请重新打开卸载程序。");
                                    var links=new DesktopLinks(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),exe);
                                    int result=ApplyChange(dir,exe,true,false,()=>RemoveProduct(links.Options(true,false)));
                                    warning=FinishRemoval(links,exe,false,erase);
                                    return result;
                                });
                                running=false;
                                ShowCompletion(dialog,"卸载",erase,false,status,warning,true);
                            } catch(Exception error) {
                                running=false;
                                confirm.Enabled=cancel.Enabled=clear.Enabled=true;
                                confirm.Text="卸载";
                                ShowResult(dialog,"卸载失败",error.Message,confirm.PerformClick,false,true);
                            }
                        };
                        dialog.ShowDialog();
                    }
                    return 0;
                }
            } catch(Exception e) {
                MessageBox.Show(e.Message,DisplayName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return 1;
            } finally {
                if(worker) {
                    try { RemoveWorker(); }
                    catch(Exception) { System.Diagnostics.Trace.WriteLine("未能清理卸载临时文件。"); }
                }
            }
        }
#endif

        static bool StopInstalled(string exe)
        {
            int session;
            using (var self=Process.GetCurrentProcess()) session=self.SessionId;
            bool stopped=false;
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe))) {
                using(p) {
                    try {
                        if(p.HasExited || p.SessionId!=session ||
                           !String.Equals(p.MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase)) continue;
                        EventWaitHandle signal;
                        var channel=String.Equals(Path.GetFileName(exe),LegacyName,StringComparison.OrdinalIgnoreCase)
                            ? @"Local\CodexQuota.Exit." : @"Local\ChatGPTQuota.Exit.";
                        if (EventWaitHandle.TryOpenExisting(channel+p.Id,out signal)) {
                            using(signal) signal.Set();
                            if (!p.WaitForExit(35000)) throw new IOException("小组件未能及时退出，本次操作已停止。");
                        } else {
                            // A second launcher may still be exiting. Never terminate it by force.
                            if(!p.WaitForExit(3000)) throw new IOException("请退出小组件后重试。");
                            continue;
                        }
                        stopped=true;
                    } catch(InvalidOperationException) { if (!p.HasExited) throw; }
                }
            }
            return stopped;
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
            using(var run=enabled ? Registry.CurrentUser.CreateSubKey(key) : Registry.CurrentUser.OpenSubKey(key,true)) {
                if(run==null) return;
                string value=run.GetValue(name) as string;
                bool present=StartupMatches(value,exe);
                if(enabled && !present) run.SetValue(name,command);
                if(!enabled && present) run.DeleteValue(name,false);
            }
        }

        internal static void ClearSettings(string subkey)
        {
            // Only remove preferences owned by the widget, after Windows Installer commits.
            using(var settings=Registry.CurrentUser.OpenSubKey(subkey,true)) {
                if(settings==null) return;
                foreach(string value in new[]{"RefreshMinutes","TrayWindowMinutes","UpdateCheckDays","LastUpdateCheck","UpdateRetryAt","LatestVersion","IgnoredVersion","LatestNotes",NewYear.Setting})
                    settings.DeleteValue(value,false);
                settings.DeleteValue("DesktopShortcut",false);
                if(settings.ValueCount!=0 || settings.SubKeyCount!=0) return;
            }
            Registry.CurrentUser.DeleteSubKey(subkey,false);
        }
    }
}
