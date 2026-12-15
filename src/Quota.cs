using System;
using System.Collections.Generic;
using System.Diagnostics;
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
                if (m == 10080) return "每周";
                if (m == 1440) return "每日";
                if (m <= 0) return "当前周期";
                if (m % 1440 == 0) return (m / 1440) + " 天";
                if (m % 60 == 0) return (m / 60) + " 小时";
                return m + " 分钟";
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
            get { return Reset.HasValue ? "等待更新" : "重置时间未知"; }
        }

        public string ResetTip(DateTimeOffset now,bool compact)
        {
            string duration=Countdown(now);
            if (duration.Length==0) return ResetStatus;
            return (compact ? "" : "Resets in ")+duration+" · "+ResetLabel;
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
                return new Snapshot { Error = "账号暂未提供 Codex 额度" };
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
            var delay=untilQuery < TimeSpan.FromMinutes(1) ? untilQuery : TimeSpan.FromMinutes(1);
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
            if (Error != null) return "Codex · " + Error;
            if (Windows.Length==1) {
                var one=Windows[0];
                string full="Codex · "+one.Label+"剩余 "+one.Remaining+"%\n"+one.ResetTip(now,false);
                if (full.Length<=63) return full;
            }
            string tip = "Codex 剩余";
            foreach (var w in Windows)
                tip += "\n" + w.Label + " " + w.Remaining + "% " + w.ResetTip(now,true);
            if (tip.Length<=63) return tip;
            // Keep both countdowns even when the two local reset times would exceed NotifyIcon.Text.
            tip="Codex 剩余";
            foreach (var w in Windows) {
                string duration=w.Countdown(now);
                tip+="\n"+w.Label+" "+w.Remaining+"% "+(duration.Length>0 ? duration : w.ResetStatus);
            }
            return tip.Length <= 63 ? tip : "Codex · 最低剩余 " + Remaining + "%\n单击查看各周期";
        }
    }

    internal static class Query
    {
        // Use only the per-user Codex Desktop install. Its version directory changes on updates.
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
            p.StandardInput.WriteLine(@"{""method"":""initialize"",""id"":1,""params"":{""clientInfo"":{""name"":""codex_quota_tray"",""title"":""Codex Quota"",""version"":""1.4.0""}}}");
            var clock = Stopwatch.StartNew();
            for (;;) {
                int timeout = 25000 - (int)clock.ElapsedMilliseconds;
                var line = p.StandardOutput.ReadLineAsync();
                if (timeout <= 0 || !line.Wait(timeout,stop)) return new Snapshot { Error = "查询超时，请检查网络" };
                stop.ThrowIfCancellationRequested();
                if (line.Result == null) return new Snapshot { Error = "Codex 查询进程已断开" };
                var message = json.Deserialize<Dictionary<string, object>>(line.Result);
                if (message == null || !message.ContainsKey("id") || message.ContainsKey("method")) continue;
                if (message.ContainsKey("error")) return new Snapshot { Error = "请检查 Codex 登录状态和网络" };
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
            try {
                p.BeginErrorReadLine();
                return Exchange(p,stop);
            } finally {
                CloseClient(p,stop);
            }
        }

        public static Snapshot Read(CancellationToken stop=default(CancellationToken))
        {
            try {
                stop.ThrowIfCancellationRequested();
                string exe = FindClient();
                if (exe == null) return new Snapshot { Error = "未找到本机 Codex 桌面客户端" };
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
