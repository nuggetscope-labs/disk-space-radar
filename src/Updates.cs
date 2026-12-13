using System;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DiskRadar
{
    /// <summary>
    /// Asks GitHub whether a newer release of Disk Space Radar exists. It only reads the public release list:
    /// nothing about this computer or its user is sent, and nothing is downloaded or installed by itself.
    /// </summary>
    public static class Updates
    {
        private const string Api = "https://api.github.com/repos/nuggetscope-labs/disk-space-radar/releases/latest";

        public sealed class Result
        {
            public bool Ok;
            public Version Latest;
            public string Error;
            public bool Newer { get { return Ok && Latest != null && Latest > AppInfo.Version; } }
        }

        public static Task<Result> CheckAsync()
        {
            return Task.Factory.StartNew(() => Check());
        }

        public static Result Check()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
                var req = (HttpWebRequest)WebRequest.Create(Api);
                req.UserAgent = "DiskSpaceRadar-UpdateCheck";   // GitHub requires one; it names only the app
                req.Accept = "application/vnd.github+json";
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var r = new StreamReader(resp.GetResponseStream()))
                {
                    string json = r.ReadToEnd();
                    var m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?(\\d+(?:\\.\\d+){1,3})");
                    if (!m.Success) return new Result { Error = "The release list could not be read." };
                    var v = new Version(m.Groups[1].Value);
                    return new Result { Ok = true, Latest = new Version(v.Major, v.Minor, Math.Max(0, v.Build)) };
                }
            }
            catch (WebException ex)
            {
                var hr = ex.Response as HttpWebResponse;
                if (hr != null && hr.StatusCode == HttpStatusCode.NotFound) return new Result { Error = "No releases were found." };
                return new Result { Error = "No internet connection, or GitHub could not be reached." };
            }
            catch (Exception ex) { return new Result { Error = ex.Message }; }
        }
    }
}
