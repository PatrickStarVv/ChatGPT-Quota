using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Threading;
using System.Windows.Forms;

namespace ChatGPTQuota
{
    internal sealed class QuotaWindow
    {
        internal const int FiveHours=300, Week=10080;
        public double? usedPercent { get; set; }
        public int? windowDurationMins { get; set; }
        public long? resetsAt { get; set; }
        internal bool ShowAtLeastOnePercent;

        public int Remaining
        {
            get {
                double left = Math.Max(ShowAtLeastOnePercent ? 1 : 0, 100 - usedPercent.Value);
                return (int)Math.Round(Math.Min(100, left), MidpointRounding.AwayFromZero);
            }
        }

        public string Label
        {
            get {
                int m = windowDurationMins ?? 0;
                if (m == Week) return "周额度";
                if (m <= 0) return "本期额度";
                if (m % 1440 == 0) return (m / 1440) + "天";
                if (m % 60 == 0) return (m / 60) + "小时";
                return m + "分钟";
            }
        }

        public DateTimeOffset? Reset
        {
            get {
                long sec = resetsAt ?? 0;
                if (sec <= 0 || sec > 253402300799L) return null;
                return DateTimeOffset.FromUnixTimeSeconds(sec).ToLocalTime();
            }
        }

        // Subtract instants, not local clock values, so a timezone change cannot skew the duration.
        public string Countdown(DateTimeOffset now)
        {
            var reset=Reset;
            if (!reset.HasValue) return "";
            var left=reset.Value-now;
            if (left<=TimeSpan.Zero) return "";
            if (left.TotalMinutes<1) return "<1m";
            if (left.Days>0) return left.Days+"d "+left.Hours+"h";
            if (left.Hours>0) return left.Hours+"h"+(left.Minutes==0 ? "" : " "+left.Minutes+"m");
            return left.Minutes+"m";
        }

        public string ResetStatus
        {
            get { return Reset.HasValue ? "等待刷新" : "重置时间未知"; }
        }

