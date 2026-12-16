using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
namespace CodexQuota
{
    class Tests
    {
        static void Expect(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            Console.WriteLine("OK  " + name);
        }
        static Snapshot Decode(string input)
        {
            return Snapshot.Parse(new JavaScriptSerializer().Deserialize<Response>(input));
        }

        static string PlainTip(string tip)
        {
            return System.Text.RegularExpressions.Regex.Replace(tip,@"\p{Zs}+"," ").Replace(" （","（");
        }

        static void CheckTipAlignment(string tip,string duration)
        {
            string[] lines=tip.Split('\n');
            Expect(lines.Length==3 && PlainTip(tip).Contains("周额度 18% "+duration+"（"),"native tooltip with "+duration);
            foreach(char marker in new[]{'%', '（'}) {
                int a=lines[1].IndexOf(marker), b=lines[2].IndexOf(marker);
                float delta=Math.Abs(TipSpacing.Width(lines[1],a)-TipSpacing.Width(lines[2],b));
                Expect(a>0 && b>0 && delta<=TipSpacing.Width(" ",1)/2+0.1f,"aligned "+marker+" for "+duration);
            }
        }

        static void CheckTipColumns(DateTimeOffset now)
        {
            var a=new QuotaWindow {windowDurationMins=300};
            var b=new QuotaWindow {windowDurationMins=10080};
            var sample=new Snapshot {Windows=new[]{a,b}};
            int checkedTips=0;
            foreach (int x in new[]{0,9,69,100})
            foreach (int y in new[]{0,9,18,100})
            foreach (int shortMinutes in new[]{0,5,60,159,299})
            foreach (int weekMinutes in new[]{15,1439,4570,10079}) {
                a.usedPercent=100-x; b.usedPercent=100-y;
                a.resetsAt=now.AddMinutes(shortMinutes).AddSeconds(30).ToUnixTimeSeconds();
                b.resetsAt=now.AddMinutes(weekMinutes).AddSeconds(30).ToUnixTimeSeconds();
                string tip=sample.Tip(now);
                string expected="ChatGPT\n5小时 "+x+"% "+a.Countdown(now)+"（"+a.ResetLabel+"）"+
                                "\n周额度 "+y+"% "+b.Countdown(now)+"（"+b.ResetLabel+"）";
                if (tip.Length>63 || PlainTip(tip)!=expected) throw new Exception("Missing tooltip fields: "+tip);
                checkedTips++;
            }
            Expect(checkedTips==320,"dual tips keep both reset times within 63 characters for 320 combinations");
            a.usedPercent=31; b.usedPercent=82;
            a.resetsAt=now.AddMinutes(159).ToUnixTimeSeconds();
            b.resetsAt=now.AddDays(3).AddHours(4).ToUnixTimeSeconds();
            using(var icon=new NotifyIcon()) {
                icon.Text=sample.Tip(now);
                CheckTipAlignment(icon.Text,"3d 4h");
                b.resetsAt=now.AddDays(3).AddHours(17).ToUnixTimeSeconds();
                icon.Text=sample.Tip(now);
                CheckTipAlignment(icon.Text,"3d 17h");
                a.windowDurationMins=b.windowDurationMins=Int32.MaxValue;
                icon.Text=sample.Tip(now);
                Expect(icon.Text.Contains("69%") && icon.Text.Contains("18%"),"long native tooltip preserves both percentages");
                icon.Text=new Snapshot {Error=new string('x',100)}.Tip(now);
                Expect(icon.Text.StartsWith("ChatGPT"),"long error fits native tooltip");
            }
            a.windowDurationMins=300; b.windowDurationMins=10080;
            a.resetsAt=null;
            Expect(sample.Tip(now).Contains("重置时间未知") && sample.Tip(now).Contains(b.ResetLabel),"missing reset does not hide the other window");
        }

