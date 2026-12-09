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
    public class GpuCheckCompareTests
    {
        static readonly DateTime Dec6 = new DateTime(2026, 12, 6, 19, 0, 0), Dec12 = new DateTime(2026, 12, 12, 20, 0, 0);

        // Numbers and month names must read the same whatever the PC's language is: "2,610 MHz", "Dec 10".
        [TestInitialize]
        public void Init() { Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE"); }

        [TestCleanup]
        public void Done() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        // The results are made by hand, so these tests don't depend on GpuCheck.Analyze's rules.
        static GpuCheckResult Result(DateTime start, double hotSpot = 86, double heat = 0, string game = "cs2.exe", string driver = "581.80", GpuVerdict verdict = null)
        {
            var stats = new GpuCheckStats
            {
                Seconds = 1300, CountedSeconds = 1260, Load = 96, ClockMhz = 2610, PeakClockMhz = 2640, TempC = 74, HotSpotC = hotSpot, HotSpotGapC = hotSpot - 74,
                PowerW = 310, PowerLimitW = 320, VramUsedMb = 9318, VramTotalMb = 16376, PcieGen = 4, PcieLanes = 16, PcieMaxGen = 4, PcieMaxLanes = 16, CpuThread = 60,
                OverheatingShare = 0, HeatShare = heat, PowerBrakeShare = 0, PowerLimitShare = 0.4, SlowLinkShare = 0, VramFullShare = 0, CpuLimitedShare = 0, FrameCapShare = 0,
            };
            return new GpuCheckResult
            {
                Info = new GpuCheckInfo
                {
                    Start = start, End = start.AddMinutes(22), Gpu = "NVIDIA GeForce RTX 4080 SUPER", VendorId = 0x10DE, DeviceId = 0x2702,
                    Driver = driver, Bios = "F12", Game = game, Path = @"C:\checks\" + start.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv",
                },
                CountedSeconds = 1260, Stats = stats,
                Verdicts = new List<GpuVerdict> { verdict ?? FullSpeed() },
            };
        }

        static GpuVerdict Heat(double share) { return new GpuVerdict(GpuVerdictKind.Heat, 2, "Heat-limited " + Math.Round(share * 100) + "% of the time", "") { Share = share }; }
        static GpuVerdict FullSpeed() { return new GpuVerdict(GpuVerdictKind.FullSpeed, 0, "Full speed", ""); }

        static SystemChange Driver(DateTime t, string version) { return new SystemChange { Time = t, Kind = ChangeKind.GpuDriver, Key = "gpu-10de-2702", Name = "NVIDIA driver " + version }; }

        static GpuStatChange Row(GpuCheckComparison c, string label) { return c.Stats.SingleOrDefault(s => s.Label == label); }

        [TestMethod]
        public void TheSameGameShowsWhatGotBetter()
        {
            var older = Result(Dec6, hotSpot: 104, heat: 0.34, verdict: Heat(0.34));
            var newer = Result(Dec12, hotSpot: 88);
            var c = GpuCheckCompare.Compare(older, newer, null);

            var hot = Row(c, "Hot spot");
            Assert.AreEqual("104 °C", hot.Older);
            Assert.AreEqual("88 °C", hot.Newer);
            Assert.AreEqual(GpuChange.Better, hot.Change);
            var heat = Row(c, "Heat-limited");
            Assert.AreEqual("34%", heat.Older);
            Assert.AreEqual("0%", heat.Newer);
            Assert.AreEqual(GpuChange.Better, heat.Change);
            Assert.AreEqual(GpuChange.Better, Row(c, "Hot spot gap").Change);
            Assert.AreEqual(GpuChange.Same, Row(c, "Temperature").Change);
            Assert.AreEqual("21 min", Row(c, "Game time").Older);
            Assert.AreEqual("2,610 MHz", Row(c, "Clock").Newer);
            Assert.AreEqual("9.1 GB", Row(c, "VRAM").Newer);
            Assert.AreEqual("Gen4 x16", Row(c, "PCIe link").Newer);
            Assert.IsNull(Row(c, "Overheating"), "never held back by it: no row");

            Assert.AreEqual(2, c.Verdicts.Count);
            var gone = c.Verdicts[0];
            Assert.AreEqual(GpuVerdictKind.Heat, gone.Kind);
            Assert.AreEqual("Heat-limited", gone.Title);
            Assert.AreEqual(GpuChange.Gone, gone.Change);
            Assert.AreEqual(0.34, gone.OlderShare);
            Assert.AreEqual(0.0, gone.NewerShare, "the newer check's share, from its stats");
            Assert.AreEqual(GpuChange.New, c.Verdicts[1].Change);
            Assert.AreEqual("Full speed", c.Verdicts[1].Title);

            Assert.AreEqual(0, c.Notes.Count);
            Assert.AreEqual(0, c.Between.Count);
            Assert.AreEqual("Heat-limited 34% → 0% · Hot spot 104 → 88 °C", GpuCheckCompare.Line(c));
        }

        [TestMethod]
        public void AVerdictThatMovedSaysWhichWay()
        {
            var c = GpuCheckCompare.Compare(Result(Dec6, heat: 0.12, verdict: Heat(0.12)), Result(Dec12, heat: 0.40, verdict: Heat(0.40)), null);
            var v = c.Verdicts.Single();
            Assert.AreEqual(GpuChange.Worse, v.Change);
            Assert.AreEqual(0.12, v.OlderShare);
            Assert.AreEqual(0.40, v.NewerShare);
            Assert.AreEqual(GpuChange.Worse, Row(c, "Heat-limited").Change);
            Assert.AreEqual("Heat-limited 12% → 40%", GpuCheckCompare.Line(c));

            var estimated = Heat(0.2);
            estimated.Estimated = true;
            c = GpuCheckCompare.Compare(Result(Dec6), Result(Dec12, heat: 0.2, verdict: estimated), null);
            Assert.AreEqual("Probably heat-limited", c.Verdicts.Single(x => x.Change == GpuChange.New).Title);

            c = GpuCheckCompare.Compare(Result(Dec6, heat: 0.34, verdict: Heat(0.34)), Result(Dec12, heat: 0.33, verdict: Heat(0.33)), null);
            Assert.AreEqual(0, c.Verdicts.Count, "34% → 33% is the same");
        }

        [TestMethod]
        public void NothingChanged()
        {
            var c = GpuCheckCompare.Compare(Result(Dec6), Result(Dec12), new List<SystemChange>());
            Assert.IsTrue(c.Stats.Count > 0);
            Assert.IsTrue(c.Stats.All(s => s.Change == GpuChange.Same));
            Assert.AreEqual(0, c.Verdicts.Count);
            Assert.AreEqual(0, c.Between.Count);
            Assert.AreEqual(0, c.Notes.Count);
            Assert.AreEqual("", GpuCheckCompare.Line(c));
        }

        [TestMethod]
        public void SmallMovesAreTheSame()
        {
            var older = Result(Dec6);
            var newer = Result(Dec12);
            newer.Stats.TempC = 75.4;
            newer.Stats.ClockMhz = 2590;
            newer.Stats.Load = 94;
            newer.Stats.PowerW = 250;
            var c = GpuCheckCompare.Compare(older, newer, null);
            Assert.AreEqual("75 °C", Row(c, "Temperature").Newer);
            Assert.AreEqual(GpuChange.Same, Row(c, "Temperature").Change);
            Assert.AreEqual(GpuChange.Same, Row(c, "Clock").Change);
            Assert.AreEqual(GpuChange.Same, Row(c, "GPU load").Change);
            Assert.AreEqual(GpuChange.Same, Row(c, "Power").Change, "more power is neither better nor worse");
            Assert.AreEqual("", GpuCheckCompare.Line(c));

            newer.Stats.Load = 81;
            newer.Stats.PcieGen = 1;
            c = GpuCheckCompare.Compare(older, newer, null);
            Assert.AreEqual(GpuChange.Changed, Row(c, "GPU load").Change, "lower load is neither better nor worse: a frame cap lowers it too");
            Assert.AreEqual(GpuChange.Worse, Row(c, "PCIe link").Change);
            Assert.AreEqual("Gen1 x16", Row(c, "PCIe link").Newer);
            Assert.AreEqual("PCIe link Gen4 x16 → Gen1 x16 · GPU load 96% → 81%", GpuCheckCompare.Line(c));
        }

        [TestMethod]
        public void AnyOverheatingCountsAndLeadsTheLine()
        {
            var older = Result(Dec6, hotSpot: 100);
            var newer = Result(Dec12, hotSpot: 88, heat: 0.25, verdict: Heat(0.25));
            newer.Stats.OverheatingShare = 0.004;
            var c = GpuCheckCompare.Compare(older, newer, null);
            var row = Row(c, "Overheating");
            Assert.AreEqual("0%", row.Older);
            Assert.AreEqual("<1%", row.Newer);
            Assert.AreEqual(GpuChange.Worse, row.Change);
            Assert.AreEqual("Overheating 0% → <1% · Heat-limited 0% → 25%", GpuCheckCompare.Line(c));
        }

        [TestMethod]
        public void TheOrderOfTheTwoDoesntMatter()
        {
            var older = Result(Dec6, hotSpot: 104, heat: 0.34, verdict: Heat(0.34));
            var newer = Result(Dec12, hotSpot: 88);
            var c = GpuCheckCompare.Compare(newer, older, null);
            Assert.AreSame(older, c.Older);
            Assert.AreSame(newer, c.Newer);
            Assert.AreEqual(GpuChange.Better, Row(c, "Hot spot").Change);
        }

        [TestMethod]
        public void DifferentGamesAreNoted()
        {
            var c = GpuCheckCompare.Compare(Result(Dec6), Result(Dec12, game: "eldenring.exe"), null);
            CollectionAssert.AreEqual(new[] { "Different games. Compare the same game and settings." }, c.Notes);
            Assert.AreEqual(0, GpuCheckCompare.Compare(Result(Dec6), Result(Dec12, game: ""), null).Notes.Count, "an unknown game might be the same one");
            Assert.AreEqual(0, GpuCheckCompare.Compare(Result(Dec6), Result(Dec12, game: "CS2.EXE"), null).Notes.Count);
        }

        [TestMethod]
        public void ADifferentCardIsNoted()
        {
            var newer = Result(Dec12, driver: "25.11.1");
            newer.Info.Gpu = "AMD Radeon RX 7900 XTX";
            newer.Info.VendorId = 0x1002;
            newer.Info.DeviceId = 0x744C;
            newer.Stats.PcieGen = null;
            var c = GpuCheckCompare.Compare(Result(Dec6), newer, null);
            CollectionAssert.AreEqual(new[] { "Different graphics card." }, c.Notes);
            Assert.AreEqual(0, c.Between.Count, "another card's driver isn't an update");
            Assert.AreEqual("-", Row(c, "PCIe link").Newer);
            Assert.AreEqual(GpuChange.Same, Row(c, "PCIe link").Change);
        }

        [TestMethod]
        public void TheChangesInBetweenAreListed()
        {
            var older = Result(Dec6);
            var newer = Result(Dec12, driver: "591.44");
            var changes = new List<SystemChange>
            {
                Driver(new DateTime(2026, 11, 20, 18, 4, 0), "581.80"),
                new SystemChange { Time = new DateTime(2026, 12, 1), Kind = ChangeKind.Bios, Key = "bios", Name = "BIOS F12", Approximate = true },   // before the older check
                new SystemChange { Time = new DateTime(2026, 12, 9), Kind = ChangeKind.WindowsUpdate, Key = "windows-update", Name = "Windows updates" },
                Driver(new DateTime(2026, 12, 10, 21, 15, 0), "591.44"),
                Driver(new DateTime(2026, 12, 14), "595.00"),                                                                                          // after the newer one
            };
            var c = GpuCheckCompare.Compare(older, newer, changes);
            CollectionAssert.AreEqual(new[] { "Windows updates (Dec 9)", "NVIDIA driver 581.80 → 591.44 (Dec 10)" }, c.Between);
            Assert.AreEqual("", GpuCheckCompare.Line(c), "facts only: the line is about the numbers");

            // Without the earlier install, the older check knows which driver it ran on.
            c = GpuCheckCompare.Compare(older, newer, changes.Skip(1));
            CollectionAssert.AreEqual(new[] { "Windows updates (Dec 9)", "NVIDIA driver 581.80 → 591.44 (Dec 10)" }, c.Between);

            // Without the change list, the two checks' own headers still tell.
            newer.Info.Bios = "F13";
            c = GpuCheckCompare.Compare(older, newer, null);
            CollectionAssert.AreEqual(new[] { "NVIDIA driver 581.80 → 591.44", "BIOS F12 → F13" }, c.Between);

            // Someone else's check: this PC's changes say nothing about it.
            newer.Info.ReadOnly = true;
            Assert.AreEqual(0, GpuCheckCompare.Compare(older, newer, changes).Between.Count);
        }

        [TestMethod]
        public void AChangeTheChecksContradictIsLeftOut()
        {
            // The change list dates a reinstall of the same driver between the checks; both checks ran on 581.80.
            var changes = new List<SystemChange> { Driver(new DateTime(2026, 12, 10), "581.80") };
            Assert.AreEqual(0, GpuCheckCompare.Compare(Result(Dec6), Result(Dec12), changes).Between.Count);

            var updates = new List<SystemChange>
            {
                new SystemChange { Time = new DateTime(2026, 12, 8), Kind = ChangeKind.WindowsUpdate, Key = "windows-update", Name = "Windows update" },
                new SystemChange { Time = new DateTime(2026, 12, 11), Kind = ChangeKind.WindowsUpdate, Key = "windows-update", Name = "Windows updates" },
                new SystemChange { Time = new DateTime(2026, 12, 10), Kind = ChangeKind.WindowsUpgrade, Key = "windows", Name = "Windows upgrade" },
            };
            CollectionAssert.AreEqual(new[] { "Windows updates (Dec 8, Dec 11)", "Windows upgrade (Dec 10)" }, GpuCheckCompare.Compare(Result(Dec6), Result(Dec12), updates).Between);
        }

        [TestMethod]
        public void PreviousIsTheNewestEarlierCheckOfTheSameGame()
        {
            var a = Result(new DateTime(2026, 12, 1)).Info;
            var b = Result(new DateTime(2026, 12, 5)).Info;
            var c = Result(new DateTime(2026, 12, 8), game: "eldenring.exe").Info;
            var d = Result(new DateTime(2026, 12, 9), game: "").Info;
            var e = Result(new DateTime(2026, 12, 10)).Info;
            var all = new List<GpuCheckInfo> { e, d, c, b, a };
            Assert.AreSame(b, GpuCheckCompare.Previous(e, all));
            Assert.AreSame(a, GpuCheckCompare.Previous(b, all));
            Assert.IsNull(GpuCheckCompare.Previous(a, all));
            Assert.IsNull(GpuCheckCompare.Previous(c, all));
            Assert.IsNull(GpuCheckCompare.Previous(d, all), "no game, nothing to match");
            Assert.IsNull(GpuCheckCompare.Previous(e, null));
        }

        [TestMethod]
        public void MissingChecksGiveAnEmptyComparison()
        {
            var c = GpuCheckCompare.Compare(null, Result(Dec12), null);
            Assert.AreEqual(0, c.Stats.Count);
            Assert.AreEqual("", GpuCheckCompare.Line(c));
            Assert.AreEqual("", GpuCheckCompare.Line(null));
        }
    }
}
