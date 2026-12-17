using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace ChatGPTQuota
{
    internal static class Updates
    {
        const string Api = "https://api.github.com/repositories/1495769106/releases/latest";
        const string Prefix = "<!-- ChatGPTQuota-RSA-v1 ";
        internal const int MaxBytes = 8*1024*1024;
        internal static readonly Version Current = typeof(Updates).Assembly.GetName().Version;

        internal static int NormalizeDays(object value)
        {
            int days=value is int ? (int)value : 1;
            return days==0 || days==7 ? days : 1;
        }

        internal static bool Due(long last, long now, int days)
        {
            return days>0 && (last<=0 || now<last || now-last>=days*86400L);
        }

        internal static Version ParseTag(string tag)
        {
            if (String.IsNullOrEmpty(tag) || tag.Length>32) return null;
            if (tag[0]=='v' || tag[0]=='V') tag=tag.Substring(1);
            Version v;
            return Version.TryParse(tag,out v) && v.Build>=0 && v.Revision<0 && v.ToString()==tag ? v : null;
        }

        sealed class Asset {
            public string name { get; set; }
            public string state { get; set; }
            public long size { get; set; }
            public long id { get; set; }
        }
        sealed class Release {
            public string tag_name { get; set; }
            public bool? draft { get; set; }
            public bool? prerelease { get; set; }
            public string body { get; set; }
            public Asset[] assets { get; set; }
        }
        static Release ReadRelease(string json)
        {
            return new JavaScriptSerializer { MaxJsonLength=65536, RecursionLimit=20 }.Deserialize<Release>(json);
        }
        static Version Stable(Release release)
        {
            return release!=null && release.draft==false && release.prerelease==false
                ? ParseTag(release.tag_name) : null;
        }
        internal static Version ParseRelease(string json) { return Stable(ReadRelease(json)); }
        internal static Version ParseRelease(string json,out string notes)
        {
            var release=ReadRelease(json);
            var version=Stable(release);
            notes=version!=null ? ReleaseNotes.Format(release.body) : "";
            return version;
        }

        // Never take a command, filename or arbitrary download URL from the release body.
        internal static UpdatePackage SelectPackage(string json,Version wanted)
        {
            var r=ReadRelease(json);
            if (wanted==null || wanted<=Current || Stable(r)!=wanted || r.tag_name!="v"+wanted ||
                    r.assets==null || r.body==null) throw new InvalidDataException();
            int at=r.body.IndexOf(Prefix,StringComparison.Ordinal);
            if(at<0 || at!=r.body.LastIndexOf(Prefix,StringComparison.Ordinal)) throw new CryptographicException();
            at+=Prefix.Length;
            int end=r.body.IndexOf(" -->",at,StringComparison.Ordinal);
            if(end-at!=512) throw new CryptographicException();
            byte[] sig;
            try { sig=Convert.FromBase64String(r.body.Substring(at,512)); }
            catch(FormatException) { throw new CryptographicException(); }
            if(sig.Length!=384) throw new CryptographicException();
            string name="ChatGPT-Quota-Setup-v"+wanted+".exe";
            Asset asset=null;
            foreach(var a in r.assets) {
                if(a==null || a.name!=name) continue;
                if(asset!=null || a.state!="uploaded" || a.id<=0 || a.size<=0 || a.size>MaxBytes)
                    throw new InvalidDataException();
                asset=a;
            }
            if(asset==null) throw new InvalidDataException();
            return new UpdatePackage(wanted,asset.id,(int)asset.size,sig);
        }

        internal static bool AllowedRedirect(Uri next)
        {
            return next!=null && next.IsAbsoluteUri && next.Scheme=="https" && next.IsDefaultPort &&
                String.IsNullOrEmpty(next.UserInfo) &&
                (next.Host=="release-assets.githubusercontent.com" || next.Host=="objects.githubusercontent.com");
        }

        static void Read(Uri uri,bool binary,CancellationToken token,Action<Stream,long> consume)
        {
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            for(int hop=0;hop<=2;hop++) {
                token.ThrowIfCancellationRequested();
                var request=(HttpWebRequest)WebRequest.Create(uri);
                request.UserAgent="ChatGPTQuota";
                request.Accept=binary ? "application/octet-stream" : "application/vnd.github+json";
                request.Timeout=request.ReadWriteTimeout=binary ? 15000 : 8000;
                request.AllowAutoRedirect=false;
                request.KeepAlive=false;
                request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                using(token.Register(request.Abort)) {
                    try {
                        using(var response=(HttpWebResponse)request.GetResponse()) {
                            int code=(int)response.StatusCode;
                            if(binary && (code==302 || code==307 || code==303)) {
                                Uri next;
                                if(!Uri.TryCreate(response.Headers["Location"],UriKind.Absolute,out next)
                                    || !AllowedRedirect(next)) throw new InvalidDataException();
                                uri=next;
                                continue;
                            }
                            if(code!=200) throw new InvalidDataException();
                            using(var stream=response.GetResponseStream()) consume(stream,response.ContentLength);
                            return;
                        }
                    } catch(WebException ex) {
                        if(ex.Response!=null) ex.Response.Dispose();
                        throw;
                    }
                }
            }
            throw new InvalidDataException();
        }

        static string Latest(CancellationToken token)
        {
            string json=null;
            Read(new Uri(Api),false,token,delegate(Stream stream,long size) {
                if(size>65536) throw new InvalidDataException();
                using(var reader=new StreamReader(stream,Encoding.UTF8)) {
                    var text=new char[65537];
                    int count=reader.ReadBlock(text,0,text.Length);
                    if(count==text.Length) throw new InvalidDataException();
                    json=new string(text,0,count);
                }
            });
            return json;
        }

        internal static Version Fetch(out string notes)
        {
            try {
                using(var timeout=new CancellationTokenSource(12000))
                    return ParseRelease(Latest(timeout.Token),out notes);
            } catch(Exception) {notes="";return null;}
        }

        internal static UpdatePackage Download(Version wanted, CancellationToken token, Action<int> progress,
                                               UpdatePackage cached=null)
        {
            // Refetch, even for cached badges. A newly published version needs a fresh click.
            string json=Latest(token);
            if(ParseRelease(json)!=wanted) throw new InvalidDataException("Release changed");
            var package=SelectPackage(json,wanted);
            // Retry only the exact release still offered by GitHub. Launch re-verifies the file.
            if(package.Matches(cached)) return cached;
            try {
                Read(package.Source,true,token,delegate(Stream stream,long size) {
                    if(size>=0 && size!=package.Length) throw new InvalidDataException();
                    package.Stage(stream,token,progress);
                });
                token.ThrowIfCancellationRequested();
                return package;
            } catch {
                package.Dispose();
                throw;
            }
        }
    }
}
