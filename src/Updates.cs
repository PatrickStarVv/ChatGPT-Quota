using System;
using System.Net;

namespace ChatGPTQuota
{
    internal enum UpdateCheck { None, Scheduled, Retry, Manual }

    internal static class Updates
    {
        const string Releases = "https://github.com/PatrickStarVv/ChatGPT-Quota/releases/";
        const string TagPrefix = Releases+"tag/v";
        internal const string Page = Releases+"latest";
        internal static readonly Version Current = typeof(Updates).Assembly.GetName().Version;
        const long Day=24*60*60;
        internal const long RetryDelay=30*60;

        internal static UpdateCheck Automatic(long last,long retryAt,long now)
        {
            if (last<=0 || now<last || now-last>=Day) return UpdateCheck.Scheduled;
            return retryAt>0 && now>=retryAt ? UpdateCheck.Retry : UpdateCheck.None;
        }

        internal static TimeSpan UntilAutomatic(long last,long retryAt,DateTimeOffset now)
        {
            if(last<=0 || last>now.ToUnixTimeSeconds()) return TimeSpan.Zero;
            long next=retryAt>0 ? Math.Min(last+Day,retryAt) : last+Day;
            return DateTimeOffset.FromUnixTimeSeconds(next)-now;
        }

        internal static long NextRetry(UpdateCheck check,bool success,long now,long pending)
        {
            if(check==UpdateCheck.Manual) return pending;
            return check==UpdateCheck.Scheduled && !success ? now+RetryDelay : 0;
        }

        internal static bool ShouldNotify(string available,string ignored)
        {
            return available!=null && available!=ignored;
        }

        internal static Version ParseVersion(string text)
        {
            if (String.IsNullOrEmpty(text) || text.Length>32) return null;
            Version v;
            return Version.TryParse(text,out v) && v.Build>=0 && v.Revision<0 && v.ToString()==text ? v : null;
        }

        internal static Version ParseRedirect(int status,string location)
        {
            if(status!=301 && status!=302 && status!=303 && status!=307 && status!=308) return null;
            // Match the raw header exactly, before any URI decoding or path normalization.
            if(location==null || !location.StartsWith(TagPrefix,StringComparison.Ordinal)) return null;
            return ParseVersion(location.Substring(TagPrefix.Length));
        }

        internal static Version Fetch()
        {
            try {
                // The framework compiler targets the legacy CLR networking defaults.
                ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
                var request=(HttpWebRequest)WebRequest.Create(Page);
                request.Method="HEAD";
                request.UserAgent="ChatGPTQuota";
                request.Timeout=request.ReadWriteTimeout=8000;
                request.AllowAutoRedirect=false;
                request.KeepAlive=false;
                request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                using (var response=(HttpWebResponse)request.GetResponse()) {
                    return ParseRedirect((int)response.StatusCode,response.Headers[HttpResponseHeader.Location]);
                }
            } catch (WebException e) {
                if (e.Response!=null) e.Response.Close();
                return null;
            } catch (Exception) {
                return null;
            }
        }
    }
}
