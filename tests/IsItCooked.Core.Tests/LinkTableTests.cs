// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    /// <summary>The rules every link in <see cref="LinkTable"/> must follow. Whether each still opens: LinkTests (online).</summary>
    [TestClass]
    public class LinkTableTests
    {
        /// <summary>Official vendor and project sites. A new site belongs here only after someone checked it is the vendor's own.</summary>
        static readonly string[] OfficialSites =
        {
            "microsoft.com", "nvidia.com", "amd.com", "intel.com", "wagnardsoft.com", "memtest.org", "samsung.com", "sandisk.com",
            "crucial.com", "kingston.com", "seagate.com", "skhynix.com", "solidigm.com", "kioxia.com",
        };

        static readonly string[] TrackingKeys = { "utm_", "ref", "aff", "cid", "gclid", "fbclid", "mc_", "tag", "source", "campaign", "partner" };

        [TestMethod]
        public void TheTableIsNotEmpty() { Assert.IsTrue(LinkTable.All.Count() >= 20); }

        [TestMethod]
        public void LinksAreUnique()
        {
            var all = LinkTable.All.ToList();
            foreach (var dup in all.GroupBy(l => l.Url.TrimEnd('/'), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                Assert.Fail(dup.Key + " is in the table " + dup.Count() + " times");
            foreach (var dup in all.GroupBy(l => l.Vendor + " / " + l.Purpose).Where(g => g.Count() > 1))
                Assert.Fail(dup.Key + " has " + dup.Count() + " links");
        }

        [TestMethod]
        public void LinksAreHttpsOnOfficialSites()
        {
            foreach (var l in LinkTable.All)
            {
                Uri u;
                Assert.IsTrue(Uri.TryCreate(l.Url, UriKind.Absolute, out u), l.Url);
                Assert.AreEqual("https", u.Scheme, l.Url);
                Assert.IsTrue(OfficialSites.Any(s => u.Host == s || u.Host.EndsWith("." + s)), l.Url + ": not a site on the official list");
                Assert.AreEqual("", u.UserInfo, l.Url);
                Assert.IsTrue(u.IsDefaultPort, l.Url);
            }
        }

        [TestMethod]
        public void LinksHaveNoTrackingParameters()
        {
            foreach (var l in LinkTable.All)
            {
                var u = new Uri(l.Url);
                // Official pages open fine without a query string; one is where tracking and affiliate codes hide.
                Assert.AreEqual("", u.Query, l.Url);
                Assert.AreEqual("", u.Fragment, l.Url);
                string lower = l.Url.ToLowerInvariant();
                foreach (var key in TrackingKeys) Assert.IsFalse(lower.Contains("?" + key) || lower.Contains("&" + key), l.Url + " has " + key);
            }
        }

        [TestMethod]
        public void EveryLinkHasACheckedDate()
        {
            foreach (var l in LinkTable.All)
            {
                DateTime day;
                Assert.IsTrue(DateTime.TryParseExact(l.Checked, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day), l.Url + ": Checked \"" + l.Checked + "\"");
                Assert.IsTrue(day >= new DateTime(2026, 1, 1) && day <= DateTime.Today.AddDays(1), l.Url + ": Checked " + l.Checked);
            }
        }

        [TestMethod]
        public void EveryLinkSaysWhoAndWhatForAndHasAShortButton()
        {
            foreach (var l in LinkTable.All)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(l.Vendor), l.Url);
                Assert.IsFalse(string.IsNullOrWhiteSpace(l.Purpose), l.Url);
                int words = l.Label.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
                Assert.IsTrue(words >= 1 && words <= 3, l.Url + ": \"" + l.Label + "\"");
            }
        }

        [TestMethod]
        public void GpuAndChipsetDriversForEachVendor()
        {
            StringAssert.Contains(LinkTable.GpuDriver("NVIDIA").Url, "nvidia.com");
            StringAssert.Contains(LinkTable.GpuDriver("AMD").Url, "amd.com");
            StringAssert.Contains(LinkTable.GpuDriver("Intel").Url, "intel.com");
            StringAssert.Contains(LinkTable.GpuDriver("nvidia").Url, "nvidia.com", "any case");
            StringAssert.Contains(LinkTable.ChipsetDriver("AMD").Url, "amd.com");
            StringAssert.Contains(LinkTable.ChipsetDriver("Intel").Url, "intel.com");
            Assert.IsNull(LinkTable.GpuDriver(null));
            Assert.IsNull(LinkTable.GpuDriver("Matrox"));
            Assert.IsNull(LinkTable.ChipsetDriver("NVIDIA"));
            Assert.AreNotEqual(LinkTable.GpuDriver("AMD").Url, LinkTable.ChipsetDriver("AMD").Url);
        }

        [TestMethod]
        public void DriveToolsByMaker()
        {
            Assert.AreEqual("Samsung Magician", LinkTable.DriveTool("Disk 0: Samsung SSD 980 PRO 1TB (fw 5B2QGXA7)").Label);
            Assert.AreEqual("SanDisk Dashboard", LinkTable.DriveTool("Disk 1: WD_BLACK SN850X 2000GB (fw 620311WD)").Label);
            Assert.AreEqual("Storage Executive", LinkTable.DriveTool("Disk 2: CT2000P3PSSD8 (fw P9CR40A)").Label);
            Assert.IsNull(LinkTable.DriveTool("Disk 3: Generic USB Flash Disk (fw 1.00)"));
            Assert.IsNull(LinkTable.DriveTool(null));
        }

        [TestMethod]
        public void EveryNamedStopCodeHasItsOwnMicrosoftPage()
        {
            foreach (uint code in BugChecks.NamedCodes)
            {
                var link = LinkTable.StopCode(code);
                Assert.AreNotSame(LinkTable.StopCodes, link, string.Format("0x{0:X} {1} has no page of its own", code, BugChecks.Name(code)));
                StringAssert.StartsWith(link.Url, "https://learn.microsoft.com/windows-hardware/drivers/debugger/bug-check-0x" + code.ToString("x") + "-");
                Assert.AreEqual("Stop code " + LinkTable.Hex(code), link.Label);
            }
        }

        [TestMethod]
        public void StopCodesWithFlagBitsAndUnknownCodes()
        {
            Assert.AreSame(LinkTable.StopCode(0x7E), LinkTable.StopCode(0x1000007E));
            Assert.AreSame(LinkTable.StopCodes, LinkTable.StopCode(0x12345), "unknown codes get the list of all stop codes");
            StringAssert.Contains(LinkTable.StopCode(0xC000021A).Url, "0xc000021a");
        }
    }
}
