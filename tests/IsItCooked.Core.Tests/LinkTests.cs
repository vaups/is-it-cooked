// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Net;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    /// <summary>
    /// Checks that every link the app can open still works. Goes online, so it only runs with .\build.ps1 -CheckLinks
    /// (which sets ISITCOOKED_CHECK_LINKS=1); otherwise these tests are skipped. The app itself never does this.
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
            }
        }

        [TestMethod, TestCategory("Links")]
        [DynamicData(nameof(Links))]
        public void LinkOpens(string url)
        {
            if (Environment.GetEnvironmentVariable("ISITCOOKED_CHECK_LINKS") != "1")
                Assert.Inconclusive("Goes online: run .\build.ps1 -CheckLinks to check links.");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpStatusCode status = Request(url, "HEAD");
            if (status == HttpStatusCode.MethodNotAllowed || status == HttpStatusCode.NotFound) status = Request(url, "GET");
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
