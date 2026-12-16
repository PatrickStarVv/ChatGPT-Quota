using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Threading;

namespace CodexQuota
{
    internal sealed class QuotaWindow
    {
        public double? usedPercent { get; set; }
        public int? windowDurationMins { get; set; }
        public long? resetsAt { get; set; }

        public int Remaining
        {
            get { return (int)Math.Round(Math.Min(100, Math.Max(0, 100 - usedPercent.Value)), MidpointRounding.AwayFromZero); }
        }

        public string Label
        {
            get {
                int m = windowDurationMins ?? 0;
                if (m == 10080) return "周额度";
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

        public string ResetLabel
        {
            get {
                var date=Reset;
                if (!date.HasValue) return "";
                return "周"+"日一二三四五六"[(int)date.Value.DayOfWeek]
                    +date.Value.ToString(" HH:mm",System.Globalization.CultureInfo.InvariantCulture);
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

        public string ResetTip(DateTimeOffset now)
        {
            string duration=Countdown(now);
            if (duration.Length==0) return ResetStatus;
            return duration+"（"+ResetLabel+"）";
        }
    }

    // Explorer draws a plain string in a proportional font. Measure once, then
    // approximate column positions without creating a custom window or timer.
    internal static class TipSpacing
    {
        const string Glyphs="0123456789%dhm< \u2009\u2002\u2007\u3000";
        static readonly float[] widths=new float[Glyphs.Length];
        static readonly string[] gaps={"","\u2009"," ","\u2002","\u2007","  ","\u2002\u2009",
                                       "\u2007\u2009","\u2007 ","\u3000","\u3000 ","\u3000\u2007","\u3000\u3000"};

        static TipSpacing()
        {
            using(var font=SystemFonts.StatusFont)
            using(var bitmap=new Bitmap(1,1))
            using(var g=Graphics.FromImage(bitmap))
            using(var fmt=StringFormat.GenericTypographic) {
                fmt.FormatFlags|=StringFormatFlags.MeasureTrailingSpaces;
                for(int i=0;i<Glyphs.Length;i++)
                    widths[i]=g.MeasureString(Glyphs[i].ToString(),font,1000,fmt).Width;
            }
        }

        internal static float Width(string text,int end)
        {
            float total=0;
            for(int i=0;i<end;i++) {
                int index=Glyphs.IndexOf(text[i]);
                total+=widths[index<0 ? widths.Length-1 : index]; // CJK labels are full-width.
            }
            return total;
        }

        internal static void Align(string[] rows,char marker,ref int spare)
        {
            int a=rows[0].IndexOf(marker), b=rows[1].IndexOf(marker);
            if(a<0 || b<0) return;
            float delta=Width(rows[0],a)-Width(rows[1],b);
            int i=delta<0 ? 0 : 1;
            string row=rows[i];
            int end=i==0 ? a : b;
            int split=row.LastIndexOf(' ',end);
            if(split<0) return;

            // Replace the existing separator. Split extra space around the final
            // unit so a short value like 4h doesn't leave a hole before the time.
            float space=Width(" ",1), extra=Math.Abs(delta), cost=extra;
            string inner=" ", tail="";
            foreach(var mid in gaps) {
                float fill=Width(mid,mid.Length)-space;
                if(fill<0 || mid.Length>spare+1) continue;
                int choices=marker=='%' ? 1 : gaps.Length;
                for(int j=0;j<choices;j++) {
                    string last=gaps[j];
                    if(mid.Length+last.Length>spare+1) continue;
                    float pad=Width(last,last.Length);
                    float loss=Math.Abs(extra-fill-pad)+Math.Abs(fill-pad)*.07f;
                    if(loss<cost) { cost=loss; inner=mid; tail=last; }
                }
            }
            if(inner==" " && tail.Length==0) return;
            rows[i]=row.Insert(end,tail).Remove(split,1).Insert(split,inner);
            spare-=inner.Length+tail.Length-1;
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
        public Bucket rateLimits { get; set; }
        public Dictionary<string, Bucket> rateLimitsByLimitId { get; set; }
    }

    internal sealed class Snapshot
    {
        public readonly DateTimeOffset Time = DateTimeOffset.Now;
        public string Plan = "";
        public QuotaWindow[] Windows = new QuotaWindow[0];
        public string Error;
        public int Remaining { get { return Windows.Min(w => w.Remaining); } }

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
            var plan = b.planType ?? "";
            if (plan.Length > 16 || plan == "unknown") plan = "";
            return new Snapshot { Plan = plan.ToUpperInvariant(), Windows = windows };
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
            // .NET Framework NotifyIcon.Text rejects strings longer than 63 UTF-16 units.
            string text=TipText(now);
            if (text.Length<=63) return text;
            if (Error!=null) return "ChatGPT · 暂无法获取额度";
            string compact="ChatGPT";
            foreach (var w in Windows) compact+="\n"+w.Label+" "+w.Remaining+"%";
            return compact;
        }

        string TipText(DateTimeOffset now)
        {
            if (Error != null) return "ChatGPT · " + Error;
            const string header="ChatGPT\n";
            var rows=new string[Windows.Length];
            for(int i=0;i<Windows.Length;i++) {
                var w=Windows[i];
                rows[i]=w.Label+" "+w.Remaining+"% "+w.ResetTip(now);
            }
            if(rows.Length==2) {
                int spare=63-header.Length-1-rows[0].Length-rows[1].Length;
                TipSpacing.Align(rows,'%',ref spare);
                TipSpacing.Align(rows,'（',ref spare);
            }
            return header+String.Join("\n",rows);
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

        static Snapshot Exchange(Process p, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            var json = new JavaScriptSerializer();
            p.StandardInput.AutoFlush = true;
            p.StandardInput.WriteLine(@"{""method"":""initialize"",""id"":1,""params"":{""clientInfo"":{""name"":""codex_quota_tray"",""title"":""ChatGPT Quota"",""version"":""1.5.1""}}}");
            var clock = Stopwatch.StartNew();
            for (;;) {
                int timeout = 25000 - (int)clock.ElapsedMilliseconds;
                var line = p.StandardOutput.ReadLineAsync();
                if (timeout <= 0 || !line.Wait(timeout,stop)) return new Snapshot { Error = "查询超时，请检查网络" };
                stop.ThrowIfCancellationRequested();
                if (line.Result == null) return new Snapshot { Error = "ChatGPT 连接已断开" };
                var message = json.Deserialize<Dictionary<string, object>>(line.Result);
                if (message == null || !message.ContainsKey("id") || message.ContainsKey("method")) continue;
                if (message.ContainsKey("error")) return new Snapshot { Error = "请检查 ChatGPT 登录状态和网络" };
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
