using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyVersion("1.6.0.0")]
[assembly: System.Reflection.AssemblyTitle("ChatGPT Quota")]
[assembly: System.Reflection.AssemblyProduct("ChatGPT Quota")]

namespace ChatGPTQuota
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool owner;
            using (var mutex = new Mutex(true, @"Local\ChatGPTQuotaTray.v1", out owner)) {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (!owner) {
                    MessageBox.Show("小组件已在运行，请在右下角查看。", "ChatGPT 额度");
                    return;
                }
                using (var app = new Tray()) Application.Run(app);
                mutex.ReleaseMutex();
            }
        }
    }

    sealed class Tray : ApplicationContext
    {
        const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string StartupName = "ChatGPT-Quota";
        const string SettingsKey = @"HKEY_CURRENT_USER\Software\ChatGPT-Quota";
        readonly NativeTrayIcon tray = new NativeTrayIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval=15000 };
        readonly Card card;
        readonly ToolStripMenuItem startup;
        const string NowLabel = "Now";
        readonly ToolStripMenuItem checkNow;
        ToolStripMenuItem selectedFrequency;
        int updateDays=1;
        long lastUpdateCheck;
        string availableVersion;
        bool checkingUpdates;
        CancellationTokenSource transfer;
        bool installerOpen, canceled;
        int cleanupAttempts=3;
        Snapshot data;
        Point anchor;
        bool busy, closed;
        int displayed = -2;
        bool lightTaskbar;
        int iconPixels;
        DateTimeOffset lastQuery;
        Icon current;
        readonly EventWaitHandle stopSignal;
        readonly RegisteredWaitHandle stopRegistration;
        readonly CancellationTokenSource shutdown = new CancellationTokenSource();
        bool exiting;

        public Tray()
        {
            int interval=5;
            try { interval=(int)Registry.GetValue(SettingsKey,"RefreshMinutes",5); } catch (Exception) {}
            card=new Card(Refresh,interval);
            card.ManualUpdate=!UpdatePackage.Configured;
            card.UpdateClicked+=StartUpdate;
            try {
                updateDays=Updates.NormalizeDays(Registry.GetValue(SettingsKey,"UpdateCheckDays",1));
                lastUpdateCheck=Registry.GetValue(SettingsKey,"LastUpdateCheck",null) as long? ?? 0L;
                var cached=Updates.ParseTag(Registry.GetValue(SettingsKey,"LatestVersion",null) as string);
                if (cached!=null && cached>Updates.Current) availableVersion=cached.ToString();
            } catch (Exception) {}
            UpdateNotice();
            int pid;
            using(var self=System.Diagnostics.Process.GetCurrentProcess()) pid=self.Id;
            stopSignal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ChatGPTQuota.Exit."+pid);
            stopRegistration=ThreadPool.RegisterWaitForSingleObject(stopSignal,delegate {
                try { card.BeginInvoke((Action)RequestExit); }
                catch(InvalidOperationException) { }
            },null,Timeout.Infinite,true);
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = true;
            menu.Items.Add(IntervalMenu());
            checkNow = new ToolStripMenuItem(NowLabel,null,delegate { CheckForUpdates(true); });
            startup = new ToolStripMenuItem("开机自启",null,ToggleStartup);
            var updates=new ToolStripMenuItem("检查更新");
            var choices=(ToolStripDropDownMenu)updates.DropDown;
            choices.ShowImageMargin=false;
            choices.ShowCheckMargin=true;
            choices.Items.Add(checkNow);
            choices.Items.Add(new ToolStripSeparator());
            AddUpdateChoice(choices,"每天",1);
            AddUpdateChoice(choices,"每周",7);
            AddUpdateChoice(choices,"永不",0);
            choices.Items.Add(new ToolStripSeparator());
            choices.Items.Add(new ToolStripMenuItem("v"+Updates.Current.ToString(3)) { Enabled=false });
            menu.Items.Add(updates);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(startup);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出小组件",null,delegate { RequestExit(); });
            menu.Opening += delegate { card.Hide(); startup.Checked=IsStartup(); };
            tray.ContextMenuStrip=menu;
            tray.LeftClick += delegate {
                if (exiting || closed) return;
                if (card.Visible) { card.Hide(); return; }
                UpdateNotice();
                anchor=Cursor.Position;
                Check();
                card.Present(data,busy,anchor,tray.Text);
            };
            SystemEvents.UserPreferenceChanged+=OnThemeChanged;
            SystemEvents.DisplaySettingsChanged+=OnThemeChanged;
            timer.Tick += delegate { Check(); };
            Refresh();
            tray.Visible=true;
        }

        static string LaunchCommand { get { return "\"" + Application.ExecutablePath + "\""; } }
        static bool IsStartup()
        {
            try {
                return String.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\"+StartupKey,StartupName,null) as string,
                                     LaunchCommand,StringComparison.OrdinalIgnoreCase);
            } catch (Exception) { return false; }
        }
        void ToggleStartup(object sender,EventArgs e)
        {
            try {
                using (var key=Registry.CurrentUser.CreateSubKey(StartupKey)) {
                    if (IsStartup()) key.DeleteValue(StartupName,false);
                    else key.SetValue(StartupName,LaunchCommand);
                }
            } catch (Exception) { MessageBox.Show("无法更改开机自启设置，请检查系统权限。","ChatGPT 额度"); }
        }

        void RequestExit()
        {
            if (exiting || closed) return;
            exiting=true;
            timer.Stop();
            tray.Visible=false;
            card.Hide();
            // The query worker owns the child and finishes cleanup before ExitThread.
            if (busy) shutdown.Cancel();
            if (transfer!=null) transfer.Cancel();
            if (!busy && transfer==null) ExitThread();
        }

        TimeSpan Period { get { return TimeSpan.FromMinutes(card.Minutes); } }

        ToolStripMenuItem IntervalMenu()
        {
            var intervals=new ToolStripMenuItem("刷新间隔");
            var list=(ToolStripDropDownMenu)intervals.DropDown;
            list.ShowImageMargin=false;
            list.ShowCheckMargin=true;
            foreach(int minutes in Card.Choices) {
                string label=minutes+" 分钟";
                var choice=new ToolStripMenuItem((minutes<10 ? "  " : "")+label) {
                    AccessibleName=label, Checked=card.Minutes==minutes
                };
                choice.Click+=delegate {
                    if(minutes==card.Minutes) return;
                    card.SetInterval(minutes);
                    foreach(ToolStripMenuItem item in list.Items) item.Checked=item==choice;
                    try { Registry.SetValue(SettingsKey,"RefreshMinutes",minutes,RegistryValueKind.DWord); }
                    catch (Exception) {
                        MessageBox.Show("无法保存刷新间隔，本次运行仍将使用新间隔。","ChatGPT 额度");
                    }
                    Check();
                };
                list.Items.Add(choice);
            }
            return intervals;
        }

        void AddUpdateChoice(ToolStripDropDownMenu choices,string label,int days)
        {
            var item=new ToolStripMenuItem(label) { Checked=updateDays==days };
            if (item.Checked) selectedFrequency=item;
            item.Click+=delegate {
                if (updateDays==days) return;
                selectedFrequency.Checked=false;
                item.Checked=true;
                selectedFrequency=item;
                updateDays=days;
                try { Registry.SetValue(SettingsKey,"UpdateCheckDays",days,RegistryValueKind.DWord); }
                catch (Exception) {
                    MessageBox.Show("无法保存自动检查更新的设置，本次运行仍将使用新设置。","ChatGPT Quota");
                }
                UpdateNotice();
                CheckAutomaticUpdates();
            };
            choices.Items.Add(item);
        }

        void UpdateNotice(bool manual=false)
        {
            string notice=updateDays==0 && !manual && transfer==null && !installerOpen ? null : availableVersion;
            if (card.UpdateVersion==notice) return;
            card.UpdateVersion=notice;
            card.SetUpdateStep(UpdateStep.Available);
            if (card.Visible) card.Present(data,busy,anchor,tray.Text);
        }

        void CheckAutomaticUpdates()
        {
#if !NO_UPDATE_CHECK
            if (updateDays!=0) CheckForUpdates(false);
#endif
        }

        async void StartUpdate()
        {
            if(exiting || closed || installerOpen) return;
            if(card.ManualUpdate) {
                // Local source builds have no trust anchor. Never run downloaded code in them.
                try { using(Process.Start(new ProcessStartInfo("https://github.com/PatrickStarVv/ChatGPT-Quota/releases/latest"){UseShellExecute=true})) {} }
                catch(Exception) {MessageBox.Show("无法打开 GitHub 发布页。","ChatGPT Quota");}
                return;
            }
            if(transfer!=null) {
                canceled=true;
                transfer.Cancel();
                return;
            }
            Version wanted=Updates.ParseTag(availableVersion);
            if(wanted==null || wanted<=Updates.Current) return;
            var operation=new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var token=operation.Token;
            transfer=operation;
            canceled=false;
            checkNow.Enabled=false;
            card.SetUpdateStep(UpdateStep.Downloading);
            IProgress<int> progress=new Progress<int>(delegate(int value) {
                if(!closed && !exiting && transfer==operation && !token.IsCancellationRequested)
                    card.SetUpdateStep(value<0 ? UpdateStep.Verifying : UpdateStep.Downloading,value);
            });
            UpdatePackage package=null;
            Process installer=null;
            try {
                package=await Task.Run(()=>Updates.Download(wanted,token,progress.Report));
                token.ThrowIfCancellationRequested();
                card.SetUpdateStep(UpdateStep.Verifying);
                await package.CheckAttachmentAsync();
                token.ThrowIfCancellationRequested();
                if(closed || exiting) return;
                installer=package.Launch();
                installerOpen=true;
                card.SetUpdateStep(UpdateStep.Installing);
            } catch(Exception ex) {
                if(!closed && !exiting) {
                    bool declined=ex is System.ComponentModel.Win32Exception &&
                        ((System.ComponentModel.Win32Exception)ex).NativeErrorCode==1223;
                    card.SetUpdateStep(canceled || declined ? UpdateStep.Available :
                        ex is CryptographicException ? UpdateStep.Rejected : UpdateStep.Failed);
                    if(!canceled && !declined && !card.Visible)
                        MessageBox.Show(ex is CryptographicException ? "签名验证失败，已阻止安装。" :
                            "更新失败，请重新检查更新。","ChatGPT Quota");
                }
            } finally {
                transfer=null;
                operation.Dispose();
                if(installer==null && package!=null) package.Dispose();
                if(!closed && !exiting) checkNow.Enabled=!checkingUpdates && !installerOpen;
                if(exiting && !busy && !closed) ExitThread();
            }
            if(installer==null) return;
            // Setup owns the existing stop/restart handshake. Never wait for it during exit.
            using(package) using(installer) {
                try { await Task.Run(()=>installer.WaitForExit()); }
                catch(InvalidOperationException) {}
            }
            if(closed || exiting) return;
            installerOpen=false;
            checkNow.Enabled=true;
            card.SetUpdateStep(UpdateStep.Available);
            UpdateNotice();
        }

        void CheckForUpdates(bool manual)
        {
            if (checkingUpdates || transfer!=null || installerOpen || closed || exiting) return;
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!manual && !Updates.Due(lastUpdateCheck,now,updateDays)) return;
            checkingUpdates=true;
            checkNow.Enabled=false;
            checkNow.Text="检查中…";
            // Count offline attempts, but never postpone the next automatic check with Now.
            if (!manual) {
                lastUpdateCheck=now;
                try { Registry.SetValue(SettingsKey,"LastUpdateCheck",now,RegistryValueKind.QWord); }
                catch (Exception) {}
            }
            ThreadPool.QueueUserWorkItem(delegate {
                var latest=Updates.Fetch();
                try { card.BeginInvoke((Action)delegate { FinishUpdateCheck(latest,manual); }); }
                catch (InvalidOperationException) {} // The tray has already exited.
            });
        }

        void FinishUpdateCheck(Version latest, bool manual)
        {
            if (closed || exiting) return;
            checkingUpdates=false;
            checkNow.Enabled=transfer==null && !installerOpen;
            checkNow.Text=NowLabel;
            if(transfer!=null || installerOpen) return;
            if (latest!=null) {
                string available=latest>Updates.Current ? latest.ToString() : null;
                if (available!=availableVersion) {
                    availableVersion=available;
                    try { Registry.SetValue(SettingsKey,"LatestVersion",available??""); }
                    catch (Exception) {}
                    UpdateNotice();
                }
            }
            if (!manual) return;
            const string title="ChatGPT Quota · 检查更新";
            if (latest==null) MessageBox.Show("检查更新失败，请稍后重试。",title);
            else if (latest<=Updates.Current) MessageBox.Show("已是最新版本 v"+Updates.Current.ToString(3)+"。",title);
            else {
                anchor=Cursor.Position;
                UpdateNotice(true);
                card.SetUpdateStep(UpdateStep.Available);
                card.Present(data,busy,anchor,tray.Text);
            }
        }

        void Check(bool refreshed=false)
        {
            if (busy || closed || exiting) return;
            CheckAutomaticUpdates();
            var now=DateTimeOffset.Now;
            var elapsed=now-lastQuery;
            if (data==null || elapsed>=Period || elapsed<TimeSpan.Zero || data.Expired(now)) {
                Refresh();
                return;
            }
            if (refreshed) UpdateDisplay();
            else if (UpdateTip() && card.Visible) {
                card.AccessibleName=tray.Text;
                card.Invalidate();
            }
            var delay=data.NextTick(now,Period-elapsed);
            timer.Interval=(int)Math.Max(100,Math.Ceiling(delay.TotalMilliseconds));
            timer.Start();
        }

        async void Refresh()
        {
            if (busy || closed || exiting) return;
            if(cleanupAttempts>0 && transfer==null && !installerOpen) {
                if(UpdatePackage.CleanupPending()) cleanupAttempts--;
                else cleanupAttempts=0;
            }
            timer.Stop();
            busy=true;
            var now=DateTimeOffset.Now;
            if (data!=null && (data.Expired(now) || now-lastQuery>Period+TimeSpan.FromMinutes(5))) data=null;
            UpdateDisplay();
            var token=shutdown.Token;
            var result=await System.Threading.Tasks.Task.Run(() => Query.Read(token));
            if (closed) return;
            if (exiting) { busy=false; if(transfer==null) ExitThread(); return; }
            data=result;
            busy=false;
            lastQuery=DateTimeOffset.Now;
            Check(refreshed:true);
        }

        void OnThemeChanged(object sender,EventArgs e)
        {
            if (!closed && card.IsHandleCreated) {
                try { card.BeginInvoke((Action)delegate { if (!closed) UpdateDisplay(); }); }
                catch (InvalidOperationException) { }
            }
        }

        bool UpdateTip()
        {
            string tip=data==null ? Snapshot.TipHeader+"查询中…" : data.Tip();
            if (tip==tray.Text) return false;
            tray.Text=tip;
            return true;
        }

        void UpdateDisplay()
        {
            UpdateTip();
            int n=data==null || data.Error!=null ? -1 : data.Remaining;
            bool light=Art.LightTaskbar();
            int pixels=Math.Max(16,SystemInformation.SmallIconSize.Width);
            if (n!=displayed || light!=lightTaskbar || pixels!=iconPixels) {
                var old=current;
                current=Art.TrayIcon(n,light,pixels);
                tray.Icon=current;
                displayed=n;
                lightTaskbar=light;
                iconPixels=pixels;
                if (old!=null) old.Dispose();
            }
            if (card.Visible) card.Present(data,busy,anchor,tray.Text);
        }

        protected override void Dispose(bool disposing)
        {
            closed=true;
            if (disposing) {
                stopRegistration.Unregister(null);
                stopSignal.Dispose();
                if (busy && !exiting) shutdown.Cancel();
                if (transfer!=null) transfer.Cancel();
                shutdown.Dispose();
                SystemEvents.UserPreferenceChanged-=OnThemeChanged;
                SystemEvents.DisplaySettingsChanged-=OnThemeChanged;
                timer.Dispose();
                tray.Visible=false;
                tray.Dispose();
                if (current!=null) current.Dispose();
                card.Dispose();
                menu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