        static void CheckCancellation()
        {
            Expect(Query.Read(new CancellationToken(true)).Error=="查询已取消","cancel before client startup");
            var start=new ProcessStartInfo(Application.ExecutablePath,"--stall") {
                UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true
            };
            using (var stop=new CancellationTokenSource())
            using (var child=Process.Start(start)) {
                var clock=Stopwatch.StartNew();
                stop.CancelAfter(250);
                bool canceled=false;
                try { Query.ReadClient(child,stop.Token); }
                catch (OperationCanceledException) { canceled=true; }
                Expect(canceled && child.HasExited && clock.ElapsedMilliseconds<3000,
                       "cancel blocked read and reap child");
            }
        }

        static void CheckUpdates()
        {
            var latest=new Version(1,10,0);
            Expect(Updates.ParseTag("v1.10.0")==latest && Updates.ParseTag("1.9.9")==new Version(1,9,9)
                   && latest>Updates.ParseTag("1.9.9"),"numeric version ordering with and without v");
            Expect(Updates.ParseTag(null)==null && Updates.ParseTag("1.2")==null &&
                   Updates.ParseTag("v1.2.3.4")==null && Updates.ParseTag("v1.2.3-rc1")==null,"reject invalid version tags");
            const string release=@"{""tag_name"":""v1.10.0"",""draft"":false,""prerelease"":false}";
            Expect(Updates.ParseRelease(release)==latest,"stable GitHub release");
            Expect(Updates.ParseRelease(release.Replace("false,","true,"))==null &&
                   Updates.ParseRelease(release.Replace("false}","true}"))==null,"ignore drafts and prereleases");
            Expect(Updates.ParseRelease("{}")==null && Updates.ParseRelease(@"{""tag_name"":""v1.10.0""}")==null &&
                   Updates.ParseRelease(release.Replace("v1.10.0","invalid"))==null,"reject incomplete or invalid releases");
            Expect(Updates.NormalizeDays(0)==0 && Updates.NormalizeDays(1)==1 && Updates.NormalizeDays(7)==7,
                   "preserve supported update intervals");
            Expect(Updates.NormalizeDays(null)==1 && Updates.NormalizeDays("7")==1 && Updates.NormalizeDays(0L)==1
                   && Updates.NormalizeDays(-1)==1 && Updates.NormalizeDays(2)==1,"default to daily for missing or invalid settings");
            const long last=1700000000;
            foreach (int days in new[]{1,7}) {
                long due=last+days*86400L;
                Expect(Updates.Due(0,42,days) && Updates.Due(last,last-1,days) && !Updates.Due(last,due-1,days)
                       && Updates.Due(last,due,days),"first check, clock rollback and interval boundary, days="+days);
            }
            Expect(!Updates.Due(0,42,0) && !Updates.Due(last,last-1,0) && !Updates.Due(last,last+30*86400L,0),
                   "skip all automatic checks when disabled");
        }

