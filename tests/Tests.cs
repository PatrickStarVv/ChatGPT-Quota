using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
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
            using(var menu=new ContextMenuStrip()) {
                var style=new TrayMenu();
                style.Apply(menu,font);
                var parent=new ToolStripMenuItem("额度周期");
                var sub=(ToolStripDropDownMenu)parent.DropDown;
                style.Apply(sub,font);
                sub.Items.Add(new ToolStripMenuItem("5小时") {Checked=true});
                sub.Items.Add("周额度");
                menu.Items.Add(parent);
                menu.Items.Add("退出小组件");
                Expect(!parent.ShowShortcutKeys && ((ToolStripMenuItem)sub.Items[0]).ShowShortcutKeys,
                       "only the main menu drops the unused shortcut column");
                foreach(var list in new ToolStripDropDownMenu[]{menu,sub}) {
                    list.PerformLayout();
                    foreach(ToolStripItem item in list.Items) {
                        var r=item.Bounds;
                        Expect(r.Height>=font.Height+8 && list.GetItemAt(r.Width/2,r.Top+1)==item &&
                               list.GetItemAt(r.Width/2,r.Bottom-2)==item,"full menu row is clickable: "+item.Text);
                    }
                    using(var bmp=new Bitmap(list.Width,list.Height))
                    foreach(bool light in new[]{true,false}) {
                        style.SetTheme(light);
                        list.DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));
                    }
                }
                var wide=new ToolStripMenuItem("刷新间隔");
                style.Apply((ToolStripDropDownMenu)wide.DropDown,font);
                wide.DropDownItems.Add("30 分钟");
                menu.Items.Add(wide);
                menu.PerformLayout();
                int narrowWidth=sub.GetPreferredSize(Size.Empty).Width;
                int wideWidth=wide.DropDown.GetPreferredSize(Size.Empty).Width;
                var work=Rectangle.FromLTRB(menu.Left-800,menu.Top,menu.Right+narrowWidth+4,menu.Bottom+400);
                TrayMenu.AlignSubmenus(menu,work);
                Expect(wideWidth>narrowWidth && menu.DefaultDropDownDirection==ToolStripDropDownDirection.Left,
                       "all submenus open left when only the narrow one fits on the right");
                work.Width+=wideWidth;
                TrayMenu.AlignSubmenus(menu,work);
                Expect(menu.DefaultDropDownDirection==ToolStripDropDownDirection.Right,
                       "all submenus open right when the widest fits");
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
            var latest=new Version(1,10,0);
            Expect(Updates.ParseTag("v1.10.0")==latest && Updates.ParseTag("1.9.9")==new Version(1,9,9)
                   && latest>Updates.ParseTag("1.9.9"),"numeric version ordering with and without v");
            Expect(Updates.ParseTag(null)==null && Updates.ParseTag("1.2")==null &&
                   Updates.ParseTag("v1.2.3.4")==null && Updates.ParseTag("v1.2.3-rc1")==null,"reject invalid version tags");
            const string release=@"{""tag_name"":""v1.10.0"",""draft"":false,""prerelease"":false}";
            Expect(Updates.ParseRelease(release)==latest,"stable GitHub release");
            string notes;
            string signed=Fixture(new string('a',512),3).Replace("notes","- **第一条**\\n- 第二条");
            Expect(Updates.ParseRelease(signed,out notes)==new Version(1,6,0) && notes=="• 第一条\r\n• 第二条",
                   "visible plain text only, no signature or Markdown");
            Expect(ReleaseNotes.FromCache("1.6.0","1.6.0\n"+notes)==notes &&
                   ReleaseNotes.FromCache("1.6.1","1.6.0\n"+notes)=="","ignore stale notes after version changes");
            Expect(Updates.ParseRelease(signed.Replace("false","true"),out notes)==null && notes=="" &&
                   Updates.ParseRelease(release,out notes)==latest && notes=="","ignore draft or absent notes");
            Expect(ReleaseNotes.Embedded().Length>0 && ReleaseNotes.Format(new string('x',9000)).Length<=8001,
                   "offline changelog present and remote text bounded");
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

        static void Reject<T>(Action action,string label) where T:Exception
        {
            try {action();}
            catch(T) {Expect(true,label);return;}
            throw new Exception("Unexpected success: "+label);
        }

        static string Fixture(string signature,int size)
        {
            return new JavaScriptSerializer().Serialize(new {
                tag_name="v1.6.0", draft=false, prerelease=false,
                body="notes\n\n<!-- ChatGPTQuota-RSA-v1 "+signature+" -->",
                assets=new[]{new { id=123L, state="uploaded", size=size,
                    name="ChatGPT-Quota-Setup-v1.6.0.exe", browser_download_url="https://example.org/ignore" }}
            });
        }
        static void CheckSecurity()
        {
            string path=Path.Combine(Path.GetTempPath(),"Quota Test","ChatGPT-Quota-Setup.exe");
            var start=UpdatePackage.InstallerStartInfo(path);
            Expect(start.FileName==path && start.WorkingDirectory==Path.GetDirectoryName(path) &&
                   start.UseShellExecute && start.Verb=="open" && start.ErrorDialog && start.Arguments=="",
                   "Windows installer prompts enabled for the verified path");
            using(var card=new Card(delegate{})) {
                card.UpdateVersion="1.10.0";
                card.SetUpdateStep(UpdateStep.NotStarted);
                Expect(card.AccessibleDescription.Contains("安装程序未启动") && card.AccessibleDescription.Contains("重试启动"),
                       "launch failure offers explicit retry instead of another download");
            }
            var v=new Version(1,6,0);
            using(var key=new RSACng(3072))
            using(var input=new MemoryStream(new byte[]{1,2,3})) {
                var pub=key.ExportParameters(false).Modulus;
                var sig=key.SignData(UpdatePackage.Message(input,v),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
                Expect(UpdatePackage.Verify(input,v,sig,pub),"signed bytes accepted");
                Expect(!UpdatePackage.Verify(input,new Version(1,6,1),sig,pub),"reject relabeled package");
                input.Position=1;input.WriteByte(0);
                Expect(!UpdatePackage.Verify(input,v,sig,pub),"one changed byte rejected");
                input.Position=1;input.WriteByte(2);
                sig[7]^=1;
                Expect(!UpdatePackage.Verify(input,v,sig,pub),"forged signature rejected");
                Expect(!UpdatePackage.Verify(input,v,new byte[0],pub),"empty signature rejected");
                var text=Fixture(Convert.ToBase64String(sig),3);
                using(var offer=Updates.SelectPackage(text,v))
                using(var same=Updates.SelectPackage(text,v))
                using(var changed=new UpdatePackage(v,456,3,sig))
                using(var other=new UpdatePackage(v,123,3,new byte[384])) {
                    Expect(offer.Source.AbsoluteUri=="https://api.github.com/repositories/1495769106/releases/assets/123","fixed repository asset API");
                    Expect(offer.Matches(same) && !offer.Matches(null) && !offer.Matches(changed) &&
                           !offer.Matches(other),"reuse only the identical signed release for retry");
                }
                Reject<CryptographicException>(()=>Updates.SelectPackage(text.Replace("RSA-v1","RSA-v2"),v),"missing signature");
                Reject<CryptographicException>(()=>Updates.SelectPackage(Fixture("invalid",3),v),"malformed signature");
                Reject<InvalidDataException>(()=>Updates.SelectPackage(text.Replace("Setup-v","Other-v"),v),"wrong asset name");
                Reject<InvalidDataException>(()=>Updates.SelectPackage(text.Replace("uploaded","new"),v),"incomplete release");
                Reject<InvalidDataException>(()=>Updates.SelectPackage(text,new Version(1,6,1)),"changed offer");
                Reject<InvalidDataException>(()=>Updates.SelectPackage(Fixture(Convert.ToBase64String(sig),Updates.MaxBytes+1),v),"excessive size");
                Reject<InvalidDataException>(()=>Updates.SelectPackage(text,new Version(0,0,0)),"no downgrade");
                using(var f=Updates.SelectPackage(text,v)) {
                    Reject<OperationCanceledException>(()=>f.Stage(input,new CancellationToken(true),delegate{}),"cancel transfer");
                }
                using(var f=Updates.SelectPackage(text,v))
                using(var bad=new MemoryStream(new byte[4])) {
                    Reject<InvalidDataException>(()=>f.Stage(bad,CancellationToken.None,delegate{}),"too many bytes");
                }
                using(var f=Updates.SelectPackage(text,v))
                using(var bad=new MemoryStream(new byte[2])) {
                    Reject<InvalidDataException>(()=>f.Stage(bad,CancellationToken.None,delegate{}),"truncated download");
                }
            }
            Expect(Updates.AllowedRedirect(new Uri("https://release-assets.githubusercontent.com/a")) &&
                !Updates.AllowedRedirect(new Uri("http://release-assets.githubusercontent.com/a")) &&
                !Updates.AllowedRedirect(new Uri("https://release-assets.githubusercontent.com.invalid/a")) &&
                !Updates.AllowedRedirect(new Uri("https://example.com@objects.githubusercontent.com/a")) &&
                !Updates.AllowedRedirect(new Uri("https://objects.githubusercontent.com:444/a")),"only approved HTTPS asset hosts");
        }

        static void CheckSignedFixture(string path,string notes)
        {
            string body=File.ReadAllText(notes);
            var asset=new FileInfo(path);
            var version=Version.Parse(System.Reflection.AssemblyName.GetAssemblyName(asset.FullName).Version.ToString(3));
            var json=new JavaScriptSerializer().Serialize(new {
                tag_name="v"+version, draft=false, prerelease=false, body=body,
                assets=new[]{new {id=123L, state="uploaded", size=asset.Length, name=asset.Name}}
            });
            string visible;
            Expect(Updates.ParseRelease(json,out visible)==version && visible==ReleaseNotes.Embedded(),
                   "signed release shows the same changelog as the offline installer");
            string temp;
            using(var package=Updates.SelectPackage(json,version))
            using(var file=File.OpenRead(path)) {
                int step=0;
                package.Stage(file,CancellationToken.None,delegate(int i){step=i;});
                temp=package.PathName;
                Expect(step==-1 && File.Exists(temp),"release signature verified with embedded public key");
                package.CheckAttachmentAsync().GetAwaiter().GetResult();
                using(var held=package.OpenVerified())
                    Expect(held.Length==file.Length,"Windows attachment checks and locked verification");
                using(var altered=File.OpenWrite(temp)) altered.WriteByte(0);
                Reject<CryptographicException>(()=>package.OpenVerified(),"post-download replacement rejected before launch");
            }
            Expect(!File.Exists(temp) && !Directory.Exists(Path.GetDirectoryName(temp)),"staged file and directory removed");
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
            if(args.Length==3 && args[0]=="--signed-fixture") {
                CheckSignedFixture(args[1],args[2]);
                return 0;
            }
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
            CheckPopupPosition();
            CheckTrayMenu();
            CheckCancellation();
            CheckUpdates();
            CheckSecurity();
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
                    int updates=0,notesOpened=0;
                    panel.UpdateNotesClicked+=delegate { notesOpened++; };
                    panel.UpdateClicked+=delegate { updates++; };
                    foreach (var snap in new[]{single,pair,new Snapshot{Error="offline"}}) {
                        panel.Configure(snap,false,true,dpi);
                        int height=panel.Height;
                        panel.UpdateVersion="1.10.0";
                        panel.Configure(snap,false,snap!=pair,dpi);
                        int before=updates;
                        var link=new Point((int)(250*dpi),panel.Height-(int)(80*dpi));
                        panel.ClickAt(new Point((int)(170*dpi),link.Y));
                        if(notesOpened!=before+1 || updates!=before) throw new Exception("notes must not download");
                        panel.ClickAt(link);
                        panel.ClickAt(new Point((int)(146*dpi),panel.Height-(int)(26*dpi)));
                        if (updates!=before+1 || panel.Height!=height+40*dpi) throw new Exception("update link or menu dismissal");
                        panel.UpdateVersion=null;
                        panel.Configure(snap,false,true,dpi);
                        panel.ClickAt(new Point((int)(60*dpi),link.Y));
                        if (panel.Height!=height || updates!=before+1 || clicked!=1) throw new Exception("hidden update link");
                    }
                    Expect(updates==3,"update banner on weekly, dual and error panels at "+dpi);
                    foreach(var result in new[]{UpdateStep.Current,UpdateStep.CheckFailed}) {
                        panel.UpdateVersion=result==UpdateStep.Current ? null : "1.10.0";
                        panel.SetUpdateStep(result);
                        panel.Configure(single,false,true,dpi);
                        int y=(int)(173*dpi);
                        panel.ClickAt(new Point((int)(170*dpi),y));
                        panel.ClickAt(new Point((int)(250*dpi),y));
                        Expect(panel.ShowingCheckResult && panel.Height==initialBounds.Height+40*dpi &&
                               panel.AccessibleDescription.StartsWith(result==UpdateStep.Current ? "已是最新版本" : "检查更新失败") &&
                               updates==3 && notesOpened==3,"read-only check result "+result+" at "+dpi);
                    }
                    panel.SetUpdateStep(UpdateStep.Available);
                    panel.UpdateVersion="1.6.1";
                    panel.Configure(single,false,true,dpi);
                    var cancel=new Point((int)(270*dpi),(int)(173*dpi));
                    panel.SetUpdateStep(UpdateStep.Downloading,68);
                    panel.ClickAt(new Point((int)(170*dpi),cancel.Y));
                    panel.ClickAt(new Point((int)(55*dpi),cancel.Y));
                    panel.ClickAt(cancel);
                    panel.SetUpdateStep(UpdateStep.Verifying);
                    panel.ClickAt(cancel);
                    panel.SetUpdateStep(UpdateStep.Installing);
                    panel.ClickAt(cancel);
                    Expect(notesOpened==3 && updates==4,"limit cancellation, disable click during verification and setup at "+dpi);
                    panel.SetUpdateStep(UpdateStep.Rejected);
                    panel.ClickAt(cancel);
                    Expect(updates==5,"retry rejected update at "+dpi);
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
