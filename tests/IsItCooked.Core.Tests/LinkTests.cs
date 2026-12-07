// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Net;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    /// <summary>
    /// Checks that every link the app can open still works: its own links and every page in <see cref="LinkTable"/>.
    /// Goes online, so it only runs with .\build.ps1 -CheckLinks (which sets ISITCOOKED_CHECK_LINKS=1); otherwise these
    /// tests are skipped. The app itself never does this.
    /// </summary>
    [TestClass]
    public class LinkTests
    {
        public static IEnumerable<object[]> Links
        {
            get
            {
                foreach (var u in new[]
                {
                    AppInfo.RepoUrl,
                    AppInfo.RepoUrl + "/releases/latest",
                    AppInfo.RepoUrl + "/blob/main/docs/TUTORIAL.md",
                    AppInfo.RepoUrl + "/issues/new/choose",
                    AppInfo.DonateUrl,
                    Updater.LatestUrl,
                    PawnIo.Website,
                    PawnIo.DownloadUrl,
                    "https://github.com/namazso/PawnIO",
                    "https://github.com/LibreHardwareMonitor/LibreHardwareMonitor",
                })
                    yield return new object[] { u };
                // The official pages the findings' buttons open (drivers, drive tools, stop codes, how-tos).
                foreach (var link in LinkTable.All)
                    yield return new object[] { link.Url };
                // The BIOS & drivers page's maker pages, filled with real models.
                foreach (var url in LinkTable.BiosPageSamples())
                    yield return new object[] { url };
            }
        }

        [TestMethod, TestCategory("Links")]
        [DynamicData(nameof(Links))]
        public void LinkOpens(string url)
        {
            if (Environment.GetEnvironmentVariable("ISITCOOKED_CHECK_LINKS") != "1")
                Assert.Inconclusive("Goes online: run .\build.ps1 -CheckLinks to check links.");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpStatusCode status;
            try
            {
                status = Request(url, "HEAD");
                if (status == HttpStatusCode.MethodNotAllowed || status == HttpStatusCode.NotFound) status = Request(url, "GET");
            }
            catch (WebException ex) when (ex.Status == WebExceptionStatus.Timeout)
            {
                // Some sites (acer.com) never answer scripts at all, not even their home page.
                Assert.Inconclusive(url + " didn't answer in 20 s: the site may block automated checks, so open it in a browser.");
                return;
            }
            if (status == HttpStatusCode.Forbidden || status == (HttpStatusCode)429 || status == HttpStatusCode.ServiceUnavailable)
                Assert.Inconclusive(url + " answered " + (int)status + ": the site blocks automated checks, so open it in a browser.");
            Assert.IsTrue((int)status >= 200 && (int)status < 300, url + " answered " + (int)status);
        }

        static HttpStatusCode Request(string url, string method)
        {
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.Method = method;
            r.AllowAutoRedirect = true;
            r.Timeout = 20000;
            r.UserAgent = "IsItCooked-link-check";
            try { using (var resp = (HttpWebResponse)r.GetResponse()) return resp.StatusCode; }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                if (resp == null) throw;
                using (resp) return resp.StatusCode;
            }
        }
    }
}
