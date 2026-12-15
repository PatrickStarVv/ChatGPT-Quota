using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyVersion("1.4.3.0")]
[assembly: System.Reflection.AssemblyTitle("CodexQuota")]

namespace CodexQuota
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool owner;
            using (var mutex = new Mutex(true, @"Local\CodexQuotaTray.v1", out owner)) {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (!owner) {
                    MessageBox.Show("Codex 额度已在运行，请查看任务栏右下角或隐藏图标区。", "Codex 额度");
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
        const string StartupName = "CodexQuotaTray";
        const string SettingsKey = @"HKEY_CURRENT_USER\Software\CodexQuotaTray";
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval=15000 };
        readonly Card card;
        readonly ToolStripMenuItem reload;
        readonly ToolStripMenuItem startup;
        const string NowLabel = "Now";
        readonly ToolStripMenuItem checkNow;
        ToolStripMenuItem selectedFrequency;
        int updateDays=1;
        long lastUpdateCheck;
        string availableVersion;
        bool checkingUpdates;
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
            card.UpdateClicked+=OpenReleases;
            try {
                updateDays=Updates.NormalizeDays(Registry.GetValue(SettingsKey,"UpdateCheckDays",1));
                lastUpdateCheck=Registry.GetValue(SettingsKey,"LastUpdateCheck",null) as long? ?? 0L;
                var cached=Updates.ParseTag(Registry.GetValue(SettingsKey,"LatestVersion",null) as string);
                if (cached!=null && cached>Updates.Current) availableVersion=cached.ToString();
            } catch (Exception) {}
            UpdateNotice();
            int pid;
            using(var self=System.Diagnostics.Process.GetCurrentProcess()) pid=self.Id;
            stopSignal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CodexQuota.Exit."+pid);
            stopRegistration=ThreadPool.RegisterWaitForSingleObject(stopSignal,delegate {
                try { card.BeginInvoke((Action)RequestExit); }
                catch(InvalidOperationException) { }
            },null,Timeout.Infinite,true);
            card.IntervalChanged+=delegate(int minutes) {
                try { Registry.SetValue(SettingsKey,"RefreshMinutes",minutes,RegistryValueKind.DWord); }
                catch (Exception) {
                    MessageBox.Show("无法保存刷新间隔，本次运行仍将使用新间隔。","Codex 额度");
                }
                Check();
            };
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = true;
            reload = new ToolStripMenuItem("立即刷新",null,delegate { Refresh(); });
            checkNow = new ToolStripMenuItem(NowLabel,null,delegate { CheckForUpdates(true); });
            startup = new ToolStripMenuItem("登录 Windows 时启动",null,ToggleStartup);
            menu.Items.Add(reload);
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
            menu.Items.Add("退出 Codex 额度",null,delegate { RequestExit(); });
            menu.Opening += delegate {
                startup.Checked=IsStartup();
                reload.Enabled=!busy;
            };
            tray.ContextMenuStrip=menu;
            tray.MouseClick += delegate(object s,MouseEventArgs e) {
                if (e.Button != MouseButtons.Left) return;
                if (card.Visible) { card.Hide(); return; }
                anchor=Cursor.Position;
                Check();
                card.Present(data,busy,anchor);
            };
            UpdateDisplay();
            tray.Visible=true;
            SystemEvents.UserPreferenceChanged+=OnThemeChanged;
            SystemEvents.DisplaySettingsChanged+=OnThemeChanged;
            timer.Tick += delegate { Check(); };
            Refresh();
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
            } catch (Exception) { MessageBox.Show("无法更改登录启动项，请检查系统权限。","Codex 额度"); }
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
            else ExitThread();
        }

        TimeSpan Period { get { return TimeSpan.FromMinutes(card.Minutes); } }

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
                    MessageBox.Show("无法保存自动检查更新的设置，本次运行仍将使用新设置。","CodexQuota");
                }
                UpdateNotice();
                CheckAutomaticUpdates();
            };
            choices.Items.Add(item);
        }

        void UpdateNotice()
        {
            string notice=updateDays==0 ? null : availableVersion;
            if (card.UpdateVersion==notice) return;
            card.UpdateVersion=notice;
            if (card.Visible) card.Present(data,busy,anchor);
        }

        void CheckAutomaticUpdates()
        {
#if !NO_UPDATE_CHECK
            if (updateDays!=0) CheckForUpdates(false);
#endif
        }

        void OpenReleases()
        {
            try {
                using (Process.Start(new ProcessStartInfo(Updates.Page) { UseShellExecute=true })) {}
            } catch (Exception) {
                MessageBox.Show("请在浏览器中打开\n"+Updates.Page,"CodexQuota");
            }
        }

        void CheckForUpdates(bool manual)
        {
            if (checkingUpdates || closed || exiting) return;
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
            checkNow.Enabled=true;
            checkNow.Text=NowLabel;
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
            const string title="CodexQuota · 检查更新";
            if (latest==null) MessageBox.Show("暂时无法连接 GitHub 或读取版本信息，请稍后再试。",title);
            else if (latest<=Updates.Current) MessageBox.Show("当前已是最新版本 v"+Updates.Current.ToString(3)+"。",title);
            else if (MessageBox.Show("发现新版本 v"+latest+"，要打开 GitHub 发布页吗？",title,
                        MessageBoxButtons.YesNo,MessageBoxIcon.Information)==DialogResult.Yes) OpenReleases();
        }

        void Check()
        {
            if (busy || closed || exiting) return;
            CheckAutomaticUpdates();
            var now=DateTimeOffset.Now;
            var elapsed=now-lastQuery;
            if (data==null || elapsed>=Period || elapsed<TimeSpan.Zero || data.Expired(now)) {
                Refresh();
                return;
            }
            UpdateCountdown();
            var delay=data.NextTick(now,Period-elapsed);
            timer.Interval=(int)Math.Max(100,Math.Ceiling(delay.TotalMilliseconds));
            timer.Start();
        }

        async void Refresh()
        {
            if (busy || closed || exiting) return;
            timer.Stop();
            busy=true;
            var now=DateTimeOffset.Now;
            if (data!=null && (data.Expired(now) || now-lastQuery>Period+TimeSpan.FromMinutes(5))) data=null;
            UpdateDisplay();
            var token=shutdown.Token;
            var result=await System.Threading.Tasks.Task.Run(() => Query.Read(token));
            if (closed) return;
            if (exiting) { ExitThread(); return; }
            data=result;
            busy=false;
            lastQuery=DateTimeOffset.Now;
            UpdateDisplay();
            Check();
        }

        void OnThemeChanged(object sender,EventArgs e)
        {
            if (!closed && card.IsHandleCreated) {
                try { card.BeginInvoke((Action)delegate { if (!closed) UpdateDisplay(); }); }
                catch (InvalidOperationException) { }
            }
        }

        void UpdateCountdown()
        {
            string tip=data==null ? "Codex · 查询中…" : data.Tip();
            if (tip==tray.Text) return;
            tray.Text=tip;
            if (card.Visible) {
                card.AccessibleName=tip;
                card.Invalidate();
            }
        }

        void UpdateDisplay()
        {
            UpdateCountdown();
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
            if (card.Visible) card.Present(data,busy,anchor);
        }

        protected override void Dispose(bool disposing)
        {
            closed=true;
            if (disposing) {
                stopRegistration.Unregister(null);
                stopSignal.Dispose();
                if (busy && !exiting) shutdown.Cancel();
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
