using System;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace ChatGPTQuota
{
    internal enum UpdateCheck { None, Scheduled, Retry, Manual }

    internal static class Updates
    {
        // The repository ID survives a rename without following HTTP redirects.
        const string Api = "https://api.github.com/repositories/1495769106/releases/latest";
        internal const string Page = "https://github.com/PatrickStarVv/ChatGPT-Quota/releases/latest";
        internal static readonly Version Current = typeof(Updates).Assembly.GetName().Version;

        internal static int NormalizeDays(object value)
        {
            int days=value is int ? (int)value : 1;
            return days==0 || days==7 ? days : 1;
        }

        internal static bool Due(long last, long now, int days=1)
        {
            return days>0 && (last<=0 || now<last || now-last>=days*86400L);
        }

        internal static UpdateCheck Automatic(long last,long retryAt,long now,int days)
        {
            if (days==0) return UpdateCheck.None;
            if (Due(last,now,days)) return UpdateCheck.Scheduled;
            return retryAt>0 && now>=retryAt ? UpdateCheck.Retry : UpdateCheck.None;
        }

        internal static long NextRetry(UpdateCheck check,bool success,int days,long now,long pending)
        {
            if (success || days==0) return 0;
            if (check==UpdateCheck.Scheduled) return now+30*60;
            return check==UpdateCheck.Manual ? pending : 0;
        }

        internal static bool ShouldNotify(string available,string ignored,int days)
        {
            return days>0 && available!=null && available!=ignored;
        }

        internal static Version ParseTag(string tag)
        {
            if (String.IsNullOrEmpty(tag) || tag.Length>32) return null;
            if (tag[0]=='v' || tag[0]=='V') tag=tag.Substring(1);
            Version v;
            return Version.TryParse(tag,out v) && v.Build>=0 && v.Revision<0 && v.ToString()==tag ? v : null;
        }

        sealed class Release
        {
            public string tag_name { get; set; }
            public bool? draft { get; set; }
            public bool? prerelease { get; set; }
        }

        internal static Version ParseRelease(string json)
        {
            var release=new JavaScriptSerializer { MaxJsonLength=65536, RecursionLimit=20 }.Deserialize<Release>(json);
            return release!=null && release.draft==false && release.prerelease==false
                ? ParseTag(release.tag_name) : null;
        }

        internal static Version Fetch()
        {
            try {
                // The framework compiler targets the legacy CLR networking defaults.
                ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
                var request=(HttpWebRequest)WebRequest.Create(Api);
                request.UserAgent="ChatGPTQuota";
                request.Accept="application/vnd.github+json";
                request.Timeout=request.ReadWriteTimeout=8000;
                request.AllowAutoRedirect=false;
                request.KeepAlive=false;
                request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                using (var response=(HttpWebResponse)request.GetResponse()) {
                    if (response.StatusCode!=HttpStatusCode.OK) return null;
                    using (var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8)) {
                        var text=new char[65537];
                        int count=reader.ReadBlock(text,0,text.Length);
                        return count==text.Length ? null : ParseRelease(new string(text,0,count));
                    }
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