        static void CheckTray(string dir)
        {
            foreach(bool light in new[]{false,true}) {
                var low=Art.Level(0,light);
                var mid=Art.Level(20,light);
                var high=Art.Level(50,light);
                Expect(low.R>low.G && Math.Abs(low.G-low.B)<20 && mid.R>mid.G && mid.G>mid.B && high.G>high.R &&
                       low!=mid && low!=Art.Level(-1,light),"red, amber, green and unavailable, light="+light);
                for(int n=0;n<=100;n++) {
                    var expected=n>=50 ? high : n>=20 ? mid : low;
                    if (Art.Level(n,light)!=expected) throw new Exception("Incorrect colour for "+n);
                }
                Expect(Art.Level(19,light)!=Art.Level(20,light) && Art.Level(49,light)!=Art.Level(50,light),
                       "thresholds at 20 and 50, light="+light);
            }
            using (var tile=Art.Tile(93,20)) {
                int top=20, bottom=0, left=20, right=0;
                double ink=0;
                for (int y=0;y<20;y++) for (int x=0;x<20;x++) {
                    int a=tile.GetPixel(x,y).A;
                    if (a==0) continue;
                    top=Math.Min(top,y); bottom=Math.Max(bottom,y);
                    left=Math.Min(left,x); right=Math.Max(right,x);
                    ink+=a/255.0;
                }
                Console.WriteLine("93 at 125%: {0} x {1} pixels, ink {2:F1}",right-left+1,bottom-top+1,ink);
            }
            int[] sizes={16,20,24,28,32};
            foreach (int size in sizes)
            using (var full=Art.Tile(100,size)) {
                int groups=0, top=size, bottom=-1;
                bool previous=false;
                for (int x=0;x<size;x++) {
                    bool ink=false;
                    for (int y=0;y<size;y++) {
                        if (full.GetPixel(x,y).A<12) continue;
                        ink=true;
                        top=Math.Min(top,y); bottom=Math.Max(bottom,y);
                    }
                    if (ink && !previous) groups++;
                    previous=ink;
                }
                Expect(groups==3 && (bottom-top+1)*3>=size*2,
                       "100 has three distinct digits at "+size+" px, height "+(bottom-top+1));
            }
            foreach (int size in sizes)
            foreach (bool light in new[]{false,true}) {
                for (int n=-1;n<=100;n++) {
                    using (var icon=Art.TrayIcon(n,light,size))
                    using (var bmp=new Bitmap(size,size))
                    using (var g=Graphics.FromImage(bmp)) {
                        g.Clear(Color.Black);
                        g.DrawIconUnstretched(icon,new Rectangle(0,0,size,size));
                        if (icon.Width!=size || icon.Height!=size || bmp.GetPixel(0,0).R!=0)
                            throw new Exception("Wrong tray dimensions or opaque backdrop");
                        if (n!=0 && n!=19 && n!=20 && n!=49 && n!=50 && n!=100) continue;
                        using(var tile=Art.Tile(n,size,light)) {
                            int strokes=0;
                            for (int y=0;y<size;y++)
                                for (int x=0;x<size;x++) {
                                    var c=tile.GetPixel(x,y);
                                    if (c.A>200) strokes++;
                                    var actual=bmp.GetPixel(x,y);
                                    Color expected=Art.Level(n,light);
                                    if (Math.Abs(c.A*expected.R/255-actual.R)>2 ||
                                        Math.Abs(c.A*expected.G/255-actual.G)>2 ||
                                        Math.Abs(c.A*expected.B/255-actual.B)>2)
                                        throw new Exception("Icon alpha changed");
                                }
                            if (strokes<size/2) throw new Exception("Missing digit");
                        }
                    }
                }
                Console.WriteLine("OK  transparent tray icons 0-100 and edge alpha at "+size+" px, light="+light);
            }
            using (var strip=new Bitmap(300,52))
            using (var g=Graphics.FromImage(strip)) {
                g.Clear(Color.FromArgb(29,33,43));
                int x=15;
                foreach (int n in new[]{100,93,68,32,20,7}) {
                    using (var icon=Art.TrayIcon(n,false,20))
                        g.DrawIconUnstretched(icon,new Rectangle(x,16,20,20));
                    x+=50;
                }
                strip.Save(Path.Combine(dir,"tray-preview.png"),ImageFormat.Png);
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            try { return Run(args); }
            catch(Exception error) {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }
        static int Run(string[] args)
        {
            // The offline test child ignores EOF to exercise forced cleanup.
            if (args.Length==1 && args[0]=="--stall") { Thread.Sleep(10000); return 0; }
            if (args.Length>0 && args[0]=="--live") {
                var live=Query.Read();
                Console.WriteLine(live.Tip());
                if (args.Length==2 && live.Error==null) {
                    Application.EnableVisualStyles();
                    using (var panel=new Card(delegate {})) {
                        panel.Configure(live,false,true,1.25f);
                        using(var image=new Bitmap(panel.Width,panel.Height)) {
                            panel.DrawToBitmap(image,panel.ClientRectangle);
                            image.Save(args[1],ImageFormat.Png);
                        }
                    }
                }
                return live.Error==null ? 0 : 1;
            }
            Application.EnableVisualStyles();
            CheckCancellation();
            CheckUpdates();
            var single=Decode(@"{""rateLimitsByLimitId"":{""codex"":{""planType"":""pro"",""primary"":{""usedPercent"":4,""windowDurationMins"":10080,""resetsAt"":1797654480},""secondary"":null}},""rateLimits"":{""primary"":{""usedPercent"":25}}}");
            var pair=Decode(@"{""rateLimits"":{""primary"":{""usedPercent"":82,""windowDurationMins"":300,""resetsAt"":1797222900},""secondary"":{""usedPercent"":93,""windowDurationMins"":10080,""resetsAt"":1797654480}}}");
            Expect(single.Remaining==96 && single.Windows.Length==1 && single.Windows[0].Label=="周额度","prefer codex bucket, weekly only");
            Expect(single.Windows[0].Reset.Value.UtcDateTime==new DateTime(2026,12,19,4,28,0,DateTimeKind.Utc),"reset seconds to local time");
            Expect(pair.Remaining==7 && pair.Windows.Length==2 && pair.Tip().Length<=63,"legacy pair, minimum and tooltip");
            Expect(pair.Windows[0].Label=="5小时" && pair.Windows[1].Label=="周额度" &&
                   PlainTip(pair.Tip()).Contains("5小时 18%") && PlainTip(pair.Tip()).Contains("周额度 7%"),"short labels in the dual window view");
            var fiveHours=new Snapshot {Windows=new[]{pair.Windows[0]}};
            Expect(fiveHours.Tip().StartsWith("ChatGPT\n5小时 18% "),"five-hour tooltip");
            Expect(new QuotaWindow{windowDurationMins=1440}.Label=="1天" &&
                   new QuotaWindow{windowDurationMins=4320}.Label=="3天","other whole days use the actual duration");
            Expect(new QuotaWindow{windowDurationMins=30}.Label=="30分钟" &&
                   new QuotaWindow().Label=="本期额度","short and unknown window labels");
            var target=new DateTimeOffset(new DateTime(2026,12,19,12,28,0,DateTimeKind.Local));
            CheckTipColumns(target);
            var weekly=new QuotaWindow {usedPercent=1,windowDurationMins=10080,resetsAt=target.ToUnixTimeSeconds()};
            Expect(weekly.ResetLabel=="周六 12:28","weekday and time only");
            Expect(weekly.ResetTip(target.AddDays(-5).AddHours(-6))=="5d 6h（周六 12:28）","concise reset line");
            Expect(weekly.Countdown(target.AddHours(-24))=="1d 0h","24 hour boundary");
            for (int minute=0;minute<60;minute++) {
                var now=target.AddDays(-5).AddMinutes(-minute).AddSeconds(-59);
                if (weekly.Countdown(now)!="5d 0h") throw new Exception("Unexpected minutes in day format: "+minute);
            }
            Expect(weekly.Countdown(target.AddDays(-5).AddHours(-1))=="5d 1h","whole hour after a day");
            Expect(weekly.Countdown(target.AddHours(-24).AddSeconds(1))=="23h 59m","under a day changes to hours and minutes");
            Expect(weekly.Countdown(target.AddMinutes(-1439))=="23h 59m","sub-day countdown");
            Expect(weekly.Countdown(target.AddMinutes(-59))=="59m","minutes only");
            Expect(weekly.Countdown(target.AddSeconds(-58))=="<1m" && weekly.ResetTip(target)=="等待刷新","last minute and expired");
            Expect(new QuotaWindow().ResetTip(target)=="重置时间未知","unknown reset");
            var demo=new Snapshot {Windows=new[]{weekly}};
            Expect(demo.Tip(target.AddDays(-2))=="ChatGPT\n周额度 99% 2d 0h（周六 12:28）","weekly tooltip uses the same row format");
            Expect(demo.Tip(target.AddHours(-36)).Contains("1d 12h（周六 12:28）"),"tooltip changes without requery");
            var screenshotTime=target.AddDays(-5).AddMinutes(-36);
            Expect(demo.Tip(screenshotTime).EndsWith("5d 0h（周六 12:28）"),"zero hours retained without minutes in tooltip");
            var period=TimeSpan.FromMinutes(5);
            Expect(demo.NextTick(screenshotTime,period)==period,"weekly countdown sleeps until next query");
            var slowPeriod=TimeSpan.FromMinutes(30);
            Expect(demo.NextTick(screenshotTime,slowPeriod)==slowPeriod,"no per-minute wakeup on long intervals");
            Expect(new Snapshot{Error="offline"}.NextTick(screenshotTime,slowPeriod)==slowPeriod,"offline waits for scheduled query");
            Expect(demo.NextTick(screenshotTime,TimeSpan.FromSeconds(10))==TimeSpan.FromSeconds(10),"refresh deadline comes first");
            Expect(demo.NextTick(target.AddDays(-5).AddSeconds(-9),period)==TimeSpan.FromMilliseconds(9001),"tick just after hour boundary");
            Expect(demo.NextTick(target.AddMinutes(-3).AddSeconds(-4),period)==TimeSpan.FromMilliseconds(4001),"tick just after minute boundary");
            Expect(demo.NextTick(target.AddSeconds(-2),period)==TimeSpan.FromSeconds(2),"tick at reset");
            var shortWindow=new QuotaWindow {usedPercent=0,windowDurationMins=300,resetsAt=target.AddHours(-120).ToUnixTimeSeconds()};
            var both=new Snapshot {Windows=new[]{shortWindow,weekly}};
            Expect(both.NextTick(target.AddHours(-124).AddSeconds(-15),slowPeriod)==TimeSpan.FromMilliseconds(15001),"nearest of two countdown changes");
            string tip=both.Tip(target.AddHours(-124));
            Expect(tip.Length<=63 && PlainTip(tip).Contains("100% 4h（") && PlainTip(tip).Contains("5d 4h（"),"both countdowns fit Windows tooltip");
            shortWindow.resetsAt=screenshotTime.AddMinutes(45).ToUnixTimeSeconds();
            Expect(PlainTip(both.Tip(screenshotTime)).Contains("5d 0h") && both.Tip(screenshotTime).Contains("45m"),"compact tooltip preserves zero hours");
            shortWindow.windowDurationMins=10001;
            shortWindow.resetsAt=screenshotTime.AddHours(23).AddMinutes(58).ToUnixTimeSeconds();
            tip=both.Tip(screenshotTime);
            Expect(tip.Length<=63 && PlainTip(tip).Contains("23h 58m") && PlainTip(tip).Contains("5d 0h"),"long labels keep both countdowns");
            Expect(Decode(@"{""rateLimits"":{""primary"":{""usedPercent"":null}}}").Error!=null,"unknown usage");
            Expect(Decode(@"{""rateLimitsByLimitId"":{""other"":{""primary"":{""usedPercent"":35}}}}").Error!=null,"unrelated bucket");
            Expect(new QuotaWindow{usedPercent=107}.Remaining==0 && new QuotaWindow{usedPercent=-5}.Remaining==100,"clamp");
            var reset=Decode(@"{""rateLimits"":{""primary"":{""usedPercent"":0}}}");
            reset.Windows[0].resetsAt=DateTimeOffset.Now.AddSeconds(60).ToUnixTimeSeconds();
            Expect(!reset.Expired(DateTime.Now) && reset.Expired(DateTime.Now.AddSeconds(65)),"refresh on reset");
            foreach (float dpi in new [] {1f,1.25f,1.5f,2f}) {
                int clicked=0;
                using(var panel=new Card(delegate { clicked++; }, -1)) {
                    panel.Configure(single,false,true,dpi);
                    Expect(panel.Minutes==5,"default interval");
                    var initialBounds=panel.Bounds;
                    int footer=panel.Height-(int)(26*dpi);
                    foreach(var m in Card.Choices) {
                        panel.SetInterval(m);
                        panel.ClickAt(new Point((int)(146*dpi),footer));
                        if(panel.Minutes!=m || panel.Bounds!=initialBounds || clicked!=0)
                            throw new Exception("interval indicator must be read-only");
                    }
                    panel.SetInterval(99);
                    Expect(panel.Minutes==30,"ignore invalid interval at "+dpi);
                    panel.ClickAt(new Point((int)(250*dpi),footer));
                    Expect(clicked==1,"all intervals and manual refresh at "+dpi);
                    int updates=0;
                    panel.UpdateClicked+=delegate { updates++; };
                    foreach (var snap in new[]{single,pair,new Snapshot{Error="offline"}}) {
                        panel.Configure(snap,false,true,dpi);
                        int height=panel.Height;
                        panel.UpdateVersion="1.10.0";
                        panel.Configure(snap,false,snap!=pair,dpi);
                        int before=updates;
                        var link=new Point((int)(146*dpi),panel.Height-(int)(80*dpi));
                        panel.ClickAt(link);
                        panel.ClickAt(new Point(link.X,panel.Height-(int)(26*dpi)));
                        if (updates!=before+1 || panel.Height!=height+40*dpi) throw new Exception("update link or menu dismissal");
                        panel.UpdateVersion=null;
                        panel.Configure(snap,false,true,dpi);
                        panel.ClickAt(new Point((int)(60*dpi),link.Y));
                        if (panel.Height!=height || updates!=before+1 || clicked!=1) throw new Exception("hidden update link");
                    }
                    Expect(updates==3,"update banner on weekly, dual and error panels at "+dpi);
                }
            }
            Console.WriteLine("Tray size: "+SystemInformation.SmallIconSize);
            CheckTray(Path.GetDirectoryName(args[0]));
            // The public preview always uses synthetic data, independent of local account usage.
            var sampleTime=DateTimeOffset.Now;
            single.Windows[0].usedPercent=24;
            single.Windows[0].resetsAt=sampleTime.AddDays(5).AddMinutes(36).ToUnixTimeSeconds();
            pair.Windows[0].usedPercent=31;
            pair.Windows[0].resetsAt=sampleTime.AddHours(2).AddMinutes(39).AddSeconds(30).ToUnixTimeSeconds();
            pair.Windows[1].usedPercent=82;
            pair.Windows[1].resetsAt=sampleTime.AddDays(3).AddHours(4).AddMinutes(2).ToUnixTimeSeconds();
            using(var img=new Bitmap(852,510))
            using(var g=Graphics.FromImage(img))
            using(var card=new Card(delegate {})) {
                g.Clear(Color.FromArgb(215,219,225));
                using (var dark=new SolidBrush(Color.FromArgb(29,33,43)))
                    g.FillRectangle(dark,0,404,img.Width,45);
                g.FillRectangle(Brushes.WhiteSmoke,0,449,img.Width,61);
                int x=20;
                foreach(int n in new [] {-1,0,7,10,25,36,48,59,62,75,83,95,99,100}) {
                    using(var icon=Art.TrayIcon(n,false,20))
                    using(var big=Art.TrayIcon(n,true,32)) {
                        g.DrawIconUnstretched(icon,new Rectangle(x+6,417,20,20));
                        g.DrawIconUnstretched(big,new Rectangle(x,461,32,32));
                    }
                    x+=59;
                }
                x=20;
                foreach(var snap in new[]{single,pair}) {
                    card.Configure(snap,false,snap==pair,1.25f);
                    card.CreateControl();
                    using(var bmp=new Bitmap(card.Width,card.Height)) {
                        card.DrawToBitmap(bmp,card.ClientRectangle);
                        g.DrawImageUnscaled(bmp,x,410-card.Height-10);
                    }
                    x+=415;
                }
                img.Save(args[0],ImageFormat.Png);
            }
            return 0;
        }
    }
}
