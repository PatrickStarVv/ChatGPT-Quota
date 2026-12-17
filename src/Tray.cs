using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyVersion("1.6.4.0")]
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
        string availableNotes="";
        Form notesDialog;
        bool checkingUpdates;
        CancellationTokenSource transfer;
        UpdatePackage pendingInstaller;
        bool installerOpen, canceled;
        int cleanupAttempts=3;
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
            card.ManualUpdate=!UpdatePackage.Configured;
            card.UpdateClicked+=StartUpdate;
            card.UpdateNotesClicked+=delegate { ShowNotes(availableVersion); };
            try {
                trayMinutes=Snapshot.TrayPeriod(Registry.GetValue(SettingsKey,TrayWindowKey,null));
            } catch (Exception) {}
            try {
                updateDays=Updates.NormalizeDays(Registry.GetValue(SettingsKey,"UpdateCheckDays",1));
                lastUpdateCheck=Registry.GetValue(SettingsKey,"LastUpdateCheck",null) as long? ?? 0L;
                var cached=Updates.ParseTag(Registry.GetValue(SettingsKey,"LatestVersion",null) as string);
                if (cached!=null && cached>Updates.Current) {
                    availableVersion=cached.ToString();
                    var saved=Registry.GetValue(SettingsKey,"LatestNotes",null) as string;
                    availableNotes=ReleaseNotes.FromCache(availableVersion,saved);
                }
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
            choices.Items.Add(version,null,delegate { ShowNotes(null); }).AccessibleName=version+" 更新日志";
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
            if(notesDialog!=null) notesDialog.Close();
            // The query worker owns the child and finishes cleanup before ExitThread.
            if (busy) shutdown.Cancel();
            if (transfer!=null) transfer.Cancel();
            if (!busy && transfer==null) ExitThread();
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

        UpdateStep OfferStep { get { return pendingInstaller==null ? UpdateStep.Available : UpdateStep.NotStarted; } }

        void UpdateNotice(bool manual=false)
        {
            string notice=updateDays==0 && !manual && transfer==null && !installerOpen && pendingInstaller==null ? null : availableVersion;
            if (card.UpdateVersion==notice && !card.ShowingCheckResult) return;
            card.UpdateVersion=notice;
            card.SetUpdateStep(OfferStep);
            if (card.Visible) PresentCard();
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
            var cached=pendingInstaller;
            pendingInstaller=null;
            card.SetUpdateStep(cached==null ? UpdateStep.Downloading : UpdateStep.Verifying);
            IProgress<int> progress=new Progress<int>(delegate(int value) {
                if(!closed && !exiting && transfer==operation && !token.IsCancellationRequested)
                    card.SetUpdateStep(value<0 ? UpdateStep.Verifying : UpdateStep.Downloading,value);
            });
            UpdatePackage package=null;
            Process installer=null;
            try {
                package=await Task.Run(()=>Updates.Download(wanted,token,progress.Report,cached));
                token.ThrowIfCancellationRequested();
                card.SetUpdateStep(UpdateStep.Verifying);
                if(package!=cached) await package.CheckAttachmentAsync();
                token.ThrowIfCancellationRequested();
                if(closed || exiting) return;
                try { installer=package.Launch(); }
                catch(System.ComponentModel.Win32Exception) { /* The shell did not start setup. */ }
                if(installer==null) {
                    // No automatic retry. A shell refusal does not imply the user canceled the download.
                    pendingInstaller=package;
                    card.SetUpdateStep(UpdateStep.NotStarted);
                    return;
                }
                installerOpen=true;
                card.SetUpdateStep(UpdateStep.Installing);
            } catch(Exception ex) {
                if(!closed && !exiting) {
                    card.SetUpdateStep(canceled ? UpdateStep.Available :
                        ex is CryptographicException ? UpdateStep.Rejected : UpdateStep.Failed);
                    if(!canceled && !card.Visible)
                        MessageBox.Show(ex is CryptographicException ? "签名验证失败，已阻止安装。" :
                            "更新失败，请重新检查更新。","ChatGPT Quota");
                }
            } finally {
                transfer=null;
                operation.Dispose();
                if(cached!=null && cached!=package) cached.Dispose();
                if(installer==null && package!=null && package!=pendingInstaller) package.Dispose();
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
            if (checkingUpdates || transfer!=null || installerOpen || notesDialog!=null || closed || exiting) return;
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
                string notes;
                var latest=Updates.Fetch(out notes);
                try { card.BeginInvoke((Action)delegate { FinishUpdateCheck(latest,notes,manual); }); }
                catch (InvalidOperationException) {} // The tray has already exited.
            });
        }

        void FinishUpdateCheck(Version latest,string notes,bool manual)
        {
            if (closed || exiting) return;
            checkingUpdates=false;
            checkNow.Enabled=transfer==null && !installerOpen;
            checkNow.Text=NowLabel;
            if(transfer!=null || installerOpen) return;
            if (latest!=null) {
                string available=latest>Updates.Current ? latest.ToString() : null;
                if(available==null) notes="";
                if (available!=availableVersion || notes!=availableNotes) {
                    if(available!=availableVersion && pendingInstaller!=null) {
                        pendingInstaller.Dispose();
                        pendingInstaller=null;
                    }
                    availableVersion=available;
                    availableNotes=notes;
                    try {
                        Registry.SetValue(SettingsKey,"LatestVersion",available??"");
                        Registry.SetValue(SettingsKey,"LatestNotes",available==null ? "" : available+"\n"+notes);
                    } catch (Exception) {}
                    UpdateNotice();
                }
            }
            if (!manual || notesDialog!=null) return;
            // Now uses the same tray card as a left click. Only explicit log requests open a dialog.
            UpdateNotice(true);
            card.SetUpdateStep(latest==null ? UpdateStep.CheckFailed :
                availableVersion==null ? UpdateStep.Current : OfferStep);
            PresentCard();
        }

        void ShowNotes(string version)
        {
            if(closed || exiting || notesDialog!=null) return;
            bool newer=version!=null;
            string title=newer ? "新版本 v"+version : "当前版本 v"+Updates.Current.ToString(3);
            string content=newer ? availableNotes : ReleaseNotes.Embedded();
            card.Hide();
            using(var dialog=new Form {
                Text="ChatGPT Quota  ·  更新日志", StartPosition=FormStartPosition.Manual,
                FormBorderStyle=FormBorderStyle.FixedDialog, MaximizeBox=false, MinimizeBox=false,
                AutoScaleMode=AutoScaleMode.None, BackColor=Color.White, ForeColor=Color.FromArgb(23,35,46)
            })
            using(var font=new Font("Microsoft YaHei UI",10))
            using(var heading=new Font("Microsoft YaHei UI",13,FontStyle.Bold)) {
                dialog.Font=font;
                float dpi;
                using(var g=dialog.CreateGraphics()) dpi=g.DpiX/96f;
                Func<int,int> px=x=>(int)Math.Round(x*dpi);
                dialog.Controls.Add(new Label { Text=title,Font=heading,AutoSize=true,Location=new Point(px(20),px(19)) });
                var body=ReleaseNotes.AddBody(dialog,content,px(24),px(63),px(448),px(200),font);
                int y=body.Bottom+px(22);
                dialog.ClientSize=new Size(px(496),y+px(54));
                dialog.Location=Card.PopupPosition(tray.PopupAnchor,dialog.Size,Screen.FromPoint(tray.PopupAnchor).WorkingArea);
                var cancel=new Button {Text=newer ? "稍后" : "关闭", DialogResult=DialogResult.Cancel,
                    Bounds=new Rectangle(px(newer ? 268 : 376),y,px(96),px(34)),TabIndex=0};
                dialog.Controls.Add(cancel);
                dialog.CancelButton=cancel;
                dialog.ActiveControl=cancel;
                if(newer) {
                    var apply=new Button {Text=card.ManualUpdate ? "前往下载" : "立即更新",DialogResult=DialogResult.OK,
                        Bounds=new Rectangle(px(376),y,px(96),px(34)),TabIndex=1,FlatStyle=FlatStyle.Flat,
                        BackColor=Color.FromArgb(0,116,90),ForeColor=Color.White};
                    apply.FlatAppearance.BorderSize=0;
                    dialog.Controls.Add(apply);
                }
                notesDialog=dialog;
                try { if(dialog.ShowDialog()!=DialogResult.OK || !newer) return; }
                finally { notesDialog=null; }
            }
            // A check that finished while the dialog was open may have replaced this offer.
            if(closed || exiting || installerOpen || transfer!=null || version!=availableVersion) return;
            UpdateNotice(true);
            card.SetUpdateStep(UpdateStep.Available);
            PresentCard();
            StartUpdate();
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
            if(cleanupAttempts>0 && transfer==null && !installerOpen && pendingInstaller==null) {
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
                if(pendingInstaller!=null) pendingInstaller.Dispose();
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
                menuFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
