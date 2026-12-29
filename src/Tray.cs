using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using ChatGPTQuotaSetup;

[assembly: System.Reflection.AssemblyTitle("ChatGPT Quota")]

namespace ChatGPTQuota
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length==1 && args[0]=="--uninstall") return Setup.Uninstall();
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
        readonly TrayContextMenu menu = new TrayContextMenu();
        readonly TrayMenu menuStyle=new TrayMenu();
        readonly Font menuFont=new Font("Microsoft YaHei UI",TrayMenu.FontSize);
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval=15000 };
        readonly Card card;
        readonly ToolStripMenuItem startup;
        ToolStripMenuItem trayDisplay;
        int trayMinutes=QuotaWindow.FiveHours;
        readonly CheckMenuItem checkNow=new CheckMenuItem();
        long lastUpdateCheck, retryAt;
        string availableVersion, ignoredVersion;
        bool displayedDot;
        Color displayedInk;
        TrayPalette? sampledPalette;
        DateTime nextSample;
        bool initialSamplePending=true;
        bool systemLight;
        int themePending;
        bool ShowUpdateDot { get { return Updates.ShouldNotify(availableVersion,ignoredVersion); } }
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
            try { card.Tune(Episode.Saved(Registry.GetValue(SettingsKey,NewYear.Setting,null))); }
            catch (Exception) {}
            card.ChannelChanged+=delegate(int station) {
                try { Registry.SetValue(SettingsKey,NewYear.Setting,station,RegistryValueKind.DWord); }
                catch (Exception) {}
            };
            card.UpdateClicked+=OpenReleasePage;
            card.IgnoreClicked+=IgnoreUpdate;
            try {
                trayMinutes=Snapshot.TrayPeriod(Registry.GetValue(SettingsKey,TrayWindowKey,null));
            } catch (Exception) {}
            try {
                lastUpdateCheck=Registry.GetValue(SettingsKey,"LastUpdateCheck",null) as long? ?? 0L;
                retryAt=Registry.GetValue(SettingsKey,"UpdateRetryAt",null) as long? ?? 0L;
                if (retryAt<=lastUpdateCheck || retryAt>DateTimeOffset.UtcNow.ToUnixTimeSeconds()+Updates.RetryDelay) retryAt=0;
                var cached=Updates.ParseVersion(Registry.GetValue(SettingsKey,"LatestVersion",null) as string);
                if (cached!=null && cached>Updates.Current) availableVersion=cached.ToString();
                var ignored=Updates.ParseVersion(Registry.GetValue(SettingsKey,"IgnoredVersion",null) as string);
                if (ignored!=null && ignored>Updates.Current) ignoredVersion=ignored.ToString();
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
            checkNow.Click+=delegate {
                if(checkNow.CanDownload) {
                    menu.Close();
                    OpenReleasePage();
                } else {
                    checkNow.BeginCheck();
                    CheckForUpdates(true);
                }
            };
            startup = new ToolStripMenuItem("开机自启",null,ToggleStartup);
            menu.Items.Add(checkNow);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(startup);
            menu.Items.Add(new ToolStripSeparator());
            var exit=new ExitMenuItem();
            exit.Click+=delegate { RequestExit(); };
            menu.Items.Add(exit);
            menu.Closed+=delegate { checkNow.ResetCheck(); };
            menu.Opened+=delegate { TrayMenu.AlignSubmenus(menu,Screen.FromRectangle(menu.Bounds).WorkingArea); };
            tray.RightClick+=ShowTrayMenu;
            tray.LeftClick += delegate {
                if (exiting || closed) return;
                if (card.Visible) { card.Hide(); return; }
                Check();
                PresentCard();
            };
            tray.Registered+=OnThemeChanged;
            SystemEvents.UserPreferenceChanged+=OnPreferenceChanged;
            SystemEvents.DisplaySettingsChanged+=OnThemeChanged;
            timer.Tick += delegate { Check(); };
            Refresh();
            tray.Visible=true;
            CheckAutomaticUpdates();
        }

        static bool IsStartup()
        {
            try { return Setup.StartupEnabled(StartupKey,StartupName,Application.ExecutablePath); }
            catch (Exception) { return false; }
        }
        void ToggleStartup(object sender,EventArgs e)
        {
            try {
                string exe=Application.ExecutablePath;
                Setup.SyncStartup(StartupKey,StartupName,exe,!Setup.StartupEnabled(StartupKey,StartupName,exe));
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

        void ShowTrayMenu()
        {
            if(exiting || closed || menu.Visible) return;
            card.Hide();
            menuStyle.SetTheme(Art.LightTaskbar(),card.Channel);
            startup.Checked=IsStartup();
            // Take one snapshot of the rows before measuring and positioning the menu.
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
            var anchor=tray.PopupAnchor;
            var size=menu.GetPreferredSize(Size.Empty);
            menu.Show(TrayMenu.MainPosition(anchor,size,Screen.FromPoint(anchor).WorkingArea));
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
            menuStyle.Apply(list,menuFont,compact:true);
            foreach(int minutes in Card.Choices) {
                string label=minutes+" 分钟";
                var choice=new ToolStripMenuItem(minutes+(minutes<10 ? "   " : " ")+"分钟") {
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

        void PresentCard()
        {
            card.Present(data,busy,tray.PopupAnchor,tray.Text);
        }

        void UpdateNotice()
        {
            if (current!=null && displayedDot!=ShowUpdateDot) UpdateIcon();
            string notice=ShowUpdateDot ? availableVersion : null;
            if (card.UpdateVersion==notice) return;
            card.UpdateVersion=notice;
            if (card.Visible) PresentCard();
        }

        void IgnoreUpdate()
        {
            if (exiting || closed || card.UpdateVersion==null) return;
            ignoredVersion=card.UpdateVersion;
            UpdateNotice();
            try { Registry.SetValue(SettingsKey,"IgnoredVersion",ignoredVersion); }
            catch (Exception) {
                MessageBox.Show("无法保存设置，仅本次运行忽略此版本。","ChatGPT Quota");
            }
        }

        void CheckAutomaticUpdates()
        {
#if !NO_UPDATE_CHECK
            CheckForUpdates(false);
#endif
        }

        void OpenReleasePage()
        {
            if(exiting || closed || availableVersion==null) return;
            try { using(Process.Start(new ProcessStartInfo(Updates.Page) { UseShellExecute=true })) {} }
            catch(Exception) { MessageBox.Show("无法打开 GitHub 发布页。","ChatGPT Quota"); }
        }

        void SetRetry(long value)
        {
            if (retryAt==value) return;
            retryAt=value;
            try { Registry.SetValue(SettingsKey,"UpdateRetryAt",value,RegistryValueKind.QWord); }
            catch (Exception) {}
        }

        void CheckForUpdates(bool manual)
        {
            if (checkingUpdates || closed || exiting) return;
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var check=manual ? UpdateCheck.Manual : Updates.Automatic(lastUpdateCheck,retryAt,now);
            if (check==UpdateCheck.None) return;
            checkingUpdates=true;
            // Consume a retry before dispatch. Only the regular attempt starts a new cycle.
            if (!manual) SetRetry(0);
            if (check==UpdateCheck.Scheduled) {
                lastUpdateCheck=now;
                try { Registry.SetValue(SettingsKey,"LastUpdateCheck",now,RegistryValueKind.QWord); }
                catch (Exception) {}
            }
            ThreadPool.QueueUserWorkItem(delegate {
                var latest=Updates.Fetch();
                try { card.BeginInvoke((Action)delegate { FinishUpdateCheck(latest,check); }); }
                catch (InvalidOperationException) {} // The tray has already exited.
            });
        }

        void FinishUpdateCheck(Version latest,UpdateCheck check)
        {
            if (closed || exiting) return;
            SetRetry(Updates.NextRetry(check,latest!=null,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),retryAt));
            checkingUpdates=false;
            // A click during an automatic request shares the same response.
            checkNow.FinishCheck(latest);
            if (latest!=null) {
                string available=latest>Updates.Current ? latest.ToString() : null;
                if (available!=availableVersion) {
                    availableVersion=available;
                    try { Registry.SetValue(SettingsKey,"LatestVersion",available??""); }
                    catch (Exception) {}
                    UpdateNotice();
                }
            }
            if (check==UpdateCheck.Manual) {
                // A scheduled check or retry may have come due during the manual request.
                CheckAutomaticUpdates();
            }
        }

        void Check(bool refreshed=false)
        {
            if (busy || closed || exiting) return;
            var now=DateTimeOffset.Now;
            CheckAutomaticUpdates();
            // Reuse the existing timer. A queued theme change will sample on the UI thread.
            if(now.DateTime>=nextSample && Volatile.Read(ref themePending)==0) UpdateIcon(true);
            var elapsed=now-lastQuery;
            if (data==null || elapsed>=Period || elapsed<TimeSpan.Zero || data.Expired(now)) {
                Refresh();
                return;
            }
            if (data.StaleUntil<=now) {
                data=new Snapshot { Error="上次额度已过期，请刷新" };
                refreshed=true;
            }
            if (refreshed) UpdateDisplay();
            else if (UpdateTip() && card.Visible) {
                card.AccessibleName=tray.Text;
                card.Invalidate();
            }
            var delay=data.NextTick(now,Period-elapsed);
            var untilSample=nextSample-now.DateTime;
            if (untilSample>TimeSpan.Zero && untilSample<delay) delay=untilSample;
            var untilUpdate=Updates.UntilAutomatic(lastUpdateCheck,retryAt,now);
            if (untilUpdate>TimeSpan.Zero && untilUpdate<delay) delay=untilUpdate;
            timer.Interval=(int)Math.Max(100,Math.Ceiling(delay.TotalMilliseconds));
            timer.Start();
        }

        async void Refresh()
        {
            if (busy || closed || exiting) return;
            timer.Stop();
            busy=true;
            var now=DateTimeOffset.Now;
            if (data!=null && (data.Stale || data.Expired(now) || now-lastQuery>Period+TimeSpan.FromMinutes(5))) data=null;
            UpdateDisplay();
            var token=shutdown.Token;
            var result=await System.Threading.Tasks.Task.Run(() => Query.Read(token));
            if (closed) return;
            if (exiting) { busy=false; ExitThread(); return; }
            busy=false;
            // The startup query starts before the icon is registered. Give an initially
            // hidden or covered icon one more chance on the next completed refresh.
            if(initialSamplePending && lastQuery!=default(DateTimeOffset)) {
                initialSamplePending=false;
                nextSample=DateTime.MinValue;
            }
            lastQuery=DateTimeOffset.Now;
            data=Snapshot.AfterQuery(data,result,lastQuery,Period);
            Check(refreshed:true);
        }

        void OnPreferenceChanged(object sender,UserPreferenceChangedEventArgs e)
        {
            switch(e.Category) {
                case UserPreferenceCategory.Color:
                case UserPreferenceCategory.VisualStyle:
                case UserPreferenceCategory.General:
                case UserPreferenceCategory.Desktop:
                case UserPreferenceCategory.Window:
                case UserPreferenceCategory.Accessibility:
                    OnThemeChanged(sender,e);
                    break;
            }
        }

        void OnThemeChanged(object sender,EventArgs e)
        {
            if(closed || exiting || !card.IsHandleCreated || Interlocked.Exchange(ref themePending,1)!=0) return;
            try {
                card.BeginInvoke((Action)delegate {
                    Interlocked.Exchange(ref themePending,0);
                    if(!closed && !exiting) UpdateDisplay(true);
                });
            } catch(InvalidOperationException) { Interlocked.Exchange(ref themePending,0); }
        }

        bool UpdateTip()
        {
            string tip=data==null ? Snapshot.TipHeader+"查询中…" : data.Tip();
            if (tip==tray.Text) return false;
            tray.Text=tip;
            return true;
        }

        void UpdateDisplay(bool sample=false)
        {
            UpdateTip();
            UpdateIcon(sample);
            if (card.Visible) PresentCard();
        }

        void UpdateIcon(bool sample=false)
        {
            int n=data==null ? -1 : data.TrayRemaining(trayMinutes);
            bool dot=ShowUpdateDot;
            int pixels=Math.Max(16,SystemInformation.SmallIconSize.Width);
            if(sample || current==null) {
                nextSample=TrayBackground.NextSample(DateTimeOffset.Now.DateTime);
                bool theme=Art.LightTaskbar();
                bool onTaskbar=false;
                double next=sample ? TrayBackground.Read(tray.Bounds(),pixels,out onTaskbar) : -1;
                // A temporarily covered icon should keep its last good color until a theme change.
                if(next>=0) {
                    sampledPalette=TrayBackground.Choose(next,sampledPalette);
                    if(onTaskbar) initialSamplePending=false;
                }
                else if(theme!=systemLight) sampledPalette=null;
                systemLight=theme;
            }
            TrayPalette palette=sampledPalette ?? (systemLight ? TrayPalette.Light : TrayPalette.Dark);
            bool light=palette>=TrayPalette.LightGray;
            Color ink=TrayBackground.Ink(data!=null && data.Stale ? -1 : n,palette);
            if (n!=displayed || light!=lightTaskbar || pixels!=iconPixels || dot!=displayedDot || ink!=displayedInk) {
                var old=current;
                current=Art.TrayIcon(n,light,pixels,dot,ink);
                tray.Icon=current;
                displayed=n;
                displayedDot=dot;
                displayedInk=ink;
                lightTaskbar=light;
                iconPixels=pixels;
                if (old!=null) old.Dispose();
            }
        }

        protected override void Dispose(bool disposing)
        {
            closed=true;
            if (disposing) {
                stopRegistration.Unregister(null);
                stopSignal.Dispose();
                if (busy && !exiting) shutdown.Cancel();
                shutdown.Dispose();
                tray.Registered-=OnThemeChanged;
                SystemEvents.UserPreferenceChanged-=OnPreferenceChanged;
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
