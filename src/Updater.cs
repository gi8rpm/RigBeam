using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

namespace RigBeam
{
    /// <summary>
    /// Keeps RigBeam up to date from its GitHub releases. Every release has a small file, latest.txt, with the version
    /// and the SHA-256 of the installer. A newer installer is downloaded in the background and checked. It is run when
    /// the user chooses "Restart to update", or the next time RigBeam starts, never in the middle of operating.
    /// </summary>
    public sealed class Updater : IDisposable
    {
        public const string Repository = "gi8rpm/RigBeam";
#if UPDATE_TEST
        static readonly string Releases = Environment.GetEnvironmentVariable("RIGBEAM_TEST_RELEASES");
        const int FirstCheckMs = 2000;
#else
        const string Releases = "https://github.com/" + Repository + "/releases";
        const int FirstCheckMs = 15000;
#endif
        const int CheckEveryMs = 4 * 60 * 60 * 1000;
        const long MaxBytes = 200L * 1024 * 1024;

        readonly AppConfig config;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        volatile bool stopping, requested;

        /// <summary>Version that is downloaded and ready to install, or "".</summary>
        public volatile string Ready = "";
        public volatile string Status = "";

        static string Folder
        {
            get { return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RigBeam"), "updates"); }
        }
        static string Installer { get { return Path.Combine(Folder, "RigBeam-Setup.exe"); } }
        static string Note { get { return Path.Combine(Folder, "ready.txt"); } }  // version, SHA-256, times tried

        public static Version Current { get { return Normal(Assembly.GetExecutingAssembly().GetName().Version); } }
        static Version Normal(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

        public Updater(AppConfig c)
        {
            config = c;
            Thread t = new Thread(Run);
            t.IsBackground = true;
            t.Name = "Updates";
            t.Start();
        }

        public void CheckNow() { requested = true; Status = "Checking..."; wake.Set(); }
        public void Dispose() { stopping = true; wake.Set(); }

        void Run()
        {
            wake.WaitOne(FirstCheckMs);
            while (!stopping)
            {
                if (requested || config.AutoUpdate)
                {
                    requested = false;
                    try { Check(); }
                    catch (Exception e)
                    {
                        WebException w = e as WebException;
                        HttpWebResponse r = w == null ? null : w.Response as HttpWebResponse;
                        Status = r != null && r.StatusCode == HttpStatusCode.NotFound ? "No release has been published yet" : "Could not check for updates";
                        Log.Write("Update check failed: " + e.Message);
                    }
                }
                wake.WaitOne(CheckEveryMs);
            }
        }

        void Check()
        {
            string text;
            using (MemoryStream m = new MemoryStream())
            {
                Download(Releases + "/latest/download/latest.txt", m, 4096);
                text = System.Text.Encoding.ASCII.GetString(m.ToArray());
            }
            Version version;
            string hash;
            if (!ParseLatest(text, out version, out hash)) throw new InvalidDataException("latest.txt is not valid");
            if (version <= Current) { Ready = ""; Status = "Up to date"; return; }

            string oldHash;
            Version oldVersion;
            int tries;
            bool have = ReadNote(out oldVersion, out oldHash, out tries) && oldVersion == version && oldHash == hash;
            if (!have || !File.Exists(Installer) || Hash(Installer) != hash)
            {
                Status = "Downloading " + version;
                Directory.CreateDirectory(Folder);
                string part = Installer + ".part";
                using (FileStream f = File.Create(part)) Download(Releases + "/download/v" + version + "/RigBeam-Setup.exe", f, MaxBytes);
                if (Hash(part) != hash) { File.Delete(part); throw new InvalidDataException("the download is damaged"); }
                File.Delete(Note);
                File.Delete(Installer);
                File.Move(part, Installer);
                File.WriteAllText(Note, version + " " + hash + " 0");
                Log.Write("Update " + version + " downloaded");
            }
            Ready = version.ToString();
            Status = "Version " + version + " is ready";
        }

        public static bool ParseLatest(string text, out Version version, out string hash)
        {
            version = null;
            hash = "";
            Match m = Regex.Match(text.Trim(), @"^(\d{1,5}\.\d{1,5}\.\d{1,5})\s+([0-9a-fA-F]{64})$");
            if (!m.Success) return false;
            version = new Version(m.Groups[1].Value);
            hash = m.Groups[2].Value.ToLowerInvariant();
            return true;
        }

        static void Download(string url, Stream to, long limit)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2; .NET 4.5 does not use it by default
            HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
            q.UserAgent = "RigBeam/" + Current;
            q.Timeout = 20000;
            q.ReadWriteTimeout = 30000;
            q.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            using (WebResponse r = q.GetResponse())
            using (Stream s = r.GetResponseStream())
            {
                byte[] b = new byte[65536];
                long total = 0;
                int n;
                while ((n = s.Read(b, 0, b.Length)) > 0)
                {
                    total += n;
                    if (total > limit) throw new InvalidDataException("the download is too large");
                    to.Write(b, 0, n);
                }
            }
        }

        static string Hash(string file)
        {
            using (SHA256 h = SHA256.Create())
            using (FileStream f = File.OpenRead(file))
                return BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        static bool ReadNote(out Version version, out string hash, out int tries)
        {
            version = null; hash = ""; tries = 0;
            try
            {
                string text = File.ReadAllText(Note).Trim();
                int cut = text.LastIndexOf(' ');
                return cut > 0 && int.TryParse(text.Substring(cut + 1), out tries) && ParseLatest(text.Substring(0, cut), out version, out hash);
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Starts the downloaded installer, which waits for RigBeam to close, updates it and opens it again.
        /// Returns true if RigBeam should close now. Gives up on a version that was tried twice.
        /// </summary>
        public static bool Install(bool atStartup)
        {
            try
            {
                Version version;
                string hash;
                int tries;
                if (!ReadNote(out version, out hash, out tries) || !File.Exists(Installer)) return false;
                if (version <= Current) { File.Delete(Note); File.Delete(Installer); return false; }
                if (atStartup && tries >= 2) return false;
                if (Hash(Installer) != hash) { File.Delete(Note); File.Delete(Installer); return false; }
                File.WriteAllText(Note, version + " " + hash + " " + (tries + 1));
                Log.Write("Installing update " + version);
                ProcessStartInfo i = new ProcessStartInfo(Installer, "/S /UPDATE");
                i.UseShellExecute = false;
                i.WorkingDirectory = Folder;
                Process.Start(i);
                return true;
            }
            catch (Exception e) { Log.Write("Update could not be installed: " + e.Message); return false; }
        }
    }
}
