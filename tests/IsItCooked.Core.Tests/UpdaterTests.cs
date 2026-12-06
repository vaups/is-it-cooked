// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class UpdaterFeedTests
    {
        const string Download = "https://github.com/vaups/is-it-cooked/releases/download/";

        /// <summary>A trimmed-down copy of GitHub's "latest release" answer.</summary>
        static string Feed(string tag = "v2.0.1", string page = "https://github.com/vaups/is-it-cooked/releases/tag/v2.0.1",
                           string portableUrl = Download + "v2.0.1/IsItCooked.exe", string portableDigest = "sha256:ABCDEF0123",
                           string setupUrl = Download + "v2.0.1/IsItCooked-Setup.exe", string extraAssets = "")
        {
            return "{\"tag_name\":" + Json(tag) + ",\"html_url\":" + Json(page) + ",\"draft\":false,\"prerelease\":false,\"assets\":[" +
                   "{\"name\":\"IsItCooked-2.0.1.zip\",\"browser_download_url\":\"" + Download + "v2.0.1/IsItCooked-2.0.1.zip\",\"size\":5000000,\"digest\":\"sha256:0000\"}," +
                   "{\"name\":\"IsItCooked-Setup.exe\",\"browser_download_url\":" + Json(setupUrl) + ",\"size\":5500000,\"digest\":\"sha256:5e7u9\"}," +
                   "{\"name\":\"IsItCooked.exe\",\"browser_download_url\":" + Json(portableUrl) + ",\"size\":5100000,\"digest\":" + Json(portableDigest) + "}" +
                   extraAssets + "]}";
        }

        static string Json(string s) { return s == null ? "null" : "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

        [TestMethod]
        public void PortableCopiesGetThePortableExe()
        {
            var u = Updater.Parse(Feed(), false, false);
            Assert.AreEqual(new Version(2, 0, 1), u.Version);
            Assert.AreEqual("v2.0.1", u.Tag);
            Assert.AreEqual("IsItCooked.exe", u.AssetName);
            Assert.AreEqual(Download + "v2.0.1/IsItCooked.exe", u.AssetUrl);
            Assert.AreEqual(5100000L, u.Size);
            Assert.AreEqual("abcdef0123", u.Sha256, "the checksum is compared in lower case");
            Assert.AreEqual("https://github.com/vaups/is-it-cooked/releases/tag/v2.0.1", u.PageUrl);
        }

        [TestMethod]
        public void InstalledCopiesGetTheSetup()
        {
            var u = Updater.Parse(Feed(), false, true);
            Assert.AreEqual("IsItCooked-Setup.exe", u.AssetName);
            Assert.AreEqual(Download + "v2.0.1/IsItCooked-Setup.exe", u.AssetUrl);
            Assert.AreEqual(5500000L, u.Size);
        }

        [TestMethod]
        public void AssetNamesAreMatchedWhateverTheCase()
        {
            string json = Feed().Replace("\"name\":\"IsItCooked.exe\"", "\"name\":\"isitcooked.EXE\"");
            Assert.IsNotNull(Updater.Parse(json, false, false).AssetUrl);
        }

        [TestMethod]
        public void TagsWithOrWithoutVAreRead()
        {
            Assert.AreEqual(new Version(2, 0, 1), Updater.Parse(Feed(tag: "2.0.1"), false, false).Version);
            Assert.AreEqual(new Version(10, 2, 0), Updater.Parse(Feed(tag: "V10.2"), false, false).Version);
            Assert.AreEqual(new Version(2, 0, 1), Updater.Parse(Feed(tag: "v2.0.1.0"), false, false).Version, "a fourth part is ignored");
        }

        [TestMethod]
        public void TagsThatAreNotVersionsAreRejected()
        {
            foreach (string tag in new[] { "v2.0.0-beta.1", "latest", "", null })
                Assert.ThrowsExactly<InvalidDataException>(() => Updater.Parse(Feed(tag: tag), false, false), tag ?? "(no tag)");
        }

        [TestMethod]
        public void RepliesThatAreNotAReleaseAreRejected()
        {
            Assert.ThrowsExactly<InvalidDataException>(() => Updater.Parse("[]", false, false));
            Assert.ThrowsExactly<InvalidDataException>(() => Updater.Parse("\"text\"", false, false));
            Assert.ThrowsExactly<InvalidDataException>(() => Updater.Parse("{\"message\":\"API rate limit exceeded\"}", false, false));
            Assert.Throws<ArgumentException>(() => Updater.Parse("<html>GitHub is down</html>", false, false));
        }

        [TestMethod]
        public void ReleasesWithoutTheFileOfferNothingToDownload()
        {
            var u = Updater.Parse("{\"tag_name\":\"v2.0.1\",\"html_url\":\"https://github.com/vaups/is-it-cooked/releases/tag/v2.0.1\"}", false, false);
            Assert.AreEqual(new Version(2, 0, 1), u.Version);
            Assert.IsNull(u.AssetUrl);
            Assert.IsNull(u.Sha256);
        }

        [TestMethod]
        public void OnlySha256ChecksumsAreUsed()
        {
            Assert.IsNull(Updater.Parse(Feed(portableDigest: null), false, false).Sha256);
            Assert.IsNull(Updater.Parse(Feed(portableDigest: "sha1:abcdef"), false, false).Sha256);
            Assert.IsNull(Updater.Parse(Feed(portableDigest: "abcdef"), false, false).Sha256);
            Assert.AreEqual("ab12", Updater.Parse(Feed(portableDigest: "SHA256: AB12 "), false, false).Sha256);
        }

        [TestMethod]
        public void FilesFromAnywhereElseAreNeverOffered()
        {
            foreach (string url in new[]
            {
                "http://github.com/vaups/is-it-cooked/releases/download/v2.0.1/IsItCooked.exe",
                "https://github.com/vaups/is-it-cooked-fork/releases/download/v2.0.1/IsItCooked.exe",
                "https://github.com/someone/is-it-cooked/releases/download/v2.0.1/IsItCooked.exe",
                "https://github.com.example.net/vaups/is-it-cooked/releases/download/v2.0.1/IsItCooked.exe",
                "https://github.com/vaups/is-it-cooked/releases/download/../../../evil/repo/releases/download/v1/IsItCooked.exe",
                "file:///C:/Users/Public/IsItCooked.exe",
                "",
            })
            {
                var u = Updater.Parse(Feed(portableUrl: url), false, false);
                Assert.IsNull(u.AssetUrl, url);
                Assert.IsNull(u.Sha256, url);
            }
        }

        [TestMethod]
        public void ReleasePagesOutsideTheRepositoryFallBackToTheReleasesPage()
        {
            const string fallback = "https://github.com/vaups/is-it-cooked/releases/latest";
            Assert.AreEqual(fallback, Updater.Parse(Feed(page: "https://evil.example/vaups/is-it-cooked/releases/tag/v2.0.1"), false, false).PageUrl);
            Assert.AreEqual(fallback, Updater.Parse(Feed(page: "http://github.com/vaups/is-it-cooked/releases/tag/v2.0.1"), false, false).PageUrl);
            Assert.AreEqual(fallback, Updater.Parse(Feed(page: "https://github.com/vaups/is-it-cooked/../other/releases"), false, false).PageUrl);
            Assert.AreEqual(fallback, Updater.Parse(Feed(page: null), false, false).PageUrl);
        }
    }

    [TestClass]
    public class UpdaterTrustTests
    {
        [TestMethod]
        public void OnlyThisRepositorysReleaseFilesAreTrusted()
        {
            Assert.IsTrue(Updater.IsTrustedDownload("https://github.com/vaups/is-it-cooked/releases/download/v2.0.1/IsItCooked.exe", false));
            Assert.IsTrue(Updater.IsTrustedDownload("https://GitHub.com/Vaups/Is-It-Cooked/releases/download/v2.0.1/IsItCooked.exe", false), "GitHub names ignore case");
            Assert.IsFalse(Updater.IsTrustedDownload("https://user@github.com/vaups/is-it-cooked/releases/download/v2.0.1/IsItCooked.exe", false));
            Assert.IsFalse(Updater.IsTrustedDownload("https://github.com:8443/vaups/is-it-cooked/releases/download/v2.0.1/IsItCooked.exe", false));
            Assert.IsFalse(Updater.IsTrustedDownload("https://github.com/vaups/is-it-cooked/releases/download%2F..%2F..%2Fx/IsItCooked.exe", false));
            Assert.IsFalse(Updater.IsTrustedDownload("https://objects.githubusercontent.com/vaups/is-it-cooked/releases/download/x.exe", false));
            Assert.IsFalse(Updater.IsTrustedDownload("not a url", false));
            Assert.IsFalse(Updater.IsTrustedDownload(null, false));
        }

        [TestMethod]
        public void TestFeedsMayOnlyPointAtLocalFiles()
        {
            Assert.IsTrue(Updater.IsTrustedDownload("file:///C:/temp/feed/IsItCooked.exe", true));
            Assert.IsFalse(Updater.IsTrustedDownload("https://github.com/vaups/is-it-cooked/releases/download/v2.0.1/IsItCooked.exe", true));
            Assert.IsFalse(Updater.IsTrustedDownload("http://localhost/IsItCooked.exe", true));
        }

        [TestMethod]
        public void TheTestFeedSettingOnlyAcceptsFileUrls()
        {
            Assert.AreEqual("file:///C:/temp/feed.json", Updater.TestFeedFrom("file:///C:/temp/feed.json"));
            Assert.AreEqual("FILE:///C:/temp/feed.json", Updater.TestFeedFrom("FILE:///C:/temp/feed.json"));
            Assert.IsNull(Updater.TestFeedFrom("https://example.com/feed.json"));
            Assert.IsNull(Updater.TestFeedFrom("C:\\temp\\feed.json"));
            Assert.IsNull(Updater.TestFeedFrom(""));
            Assert.IsNull(Updater.TestFeedFrom(null));
        }

        [TestMethod]
        public void ATestFeedOffersItsLocalFilesButNotGitHubs()
        {
            string json = "{\"tag_name\":\"v9.0.0\",\"assets\":[{\"name\":\"IsItCooked.exe\",\"browser_download_url\":\"file:///C:/temp/IsItCooked.exe\",\"digest\":\"sha256:aa\"}]}";
            Assert.AreEqual("file:///C:/temp/IsItCooked.exe", Updater.Parse(json, true, false).AssetUrl);
            Assert.IsNull(Updater.Parse(json, false, false).AssetUrl);
        }
    }

    [TestClass]
    public class UpdaterVersionTests
    {
        [TestMethod]
        public void ThisBuildsVersionIsTheAssemblyVersionWithoutTheFourthPart()
        {
            var v = typeof(Updater).Assembly.GetName().Version;
            Assert.AreEqual(0, v.Revision, "assembly versions must be x.y.z.0: the 1.1.x updater compares them with the tag");
            Assert.AreEqual(new Version(v.Major, v.Minor, v.Build), Updater.Current);
            Assert.AreEqual(v.Major + "." + v.Minor + "." + v.Build, AppInfo.Version);
        }

        [TestMethod]
        public void VersionsCompareAsNumbers()
        {
            Assert.IsTrue(new Version(2, 0, 0) > Updater.Trim(new Version(1, 1, 0, 0)));
            Assert.IsTrue(new Version(1, 10, 0) > new Version(1, 9, 9));
            Assert.AreEqual(new Version(2, 0, 0), Updater.Trim(new Version(2, 0, 0, 0)));
            Assert.AreEqual(new Version(2, 0, 0), Updater.Trim(new Version(2, 0)), "a missing patch number counts as 0");
        }

        [TestMethod]
        public void InstalledCopiesAreRecognisedByTheirFolder()
        {
            string root = Path.Combine(Path.GetTempPath(), "IsItCooked.Tests", Guid.NewGuid().ToString("N"));
            string installed = Path.Combine(root, "IsItCooked"), portable = Path.Combine(root, "Tools"), noUninstaller = Path.Combine(root, "b", "IsItCooked");
            try
            {
                Directory.CreateDirectory(installed); File.WriteAllText(Path.Combine(installed, "Uninstall.exe"), "");
                Directory.CreateDirectory(portable); File.WriteAllText(Path.Combine(portable, "Uninstall.exe"), "");
                Directory.CreateDirectory(noUninstaller);
                Assert.IsTrue(Updater.IsInstallFolder(installed));
                Assert.IsFalse(Updater.IsInstallFolder(portable), "a portable copy in another folder");
                Assert.IsFalse(Updater.IsInstallFolder(noUninstaller), "an IsItCooked folder without Uninstall.exe");
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }
    }

    /// <summary>The download is only handed over when its SHA-256 and its version both match the release.</summary>
    [TestClass]
    public class UpdaterDownloadTests
    {
        string root, source, target;
        readonly List<string> log = new List<string>();

        [TestInitialize]
        public void Init()
        {
            root = Path.Combine(Path.GetTempPath(), "IsItCooked.Tests", Guid.NewGuid().ToString("N"));
            target = Path.Combine(root, "update");
            Directory.CreateDirectory(root);
            // Any .NET assembly will do as the "new version": this engine DLL has this build's version.
            source = Path.Combine(root, "IsItCooked.exe");
            File.Copy(typeof(Updater).Assembly.Location, source);
        }

        [TestCleanup]
        public void Cleanup() { try { Directory.Delete(root, true); } catch { } }

        UpdateInfo Release(string sha256 = null, Version version = null)
        {
            return new UpdateInfo
            {
                Version = version ?? Updater.Current, Tag = "v" + (version ?? Updater.Current), AssetName = "IsItCooked.exe",
                AssetUrl = new Uri(source).AbsoluteUri, Size = new FileInfo(source).Length, Sha256 = sha256 ?? Sha256(source)
            };
        }

        static string Sha256(string path)
        {
            using (var s = File.OpenRead(path)) using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
        }

        string Get(UpdateInfo u) { return Updater.Download(u, log.Add, pct => { }, target); }

        [TestMethod]
        public void AMatchingFileIsAccepted()
        {
            var progress = new List<int>();
            string file = Updater.Download(Release(), log.Add, progress.Add, target);
            Assert.IsNotNull(file, string.Join(" | ", log));
            Assert.AreEqual(Sha256(source), Sha256(file));
            Assert.AreEqual(100, progress[progress.Count - 1]);
            StringAssert.Contains(string.Join(" | ", log), "Download checked");
        }

        [TestMethod]
        public void ATamperedFileIsRefusedAndDeleted()
        {
            var u = Release();
            using (var f = File.OpenWrite(source)) { f.Seek(-1, SeekOrigin.End); f.WriteByte(0x42); }   // changed after the checksum was published
            Assert.IsNull(Get(u));
            StringAssert.Contains(string.Join(" | ", log), "doesn't match the SHA-256 checksum");
            Assert.AreEqual(0, Directory.Exists(target) ? Directory.GetFiles(target).Length : 0, "nothing is left behind");
        }

        [TestMethod]
        public void AFileWithTheWrongVersionIsRefused()
        {
            Assert.IsNull(Get(Release(version: new Version(9, 9, 9))));
            StringAssert.Contains(string.Join(" | ", log), "not 9.9.9");
            Assert.AreEqual(0, Directory.GetFiles(target).Length);
        }

        [TestMethod]
        public void NothingIsDownloadedWithoutAChecksumOrATrustedLink()
        {
            Assert.IsNull(Get(Release(sha256: "")));
            StringAssert.Contains(log[log.Count - 1], "can't be verified");
            var noLink = Release(); noLink.AssetUrl = null;
            Assert.IsNull(Get(noLink));
            StringAssert.Contains(log[log.Count - 1], "Get it from the release page");
            Assert.IsFalse(Directory.Exists(target), "nothing was even started");
        }
    }
}
