using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
namespace ChatGPTQuota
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
            return System.Text.RegularExpressions.Regex.Replace(tip.Replace('５','5'),@"\p{Zs}+"," ");
        }

        static string CompactTip(string tip)
        {
            return PlainTip(tip).Replace(" ","");
        }

        static string ResetAt(QuotaWindow w)
        {
            DateTime local=DateTimeOffset.FromUnixTimeSeconds(w.resetsAt.Value).LocalDateTime;
            return "(周"+"日一二三四五六"[(int)local.DayOfWeek]+local.ToString("HH:mm",System.Globalization.CultureInfo.InvariantCulture)+")";
        }

        // Measure the actual prefixes as a whole, independently of the layout code.
        static int Column(string row,char marker,Font font)
        {
            int end=row.IndexOf(marker);
            if(end<=0) throw new Exception("Missing tooltip column "+marker);
            return TextRenderer.MeasureText(row.Substring(0,end),font,new Size(2000,100),
                TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine).Width;
        }

        static void CheckTipAlignment(string tip,string duration)
        {
            string[] lines=tip.Split('\n');
            Expect(lines.Length==4 && lines[0]=="ChatGPT Quota" && lines[1]=="" &&
                CompactTip(lines[3]).StartsWith("周额度18%"+duration.Replace(" ","")+"(周"),"native tooltip with "+duration);
            Expect(lines[2].Contains("69%   2h") && lines[3].Contains("18%   3d"),
                   "three ordinary spaces before both countdowns for "+duration);
            using(var font=SystemFonts.StatusFont)
                foreach(char marker in new[]{'%','(',')'}) {
                    int delta=Math.Abs(Column(lines[2],marker,font)-Column(lines[3],marker,font));
                    Expect(delta<=1,"aligned "+marker+" for "+duration+" (difference "+delta+" px)");
                }
        }

        static void CheckTipColumns(DateTimeOffset now)
        {
            var a=new QuotaWindow {windowDurationMins=300};
            var b=new QuotaWindow {windowDurationMins=10080};
            var sample=new Snapshot {Windows=new[]{a,b}};
            int checkedTips=0,maxDelta=0;
            using(var font=SystemFonts.StatusFont)
            foreach (int x in new[]{0,9,69,100})
            foreach (int y in new[]{0,9,18,100})
            foreach (int shortMinutes in new[]{0,5,60,159,299})
            foreach (int weekMinutes in new[]{15,1439,1440,4570,10079}) {
                a.usedPercent=100-x; b.usedPercent=100-y;
                a.resetsAt=now.AddMinutes(shortMinutes).AddSeconds(30).ToUnixTimeSeconds();
                b.resetsAt=now.AddMinutes(weekMinutes).AddSeconds(30).ToUnixTimeSeconds();
                string tip=sample.Tip(now);
                string expected="ChatGPT Quota\n\n5小时 "+x+"%   "+a.Countdown(now)+ResetAt(a)+
                                "\n周额度 "+y+"%   "+b.Countdown(now)+ResetAt(b);
                if (tip.Length>127 || !tip.StartsWith("ChatGPT Quota\n\n") || CompactTip(tip)!=CompactTip(expected))
                    throw new Exception("Missing tooltip fields: "+tip);
                var gaps=System.Text.RegularExpressions.Regex.Matches(tip,@"% {3}");
                if (gaps.Count!=2 || gaps[0].Length!=gaps[1].Length)
                    throw new Exception("Expected equal ordinary spaces before both countdowns: "+tip);
                string[] lines=tip.Split('\n');
                foreach(char marker in "%()")
                    maxDelta=Math.Max(maxDelta,Math.Abs(Column(lines[2],marker,font)-Column(lines[3],marker,font)));
                checkedTips++;
            }
            Expect(checkedTips==400,"native tips keep both percentages, separating spaces, countdowns and local reset times for 400 combinations");
            Expect(maxDelta<=2,"maximum column difference across all cases: "+maxDelta+" px");
            a.usedPercent=31; b.usedPercent=82;
            a.resetsAt=now.AddMinutes(159).ToUnixTimeSeconds();
            b.resetsAt=now.AddDays(3).AddHours(4).ToUnixTimeSeconds();
            using(var icon=new NativeTrayIcon()) {
                icon.Text=sample.Tip(now);
                CheckTipAlignment(icon.Text,"3d 4h");
                string[] lines=icon.Text.Split('\n');
                Expect(icon.Text.Length>63 && lines[2].Contains("2h 39m \u200a(") &&
                       lines[3].Contains("h \u200a("),"dual native tooltip retains the bracket gaps");
                using(var font=SystemFonts.StatusFont) {
                    string unpadded=lines[3].Substring(0,lines[3].IndexOf("3d",StringComparison.Ordinal))+b.ResetTip(now);
                    int spare=Column(lines[2],'(',font)-Column(unpadded,'(',font);
                    int gap=Column("4\u205fh",'h',font)-Column("4h",'h',font);
                    Expect(lines[3].Contains("4\u205fh")==(gap>0 && spare>=gap),
                           "only spend existing alignment padding on the hour gap");
                }
                a.resetsAt=now.AddHours(2).ToUnixTimeSeconds();
                Expect(sample.Tip(now).Contains("3d 4h \u200a("),"no hour gap when the weekly row needs no padding");
                a.resetsAt=now.AddMinutes(159).ToUnixTimeSeconds();
                b.resetsAt=now.AddDays(3).AddHours(17).ToUnixTimeSeconds();
                icon.Text=sample.Tip(now);
                CheckTipAlignment(icon.Text,"3d 17h");
                a.usedPercent=b.usedPercent=0;
                a.resetsAt=now.AddMinutes(299).ToUnixTimeSeconds();
                b.resetsAt=now.AddMinutes(1439).ToUnixTimeSeconds();
                icon.Text=sample.Tip(now);
                Expect(CompactTip(icon.Text)=="ChatGPTQuota\n\n5小时100%4h59m"+ResetAt(a)+"\n周额度100%23h59m"+ResetAt(b),
                       "native control accepts two 100% rows with full times");
                a.resetsAt=b.resetsAt;
                a.windowDurationMins=1500;
                icon.Text=sample.Tip(now);
                string unusual=CompactTip(icon.Text).Replace("(","").Replace(")","");
                Expect(unusual.EndsWith(ResetAt(b).Trim('(',')')) &&
                       unusual.Contains("25小时100%23h59m"+ResetAt(a).Trim('(',')')),
                       "long nonstandard windows keep both reset times");
                a.usedPercent=31; b.usedPercent=82;
                b.resetsAt=now.AddDays(3).AddHours(17).ToUnixTimeSeconds();
                a.windowDurationMins=b.windowDurationMins=Int32.MaxValue;
                icon.Text=sample.Tip(now);
                Expect(icon.Text.Contains("69%") && icon.Text.Contains("18%"),"long native tooltip preserves both percentages");
                icon.Text=new Snapshot {Error=new string('x',128)}.Tip(now);
                Expect(icon.Text=="ChatGPT Quota\n\n暂无法获取额度","long error fits native tooltip");
                icon.Text=new Snapshot {Error="未找到 ChatGPT 桌面版"}.Tip(now);
                Expect(icon.Text=="ChatGPT Quota\n\n未找到 ChatGPT 桌面版","error below title and blank line");
            }
            a.windowDurationMins=300; b.windowDurationMins=10080;
            a.resetsAt=null;
            Expect(CompactTip(sample.Tip(now))=="ChatGPTQuota\n\n5小时69%重置时间未知\n周额度18%3d17h"+ResetAt(b),
                   "missing reset does not hide the other countdown");
            a.resetsAt=now.ToUnixTimeSeconds();
            Expect(PlainTip(sample.Tip(now)).Contains("5小时 69% 等待刷新\n周额度 18% ") &&
                   CompactTip(sample.Tip(now)).EndsWith(ResetAt(b)),"expired window never shows stale reset time");
        }

        static void CheckTraySelection()
        {
            var shortWindow=new QuotaWindow {windowDurationMins=300,usedPercent=31};
            var week=new QuotaWindow {windowDurationMins=10080,usedPercent=82};
            var sample=new Snapshot {Windows=new[]{week,shortWindow}};
            Expect(Snapshot.TrayPeriod(null)==300 && Snapshot.TrayPeriod("10080")==300 &&
                   Snapshot.TrayPeriod(0)==300 && Snapshot.TrayPeriod(10080)==10080,"fixed five-hour default including legacy auto");
            Expect(sample.HasTrayChoice && sample.TrayRemaining(0)==69 && sample.TrayRemaining(300)==69 &&
                   sample.TrayRemaining(10080)==18,"tray follows duration even when the weekly window comes first");
            Expect(sample.TrayRemaining(42)==69 && sample.Tip().Contains("69%") && sample.Tip().Contains("18%"),
                   "invalid preference falls back to five hours, tooltip retains both windows");
            shortWindow.usedPercent=100;
            week.usedPercent=0;
            Expect(sample.TrayRemaining(0)==0 && sample.TrayRemaining(300)==0 && sample.TrayRemaining(10080)==100,
                   "five-hour and weekly choices remain fixed after refresh");
            sample.Windows=new[]{week};
            Expect(!sample.HasTrayChoice && sample.TrayRemaining(300)==100,"weekly only ignores five-hour preference");
            sample.Windows=new[]{shortWindow};
            Expect(!sample.HasTrayChoice && sample.TrayRemaining(10080)==0,"five-hour only ignores weekly preference");
            sample.Windows=new[]{shortWindow,week};
            Expect(sample.HasTrayChoice && sample.TrayRemaining(10080)==100,"preferred window returns with both limits");
            shortWindow.windowDurationMins=60;
            Expect(!sample.HasTrayChoice && sample.TrayRemaining(10080)==0,"other window pairs keep minimum behavior");
            Expect(new Snapshot().TrayRemaining(0)==-1 && new Snapshot {Error="offline"}.TrayRemaining(300)==-1,
                   "missing limits never display fictitious percentages");
        }

        static void CheckUsageFloor()
        {
            const string week=@"{""rateLimitsByLimitId"":{""codex"":{""primary"":{""usedPercent"":100,""windowDurationMins"":10080}}}}";
            string allowedWeek=week.Insert(1,@"""ordinaryUsageAllowed"":true,");
            var usable=Decode(allowedWeek);
            Expect(usable.TrayRemaining(300)==1 && usable.Windows[0].Remaining==1 &&
                   usable.Windows[0].usedPercent==100 && CompactTip(usable.Tip()).Contains("周额度1%"),
                   "weekly quota still usable: show 1% everywhere without changing raw usage");
            foreach(string flag in new[]{"false","null"})
                Expect(Decode(allowedWeek.Replace("true",flag)).Remaining==0,
                       "no minimum for ordinaryUsageAllowed="+flag);
            Expect(Decode(week).Remaining==0,"missing usage permission keeps the previous calculation");

            var pair=Decode(@"{""ordinaryUsageAllowed"":true,""rateLimits"":{
                ""primary"":{""usedPercent"":99.6,""windowDurationMins"":300},
                ""secondary"":{""usedPercent"":98,""windowDurationMins"":10080}}}");
            Expect(pair.TrayRemaining(300)==1 && pair.TrayRemaining(10080)==2 &&
                   CompactTip(pair.Tip()).Contains("5小时1%"),"only raise the near-zero window of a pair");
            var other=Decode(@"{""ordinaryUsageAllowed"":true,""rateLimits"":{
                ""primary"":{""usedPercent"":100,""windowDurationMins"":60},
                ""secondary"":{""usedPercent"":100}}}");
            Expect(other.Windows[0].Remaining==0 && other.Windows[1].Remaining==0,
                   "other and unknown windows have no minimum");
            foreach(int duration in new[]{298,299,301,302,10078,10079,10081,10082}) {
                int expected=duration==299 || duration==301 || duration==10079 || duration==10081 ? 1 : 0;
                Expect(Decode(allowedWeek.Replace("10080",duration.ToString())).Remaining==expected,
                       "one-minute tolerance for plan window "+duration);
            }
        }

        static void CheckPopupPosition()
        {
            var work=new Rectangle(0,0,2560,1380);
            var anchor=new Point(2310,1410);
            var normal=Card.PopupPosition(anchor,new Size(395,261),work);
            var update=Card.PopupPosition(anchor,new Size(395,311),work);
            Expect(normal.X==2113 && normal.X==update.X && normal.Y+261==update.Y+311 &&
                   update.Y+311==work.Bottom-10,"refresh and update preserve the tray center and bottom edge");
            var secondary=new Rectangle(-1920,48,1920,1032);
            Expect(Card.PopupPosition(new Point(-275,21),new Size(316,360),secondary)==new Point(-433,58),
                   "top taskbar on a negative-coordinate monitor");
            Expect(Card.PopupPosition(new Point(2510,1410),new Size(620,250),work)==new Point(1930,1120),
                   "wide release dialog stays on the tray monitor");
            Expect(Card.PopupPosition(new Point(-1918,1040),new Size(395,390),secondary)==new Point(-1912,680),
                   "popup stays inside the left edge of the tray monitor");
            var menu=new Size(156,160);
            Expect(TrayMenu.MainPosition(anchor,menu,work)==new Point(2232,1210) &&
                   TrayMenu.MainPosition(anchor,new Size(156,196),work)==new Point(2232,1174),
                   "tray menus share the icon center and the card's bottom margin");
            Expect(TrayMenu.MainPosition(new Point(-275,21),menu,secondary)==new Point(-353,58),
                   "top tray on the second monitor opens downwards");
            Expect(TrayMenu.MainPosition(new Point(2580,900),menu,work)==new Point(2394,820) &&
                   TrayMenu.MainPosition(new Point(2200,1160),menu,work)==new Point(2122,980),
                   "side taskbar and hidden tray icons keep the menu nearby");
        }

        static void CheckTrayMenu()
        {
            using(var font=new Font("Microsoft YaHei UI",TrayMenu.FontSize))
            using(var menu=new TrayContextMenu()) {
                var style=new TrayMenu();
                style.Apply(menu,font);
                var parent=new ToolStripMenuItem("额度周期");
                var sub=(ToolStripDropDownMenu)parent.DropDown;
                style.Apply(sub,font);
                sub.Items.Add(new ToolStripMenuItem("5小时") {Checked=true});
                sub.Items.Add("周额度");
                menu.Items.Add(parent);
                var startup=new ToolStripMenuItem("开机自启") {Checked=true};
                menu.Items.Add(startup);
                var exit=new ExitMenuItem();
                menu.Items.Add(exit);
                Expect(!menu.ShowCheckMargin && !sub.ShowCheckMargin && !menu.ShowImageMargin && !sub.ShowImageMargin &&
                       !parent.ShowShortcutKeys && !((ToolStripMenuItem)sub.Items[0]).ShowShortcutKeys,
                       "no left gutters or shortcut columns in tray menus");
                Expect(exit.Text=="退出" && exit.VersionText=="v"+Updates.Current.ToString(3) &&
                       exit.VersionFont.SizeInPoints<font.SizeInPoints,"exit has a smaller dynamic version");
                foreach(var list in new ToolStripDropDownMenu[]{menu,sub}) {
                    list.PerformLayout();
                    foreach(ToolStripItem item in list.Items) {
                        var r=item.Bounds;
                        Expect(r.Height==parent.Height && r.Height>=font.Height+8 && r.Width==list.ClientSize.Width &&
                               list.GetItemAt(2,r.Top+1)==item && list.GetItemAt(r.Right-2,r.Bottom-2)==item,
                               "full-width hit target and consistent row height: "+item.Text);
                    }
                    using(var bmp=new Bitmap(list.Width,list.Height))
                    foreach(bool light in new[]{true,false}) {
                        style.SetTheme(light);
                        list.DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));
                    }
                }
                var row=exit.Bounds;
                int inset=TrayMenu.TextWidth("额",font);
                int versionLeft=row.Right-inset-TrayMenu.TextWidth(exit.VersionText,exit.VersionFont);
                int mid=row.Top+row.Height/2;
                Expect(row.Left+exit.ExitWidth<versionLeft && menu.OverVersion(new Point(versionLeft,mid)) &&
                       menu.OverVersion(new Point(row.Right-1,row.Bottom-1)) &&
                       menu.OverVersion(new Point(row.Left+exit.ExitWidth,row.Top)) &&
                       !menu.OverVersion(new Point(row.Left+exit.ExitWidth-1,mid)) &&
                       !menu.OverVersion(new Point(startup.Bounds.Right-5,startup.Bounds.Top+3)),
                       "version and its padding are inert, exit and startup remain active");
                var refresh=new ToolStripMenuItem("刷新间隔");
                var intervals=(ToolStripDropDownMenu)refresh.DropDown;
                style.Apply(intervals,font,compact:true);
                foreach(int m in Card.Choices) intervals.Items.Add(m+(m<10 ? "   " : " ")+"分钟");
                menu.Items.Add(refresh);
                menu.PerformLayout();
                intervals.PerformLayout();
                Expect(String.Join(",",Card.Choices)=="1,2,5,10" && intervals.Items.Count==4 &&
                       Math.Abs(intervals.Font.SizeInPoints-9f)<.01f && intervals.Items[0].Height==parent.Height-1,
                       "four compact refresh choices at 9 pt");
                int widest=Math.Max(sub.GetPreferredSize(Size.Empty).Width,intervals.GetPreferredSize(Size.Empty).Width);
                var work=Rectangle.FromLTRB(menu.Left-800,menu.Top,menu.Right+widest+13,menu.Bottom+400);
                TrayMenu.AlignSubmenus(menu,work);
                Expect(menu.DefaultDropDownDirection==ToolStripDropDownDirection.Left,
                       "all submenus open left when the widest does not fit on the right");
                work.Width++;
                TrayMenu.AlignSubmenus(menu,work);
                Expect(menu.DefaultDropDownDirection==ToolStripDropDownDirection.Right,
                       "all submenus open right when the widest fits");

                // Reproduce WinForms restoring a selection after the item has lost the mouse.
                var update=new CheckMenuItem();
                menu.Items.Add(update);
                menu.PerformLayout();
                foreach(var item in new ToolStripMenuItem[]{update,startup,exit,refresh}) {
                    item.Select();
                    Expect(item.Selected,"menu command selectable: "+item.Text);
                    menu.LeaveRows();
                    Expect(!item.Selected && startup.Checked,"clear stale hover without toggling: "+item.Text);
                }
                var bounds=menu.Bounds;
                var rowBounds=update.Bounds;
                var next=new Version(Updates.Current.Major+1,7,10);
                foreach(var result in new[]{Updates.Current,null,next}) {
                    update.BeginCheck();
                    menu.PerformLayout();
                    Expect(update.Text=="检查中…" && !update.Enabled && menu.Bounds==bounds &&
                           update.Bounds==rowBounds,"keep check row in place while waiting");
                    update.FinishCheck(result);
                    menu.PerformLayout();
                    string expected=result==null ? "检查失败" : result==next ? "新版 v"+next : "已是最新版本";
                    Expect(update.Text==expected && update.CanDownload==(result==next) &&
                           update.Enabled==(result!=Updates.Current) && update.Bounds==rowBounds && menu.Bounds==bounds &&
                           TrayMenu.TextWidth(expected,font)<=update.Width-2*inset,"inline menu result: "+expected);
                    update.ResetCheck();
                }
                update.BeginCheck();
                update.ResetCheck();
                update.FinishCheck(next);
                Expect(update.Enabled && !update.CanDownload && update.Text=="检查更新",
                       "closing the menu discards late results");
            }
        }

        static void CheckChannels()
        {
            var quota=new QuotaWindow { windowDurationMins=10080,usedPercent=50 };
            var snap=new Snapshot {Windows=new[]{quota}};
            int refreshes=0;
            using(var card=new Card(delegate {refreshes++;})) {
                var move=typeof(Card).GetMethod("OnMouseMove",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                Action<int,int,Cursor> cursorAt=(x,y,expected)=>{
                    move.Invoke(card,new object[]{new MouseEventArgs(MouseButtons.None,0,x,y,0)});
                    Expect(card.Cursor==expected,"channel "+(card.Channel+1)+" cursor at "+x+","+y);
                };
                card.Configure(snap,false,true,1);
                Expect(Episode.Saved(4)==4 && Episode.Saved(5)==0 && Episode.Saved(-1)==0 && Episode.Saved(null)==0,
                    "valid channel restored, invalid settings fall back to the first");
                cursorAt(310,171,Cursors.Hand);
                cursorAt(202,317,Cursors.Default);
                cursorAt(277,317,Cursors.Hand);
                cursorAt(202,317,Cursors.Default);
                card.ClickAt(new Point(202,317));
                Expect(card.StillName=="01-extra.jpg","camera changes the group portrait");
                var pair=new Snapshot {Windows=new[]{new QuotaWindow {windowDurationMins=300,usedPercent=50},quota}};
                foreach(float dpi in new[]{1f,1.25f,1.5f,2f})
                foreach(var sample in new[]{snap,pair}) {
                    card.Configure(sample,false,false,dpi);
                    Action<int,int> click=(x,y)=>card.ClickAt(Point.Round(new PointF(x*dpi,y*dpi)));
                    int markerY=sample==snap ? 241 : 342;
                    string layout=" at "+dpi+" with "+sample.Windows.Length+" row(s)";
                    click(216,171);
                    cursorAt((int)(180*dpi),(int)(markerY*dpi),Cursors.Default);
                    click(195,markerY);
                    if(sample==pair) click(180,241);
                    Expect(card.StillName=="02.jpg","only the cake on the last row is active"+layout);
                    click(180,markerY);
                    Expect(card.StillName=="02-extra.jpg","clicking the cake opens the second picture"+layout);

                    click(232,171);
                    cursorAt((int)(32*dpi),(int)(133*dpi),Cursors.Default);
                    click(184,markerY-3);
                    Expect(card.StillName=="03.jpg","the progress bar pan is decorative"+layout);
                    click(27,111);
                    click(43,143);
                    Expect(card.StillName=="03.jpg","clicks beside the handle and bowl are ignored"+layout);
                    click(32,133);
                    Expect(card.StillName=="03-extra.jpg","the illustrated pan opens the third picture"+layout);
                    click(184,markerY-3);
                    Expect(card.StillName=="03-extra.jpg","the egg marker is decorative"+layout);
                    click(32,133);
                    click(125,95);
                    Expect(card.StillName=="03-extra.jpg","the old pan position and paw are inactive"+layout);
                    click(170,84);
                    Expect(card.StillName=="03.jpg","the moved pan resets the third picture"+layout);
                    click(39,111);
                    Expect(card.StillName=="03-extra.jpg","clicking the pan handle also works"+layout);
                    click(134,92);
                    Expect(card.StillName=="03.jpg","the moved handle also resets the picture"+layout);
                }
                card.Configure(snap,false,false,1);
                card.ClickAt(new Point(310,171));
                quota.usedPercent=100;
                card.Configure(snap,false,false,1);
                cursorAt(30,241,Cursors.Default);
                card.ClickAt(new Point(30,241));
                Expect(card.StillName=="04.jpg","neither 0% nor a click reveals the fourth picture");
                card.Tune(4);
                cursorAt(247,86,Cursors.Default);
                card.ClickAt(new Point(100,36));
                Expect(card.StillName=="05.jpg","unlit attic does not skip the first step");
                card.ClickAt(new Point(247,86));
                Expect(card.StillName=="05-lit.jpg","castle lights turn on");
                cursorAt(100,36,Cursors.Default);
                card.ClickAt(new Point(100,36));
                Expect(card.StillName=="05-extra.jpg","lit attic opens final picture");
                card.ClickAt(new Point(28,171));
                Expect(card.StillName=="05.jpg","television resets the current channel");
                card.ClickAt(new Point(310,171));
                Expect(card.Channel==0 && refreshes==0 && quota.Remaining==0,
                    "channel navigation wraps without changing quota or refreshing");
            }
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
            const string prefix="https://github.com/PatrickStarVv/ChatGPT-Quota/releases/tag/v";
            const string url=prefix+"1.10.0";
            var latest=new Version(1,10,0);
            Expect(Updates.Page=="https://github.com/PatrickStarVv/ChatGPT-Quota/releases/latest" &&
                   Updates.ParseVersion("1.10.0")==latest && Updates.ParseVersion("1.9.9")<latest,
                   "fixed release page and numeric cached versions");
            foreach(int status in new[]{301,302,303,307,308})
                Expect(Updates.ParseRedirect(status,url)==latest,"release redirect "+status);
            foreach(int status in new[]{200,300,304,305,400,502})
                Expect(Updates.ParseRedirect(status,url)==null,"reject non-redirect "+status);
            foreach(string location in new[]{null,"",url.Substring(18),url.Replace("https:","http:"),
                url.Replace("github.com","github.com.example"),url.Replace("github.com","github.com:443"),
                url.Replace("github.com","github.com@other.example"),url.Replace("PatrickStarVv","someone"),
                url.Replace("ChatGPT-Quota","CodexQuota"),url.Replace("releases/","a/../releases/"),
                url.Replace("tag/","tag%2f"),url.Replace("/v","/"),url.Replace("/v","/V"),
                url+"?q=a",url+"#tag",url+"/",url+"\r\n",url+","+url})
                Expect(Updates.ParseRedirect(302,location)==null,"reject noncanonical release location");
            foreach(string tag in new[]{"","1.2","1.2.3.4","01.2.3","v1.2.3","1.2.3-rc1","1.2.3+meta",
                "1.+2.3","1.2.-3","1.2.3 ","1.2.2147483648"})
                Expect(Updates.ParseRedirect(302,prefix+tag)==null,"reject invalid release tag "+tag);
            Expect(!Updates.ShouldNotify(null,null) && !Updates.ShouldNotify("1.7.3","1.7.3") &&
                   Updates.ShouldNotify("1.7.3",null) && Updates.ShouldNotify("1.7.4","1.7.3"),
                   "only the ignored version suppresses the dot");

            const long last=1700000000, due=last+86400;
            Expect(Updates.Automatic(0,0,last)==UpdateCheck.Scheduled &&
                   Updates.Automatic(last,0,last-1)==UpdateCheck.Scheduled &&
                   Updates.Automatic(last,0,due-1)==UpdateCheck.None &&
                   Updates.Automatic(last,0,due)==UpdateCheck.Scheduled &&
                   Updates.Automatic(last,0,due+1)==UpdateCheck.Scheduled,
                   "first launch, clock rollback, daily check and overdue restart");
            long retry=Updates.NextRetry(UpdateCheck.Scheduled,false,last+5,0);
            Expect(retry==last+1805 && Updates.Automatic(last,retry,retry-1)==UpdateCheck.None &&
                   Updates.Automatic(last,retry,retry)==UpdateCheck.Retry &&
                   Updates.Automatic(last,retry,retry+1)==UpdateCheck.Retry,
                   "one retry 30 minutes after failure, including across restart");
            Expect(Updates.UntilAutomatic(last,retry,DateTimeOffset.FromUnixTimeSeconds(retry-2).AddMilliseconds(350))
                   ==TimeSpan.FromMilliseconds(1650) &&
                   Updates.UntilAutomatic(last,0,DateTimeOffset.FromUnixTimeSeconds(last))==TimeSpan.FromHours(24),
                   "existing timer wakes for the earlier automatic check");
            Expect(Updates.NextRetry(UpdateCheck.Scheduled,true,last,0)==0 &&
                   Updates.NextRetry(UpdateCheck.Retry,false,retry+2,0)==0 &&
                   Updates.NextRetry(UpdateCheck.Retry,true,retry+2,0)==0 &&
                   Updates.Automatic(last,retry,due)==UpdateCheck.Scheduled,
                   "retry never repeats or delays the next daily cycle");
            Expect(Updates.NextRetry(UpdateCheck.Manual,true,last,retry)==retry &&
                   Updates.NextRetry(UpdateCheck.Manual,false,last,retry)==retry &&
                   Updates.NextRetry(UpdateCheck.Manual,false,last,0)==0,
                   "manual checks neither cancel nor schedule an automatic retry");
        }

        static void CheckStaleQuota()
        {
            var old=new Snapshot { Windows=new[]{
                new QuotaWindow { usedPercent=27, windowDurationMins=300 },
                new QuotaWindow { usedPercent=8, windowDurationMins=10080 }
            }};
            var period=TimeSpan.FromMinutes(5);
            var now=old.Time+period;
            var network=Query.RpcFailure(new JavaScriptSerializer().DeserializeObject(@"{""message"":""error sending request for url""}"));
            var cached=Snapshot.AfterQuery(old,network,now,period);
            Expect(!old.Stale && cached.Stale && cached.Time==old.Time && cached.StaleUntil==now+period &&
                   cached.TrayRemaining(300)==73 && cached.TrayRemaining(10080)==92,"retain both windows and original time once");
            Expect(cached.Tip(now).Contains("刷新失败") && cached.Tip(now).Length<=Snapshot.TipLimit &&
                   cached.NextTick(now,TimeSpan.FromMinutes(30))==period,"stale tip and expiry survive interval change");
            Expect(Snapshot.AfterQuery(null,network,now,period)==network &&
                   Snapshot.AfterQuery(cached,network,now,period)==network &&
                   Snapshot.AfterQuery(old,network,now+period,period)==network,"no initial, repeated or over-age fallback");
            var auth=Query.RpcFailure(new JavaScriptSerializer().DeserializeObject(@"{""message"":""account authentication required""}"));
            var loginTimeout=Query.RpcFailure(new JavaScriptSerializer().DeserializeObject(@"{""message"":""authentication timed out""}"));
            Expect(!loginTimeout.TemporaryFailure && !Query.RpcFailure(null).TemporaryFailure,
                   "ambiguous errors and login timeouts do not reuse quota");
            Expect(Snapshot.AfterQuery(old,auth,now,period)==auth &&
                   Snapshot.AfterQuery(cached,old,now,period)==old,"no old numbers after login error, success clears stale state");
            old.Windows[0].resetsAt=now.AddSeconds(-1).ToUnixTimeSeconds();
            Expect(Snapshot.AfterQuery(old,network,now,period)==network,"reset during query prevents fallback");
            old.Windows[0].resetsAt=old.Time.AddSeconds(-1).ToUnixTimeSeconds();
            Expect(Snapshot.AfterQuery(old,network,now,period)==network,"already expired response never reused");
            foreach(bool light in new[]{false,true})
            using(var icon=Art.Tile(73,20,light,true,Art.Level(-1,light))) {
                bool gray=false;
                for(int y=4;y<20;y++) for(int x=0;x<20;x++)
                    if(icon.GetPixel(x,y).ToArgb()==Art.Level(-1,light).ToArgb()) gray=true;
                Expect(gray && icon.GetPixel(18,1).R>icon.GetPixel(18,1).G,"stale digits keep red update dot, light="+light);
            }
        }

        static void CheckDot(int n,int size,bool light)
        {
            using(var plain=Art.Tile(n,size,light))
            using(var marked=Art.Tile(n,size,light,true)) {
                int diameter=(int)Math.Round(size*.15,MidpointRounding.AwayFromZero);
                var tight=TrayBackground.Strip(new Rectangle(0,0,size,size),size);
                var padded=TrayBackground.Strip(new Rectangle(-2*size,0,2*size,3*size),size);
                if(tight.Size!=new Size(9,1) || padded.Size!=new Size(1,9) ||
                   padded.Left<-2*size || padded.Right>-size-size/2 || padded.Top<size || padded.Bottom>2*size)
                    throw new Exception("Sample strip left the icon slot or overlaps the digits");
                for(int x=tight.Left;x<tight.Right;x++)
                    if(plain.GetPixel(x,tight.Top).A!=0 || marked.GetPixel(x,tight.Top).A!=0)
                        throw new Exception("Sample strip touches digits or dot at "+size+" px for "+n);
                int ink=0, normalTop=size, markedTop=size;
                for(int y=0;y<size;y++) for(int x=0;x<size;x++) {
                    if(plain.GetPixel(x,y).A!=0) normalTop=Math.Min(normalTop,y);
                    var pixel=marked.GetPixel(x,y);
                    if(pixel.A==0) continue;
                    if(y<diameter) {
                        if(x<size-diameter || pixel.R<=pixel.G || pixel.R<=pixel.B)
                            throw new Exception("Dot outside top-right corner");
                        ink+=pixel.A;
                    } else markedTop=Math.Min(markedTop,y);
                }
                if(ink<diameter*diameter*100 || markedTop<=diameter || markedTop>=size)
                    throw new Exception("Missing or overlapping update dot: "+n+" at "+size);
                int offset=markedTop-normalTop;
                for(int y=normalTop;y<size;y++) for(int x=0;x<size;x++) {
                    int actual=y+offset<size ? marked.GetPixel(x,y+offset).ToArgb() : 0;
                    if(plain.GetPixel(x,y).ToArgb()!=actual) throw new Exception("Dot changed digit pixels");
                }
            }
        }

        static void CheckSampleSchedule()
        {
            var day=new DateTime(2026,12,31);
            var morning=day.AddHours(11);
            var evening=day.AddHours(19);
            Expect(TrayBackground.NextSample(day)==morning &&
                   TrayBackground.NextSample(morning.AddTicks(-1))==morning &&
                   TrayBackground.NextSample(morning)==evening &&
                   TrayBackground.NextSample(evening.AddTicks(-1))==evening,
                   "local fallback slots at 11 and 19, strictly after the last sample");
            Expect(TrayBackground.NextSample(evening)==new DateTime(2027,1,1,11,0,0) &&
                   TrayBackground.NextSample(day.AddDays(3).AddHours(15))==evening.AddDays(3),
                   "next local slot after midnight or missed days");
            foreach(int minutes in Card.Choices) {
                var next=TrayBackground.NextSample(day);
                int count=0;
                for(var t=day.AddSeconds(17);t<day.AddDays(1);t=t.AddMinutes(minutes)) {
                    if(t<next) continue;
                    count++;
                    next=TrayBackground.NextSample(t);
                }
                Expect(count==2 && next==morning.AddDays(1),
                       "two fallback slots with a "+minutes+" minute refresh interval");
            }
        }

        static void CheckBackground()
        {
            CheckSampleSchedule();
            bool onTaskbar;
            Expect(TrayBackground.Read(Rectangle.Empty,20,out onTaskbar)<0 && !onTaskbar &&
                   TrayBackground.Strip(new Rectangle(0,0,300,300),20).IsEmpty,
                   "hidden and invalid icon bounds skip sampling");
            using(var hidden=new NativeTrayIcon()) Expect(hidden.Bounds().IsEmpty,"unregistered tray cannot sample the desktop");
            var bands=(TrayPalette[])Enum.GetValues(typeof(TrayPalette));
            var colors=new System.Collections.Generic.HashSet<int>();
            int[] levels={91,35,18,-1};
            var examples=new[]{0x1E222C,0x5A5B51,0x767676,0x929292,0xECEFF3};
            for(int i=0;i<examples.Length;i++) {
                double value=TrayBackground.Luminance(Color.FromArgb(examples[i]));
                var band=TrayBackground.Choose(value);
                if(band!=bands[i]) throw new Exception("Wrong tray palette for "+examples[i].ToString("X6"));
                var distinct=new System.Collections.Generic.HashSet<int>();
                foreach(int n in levels) {
                    var ink=TrayBackground.Ink(n,band);
                    if(ink.A!=255 || !distinct.Add(ink.ToArgb())) throw new Exception("Indistinct ink in "+band);
                    colors.Add(ink.ToArgb());
                }
                // Include the actual dot ink, independent of antialiasing coverage.
                using(var tile=Art.Tile(91,32,band>=TrayPalette.LightGray,true))
                    colors.Add(tile.GetPixel(29,2).ToArgb());
                for(int n=0;n<=100;n++)
                    if(TrayBackground.Ink(n,band)!=TrayBackground.Ink(n>=50?91:n>=20?35:18,band))
                        throw new Exception("Wrong quota range in "+band);
            }
            Expect(bands.Length==5 && colors.Count==20,"five distinct palettes, 20 colors including stale and dots");
            int[] previous={0x9AE3C2,0xEED287,0xFBC8CC};
            for(int i=0;i<3;i++) {
                double ratio=TrayBackground.Luminance(TrayBackground.Ink(levels[i],TrayPalette.MediumGray)) /
                    TrayBackground.Luminance(Color.FromArgb(previous[i]));
                Expect(ratio>=.95 && ratio<=.97,"medium gray luminance reduced by 3–5% for "+levels[i]);
            }
            double[] boundaries={.05,.14,.189,.8};
            for(int i=0;i<boundaries.Length;i++) {
                double b=boundaries[i];
                Expect(TrayBackground.Choose(b-.001)==bands[i] && TrayBackground.Choose(b)==bands[i+1] &&
                       TrayBackground.Choose(b+.002,bands[i])==bands[i] &&
                       TrayBackground.Choose(b-.002,bands[i+1])==bands[i+1],"stable transition at "+b);
            }
            var slot=new Rectangle(-48,20,48,72);
            var side=TrayBackground.Strip(slot,24);
            Expect(side==new Rectangle(-38,51,1,9) && slot.Contains(side),
                   "padded taskbar samples nine pixels beside the 24 px icon, including on a left monitor");
            using(var row=new Bitmap(9,1))
            using(var column=new Bitmap(1,9)) {
                var olive=Color.FromArgb(90,91,81);
                for(int x=0;x<9;x++) {
                    var pixel=x<2 ? Color.Black : x>=7 ? Color.White : olive;
                    row.SetPixel(x,0,pixel);
                    column.SetPixel(0,x,pixel);
                }
                double bg=TrayBackground.Median(row);
                TrayPalette band=TrayBackground.Choose(bg,TrayPalette.Light);
                Expect(Math.Abs(bg-.1025)<.0001 && band==TrayPalette.DarkGray &&
                       TrayBackground.Median(column)==bg,"both sample directions tolerate four outliers");
                Color high=TrayBackground.Ink(91,band), mid=TrayBackground.Ink(35,band);
                Color low=TrayBackground.Ink(18,band), stale=TrayBackground.Ink(-1,band);
                Expect(high.G>high.B && high.B>high.R && mid.R>mid.G && mid.G>mid.B &&
                       low.R>low.G && low.G>low.B && stale!=high && stale!=low && stale!=mid,
                       "green, amber, red and stale remain distinct on reported taskbar");
                Expect((high.ToArgb()&0xffffff)==0x89DEB9 && (mid.ToArgb()&0xffffff)==0xEBCF84 &&
                       (low.ToArgb()&0xffffff)==0xF6B2A9,"muted olive palette");
                for(int g=86;g<=106;g++) {
                    double shade=TrayBackground.Luminance(Color.FromArgb(g-1,g,g-10));
                    if(TrayBackground.Choose(shade,band)!=band)
                        throw new Exception("Texture changed the mint shade at green="+g);
                }
                int masks=0;
                foreach(int size in new[]{16,20,24,28,32})
                foreach(int n in new[]{91,100})
                foreach(bool dot in new[]{false,true})
                using(var adapted=Art.Tile(n,size,false,dot,high))
                using(var original=Art.Tile(n,size,false,dot)) {
                    bool found=false;
                    for(int y=0;y<size;y++) for(int x=0;x<size;x++) {
                        Color before=original.GetPixel(x,y), after=adapted.GetPixel(x,y);
                        if(before.A!=after.A || (before.R>before.G && before!=after))
                            throw new Exception("Mask or dot changed");
                        found|=after==high;
                    }
                    if(found) masks++;
                }
                Expect(masks==20,"adaptive color preserves 91 and 100 glyphs and dots at all five scales");
            }
            double lowest=Double.MaxValue;
            for(int i=0;i<=10000;i++) {
                double bg=i/10000.0;
                foreach(var prior in bands)
                foreach(int level in levels) {
                    var band=TrayBackground.Choose(bg,prior);
                    double ink=TrayBackground.Luminance(TrayBackground.Ink(level,band));
                    double contrast=(Math.Max(ink,bg)+.05)/(Math.Min(ink,bg)+.05);
                    lowest=Math.Min(lowest,contrast);
                    if(contrast<3 && (bg<.176 || bg>=.193 || level<0))
                        throw new Exception("Low contrast outside the gray transition at "+bg+" for "+level);
                }
            }
            Expect(lowest>=2.79,"contrast across 10001 backgrounds and all previous palettes, minimum "+lowest.ToString("F3"));
        }

        static void CheckTray(string dir)
        {
            CheckBackground();
            Expect(Art.Level(35,true)==Color.FromArgb(179,119,0) && Art.Level(35,false)==Color.FromArgb(255,202,100) &&
                   Art.Level(19,true)==Color.FromArgb(176,29,32) && Art.Level(50,true)==Color.FromArgb(23,101,78) &&
                   Art.Level(19,false)==Color.FromArgb(255,133,127) && Art.Level(50,false)==Color.FromArgb(122,214,178),
                   "standard tray colors unchanged");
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
            foreach (int n in new[]{24,44,74,84,94,93})
            using (var tile=Art.Tile(n,20)) {
                int top=20, bottom=-1;
                for (int y=0;y<20;y++) for (int x=0;x<20;x++) {
                    if (tile.GetPixel(x,y).A<12) continue;
                    top=Math.Min(top,y); bottom=Math.Max(bottom,y);
                }
                Expect(top==3 && bottom==17,n+" stays on the same 15 pixel rows at 125%");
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
                    CheckDot(n,size,light);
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
                using(var icon=Art.TrayIcon(100,light,size,true))
                using(var bmp=new Bitmap(size,size))
                using(var g=Graphics.FromImage(bmp)) {
                    g.Clear(Color.Black);
                    g.DrawIconUnstretched(icon,new Rectangle(0,0,size,size));
                    var dot=bmp.GetPixel(size-2,1);
                    Expect(dot.R>dot.G && dot.R>dot.B,"red dot in ICO and unchanged digits 0-100 at "+size+" px, light="+light);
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
            CheckTraySelection();
            CheckUsageFloor();
            CheckPopupPosition();
            CheckTrayMenu();
            CheckChannels();
            CheckCancellation();
            CheckUpdates();
            CheckStaleQuota();
            var plans=new[]{"free","go","plus","prolite","pro","promax","business","enterprise"};
            var labels=new[]{"Free","Go","Plus","Pro 100","Pro 200","Pro 500","Business","Enterprise"};
            for(int i=0;i<plans.Length;i++)
                Expect(Snapshot.PlanName(plans[i])==labels[i],"plan label "+labels[i]);
            Expect(Snapshot.PlanName("unknown")=="" && Snapshot.PlanName(null)=="","unknown plan is not guessed");
            var single=Decode(@"{""rateLimitsByLimitId"":{""codex"":{""planType"":""pro"",""primary"":{""usedPercent"":4,""windowDurationMins"":10080,""resetsAt"":1797654480},""secondary"":null}},""rateLimits"":{""primary"":{""usedPercent"":25}}}");
            var pair=Decode(@"{""rateLimits"":{""primary"":{""usedPercent"":82,""windowDurationMins"":300,""resetsAt"":1797222900},""secondary"":{""usedPercent"":93,""windowDurationMins"":10080,""resetsAt"":1797654480}}}");
            Expect(single.Remaining==96 && single.Windows.Length==1 && single.Windows[0].Label=="周额度","prefer codex bucket, weekly only");
            Expect(single.Windows[0].Reset.Value.UtcDateTime==new DateTime(2026,12,19,4,28,0,DateTimeKind.Utc),"reset seconds to local time");
            Expect(pair.Remaining==7 && pair.Windows.Length==2 && pair.Tip().Length<=127,"legacy pair, minimum and tooltip");
            Expect(pair.Windows[0].Label=="5小时" && pair.Windows[1].Label=="周额度" &&
                   PlainTip(pair.Tip()).Contains("5小时 18%") && PlainTip(pair.Tip()).Contains("周额度 7%"),"short labels in the dual window view");
            var fiveHours=new Snapshot {Windows=new[]{pair.Windows[0]}};
            Expect(fiveHours.Tip(pair.Windows[0].Reset.Value.AddMinutes(-159))==
                   "ChatGPT Quota\n\n5小时 18%   2h 39m \u200a("+pair.Windows[0].ResetLabel+")","five-hour tooltip");
            Expect(new QuotaWindow{windowDurationMins=1440}.Label=="1天" &&
                   new QuotaWindow{windowDurationMins=4320}.Label=="3天","other whole days use the actual duration");
            Expect(new QuotaWindow{windowDurationMins=30}.Label=="30分钟" &&
                   new QuotaWindow().Label=="本期额度","short and unknown window labels");
            var target=new DateTimeOffset(new DateTime(2026,12,19,12,28,0,DateTimeKind.Local));
            CheckTipColumns(target);
            var weekly=new QuotaWindow {usedPercent=1,windowDurationMins=10080,resetsAt=target.ToUnixTimeSeconds()};
            Expect(weekly.ResetTip(target.AddDays(-5).AddHours(-6))=="5d 6h \u200a(周六 12:28)","local weekday and clock after countdown");
            var midnight=new QuotaWindow {resetsAt=new DateTimeOffset(target.Date.AddDays(1)).ToUnixTimeSeconds()};
            Expect(midnight.ResetLabel=="周日 00:00","Sunday midnight in local time");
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
            Expect(demo.Tip(target.AddDays(-2))=="ChatGPT Quota\n\n周额度 99%   2d 0h \u200a(周六 12:28)","single weekly tooltip keeps hours together");
            Expect(demo.Tip(target.AddHours(-36)).EndsWith("%   1d 12h \u200a(周六 12:28)"),"tooltip changes without requery");
            var screenshotTime=target.AddDays(-5).AddMinutes(-36);
            Expect(demo.Tip(screenshotTime).EndsWith("%   5d 0h \u200a(周六 12:28)"),"zero hours retained without minutes in tooltip");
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
            Expect(tip.Length<=127 && CompactTip(tip)=="ChatGPTQuota\n\n5小时100%4h(周一12:28)\n周额度99%5d4h(周六12:28)","both countdowns fit Windows tooltip");
            shortWindow.resetsAt=screenshotTime.AddMinutes(45).ToUnixTimeSeconds();
            Expect(CompactTip(both.Tip(screenshotTime)).Contains("5d0h") && both.Tip(screenshotTime).Contains("45m"),"compact tooltip preserves zero hours");
            shortWindow.windowDurationMins=10001;
            shortWindow.resetsAt=screenshotTime.AddHours(23).AddMinutes(58).ToUnixTimeSeconds();
            tip=both.Tip(screenshotTime);
            Expect(tip.Length<=127 && CompactTip(tip).Contains("23h58m") && CompactTip(tip).Contains("5d0h"),"long labels keep both countdowns");
            Expect(Decode(@"{""rateLimits"":{""primary"":{""usedPercent"":null}}}").Error!=null,"unknown usage");
            Expect(Decode(@"{""rateLimitsByLimitId"":{""other"":{""primary"":{""usedPercent"":35}}}}").Error!=null,"unrelated bucket");
            Expect(new QuotaWindow{usedPercent=107}.Remaining==0 && new QuotaWindow{usedPercent=-5}.Remaining==100,"clamp");
            var reset=Decode(@"{""rateLimits"":{""primary"":{""usedPercent"":0}}}");
            reset.Windows[0].resetsAt=DateTimeOffset.Now.AddSeconds(60).ToUnixTimeSeconds();
            Expect(!reset.Expired(DateTime.Now) && reset.Expired(DateTime.Now.AddSeconds(65)),"refresh on reset");
            foreach(int saved in new[]{1,2,5,10,15,30})
                using(var savedPanel=new Card(delegate {},saved))
                    Expect(savedPanel.Minutes==(saved>10 ? 5 : saved),"saved refresh interval "+saved);
            using(var panel=new Card(delegate {})) {
                IntPtr original=panel.Handle;
                panel.Close();
                Expect(!panel.IsDisposed && !panel.Visible && panel.Handle==original,
                       "user close preserves the panel handle for callbacks and reopening");
            }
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
                    Expect(panel.Minutes==10,"ignore invalid interval at "+dpi);
                    panel.ClickAt(new Point((int)(250*dpi),footer));
                    Expect(clicked==1,"all intervals and manual refresh at "+dpi);
                    int updates=0,ignores=0;
                    panel.UpdateClicked+=delegate { updates++; };
                    panel.IgnoreClicked+=delegate { ignores++; };
                    foreach (var snap in new[]{single,pair,new Snapshot{Error="offline"}}) {
                        panel.Configure(snap,false,true,dpi);
                        int height=panel.Height;
                        panel.UpdateVersion="1.10.0";
                        panel.Configure(snap,false,snap!=pair,dpi);
                        int before=updates;
                        var link=new Point((int)(250*dpi),panel.Height-(int)(80*dpi));
                        panel.ClickAt(new Point((int)(60*dpi),link.Y));
                        panel.ClickAt(new Point((int)(204*dpi),link.Y));
                        if(updates!=before || ignores!=before) throw new Exception("version text or gap activated a link");
                        panel.ClickAt(new Point((int)(157*dpi),link.Y));
                        if(ignores!=before+1 || updates!=before) throw new Exception("ignore and download targets overlap");
                        panel.ClickAt(link);
                        panel.ClickAt(new Point((int)(146*dpi),panel.Height-(int)(26*dpi)));
                        if (updates!=before+1 || panel.Height!=height+40*dpi) throw new Exception("update link or menu dismissal");
                        panel.UpdateVersion=null;
                        panel.Configure(snap,false,true,dpi);
                        panel.ClickAt(new Point((int)(157*dpi),link.Y));
                        if (panel.Height!=height || updates!=before+1 || ignores!=before+1 || clicked!=1) throw new Exception("hidden update link");
                    }
                    Expect(updates==3 && ignores==3,"ignore and download on weekly, dual and error panels at "+dpi);
                    panel.UpdateVersion="1.10.0";
                    panel.Configure(single,false,true,dpi);
                    var keyDown=typeof(Control).GetMethod("OnKeyDown",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
                    foreach(var modifier in new[]{Keys.Control,Keys.Alt,Keys.Shift,Keys.Control|Keys.Shift})
                    foreach(var key in new[]{Keys.F5,Keys.Enter,Keys.U,Keys.I})
                        keyDown.Invoke(panel,new object[]{new KeyEventArgs(modifier|key)});
                    Expect(clicked==1 && ignores==3 && updates==3,"modified keys do not trigger actions at "+dpi);
                    foreach(var key in new[]{Keys.F5,Keys.Enter,Keys.U,Keys.I})
                        keyDown.Invoke(panel,new object[]{new KeyEventArgs(key)});
                    Expect(clicked==3 && ignores==4 && updates==4,"plain panel keys still work at "+dpi);
                    Expect(panel.AccessibleDescription.Contains("前往下载") && panel.AccessibleDescription.Contains("忽略此版本"),
                           "release action labels at "+dpi);
                    if (dpi==1.25f) {
                        using(var preview=new Bitmap(panel.Width,panel.Height)) {
                            panel.DrawToBitmap(preview,panel.ClientRectangle);
                            preview.Save(Path.Combine(Path.GetDirectoryName(args[0]),"update-banner.png"),ImageFormat.Png);
                        }
                    }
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
            using(var img=new Bitmap(960,686))
            using(var g=Graphics.FromImage(img))
            using(var card=new Card(delegate {})) {
                g.Clear(Color.FromArgb(215,219,225));
                using (var dark=new SolidBrush(Color.FromArgb(29,33,43)))
                    g.FillRectangle(dark,0,576,img.Width,45);
                g.FillRectangle(Brushes.WhiteSmoke,0,621,img.Width,65);
                int x=20;
                foreach(int n in new [] {-1,0,7,10,25,36,48,59,62,75,83,95,99,100}) {
                    using(var icon=Art.TrayIcon(n,false,20))
                    using(var big=Art.TrayIcon(n,true,32)) {
                        g.DrawIconUnstretched(icon,new Rectangle(x+6,589,20,20));
                        g.DrawIconUnstretched(big,new Rectangle(x,633,32,32));
                    }
                    x+=67;
                }
                x=20;
                foreach(var snap in new[]{single,pair}) {
                    card.Configure(snap,false,snap==pair,1.25f);
                    card.CreateControl();
                    using(var bmp=new Bitmap(card.Width,card.Height)) {
                        card.DrawToBitmap(bmp,card.ClientRectangle);
                        g.DrawImageUnscaled(bmp,x,568-card.Height);
                    }
                    x+=470;
                }
                img.Save(args[0],ImageFormat.Png);
            }
            return 0;
        }
    }
}
