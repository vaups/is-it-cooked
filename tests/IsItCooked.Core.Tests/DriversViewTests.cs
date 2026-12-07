// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class DriversViewTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 6, 12, 0, 0);

        // Month names must stay English whatever the PC's language is.
        [TestInitialize]
        public void Init() { Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE"); }

        [TestCleanup]
        public void Done() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        static PcIdentity Desktop(string maker = "Gigabyte Technology Co., Ltd.", string board = "X870 AORUS ELITE WIFI7 ICE")
        {
            return new PcIdentity
            {
                BoardMaker = maker, BoardProduct = board, SystemMaker = maker, ChassisTypes = new[] { 3 }, PcSystemType = 1,
                CpuMaker = "AuthenticAMD", BiosVersion = "F13e", BiosDate = new DateTime(2026, 10, 19),
                Gpus = new List<DriverInfo> { new DriverInfo { Device = "NVIDIA GeForce RTX 4080 SUPER", Vendor = "NVIDIA", Version = "32.0.15.6614", Date = new DateTime(2026, 11, 20) } },
                Chipset = new DriverInfo { Device = "AMD Chipset Software", Vendor = "AMD", Version = "7.12.04.858", Date = new DateTime(2025, 3, 10) },
            };
        }

        static CrashEvent Ev(string category, string source, int id, string summary, int daysAgo)
        {
            return new CrashEvent { Category = category, Source = source, Id = id, Summary = summary, Time = Now.AddDays(-daysAgo), Severity = 2 };
        }

        // ---- whether to update ----

        [TestMethod]
        public void ARecentBiosWithNoHardwareErrorsIsOptional()
        {
            var a = BiosAdvice.Decide(Now.AddMonths(-3), Now, 0);
            Assert.IsTrue(a.Optional);
            Assert.AreEqual("Update optional", a.Text);
            Assert.AreEqual("Under 9 months old, no hardware errors", a.Reason);
            Assert.AreEqual(Tone.Good, a.Tone);
            Assert.IsTrue(BiosAdvice.Decide(Now.AddMonths(-9), Now, 0).Optional);
        }

        [TestMethod]
        public void AnOldBiosIsSuggested()
        {
            var a = BiosAdvice.Decide(new DateTime(2025, 10, 1), Now, 0);
            Assert.IsFalse(a.Optional);
            Assert.AreEqual("Update suggested", a.Text);
            Assert.AreEqual("14 months old", a.Reason);
            Assert.AreEqual(Tone.Warn, a.Tone);
            Assert.IsFalse(BiosAdvice.Decide(Now.AddMonths(-9).AddDays(-1), Now, 0).Optional);
        }

        [TestMethod]
        public void HardwareErrorsSuggestAnUpdateWhateverTheAge()
        {
            Assert.AreEqual("1 hardware error", BiosAdvice.Decide(Now.AddMonths(-2), Now, 1).Reason);
            Assert.AreEqual("3 hardware errors", BiosAdvice.Decide(Now.AddMonths(-2), Now, 3).Reason);
            Assert.AreEqual("14 months old, 2 hardware errors", BiosAdvice.Decide(new DateTime(2025, 10, 1), Now, 2).Reason);
            Assert.AreEqual("2 hardware errors", BiosAdvice.Decide(null, Now, 2).Reason);
        }

        [TestMethod]
        public void NoDateAndNoErrorsSaysNothing()
        {
            Assert.IsNull(BiosAdvice.Decide(null, Now, 0));
        }

        [TestMethod]
        public void AFirmwareBlueScreenCountsOnceWhereverItWasFound()
        {
            var events = new List<CrashEvent>
            {
                Ev("Hardware", "Microsoft-Windows-WHEA-Logger", 18, "Machine check", 1),
                Ev("Hardware", "Microsoft-Windows-WHEA-Logger", 18, "Machine check", 60),   // before the range
                // One 0x124 blue screen, as the event log, Windows Error Reporting and a dump each have it.
                Ev("BSOD", "Microsoft-Windows-WER-SystemErrorReporting", 1001, "Blue screen 0x124 WHEA_UNCORRECTABLE_ERROR", 2),
                Ev("BSOD", "WER BlueScreen", 0x124, "Blue screen 0x124 WHEA_UNCORRECTABLE_ERROR", 2),
                // Not firmware.
                Ev("BSOD", "Microsoft-Windows-WER-SystemErrorReporting", 1001, "Blue screen 0x50 PAGE_FAULT_IN_NONPAGED_AREA", 3),
                Ev("BSOD", "WER BlueScreen", 0x50, "Blue screen 0x50 PAGE_FAULT_IN_NONPAGED_AREA", 3),
                Ev("Shutdown", "Microsoft-Windows-Kernel-Power", 41, "Unexpected shutdown", 3),
                null,
            };
            var dumps = new List<DumpInfo>
            {
                new DumpInfo { BugCheck = 0x124, CrashTime = Now.AddDays(-2) },
                new DumpInfo { BugCheck = 0x50, CrashTime = Now.AddDays(-3) },
                null,
            };
            var since = Now.AddDays(-30);
            Assert.AreEqual(2, BiosAdvice.FirmwareSignals(events, dumps, since));

            // A second firmware blue screen only the dumps saw: the most any one source has.
            dumps.Add(new DumpInfo { BugCheck = 0x1000009C, FileTime = Now.AddDays(-5) });
            Assert.AreEqual(3, BiosAdvice.FirmwareSignals(events, dumps, since));

            Assert.AreEqual(0, BiosAdvice.FirmwareSignals(null, null, since));
            var a = BiosAdvice.Decide(Now.AddMonths(-2), Now, events, dumps, since);
            Assert.AreEqual("3 hardware errors", a.Reason);
            Assert.IsTrue(BiosAdvice.Decide(Now.AddMonths(-2), Now, events, dumps, Now).Optional);
        }

        // ---- what the page shows ----

        [TestMethod]
        public void RowsForADesktop()
        {
            var rows = DriversView.Rows(Desktop(), Now);
            CollectionAssert.AreEqual(new[] { "Board", "BIOS", "GPU driver", "Chipset driver" }, rows.Select(r => r.Label).ToList());
            Assert.AreEqual("Gigabyte X870 AORUS ELITE WIFI7 ICE", rows[0].Value);
            Assert.AreEqual("F13e · Oct 19 · 48 days old", rows[1].Value);
            Assert.AreEqual("566.14 · Nov 20 · 16 days old", rows[2].Value);
            Assert.AreEqual("NVIDIA GeForce RTX 4080 SUPER", rows[2].Detail);
            Assert.AreEqual("7.12.04.858 · Mar 10, 2025 · 20 months old", rows[3].Value);
            Assert.AreEqual("AMD Chipset Software", rows[3].Detail);
        }

        [TestMethod]
        public void RowsWhenThingsAreMissing()
        {
            var rows = DriversView.Rows(new PcIdentity(), Now);
            CollectionAssert.AreEqual(new[] { "Board", "BIOS", "GPU driver", "Chipset driver" }, rows.Select(r => r.Label).ToList());
            CollectionAssert.AreEqual(new[] { "Unknown", "Unknown", "Not found", "Not found" }, rows.Select(r => r.Value).ToList());
            Assert.IsTrue(rows.All(r => r.Detail == ""));
            Assert.AreEqual(0, DriversView.Rows(null, Now).Count);
        }

        [TestMethod]
        public void RowsForALaptopWithTwoGraphicsCards()
        {
            var pc = new PcIdentity
            {
                SystemMaker = "LENOVO", SystemModel = "21HMCTO1WW", ProductVersion = "ThinkPad X1 Carbon Gen 11", ChassisTypes = new[] { 10 },
                BiosVersion = "N3XET53W (1.28 )",
                Gpus = new List<DriverInfo>
                {
                    new DriverInfo { Device = "NVIDIA GeForce RTX 4050 Laptop GPU", Vendor = "NVIDIA", Version = "32.0.15.6614" },
                    new DriverInfo { Device = "Intel(R) Iris(R) Xe Graphics", Vendor = "Intel", Version = "31.0.101.5592", Date = new DateTime(2024, 6, 1) },
                },
            };
            var rows = DriversView.Rows(pc, Now);
            CollectionAssert.AreEqual(new[] { "PC", "BIOS", "GPU driver", "GPU driver", "Chipset driver" }, rows.Select(r => r.Label).ToList());
            Assert.AreEqual("Lenovo ThinkPad X1 Carbon Gen 11", rows[0].Value);
            Assert.AreEqual("N3XET53W (1.28 )", rows[1].Value);
            Assert.AreEqual("566.14", rows[2].Value);
            Assert.AreEqual("31.0.101.5592 · Jun 1, 2024 · 2 years old", rows[3].Value);
        }

        [TestMethod]
        public void DatedLeavesOutWhatIsntKnown()
        {
            Assert.AreEqual("Unknown", DriversView.Dated("", null, Now));
            Assert.AreEqual("F13e", DriversView.Dated(" F13e ", null, Now));
            Assert.AreEqual("Dec 6 · 12 hours old", DriversView.Dated(null, new DateTime(2026, 12, 6), Now));
            // A date in the future (a wrong clock): no age.
            Assert.AreEqual("1.0 · Dec 9", DriversView.Dated("1.0", Now.AddDays(3), Now));
        }

        [TestMethod]
        public void TheGuideFitsTheBoard()
        {
            var gigabyte = DriversView.GuideSteps(Desktop());
            Assert.AreEqual(5, gigabyte.Count);
            StringAssert.Contains(gigabyte[0], "revision");
            Assert.AreEqual("Copy it to a USB stick (FAT32)", gigabyte[1]);
            Assert.AreEqual("Restart into the BIOS and open Q-Flash", gigabyte[2]);
            Assert.AreEqual("Don't switch off until it's done", gigabyte[3]);
            Assert.AreEqual("Turn XMP/EXPO back on", gigabyte[4]);

            Assert.AreEqual("Download the BIOS for this exact board", DriversView.GuideSteps(Desktop("ASUSTeK COMPUTER INC.", "ROG STRIX B650E-F GAMING WIFI"))[0]);
            Assert.AreEqual("Restart into the BIOS and open EZ Flash", DriversView.GuideSteps(Desktop("ASUSTeK COMPUTER INC.", "ROG STRIX B650E-F GAMING WIFI"))[2]);
            Assert.AreEqual("Restart into the BIOS and open M-Flash", DriversView.GuideSteps(Desktop("Micro-Star International Co., Ltd.", "MAG B550 TOMAHAWK (MS-7C91)"))[2]);
            Assert.AreEqual("Restart into the BIOS and open Instant Flash", DriversView.GuideSteps(Desktop("ASRock", "B650M Pro RS"))[2]);
            Assert.AreEqual("Restart into the BIOS and open its flash tool", DriversView.GuideSteps(Desktop("BIOSTAR Group", "B550MH"))[2]);
            Assert.AreEqual(5, DriversView.GuideSteps(null).Count);
        }

        [TestMethod]
        public void TheGuideForLaptopsAndPrebuiltsUsesTheMakersUpdater()
        {
            var laptop = new PcIdentity { SystemMaker = "LENOVO", SystemModel = "21HMCTO1WW", ChassisTypes = new[] { 10 } };
            CollectionAssert.AreEqual(new[]
            {
                "Download the update for this exact model", "Plug in the charger", "Run it and let the PC restart", "Don't switch off until it's done",
            }, DriversView.GuideSteps(laptop));

            var prebuilt = new PcIdentity { SystemMaker = "Dell Inc.", SystemModel = "OptiPlex 7090", BoardProduct = "0J37VM", ChassisTypes = new[] { 3 } };
            var steps = DriversView.GuideSteps(prebuilt);
            Assert.AreEqual(3, steps.Count);
            Assert.IsFalse(steps.Any(s => s.Contains("charger") || s.Contains("XMP")));
        }

        // ---- the page's id ----

        [TestMethod]
        public void TheDriversPageHasAnIdAndThe1xNumbersStay()
        {
            Assert.AreEqual("drivers", PageIds.Drivers);
            Assert.AreEqual("drivers", PageIds.Parse("drivers"));
            Assert.AreEqual("drivers", PageIds.Parse(" Drivers/ "));
            Assert.AreEqual("drivers", PageIds.Section(PageIds.Parse("drivers")));
            Assert.AreEqual("about", PageIds.Parse("11"));
            Assert.AreEqual("overview", PageIds.Parse("12"));
            CollectionAssert.AreEqual(new[] { "settings", "drivers", "games/crashes", "games/checklist", "games/autoexec", "tests/gpu" }, PageIds.All.Skip(12).ToList());
            Assert.AreEqual("tests/gpu", PageIds.Parse("tests/gpu"));
            Assert.AreEqual("gpu", PageIds.Tab(PageIds.GpuCheck));
        }
    }
}
