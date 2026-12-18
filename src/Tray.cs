using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyVersion("1.7.1.0")]
[assembly: System.Reflection.AssemblyTitle("ChatGPT Quota")]
[assembly: System.Reflection.AssemblyProduct("ChatGPT Quota")]

namespace ChatGPTQuota
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length==1 && args[0]=="--uninstall") return ChatGPTQuotaSetup.Setup.Uninstall();
            bool owner;
            using (var mutex = new Mutex(true, @"Local\ChatGPTQuotaTray.v1", out owner)) {
                if (!owner) {
                    MessageBox.Show("小组件已在运行，请在右下角查看。", "ChatGPT 额度");
                    return 0;
                }
                using (var app = new Tray()) Application.Run(app);
                mutex.ReleaseMutex();
                return 0;
            }
        }
    }

    sealed class Tray : ApplicationContext
    {
        const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string StartupName = "ChatGPT-Quota";
        const string SettingsKey = @"HKEY_CURRENT_USER\Software\ChatGPT-Quota";
        const string TrayWindowKey = "TrayWindowMinutes";
        readonly NativeTrayIcon tray = new NativeTrayIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly TrayMenu menuStyle=new TrayMenu();
        readonly Font menuFont=new Font("Microsoft YaHei UI",TrayMenu.FontSize);
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval=15000 };
        readonly Card card;
        readonly ToolStripMenuItem startup;
        ToolStripMenuItem trayDisplay;
        int trayMinutes=QuotaWindow.FiveHours;
        const string NowLabel = "Now";
        readonly ToolStripMenuItem checkNow;
        ToolStripMenuItem selectedFrequency;
        int updateDays=1;
        long lastUpdateCheck;
        string availableVersion;
        bool checkingUpdates;
        Snapshot data;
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
            card.UpdateClicked+=OpenReleasePage;
            try {
                trayMinutes=Snapshot.TrayPeriod(Registry.GetValue(SettingsKey,TrayWindowKey,null));
            } catch (Exception) {}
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
            menuStyle.Apply(menu,menuFont);
            menu.Items.Add(IntervalMenu());
            checkNow = new ToolStripMenuItem(NowLabel,null,delegate { CheckForUpdates(true); });
            startup = new ToolStripMenuItem("开机自启",null,ToggleStartup);
            var updates=new ToolStripMenuItem("检查更新");
            var choices=(ToolStripDropDownMenu)updates.DropDown;
            menuStyle.Apply(choices,menuFont);
            choices.Items.Add(checkNow);
            choices.Items.Add(new ToolStripSeparator());
            AddUpdateChoice(choices,"每天",1);
            AddUpdateChoice(choices,"每周",7);
            AddUpdateChoice(choices,"永不",0);
            choices.Items.Add(new ToolStripSeparator());
            string version="v"+Updates.Current.ToString(3);
            choices.Items.Add(new ToolStripMenuItem(version) { Enabled=false });
            menu.Items.Add(updates);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(startup);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出小组件",null,delegate { RequestExit(); });
            menu.Opening += delegate {
                card.Hide();
                menuStyle.SetTheme(Art.LightTaskbar());
                startup.Checked=IsStartup();
            };
            menu.Opened+=delegate { TrayMenu.AlignSubmenus(menu,Screen.FromRectangle(menu.Bounds).WorkingArea); };
            tray.ContextMenuStrip=menu;
            tray.LeftClick += delegate {
                if (exiting || closed) return;
                if (card.Visible) { card.Hide(); return; }
                UpdateNotice();
                Check();
                PresentCard();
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
            else ExitThread();
        }

        TimeSpan Period { get { return TimeSpan.FromMinutes(card.Minutes); } }

        void UpdateTrayMenu()
        {
            bool available=data!=null && data.HasTrayChoice;
            if(available && trayDisplay==null) {
                trayDisplay=new ToolStripMenuItem("额度周期");
                var list=(ToolStripDropDownMenu)trayDisplay.DropDown;
                menuStyle.Apply(list,menuFont);
                AddTrayChoice(list,"5小时",QuotaWindow.FiveHours);
                AddTrayChoice(list,"周额度",QuotaWindow.Week);
                menu.Items.Insert(0,trayDisplay);
            }
            if(trayDisplay!=null) trayDisplay.Available=available;
        }

        void AddTrayChoice(ToolStripDropDownMenu list,string label,int minutes)
        {
            var choice=new ToolStripMenuItem(label) { Checked=trayMinutes==minutes };
            choice.Click+=delegate {
                if(exiting || closed || data==null || !data.HasTrayChoice || trayMinutes==minutes) return;
                trayMinutes=minutes;
                foreach(ToolStripMenuItem item in list.Items) item.Checked=item==choice;
                UpdateDisplay();
                try { Registry.SetValue(SettingsKey,TrayWindowKey,minutes,RegistryValueKind.DWord); }
                catch(Exception) {
                    MessageBox.Show("无法保存额度周期，本次运行仍将使用新设置。","ChatGPT 额度");
                }
            };
            list.Items.Add(choice);
        }

        ToolStripMenuItem IntervalMenu()
        {
            var intervals=new ToolStripMenuItem("刷新间隔");
            var list=(ToolStripDropDownMenu)intervals.DropDown;
            menuStyle.Apply(list,menuFont);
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

        void PresentCard()
        {
            card.Present(data,busy,tray.PopupAnchor,tray.Text);
        }

        void UpdateNotice()
        {
            string notice=updateDays==0 ? null : availableVersion;
            if (card.UpdateVersion==notice && !card.ShowingCheckResult) return;
            card.UpdateVersion=notice;
            card.SetUpdateStep(UpdateStep.Available);
            if (card.Visible) PresentCard();
        }

        void CheckAutomaticUpdates()
        {
#if !NO_UPDATE_CHECK
            if (updateDays!=0) CheckForUpdates(false);
#endif
        }

        void OpenReleasePage()
        {
            if(exiting || closed || card.UpdateVersion==null || card.ShowingCheckResult) return;
            try { using(Process.Start(new ProcessStartInfo(Updates.Page) { UseShellExecute=true })) {} }
            catch(Exception) { MessageBox.Show("无法打开 GitHub 发布页。","ChatGPT Quota"); }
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

        void FinishUpdateCheck(Version latest,bool manual)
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
                    if(!manual) UpdateNotice();
                }
            }
            if (!manual) return;
            card.UpdateVersion=availableVersion;
            card.SetUpdateStep(latest==null ? UpdateStep.CheckFailed :
                availableVersion==null ? UpdateStep.Current : UpdateStep.Available);
            PresentCard();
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
            timer.Stop();
            busy=true;
            var now=DateTimeOffset.Now;
            if (data!=null && (data.Expired(now) || now-lastQuery>Period+TimeSpan.FromMinutes(5))) data=null;
            UpdateDisplay();
            var token=shutdown.Token;
            var result=await System.Threading.Tasks.Task.Run(() => Query.Read(token));
            if (closed) return;
            if (exiting) { busy=false; ExitThread(); return; }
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
            UpdateTrayMenu();
            int n=data==null ? -1 : data.TrayRemaining(trayMinutes);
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
            if (card.Visible) PresentCard();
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
                menuFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
