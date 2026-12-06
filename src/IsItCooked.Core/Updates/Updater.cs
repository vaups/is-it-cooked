// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace IsItCooked
{
    /// <summary>A release on GitHub, and the file this copy of the app would update itself with.</summary>
    public class UpdateInfo
    {
        public Version Version;
        public string Tag, PageUrl, AssetName, AssetUrl, Sha256;
        public long Size;
    }

    /// <summary>
    /// Keeps the app up to date from this repository's GitHub releases.
    /// - Checking reads the latest release from GitHub's public API. Nothing about the PC is sent.
    /// - Installing only happens when the user clicks "Update now". The file is downloaded over HTTPS from this
    ///   repository's releases, and it is used only if its SHA-256 matches the digest GitHub publishes for it and
    ///   its version matches the release.
    /// - Installed copies run the new IsItCooked-Setup.exe silently, so Uninstall.exe and the Settings > Apps entry
    ///   are updated too. Portable copies swap IsItCooked.exe in place.
    /// The release files must keep their names (IsItCooked-Setup.exe and IsItCooked.exe), because this looks for them.
    /// </summary>
    public static class Updater
    {
        public const string LatestUrl = "https://api.github.com/repos/vaups/is-it-cooked/releases/latest";
        public const string SetupAsset = "IsItCooked-Setup.exe", PortableAsset = "IsItCooked.exe";
        const string DownloadPrefix = "https://github.com/vaups/is-it-cooked/releases/download/";
        const string SettingsKey = @"Software\IsItCooked";

        /// <summary>This copy's version (major.minor.patch).</summary>
        public static Version Current { get { return Trim(typeof(Updater).Assembly.GetName().Version); } }

        internal static Version Trim(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

        /// <summary>The running exe.</summary>
        public static string ExePath { get { return Assembly.GetEntryAssembly().Location; } }

        /// <summary>True when the setup wizard installed this copy: it sits in an IsItCooked folder next to Uninstall.exe.</summary>
        public static bool IsInstalled { get { return IsInstallFolder(Path.GetDirectoryName(ExePath)); } }

        internal static bool IsInstallFolder(string dir)
        {
            return string.Equals(Path.GetFileName(dir), "IsItCooked", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(dir, "Uninstall.exe"));
        }

        /// <summary>Test hook: ISITCOOKED_UPDATE_FEED=file:///... reads release info from a local file instead of GitHub.</summary>
        static string TestFeed { get { return TestFeedFrom(Environment.GetEnvironmentVariable("ISITCOOKED_UPDATE_FEED")); } }

        /// <summary>Only local files can stand in for GitHub: anything that isn't a file: URL is ignored.</summary>
        internal static string TestFeedFrom(string value)
        {
            return !string.IsNullOrEmpty(value) && value.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? value : null;
        }

        /// <summary>
        /// Where an update may be downloaded from: this repository's release files on GitHub over HTTPS, or, with a test feed,
        /// local files only. The URL is normalised first, so "..", odd casing or escapes can't point it somewhere else.
        /// </summary>
        internal static bool IsTrustedDownload(string url, bool testFeed)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (testFeed) return u.IsFile;
            return u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && string.IsNullOrEmpty(u.UserInfo)
                && u.AbsoluteUri.StartsWith(DownloadPrefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The release page to open in the browser: GitHub's link when it is inside this repository, otherwise the latest-release page.</summary>
        internal static string SafePageUrl(string page)
        {
            Uri u;
            string fallback = AppInfo.RepoUrl + "/releases/latest";
            if (string.IsNullOrEmpty(page) || !Uri.TryCreate(page, UriKind.Absolute, out u)) return fallback;
            return u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && string.IsNullOrEmpty(u.UserInfo)
                && u.AbsoluteUri.StartsWith(AppInfo.RepoUrl + "/", StringComparison.OrdinalIgnoreCase) ? u.AbsoluteUri : fallback;
        }

        /// <summary>"Check for updates when the app starts" (About page). On unless the user turns it off.</summary>
        public static bool AutoCheck
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(SettingsKey))
                    {
                        object v = k == null ? null : k.GetValue("CheckForUpdates");
                        return !(v is int) || (int)v != 0;
                    }
                }
                catch { return true; }
            }
            set
            {
                try { using (var k = Registry.CurrentUser.CreateSubKey(SettingsKey)) k.SetValue("CheckForUpdates", value ? 1 : 0, RegistryValueKind.DWord); }
                catch { }
            }
        }

        /// <summary>WebClient with timeouts. Headers are set on HTTP requests only, so file:// test feeds work too.</summary>
        class Web : WebClient
        {
            readonly int timeout;
            public string Accept;
            public Web(int timeoutMs) { timeout = timeoutMs; Encoding = Encoding.UTF8; }

            protected override WebRequest GetWebRequest(Uri address)
            {
                var r = base.GetWebRequest(address);
                r.Timeout = timeout;
                var h = r as HttpWebRequest;
                if (h != null)
                {
                    h.ReadWriteTimeout = timeout;
                    h.UserAgent = "IsItCooked/" + Current;
                    if (Accept != null) h.Accept = Accept;
                }
                return r;
            }
        }

        /// <summary>Reads the latest release from GitHub. Throws when GitHub can't be reached or the reply makes no sense.</summary>
        public static UpdateInfo Latest()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string feed = TestFeed ?? LatestUrl;
            string json;
            using (var wc = new Web(15000) { Accept = "application/vnd.github+json" }) json = wc.DownloadString(feed);
            return Parse(json, feed != LatestUrl);
        }

        /// <summary>The latest release when it is newer than this copy, otherwise null.</summary>
        public static UpdateInfo Check()
        {
            var u = Latest();
            return u.Version > Current ? u : null;
        }

        static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v != null ? v.ToString() : null;
        }

        static UpdateInfo Parse(string json, bool testFeed) { return Parse(json, testFeed, IsInstalled); }

        /// <summary>Reads GitHub's latest-release answer. installed picks the file: IsItCooked-Setup.exe, or IsItCooked.exe for portable copies.</summary>
        internal static UpdateInfo Parse(string json, bool testFeed, bool installed)
        {
            var root = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("GitHub sent an unexpected reply.");
            string tag = Str(root, "tag_name");
            Version v;
            if (tag == null || !Version.TryParse(tag.TrimStart('v', 'V'), out v))
                throw new InvalidDataException("the latest release has no version number (" + (tag ?? "none") + ")");

            var u = new UpdateInfo
            {
                Version = Trim(v), Tag = tag,
                PageUrl = SafePageUrl(Str(root, "html_url")),
                AssetName = installed ? SetupAsset : PortableAsset
            };

            object list;
            if (!root.TryGetValue("assets", out list) || !(list is object[])) return u;
            foreach (var item in (object[])list)
            {
                var a = item as Dictionary<string, object>;
                if (a == null || !string.Equals(Str(a, "name"), u.AssetName, StringComparison.OrdinalIgnoreCase)) continue;
                string url = Str(a, "browser_download_url");
                if (!IsTrustedDownload(url, testFeed)) break;   // never download from anywhere else
                u.AssetUrl = new Uri(url).AbsoluteUri;
                long size;
                if (long.TryParse(Str(a, "size"), out size)) u.Size = size;
                string digest = Str(a, "digest");
                if (digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) u.Sha256 = digest.Substring(7).Trim().ToLowerInvariant();
                break;
            }
            return u;
        }

        static string UpdateDir { get { return Path.Combine(Path.GetTempPath(), "IsItCooked", "update"); } }

        /// <summary>Downloads the update and checks it. Returns the file's path, or null (the reason is logged).</summary>
        public static string Download(UpdateInfo u, Action<string> log, Action<int> progress) { return Download(u, log, progress, UpdateDir); }

        internal static string Download(UpdateInfo u, Action<string> log, Action<int> progress, string folder)
        {
            if (u.AssetUrl == null) { log("This release has no " + u.AssetName + " to download. Get it from the release page instead."); return null; }
            if (string.IsNullOrEmpty(u.Sha256)) { log("GitHub didn't publish a checksum for " + u.AssetName + ", so it can't be verified. Get it from the release page instead."); return null; }
            string path = Path.Combine(folder, Path.GetFileNameWithoutExtension(u.AssetName) + "-" + u.Version + ".exe");
            try
            {
                Directory.CreateDirectory(folder);
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                log("Downloading " + u.AssetName + " " + u.Version + " from GitHub...");
                using (var sha = SHA256.Create())
                using (var wc = new Web(60000))
                using (var src = wc.OpenRead(u.AssetUrl))
                using (var dst = File.Create(path))
                {
                    var buf = new byte[81920];
                    long done = 0;
                    int n, last = -1;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        dst.Write(buf, 0, n);
                        sha.TransformBlock(buf, 0, n, null, 0);
                        done += n;
                        int pct = u.Size > 0 ? (int)Math.Min(100, done * 100 / u.Size) : 0;
                        if (pct != last) { last = pct; progress(pct); }
                    }
                    sha.TransformFinalBlock(buf, 0, 0);
                    string got = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
                    if (got != u.Sha256) throw new InvalidDataException("the file doesn't match the SHA-256 checksum GitHub published for it");
                }
                var fileVersion = Trim(AssemblyName.GetAssemblyName(path).Version);   // reads metadata only, runs nothing
                if (fileVersion != u.Version) throw new InvalidDataException("the file is version " + fileVersion + ", not " + u.Version);
                log("Download checked: its SHA-256 matches GitHub's and it is version " + fileVersion + ".");
                return path;
            }
            catch (Exception ex)
            {
                log("The update download failed: " + ex.Message + ". Nothing was changed.");
                try { File.Delete(path); } catch { }
                return null;
            }
        }

        /// <summary>
        /// Installs a downloaded, checked update. Returns true when the app must now close: the new setup (installed
        /// copies) or the new exe (portable copies) has been started. Returns false when nothing could be started;
        /// the log then says why, or that the user only has to reopen the app.
        /// </summary>
        public static bool Apply(string file, Action<string> log)
        {
            string exe = ExePath, dir = Path.GetDirectoryName(exe);
            try
            {
                if (IsInstalled)
                {
                    // The setup waits for this process to exit, updates the install folder, then reopens the app.
                    string args = string.Format("/silent /update /relaunch /waitpid:{0} \"/dir:{1}\" \"/log:{2}\"",
                        Process.GetCurrentProcess().Id, dir, Path.Combine(UpdateDir, "update.log"));
                    Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false, WorkingDirectory = UpdateDir });
                    log("Installing the update. The app will close and reopen in a few seconds.");
                    return true;
                }

                // Portable: Windows lets a running exe be renamed (not deleted), so move it aside and put the new one in its place.
                string old = exe + ".old";
                try { File.Delete(old); } catch { }
                File.Move(exe, old);
                try { Copy(file, exe); }
                catch { File.Move(old, exe); throw; }
                try { File.Delete(file); } catch { }
                try
                {
                    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = dir });
                    log("Updated. Opening the new version...");
                    return true;
                }
                catch (Exception ex)
                {
                    log("Updated to " + Trim(AssemblyName.GetAssemblyName(exe).Version) + ", but it couldn't reopen (" + ex.Message + "). Close the app and open it again.");
                    return false;
                }
            }
            catch (Exception ex)
            {
                log("The update couldn't be installed: " + ex.Message + ". Your current version still works.");
                return false;
            }
        }

        /// <summary>Copies with a few retries, because antivirus often scans a freshly downloaded exe for a moment.</summary>
        static void Copy(string from, string to)
        {
            for (int attempt = 1; ; attempt++)
            {
                try { File.Copy(from, to); return; }
                catch (IOException)
                {
                    if (attempt >= 5) throw;
                    Thread.Sleep(1000);
                }
            }
        }

        /// <summary>Called at startup: removes what an earlier update left behind (the old exe and downloaded files).</summary>
        public static void CleanUp()
        {
            var t = new Thread(() =>
            {
                Thread.Sleep(5000);   // the previous version and the setup may still be closing
                try { File.Delete(ExePath + ".old"); } catch { }
                try { foreach (var f in Directory.GetFiles(UpdateDir, "*.exe")) try { File.Delete(f); } catch { } } catch { }
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