        public string ResetLabel
        {
            get {
                var reset=Reset;
                if (!reset.HasValue) return "";
                return "周"+"日一二三四五六"[(int)reset.Value.DayOfWeek]
                    +reset.Value.ToString(" HH:mm",System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        public string ResetTip(DateTimeOffset now)
        {
            string duration=Countdown(now);
            if (duration.Length==0) return ResetStatus;
            // At 125% with YaHei UI the pair before '(' is 6 px.
            return duration+" \u200a("+ResetLabel+")";
        }
    }

    // Explorer draws plain text. Measure the actual prefixes in the system font.
    internal static class TipSpacing
    {
        static int Width(Font font,string text)
        {
            return TextRenderer.MeasureText(text,font,new Size(2000,100),
                TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine).Width;
        }

        static string Padding(Font font,int pixels)
        {
            int unit=Math.Max(1,Width(font,"1 1")-Width(font,"11"));
            int count=Math.Min(24,pixels/unit);
            int remainder=pixels-count*unit;
            string suffix="";
            if(remainder>0) {
                int best=remainder;
                foreach(string gap in new[]{"\u200a","\u205f"," "}) {
                    int diff=Math.Abs(Width(font,"1"+gap+"1")-Width(font,"11")-remainder);
                    if(diff<best) { best=diff; suffix=gap; }
                }
            }
            return new string(' ',count)+suffix;
        }

        static void Align(string[] rows,Font font,char marker)
        {
            int a=rows[0].IndexOf(marker),b=rows[1].IndexOf(marker);
            if(a<0 || b<0) return;
            int delta=Width(font,rows[0].Substring(0,a))-Width(font,rows[1].Substring(0,b));
            if(delta==0) return;
            int i=delta<0 ? 0 : 1;
            string row=rows[i];
            int pixels=Math.Abs(delta);
            int pos=row.IndexOf(' ');
            if(marker=='(') {
                // Pad between the two units. Keep a lone duration together.
                int start=row.IndexOf('%')+4;
                int split=row.IndexOf(' ',start);
                pos=split<row.IndexOf('(')-2 ? split+1 : start;
                // Borrow 3 px (125% YaHei UI) from the day/hour padding, never from the normal gap.
                if(row[split-1]=='d') {
                    int gap=Width(font,"1\u205fh")-Width(font,"1h");
                    if(gap>0 && gap<=pixels) {
                        row=row.Insert(row.IndexOf('h',split),"\u205f");
                        pixels-=gap;
                    }
                }
            }
            rows[i]=pixels==0 ? row : row.Insert(pos,Padding(font,pixels));
        }

        internal static void Fit(string[] rows)
        {
            for(int i=0;i<2;i++)
                if(rows[i].StartsWith("5小时",StringComparison.Ordinal)) rows[i]="５"+rows[i].Substring(1);
            using(var font=SystemFonts.StatusFont) {
                Align(rows,font,'%');
                Align(rows,font,'(');
            }
        }
    }

    internal sealed class Bucket
    {
        public string limitId { get; set; }
        public string planType { get; set; }
        public QuotaWindow primary { get; set; }
        public QuotaWindow secondary { get; set; }
    }

    internal sealed class Response
    {
        public bool? ordinaryUsageAllowed { get; set; }
        public Bucket rateLimits { get; set; }
        public Dictionary<string, Bucket> rateLimitsByLimitId { get; set; }
    }

    internal sealed class Snapshot
    {
        internal const string TipHeader="ChatGPT Quota\n\n";
        internal const int TipLimit=127; // NOTIFYICONDATAW.szTip includes a terminating NUL.
        public readonly DateTimeOffset Time = DateTimeOffset.Now;
        public string Plan = "";
        public QuotaWindow[] Windows = new QuotaWindow[0];
        public string Error;
        internal bool TemporaryFailure;
        internal DateTimeOffset? StaleUntil { get; private set; }
        internal bool Stale { get { return StaleUntil.HasValue; } }
        public int Remaining { get { return Windows.Min(w => w.Remaining); } }

        // Keep the last success in memory for one failed refresh only.
        internal static Snapshot AfterQuery(Snapshot previous, Snapshot result, DateTimeOffset now, TimeSpan period)
        {
            if (!result.TemporaryFailure || previous==null || previous.Error!=null || previous.Stale ||
                previous.Windows.Length==0 || now<previous.Time || now-previous.Time>=period+period)
                return result;
            // Expired() intentionally ignores resets already past when the server replied.
            // Cached numbers must never cross such a boundary.
            foreach (var window in previous.Windows)
                if (window.Reset<=now) return result;
            var cached=(Snapshot)previous.MemberwiseClone();
            cached.StaleUntil=now+period;
            return cached;
        }

        // The server can return the two windows in either order, independently of the plan name.
        internal bool HasTrayChoice
        {
            get {
                return Error==null && Windows.Length==2 &&
                    Windows.Any(w=>w.windowDurationMins==QuotaWindow.FiveHours) &&
                    Windows.Any(w=>w.windowDurationMins==QuotaWindow.Week);
            }
        }

        internal static int TrayPeriod(object saved)
        {
            return saved is int && (int)saved==QuotaWindow.Week ? QuotaWindow.Week : QuotaWindow.FiveHours;
        }

        internal int TrayRemaining(int minutes)
        {
            if(Error!=null || Windows.Length==0) return -1;
            if(HasTrayChoice) {
                int selected=TrayPeriod(minutes);
                foreach(var window in Windows)
                    if(window.windowDurationMins==selected) return window.Remaining;
            }
            return Remaining;
        }

        public static Snapshot Parse(Response data)
        {
            Bucket b = null;
            if (data != null) {
                if (data.rateLimitsByLimitId != null) data.rateLimitsByLimitId.TryGetValue("codex", out b);
                if (b == null && data.rateLimits != null &&
                    (String.IsNullOrEmpty(data.rateLimits.limitId) || data.rateLimits.limitId == "codex"))
                    b = data.rateLimits;
            }
            if (b == null || (b.primary == null && b.secondary == null))
                return new Snapshot { Error = "账号暂未提供额度数据" };
            var windows = new [] { b.primary, b.secondary }.Where(w => w != null && w.usedPercent.HasValue).ToArray();
            if (windows.Length == 0) return new Snapshot { Error = "当前额度数据不可用" };
            // Match the desktop usage page's one-minute tolerance for included plan windows.
            foreach (var window in windows) {
                long minutes = window.windowDurationMins ?? 0;
                window.ShowAtLeastOnePercent = data.ordinaryUsageAllowed == true &&
                    (Math.Abs(minutes - QuotaWindow.FiveHours) <= 1 || Math.Abs(minutes - QuotaWindow.Week) <= 1);
            }
            return new Snapshot { Plan = PlanName(b.planType), Windows = windows };
        }

        internal static string PlanName(string plan)
        {
            switch ((plan ?? "").Trim().ToLowerInvariant()) {
                case "free": return "Free";
                case "go": return "Go";
                case "plus": return "Plus";
                case "prolite": return "Pro 100";
                case "pro": return "Pro 200";
                case "promax": return "Pro 500";
                case "team": return "Team";
                case "business": return "Business";
                case "enterprise": return "Enterprise";
                case "edu": return "Edu";
                default: return "";
            }
        }

        public bool Expired(DateTimeOffset now)
        {
            foreach (var window in Windows) {
                var reset=window.Reset;
                if (reset>Time && now>=reset) return true;
            }
            return false;
        }

        // A local display tick never initiates a query unless a reset or refresh is due.
        public TimeSpan NextTick(DateTimeOffset now,TimeSpan untilQuery)
        {
            var delay=untilQuery;
            if (Stale && StaleUntil.Value>now && StaleUntil.Value-now<delay) delay=StaleUntil.Value-now;
            foreach (var window in Windows) {
                var reset=window.Reset;
                if (!reset.HasValue || reset.Value<=now) continue;
                var left=reset.Value-now;
                var step=left.Days>0 ? TimeSpan.TicksPerHour : TimeSpan.TicksPerMinute;
                // Whole units drop just after the boundary. The last minute ends at the reset.
                var next=left.TotalMinutes<1 ? left : TimeSpan.FromTicks(left.Ticks%step+TimeSpan.TicksPerMillisecond);
                if (next<delay) delay=next;
            }
            return delay;
        }

        public string Tip()
        {
            return Tip(DateTimeOffset.Now);
        }

        public string Tip(DateTimeOffset now)
        {
            if (Error!=null) return TipHeader+(Error.Length<=TipLimit-TipHeader.Length ? Error : "暂无法获取额度");
            var rows=new string[Windows.Length];
            for(int i=0;i<Windows.Length;i++) {
                var w=Windows[i];
                rows[i]=w.Label+" "+w.Remaining+"%   "+w.ResetTip(now);
            }
            if(rows.Length==2) TipSpacing.Fit(rows);
            string header=Stale ? "ChatGPT Quota · 刷新失败，上次 "+Time.ToString("HH:mm")+"\n\n" : TipHeader;
            string tip=header+String.Join("\n",rows);
            if(tip.Length<=TipLimit) return tip;
            return header+String.Join("\n",Windows.Select(w=>w.Label+" "+w.Remaining+"%"));
        }
    }

    internal static class Query
    {
        // The ChatGPT desktop app still ships the per-user Codex helper here.
        static string FindClient()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OpenAI\Codex\bin");
            if (!Directory.Exists(dir)) return null;
            return Directory.GetDirectories(dir).Concat(new [] { dir })
                .Select(d => Path.Combine(d, "codex.exe")).Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        }

        internal static Snapshot RpcFailure(object error)
        {
            var fields=error as Dictionary<string,object>;
            object value;
            string message=fields!=null && fields.TryGetValue("message",out value) ? value as string : null;
            // Prefer an explicit sign-in failure over any incidental transport error.
            message=(message??"").ToLowerInvariant();
            if (!message.Contains("auth") && !message.Contains("login") && !message.Contains("token") &&
                !message.Contains("401") && !message.Contains("403") &&
                (message.Contains("error sending request") || message.Contains("timed out") ||
                 message.Contains("timeout") || message.Contains("connection reset") ||
                 message.Contains("network is unreachable") || message.Contains("dns error")))
                return new Snapshot { Error="网络异常，请稍后刷新", TemporaryFailure=true };
            return new Snapshot { Error="请检查 ChatGPT 登录状态和网络" };
        }

        static Snapshot Exchange(Process p, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            var json = new JavaScriptSerializer();
            p.StandardInput.AutoFlush = true;
            p.StandardInput.WriteLine(@"{""method"":""initialize"",""id"":1,""params"":{""clientInfo"":{""name"":""chatgpt_quota_tray"",""title"":""ChatGPT Quota"",""version"":"""
                +Updates.Current.ToString(3)+@"""}}}");
            var clock = Stopwatch.StartNew();
            for (;;) {
                int timeout = 25000 - (int)clock.ElapsedMilliseconds;
                var line = p.StandardOutput.ReadLineAsync();
                if (timeout <= 0 || !line.Wait(timeout,stop)) return new Snapshot { Error = "查询超时，请检查网络", TemporaryFailure=true };
                stop.ThrowIfCancellationRequested();
                if (line.Result == null) return new Snapshot { Error = "ChatGPT 连接已断开", TemporaryFailure=true };
                var message = json.Deserialize<Dictionary<string, object>>(line.Result);
                if (message == null || !message.ContainsKey("id") || message.ContainsKey("method")) continue;
                if (message.ContainsKey("error")) return RpcFailure(message["error"]);
                if (Object.Equals(message["id"], 1)) {
                    p.StandardInput.WriteLine(@"{""method"":""initialized""}");
                    p.StandardInput.WriteLine(@"{""method"":""account/rateLimits/read"",""id"":2}");
                } else if (Object.Equals(message["id"], 2)) {
                    return Snapshot.Parse(json.ConvertToType<Response>(message["result"]));
                }
            }
        }

        static void CloseClient(Process p, CancellationToken stop)
        {
            try { p.StandardInput.Close(); } catch (IOException) {}
            // EOF normally ends the child immediately. Keep the 1.5 s grace period
            // interruptible even when the user exits just after a successful reply.
            const int slice=150;
            for (int elapsed=0; elapsed<1500; elapsed+=slice) {
                if (p.WaitForExit(slice)) return;
                if (stop.IsCancellationRequested) break;
            }
            try { p.Kill(); p.WaitForExit(500); } catch (InvalidOperationException) {}
        }

        internal static Snapshot ReadClient(Process p, CancellationToken stop)
        {
            using (var output=p.StandardOutput)
            using (var error=p.StandardError) {
                // Drain diagnostics without buffering entire lines or retaining process handles.
                var drain=error.BaseStream.CopyToAsync(Stream.Null,4096);
                try {
                    return Exchange(p,stop);
                } finally {
                    CloseClient(p,stop);
                    // A descendant may still hold the pipe open. Never wait indefinitely for EOF.
                    try { drain.Wait(150); } catch (AggregateException) { }
                }
            }
        }

        public static Snapshot Read(CancellationToken stop=default(CancellationToken))
        {
            try {
                stop.ThrowIfCancellationRequested();
                string exe = FindClient();
                if (exe == null) return new Snapshot { Error = "未找到新版 ChatGPT 桌面应用" };
                var start = new ProcessStartInfo(exe, "app-server --stdio") {
                    WorkingDirectory = Path.GetDirectoryName(exe),
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                stop.ThrowIfCancellationRequested();
                using (var p = Process.Start(start)) return ReadClient(p,stop);
            } catch (OperationCanceledException) {
                return new Snapshot { Error = "查询已取消" };
            } catch (Exception) {
                return new Snapshot { Error = "无法读取额度，请稍后重试" };
            }
        }
    }
}
