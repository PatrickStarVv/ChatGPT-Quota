using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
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

        static void MakeIcon(string file)
        {
            using (var output=File.Create(file))
            using (var icon=Art.TrayIcon(95,true,64)) icon.Save(output);
        }

        static void CheckTray(string dir)
        {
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
            foreach (int size in new[]{16,20,24,32}) {
                for (int n=-1;n<=100;n++) {
                    using (var icon=Art.TrayIcon(n,false,size))
                    using (var bmp=new Bitmap(size,size))
                    using (var g=Graphics.FromImage(bmp)) {
                        g.Clear(Color.Black);
                        g.DrawIconUnstretched(icon,new Rectangle(0,0,size,size));
                        if (icon.Width!=size || icon.Height!=size || bmp.GetPixel(0,0).R!=0)
                            throw new Exception("Wrong tray dimensions or opaque backdrop");
                        if (n!=95 && n!=100 && n!=25 && n!=5) continue;
                        using(var tile=Art.Tile(n,size)) {
                            int strokes=0;
                            for (int y=0;y<size;y++)
                                for (int x=0;x<size;x++) {
                                    var c=tile.GetPixel(x,y);
                                    if (c.A>200) strokes++;
                                    if (Math.Abs(c.A*c.R/255-bmp.GetPixel(x,y).R)>2)
                                        throw new Exception("Icon alpha changed");
                                }
                            if (strokes<size/2) throw new Exception("Missing digit");
                        }
                    }
                }
                Console.WriteLine("OK  transparent tray icons 0-100 and edge alpha at "+size+" px");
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
            var single=Decode(@"{""rateLimitsByLimitId"":{""codex"":{""planType"":""pro"",""primary"":{""usedPercent"":4,""windowDurationMins"":10080,""resetsAt"":1797654480},""secondary"":null}},""rateLimits"":{""primary"":{""usedPercent"":25}}}");
            var pair=Decode(@"{""rateLimits"":{""primary"":{""usedPercent"":82,""windowDurationMins"":300,""resetsAt"":1797222900},""secondary"":{""usedPercent"":93,""windowDurationMins"":10080,""resetsAt"":1797654480}}}");
            Expect(single.Remaining==96 && single.Windows.Length==1 && single.Windows[0].Label=="每周","prefer codex bucket, weekly only");
            Expect(single.Windows[0].Reset.Value.UtcDateTime==new DateTime(2026,12,19,4,28,0,DateTimeKind.Utc),"reset seconds to local time");
            Expect(pair.Remaining==7 && pair.Windows.Length==2 && pair.Tip().Length<=63,"legacy pair, minimum and tooltip");
            var target=new DateTimeOffset(new DateTime(2026,12,19,12,28,0,DateTimeKind.Local));
            var weekly=new QuotaWindow {usedPercent=7,windowDurationMins=10080,resetsAt=target.ToUnixTimeSeconds()};
            Expect(weekly.ResetLabel=="周六 12:28","weekday and time only");
            Expect(weekly.ResetTip(target.AddDays(-5).AddHours(-6),false)=="Resets in 5d 6h · 周六 12:28","concise reset line");
            Expect(weekly.Countdown(target.AddHours(-24))=="1d 0h","24 hour boundary");
            for (int minute=0;minute<60;minute++) {
                var now=target.AddDays(-5).AddMinutes(-minute).AddSeconds(-59);
                if (weekly.Countdown(now)!="5d 0h") throw new Exception("Unexpected minutes in day format: "+minute);
            }
            Expect(weekly.Countdown(target.AddDays(-5).AddHours(-1))=="5d 1h","whole hour after a day");
            Expect(weekly.Countdown(target.AddHours(-24).AddSeconds(1))=="23h 59m","under a day changes to hours and minutes");
            Expect(weekly.Countdown(target.AddMinutes(-1439))=="23h 59m","sub-day countdown");
            Expect(weekly.Countdown(target.AddMinutes(-59))=="59m","minutes only");
            Expect(weekly.Countdown(target.AddSeconds(-58))=="<1m" && weekly.ResetTip(target,false)=="等待更新","last minute and expired");
            Expect(new QuotaWindow().ResetTip(target,false)=="重置时间未知","unknown reset");
            var demo=new Snapshot {Windows=new[]{weekly}};
            Expect(demo.Tip(target.AddHours(-48)).EndsWith("Resets in 2d 0h · 周六 12:28") && demo.Tip(target.AddHours(-36)).Contains("1d 12h"),"tooltip changes without requery");
            var screenshotTime=target.AddDays(-5).AddMinutes(-36);
            Expect(demo.Tip(screenshotTime).EndsWith("Resets in 5d 0h · 周六 12:28"),"zero hours retained without minutes in tooltip");
            var period=TimeSpan.FromMinutes(5);
            Expect(demo.NextTick(screenshotTime,period)==TimeSpan.FromMinutes(1),"skip redundant countdown ticks");
            Expect(demo.NextTick(screenshotTime,TimeSpan.FromSeconds(10))==TimeSpan.FromSeconds(10),"refresh deadline comes first");
            Expect(demo.NextTick(target.AddDays(-5).AddSeconds(-9),period)==TimeSpan.FromMilliseconds(9001),"tick just after hour boundary");
            Expect(demo.NextTick(target.AddMinutes(-3).AddSeconds(-4),period)==TimeSpan.FromMilliseconds(4001),"tick just after minute boundary");
            Expect(demo.NextTick(target.AddSeconds(-2),period)==TimeSpan.FromSeconds(2),"tick at reset");
            var shortWindow=new QuotaWindow {usedPercent=0,windowDurationMins=300,resetsAt=target.AddHours(-120).ToUnixTimeSeconds()};
            var both=new Snapshot {Windows=new[]{shortWindow,weekly}};
            string tip=both.Tip(target.AddHours(-124));
            Expect(tip.Length<=63 && tip.Contains("4h ·") && tip.Contains("5d 4h"),"both countdowns fit Windows tooltip");
            shortWindow.resetsAt=screenshotTime.AddMinutes(45).ToUnixTimeSeconds();
            Expect(both.Tip(screenshotTime).Contains("5d 0h") && both.Tip(screenshotTime).Contains("45m"),"compact tooltip preserves zero hours");
            shortWindow.windowDurationMins=10001;
            shortWindow.resetsAt=screenshotTime.AddHours(23).AddMinutes(58).ToUnixTimeSeconds();
            tip=both.Tip(screenshotTime);
            Expect(tip.Length<=63 && tip.Contains("23h 58m") && tip.Contains("5d 0h"),"long labels keep both countdowns");
            Expect(Decode(@"{""rateLimits"":{""primary"":{""usedPercent"":null}}}").Error!=null,"unknown usage");
            Expect(Decode(@"{""rateLimitsByLimitId"":{""other"":{""primary"":{""usedPercent"":35}}}}").Error!=null,"unrelated bucket");
            Expect(new QuotaWindow{usedPercent=107}.Remaining==0 && new QuotaWindow{usedPercent=-5}.Remaining==100,"clamp");
            var reset=Decode(@"{""rateLimits"":{""primary"":{""usedPercent"":0}}}");
            reset.Windows[0].resetsAt=DateTimeOffset.Now.AddSeconds(60).ToUnixTimeSeconds();
            Expect(!reset.Expired(DateTime.Now) && reset.Expired(DateTime.Now.AddSeconds(65)),"refresh on reset");
            foreach (float dpi in new [] {1f,1.25f,1.5f,2f}) {
                int clicked=0, interval=0;
                using(var panel=new Card(delegate { clicked++; }, -1)) {
                    panel.IntervalChanged+=delegate(int m) { interval=m; };
                    panel.Configure(single,false,true,dpi);
                    Expect(panel.Minutes==5,"default interval");
                    foreach (var m in Card.Choices) {
                        panel.ClickAt(new Point((int)(146*dpi),(int)(184*dpi)));
                        panel.ClickAt(new Point((int)(142*dpi),(int)((20+25*Array.IndexOf(Card.Choices,m))*dpi)));
                        if(panel.Minutes!=m || interval!=m) throw new Exception("interval choice failed");
                    }
                    panel.ClickAt(new Point((int)(250*dpi),(int)(184*dpi)));
                    Expect(clicked==1,"all intervals and manual refresh at "+dpi);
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
            MakeIcon(args[1]);
            return 0;
        }
    }
}
