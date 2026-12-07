// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class BoardSupportTests
    {
        /// <summary>Each vendor's official sites: every link must stay on them.</summary>
        static readonly Dictionary<string, string[]> Official = new Dictionary<string, string[]>
        {
            { "ASUS", new[] { "www.asus.com" } },
            { "MSI", new[] { "www.msi.com" } },
            { "Gigabyte", new[] { "www.gigabyte.com" } },
            { "ASRock", new[] { "www.asrock.com" } },
            { "Dell", new[] { "www.dell.com" } },
            { "HP", new[] { "support.hp.com" } },
            { "Lenovo", new[] { "pcsupport.lenovo.com" } },
            { "Acer", new[] { "www.acer.com" } },
        };

        static PcIdentity Board(string maker, string product, string cpu = "AuthenticAMD")
        {
            return new PcIdentity { BoardMaker = maker, BoardProduct = product, SystemMaker = maker, ChassisTypes = new[] { 3 }, PcSystemType = 1, CpuMaker = cpu };
        }

        static PcIdentity Oem(string maker, string model, bool laptop, string board = "")
        {
            return new PcIdentity { SystemMaker = maker, SystemModel = model, BoardMaker = maker, BoardProduct = board, ChassisTypes = new[] { laptop ? 10 : 3 }, PcSystemType = laptop ? 2 : 1 };
        }

        static string Page(PcIdentity pc) { return BoardSupport.BiosPage(pc, () => { Assert.Fail("The serial number was read for " + pc.Name); return null; }); }

        [TestMethod]
        public void EveryVendorIsInTheTableWithASearchFallback()
        {
            CollectionAssert.AreEquivalent(Official.Keys.ToList(), BoardSupport.Vendors.ToList());
            foreach (var v in BoardSupport.Vendors)
                Assert.IsTrue(LinkTable.BiosPages.Any(l => l.Vendor == v && l.Purpose == LinkTable.SupportSearchPurpose), v + " has no search fallback");
            Assert.IsTrue(LinkTable.BiosPages.All(l => l.Purpose == LinkTable.BiosPurpose || l.Purpose == LinkTable.SupportSearchPurpose));
        }

        [TestMethod]
        public void TheLinkCheckOpensEveryPageButTheServiceTagOne()
        {
            var samples = LinkTable.BiosPageSamples().ToList();
            Assert.AreEqual(LinkTable.BiosPages.Count(l => !l.Url.Contains("{serial}")), samples.Count, string.Join("\n", samples));
            foreach (var url in samples)
            {
                StringAssert.StartsWith(url, "https://");
                Assert.IsFalse(url.Contains("{"), url);
            }
            CollectionAssert.Contains(samples, "https://www.msi.com/Motherboard/MAG-B550-TOMAHAWK/support#bios");
            CollectionAssert.Contains(samples, "https://www.asrock.com/mb/AMD/B650M%20Pro%20RS/index.asp#BIOS");
        }

        [TestMethod]
        public void TheButtonTextIsTheSameForEveryMaker()
        {
            foreach (var l in LinkTable.BiosPages) Assert.AreEqual("BIOS downloads", l.Label, l.ToString());
        }

        [TestMethod]
        public void LinksAreHttpsOnOfficialSitesWithoutTracking()
        {
            var tracking = new Regex(@"utm_|[?&#](ref|cid|source|campaign|affiliate|aff|fbclid|gclid|mc_eid|origin)=", RegexOptions.IgnoreCase);
            foreach (var l in LinkTable.BiosPages)
            {
                var uri = new Uri(Regex.Replace(l.Url, @"\{[a-z]+\}", "x"));
                Assert.AreEqual("https", uri.Scheme, l.ToString());
                CollectionAssert.Contains(Official[l.Vendor], uri.Host, l.ToString());
                Assert.IsFalse(tracking.IsMatch(l.Url), "Tracking parameter in " + l);
            }
        }

        [TestMethod]
        public void EveryEntryHasACheckedDateAndKnownPlaceholders()
        {
            foreach (var l in LinkTable.BiosPages)
            {
                DateTime d;
                Assert.IsTrue(DateTime.TryParseExact(l.Checked, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d), l + ": " + l.Checked);
                Assert.IsTrue(d >= new DateTime(2026, 1, 1) && d <= DateTime.Today.AddDays(1), l + ": " + l.Checked);
                foreach (Match m in Regex.Matches(l.Url, @"\{[^}]*\}"))
                    CollectionAssert.Contains(LinkTable.BiosPlaceholders.ToList(), m.Value, l.ToString());
            }
        }

        [TestMethod]
        public void MakersAreRecognised()
        {
            Assert.AreEqual("ASUS", BoardSupport.VendorOf("ASUSTeK COMPUTER INC."));
            Assert.AreEqual("MSI", BoardSupport.VendorOf("Micro-Star International Co., Ltd."));
            Assert.AreEqual("MSI", BoardSupport.VendorOf("MSI"));
            Assert.AreEqual("Gigabyte", BoardSupport.VendorOf("Gigabyte Technology Co., Ltd."));
            Assert.AreEqual("ASRock", BoardSupport.VendorOf("ASRock"));
            Assert.AreEqual("Dell", BoardSupport.VendorOf("Dell Inc."));
            Assert.AreEqual("Dell", BoardSupport.VendorOf("Alienware"));
            Assert.AreEqual("HP", BoardSupport.VendorOf("HP"));
            Assert.AreEqual("HP", BoardSupport.VendorOf("Hewlett-Packard"));
            Assert.AreEqual("Lenovo", BoardSupport.VendorOf("LENOVO"));
            Assert.AreEqual("Acer", BoardSupport.VendorOf("Acer"));
            Assert.IsNull(BoardSupport.VendorOf("BIOSTAR Group"));
            Assert.IsNull(BoardSupport.VendorOf("Shapes HP Ltd"));
            Assert.IsNull(BoardSupport.VendorOf(""));
            Assert.IsNull(BoardSupport.VendorOf(null));
        }

        [TestMethod]
        public void ModelNamesAreNormalised()
        {
            Assert.AreEqual("MAG-B550-TOMAHAWK", BoardSupport.MsiSlug("MAG B550 TOMAHAWK (MS-7C91)"));
            Assert.AreEqual("PRO-B650-P-WIFI", BoardSupport.MsiSlug("PRO B650-P WIFI (MS-7E26)"));
            Assert.AreEqual("MPG-X570-GAMING-PLUS", BoardSupport.MsiSlug("  MPG X570  GAMING PLUS "));
            Assert.AreEqual("MAG B550 TOMAHAWK", BoardSupport.WithoutMsiCode("MAG B550 TOMAHAWK (MS-7C91)"));
            Assert.IsNull(BoardSupport.MsiSlug("MS-7C91"));
            Assert.IsNull(BoardSupport.MsiSlug("Default string"));

            Assert.AreEqual("X570 AORUS ELITE", BoardSupport.GigabyteModel("X570 AORUS ELITE"));
            Assert.AreEqual("Z390 AORUS PRO", BoardSupport.GigabyteModel("Z390 AORUS PRO-CF"));

            Assert.AreEqual("21HM", BoardSupport.LenovoMachineType("21HMCTO1WW"));
            Assert.AreEqual("82H8", BoardSupport.LenovoMachineType("82H8"));
            Assert.IsNull(BoardSupport.LenovoMachineType("ThinkPad X1 Carbon"));

            Assert.AreEqual("AN515-57", BoardSupport.AcerModel("Nitro AN515-57"));
            Assert.AreEqual("A515-54G", BoardSupport.AcerModel("Aspire A515-54G"));
            Assert.AreEqual("SF314-512", BoardSupport.AcerModel("Swift SF314-512"));
            Assert.IsNull(BoardSupport.AcerModel("Aspire"));
        }

        [TestMethod]
        public void BoardsOpenTheirOwnBiosPage()
        {
            Assert.AreEqual("https://www.asus.com/supportonly/ROG%20STRIX%20B650E-F%20GAMING%20WIFI/helpdesk_bios/",
                Page(Board("ASUSTeK COMPUTER INC.", "ROG STRIX B650E-F GAMING WIFI")));
            StringAssert.StartsWith(Page(Board("ASUSTeK COMPUTER INC.", "TUF GAMING X570-PLUS (WI-FI)")),
                "https://www.asus.com/supportonly/TUF%20GAMING%20X570-PLUS%20");
            Assert.AreEqual("https://www.msi.com/Motherboard/MAG-B550-TOMAHAWK/support#bios",
                Page(Board("Micro-Star International Co., Ltd.", "MAG B550 TOMAHAWK (MS-7C91)")));
            Assert.AreEqual("https://www.asrock.com/mb/AMD/B650M%20Pro%20RS/index.asp#BIOS",
                Page(Board("ASRock", "B650M Pro RS", "AuthenticAMD")));
            Assert.AreEqual("https://www.asrock.com/mb/Intel/Z790%20Pro%20RS/index.asp#BIOS",
                Page(Board("ASRock", "Z790 Pro RS", "GenuineIntel")));
        }

        [TestMethod]
        public void GigabyteSearchesBecauseTheRevisionIsUnknown()
        {
            Assert.AreEqual("https://www.gigabyte.com/search?keyword=X570%20AORUS%20ELITE", Page(Board("Gigabyte Technology Co., Ltd.", "X570 AORUS ELITE")));
            Assert.AreEqual("https://www.gigabyte.com/search?keyword=X870%20AORUS%20ELITE%20WIFI7%20ICE",
                Page(Board("Gigabyte Technology Co., Ltd.", "X870 AORUS ELITE WIFI7 ICE")));
        }

        [TestMethod]
        public void WithoutWhatThePageNeedsItFallsBackToSearch()
        {
            // ASRock files boards under AMD or Intel; without the CPU maker, search.
            Assert.AreEqual("https://www.asrock.com/support/index.asp?Model=B650M%20Pro%20RS", Page(Board("ASRock", "B650M Pro RS", "")));
            // MSI laptops have no motherboard page.
            Assert.AreEqual("https://www.msi.com/search/GF65%20Thin%2010UE", Page(Oem("Micro-Star International Co., Ltd.", "GF65 Thin 10UE", true, "MS-16W1")));
            // A Lenovo model that isn't a machine type.
            Assert.AreEqual("https://pcsupport.lenovo.com/search?query=ThinkPad", Page(Oem("LENOVO", "ThinkPad", true)));
        }

        [TestMethod]
        public void LaptopsAndPrebuiltsOpenTheModelsPage()
        {
            var asus = Oem("ASUSTeK COMPUTER INC.", "ROG Zephyrus G14 GA402RJ_GA402RJ", true, "GA402RJ");
            Assert.AreEqual("https://www.asus.com/supportonly/GA402RJ/helpdesk_bios/", Page(asus));
            Assert.AreEqual("https://pcsupport.lenovo.com/products/21HM/downloads/driver-list/component?name=BIOS%2FUEFI",
                Page(Oem("LENOVO", "21HMCTO1WW", true)));
            Assert.AreEqual("https://www.acer.com/us-en/support/product-support/AN515-57", Page(Oem("Acer", "Nitro AN515-57", true)));
            Assert.AreEqual("https://support.hp.com/drivers", Page(Oem("HP", "HP Pavilion Laptop 15-eg0xxx", true)));
        }

        [TestMethod]
        public void TheServiceTagIsReadOnlyOnClickAndOnlyForDell()
        {
            var dell = Oem("Dell Inc.", "XPS 15 9530", true);
            var plan = BoardSupport.Plan(dell);
            Assert.IsTrue(BoardSupport.UsesSerial(plan));
            Assert.AreEqual("dell.com", BoardSupport.Site(plan));

            int reads = 0;
            Assert.AreEqual("https://www.dell.com/support/home/product-support/servicetag/ABC1234/drivers",
                BoardSupport.BiosPage(dell, () => { reads++; return "abc1234"; }));
            Assert.AreEqual(1, reads);
            // No real tag: Dell's search with the model instead.
            Assert.AreEqual("https://www.dell.com/support/search#q=XPS%2015%209530", BoardSupport.BiosPage(dell, () => "To Be Filled By O.E.M."));
            Assert.AreEqual("https://www.dell.com/support/search#q=XPS%2015%209530", BoardSupport.BiosPage(dell, null));

            foreach (var pc in new[] { Board("Micro-Star International Co., Ltd.", "MAG B550 TOMAHAWK (MS-7C91)"), Oem("LENOVO", "21HMCTO1WW", true) })
                Assert.IsFalse(BoardSupport.UsesSerial(BoardSupport.Plan(pc)));
        }

        [TestMethod]
        public void SerialsThatDontLookRealAreRefused()
        {
            Assert.AreEqual("ABC1234", ServiceTag.Clean(" abc1234 "));
            Assert.AreEqual("5CD1234XYZ", ServiceTag.Clean("5CD1234XYZ"));
            Assert.IsNull(ServiceTag.Clean("Default string"));
            Assert.IsNull(ServiceTag.Clean("System Serial Number"));
            Assert.IsNull(ServiceTag.Clean("0000000"));
            Assert.IsNull(ServiceTag.Clean("ABC 123"));
            Assert.IsNull(ServiceTag.Clean("../../x"));
            Assert.IsNull(ServiceTag.Clean("AB1"));
            Assert.IsNull(ServiceTag.Clean(null));
        }

        [TestMethod]
        public void UnknownMakersAndVirtualMachinesHaveNoPage()
        {
            Assert.IsNull(BoardSupport.Plan(Board("BIOSTAR Group", "B550MH")));
            Assert.IsNull(Page(Board("BIOSTAR Group", "B550MH")));
            Assert.IsNull(Page(new PcIdentity()));
            Assert.IsNull(Page(null));
            var vm = Oem("Microsoft Corporation", "Virtual Machine", false, "Virtual Machine");
            Assert.IsNull(Page(vm));
        }

        [TestMethod]
        public void FillEscapesValuesAndNeedsThemAll()
        {
            var v = new Dictionary<string, string> { { "model", "A/B C?" }, { "query", "x&y" } };
            Assert.AreEqual("https://example.test/A%2FB%20C%3F?q=x%26y", BoardSupport.Fill("https://example.test/{model}?q={query}", v));
            Assert.IsNull(BoardSupport.Fill("https://example.test/{platform}/{model}", v));
            Assert.IsNull(BoardSupport.Fill("https://example.test/{model}", new Dictionary<string, string> { { "model", " " } }));
        }
    }
}
