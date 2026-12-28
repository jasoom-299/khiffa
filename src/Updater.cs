using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Khiffa
{
    // Keeps the program current from this repository's GitHub releases.
    // A file is installed only if it came over https from GitHub, matches the sha256 GitHub publishes for it,
    // and really is a newer Khiffa.
    public static class Updater
    {
        const string Api = "https://api.github.com/repos/jasoom-299/khiffa/releases/latest", Asset = "Khiffa.exe";
        public static string Exe { get { return Assembly.GetExecutingAssembly().Location; } }
        public static Version Current { get { return Short(Assembly.GetExecutingAssembly().GetName().Version); } }
        static Version Short(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

        public class Release { public Version Version; public string Url, Sha256; }

        static byte[] Get(string url, int timeoutMs)
        {
            var r = (HttpWebRequest)WebRequest.Create(url); r.UserAgent = "Khiffa/" + Current; r.Timeout = r.ReadWriteTimeout = timeoutMs; r.Accept = "*/*";
            using (var a = (HttpWebResponse)r.GetResponse())
            {
                string h = a.ResponseUri.Host;
                if (a.ResponseUri.Scheme != "https" || !(h == "github.com" || h == "api.github.com" || h.EndsWith(".githubusercontent.com"))) throw new Exception("unexpected host " + h);
                using (var s = a.GetResponseStream()) using (var m = new MemoryStream())
                {
                    var buf = new byte[65536]; int n; while ((n = s.Read(buf, 0, buf.Length)) > 0) { m.Write(buf, 0, n); if (m.Length > 50 << 20) throw new Exception("file too big"); }
                    return m.ToArray();
                }
            }
        }

        public static Release Parse(string json)
        {
            var o = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json); Version v;
            if (!Version.TryParse(((o["tag_name"] as string) ?? "").TrimStart('v'), out v)) return null;
            foreach (Dictionary<string, object> a in (object[])o["assets"])
            {
                if ((a["name"] as string) != Asset) continue;
                object d; a.TryGetValue("digest", out d); var m = Regex.Match(d as string ?? "", "^sha256:([0-9a-f]{64})$");
                if (!m.Success) return null;
                return new Release { Version = Short(v), Url = (string)a["browser_download_url"], Sha256 = m.Groups[1].Value };
            }
            return null;
        }

        // null when already current
        public static Release Check(int timeoutMs = 8000)
        {
            var r = Parse(System.Text.Encoding.UTF8.GetString(Get(Api, timeoutMs)));
            return r != null && r.Version > Current ? r : null;
        }

        public static void Install(Release r) { Swap(Get(r.Url, 60000), r, Exe); }

        // windows lets a running exe be renamed, so the new file takes its place and the next start uses it
        public static void Swap(byte[] data, Release r, string exe)
        {
            using (var h = SHA256.Create()) if (BitConverter.ToString(h.ComputeHash(data)).Replace("-", "").ToLowerInvariant() != r.Sha256) throw new Exception("sha256 mismatch");
            string fresh = exe + ".new", old = exe + ".old";
            File.WriteAllBytes(fresh, data);
            try
            {
                var n = AssemblyName.GetAssemblyName(fresh);
                if (n.Name != "Khiffa" || Short(n.Version) != r.Version) throw new Exception("not the expected version");
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Move(fresh, exe); } catch { File.Move(old, exe); throw; }
            }
            catch { try { File.Delete(fresh); } catch { } throw; }
        }

        public static void Restart() { Process.Start(new ProcessStartInfo(Exe, "--updated") { UseShellExecute = false }); }
        public static void CleanUp() { foreach (var x in new[] { ".old", ".new" }) try { File.Delete(Exe + x); } catch { } }
    }
}
