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
    public class GpuCheckTests
    {
        [TestInitialize]
        public void Init() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        [TestCleanup]
        public void Done() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        static GpuCheckInfo Nvidia() { return new GpuCheckInfo { Gpu = "NVIDIA GeForce RTX 4080 SUPER", VendorId = GpuKinds.Nvidia, DeviceId = 0x2702 }; }
        static GpuCheckInfo Amd() { return new GpuCheckInfo { Gpu = "AMD Radeon RX 7900 XTX", VendorId = GpuKinds.Amd, DeviceId = 0x744C }; }
        static GpuCheckInfo Intel() { return new GpuCheckInfo { Gpu = "Intel(R) Arc(TM) A770 Graphics", VendorId = GpuKinds.Intel, DeviceId = 0x56A0 }; }

        /// <summary>A healthy NVIDIA second at full load, the base each test changes: clocks 2,610-2,650, nothing held back.</summary>
        static GpuSample Nv(int t)
        {
            return new GpuSample
            {
                Time = t, Load = 97, ClockMhz = 2610 + (t % 5) * 10, MaxClockMhz = 3105, TempC = 70, HotSpotC = 82,
                PowerW = 300, PowerLimitW = 320, VramUsedMb = 9318, VramTotalMb = 16376,
                PcieGen = 4, PcieLanes = 16, PcieMaxGen = 4, PcieMaxLanes = 16, CpuThread = 70, Flags = GpuLimits.Reliability,
            };
        }

        /// <summary>The same second on a card without limit flags or a live PCIe link (AMD, Intel): clock 2,500.</summary>
        static GpuSample NoFlags(int t)
        {
            return new GpuSample
            {
                Time = t, Load = 97, ClockMhz = 2500, TempC = 75, HotSpotC = 95, PowerW = 330,
                VramUsedMb = 12000, VramTotalMb = 24560, PcieMaxGen = 4, PcieMaxLanes = 16, CpuThread = 70,
            };
        }

        static List<GpuSample> Check(int seconds, Action<GpuSample, int> change = null, Func<int, GpuSample> make = null)
        {
            var list = new List<GpuSample>();
            for (int i = 0; i < seconds; i++)
            {
                var s = (make ?? Nv)(i);
                if (change != null) change(s, i);
                list.Add(s);
            }
            return list;
        }

        static List<GpuVerdictKind> Kinds(GpuCheckResult r) { return r.Verdicts.Select(v => v.Kind).ToList(); }
        static GpuVerdict Find(GpuCheckResult r, GpuVerdictKind k) { return r.Verdicts.FirstOrDefault(v => v.Kind == k); }
        static string Text(GpuVerdict v) { return v.Level + "|" + v.Title + "|" + v.Detail + "|" + string.Join("|", v.Steps.ToArray()); }

        // ---- game time ----

        [TestMethod]
        public void HealthyCardRunsAtFullSpeed()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(600));
            Assert.IsFalse(r.TooShort);
            Assert.AreEqual(600, r.CountedSeconds);
            Assert.AreEqual(600, r.Counted.Length);
            CollectionAssert.AreEqual(new[] { GpuVerdictKind.FullSpeed }, Kinds(r));
            Assert.AreEqual("Full speed", r.Main.Title);
            Assert.AreEqual(0, r.Main.Level);
            Assert.AreEqual("GPU", r.Main.Area);
            Assert.IsNull(r.Main.Share);
            Assert.IsFalse(r.Main.Estimated);
            Assert.AreEqual(0, r.Warnings.Count);
        }

        [TestMethod]
        public void UnderThreeMinutesOfGameTimeIsTooShort()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(GpuCheck.MinCountedSeconds - 1));
            Assert.IsTrue(r.TooShort);
            Assert.AreEqual(0, r.Verdicts.Count);
            Assert.IsNull(r.Main);
            Assert.IsFalse(GpuCheck.Analyze(Nvidia(), Check(GpuCheck.MinCountedSeconds)).TooShort);

            // Half an hour on the desktop with two minutes of game: still too short. The stats are there all the same.
            var desktop = GpuCheck.Analyze(Nvidia(), Check(1800, (s, i) => { if (i >= 120) s.Load = 4; }));
            Assert.IsTrue(desktop.TooShort);
            Assert.AreEqual(120, desktop.CountedSeconds);
            Assert.AreEqual(1800, desktop.Stats.Seconds);
            Assert.AreEqual(97, desktop.Stats.Load.Value, 0.01);
        }

        [TestMethod]
        public void OnlyIdleSecondsCountNothing()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(1200, (s, i) => { s.Load = 5; s.Flags = GpuLimits.Idle; s.PcieGen = 1; }));
            Assert.IsTrue(r.TooShort);
            Assert.AreEqual(0, r.CountedSeconds);
            Assert.IsTrue(r.Counted.All(c => !c));
            Assert.AreEqual(0, r.Verdicts.Count);
            Assert.IsNull(r.Stats.Load);
            Assert.IsNull(r.Stats.HeatShare);
            Assert.AreEqual("", GpuCheck.StatsLine(r.Stats));
        }

        [TestMethod]
        public void MenusMixedWithGameplayOnlyCountTheBusySeconds()
        {
            // 10 min of game, 200 s in a light menu (not counted), 100 s in a busier menu (counted, but too few to matter).
            var r = GpuCheck.Analyze(Nvidia(), Check(900, (s, i) =>
            {
                if (i >= 600 && i < 800) { s.Load = 15; s.ClockMhz = 600; s.Flags = GpuLimits.Idle; s.PcieGen = 1; }
                else if (i >= 800) { s.Load = 50; s.ClockMhz = 1800; s.CpuThread = 30; s.Flags = 0; }
            }));
            Assert.AreEqual(700, r.CountedSeconds);
            Assert.IsTrue(r.Counted[599]);
            Assert.IsFalse(r.Counted[650]);
            Assert.IsTrue(r.Counted[850]);
            CollectionAssert.AreEqual(new[] { GpuVerdictKind.FullSpeed }, Kinds(r));
            Assert.AreEqual(2650, r.Stats.PeakClockMhz.Value, 0.01);   // the menus don't drag the peak down
            Assert.AreEqual(0, r.Stats.SlowLinkShare.Value, 1e-9);      // Gen1 in the light menu is idle, not slow
        }

        [TestMethod]
        public void TheGameInFrontCountsAtAnyLoad()
        {
            var s = new GpuSample { Load = 18 };
            Assert.IsFalse(GpuCheck.IsCounted(s), "not read (a check from 2.1.0): 30% load or nothing");
            s.GameInFront = false;
            Assert.IsFalse(GpuCheck.IsCounted(s));
            s.GameInFront = true;
            Assert.IsTrue(GpuCheck.IsCounted(s));
            s.Flags = GpuLimits.Idle;
            Assert.IsFalse(GpuCheck.IsCounted(s), "in front but idle: a pause or loading screen");
            Assert.IsTrue(GpuCheck.IsCounted(new GpuSample { Load = 30, GameInFront = false }), "30% counts whatever is in front");
            Assert.IsFalse(GpuCheck.IsCounted(new GpuSample { GameInFront = true }), "no load reading");
        }

        [TestMethod]
        public void ACappedGameOnAStrongCardIsAFrameCapNotTooShort()
        {
            // 10 min capped at 60 fps (18% load) with the game in front, 5 min on the desktop, 2 min paused in the game.
            var r = GpuCheck.Analyze(Nvidia(), Check(1020, (s, i) =>
            {
                s.Load = i < 600 ? 18 : 12; s.ClockMhz = 2400; s.PowerW = 90; s.CpuThread = 40; s.Flags = 0; s.PcieGen = 1;
                s.GameInFront = i < 600 || i >= 900;
                if (i >= 900) { s.Load = 3; s.Flags = GpuLimits.Idle; }
            }));
            Assert.IsFalse(r.TooShort);
            Assert.AreEqual(600, r.CountedSeconds);
            Assert.IsTrue(r.Counted[599]);
            Assert.IsFalse(r.Counted[700]);
            Assert.IsFalse(r.Counted[950]);
            CollectionAssert.AreEqual(new[] { GpuVerdictKind.FrameCap }, Kinds(r));
            Assert.AreEqual("Frame cap or V-Sync on", r.Main.Title);
            Assert.AreEqual(18, r.Stats.Load.Value, 0.01);
            Assert.IsNull(r.Stats.SlowLinkShare, "the link is only judged at 50% load or more");

            // The same check from 2.1.0, without the reading: too short.
            var old = GpuCheck.Analyze(Nvidia(), Check(1020, (s, i) => { s.Load = 18; s.Flags = 0; }));
            Assert.IsTrue(old.TooShort);
        }

        [TestMethod]
        public void NullAndEmptyAreHandled()
        {
            var r = GpuCheck.Analyze(null, null);
            Assert.IsNotNull(r.Info);
            Assert.IsTrue(r.TooShort);
            Assert.AreEqual(0, r.Samples.Count);
            Assert.IsTrue(GpuCheck.Analyze((GpuCheckFile)null).TooShort);

            var file = new GpuCheckFile { Info = Nvidia(), Samples = Check(300) };
            file.Samples.Insert(5, null);
            var f = GpuCheck.Analyze(file);
            Assert.AreEqual(300, f.CountedSeconds);
            Assert.AreSame(file.Info, f.Info);
        }

        [TestMethod]
        public void PeakClockIsAHighPercentileNotTheSpike()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(200, (s, i) => s.ClockMhz = i == 50 ? 3100 : 2000 + i));
            // Nearest rank: the 190th of 200 sorted clocks.
            Assert.AreEqual(2190, r.Stats.PeakClockMhz.Value, 0.01);
            Assert.AreEqual(3105, r.Stats.MaxClockMhz.Value, 0.01);
        }

        // ---- verdicts one at a time ----

        [TestMethod]
        public void OverheatingFlagAtAllIsAProblem()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(600, (s, i) => { if (i == 300) s.Flags = GpuLimits.Overheating | GpuLimits.HardwareSlowdown | GpuLimits.Temperature; }));
            CollectionAssert.AreEqual(new[] { GpuVerdictKind.Overheating }, Kinds(r));   // hardware slowdown with overheating isn't the power supply
            var v = r.Main;
            Assert.AreEqual(3, v.Level);
            Assert.AreEqual("Overheating", v.Title);
            Assert.AreEqual("The card hit its emergency heat limit.", v.Detail);
            CollectionAssert.AreEqual(new[] { "Clean the dust out.", "Check the case fans spin.", "Replace the thermal paste (between the chip and its cooler)." }, v.Steps);
            Assert.AreEqual(1 / 600.0, v.Share.Value, 1e-9);
            Assert.AreEqual(1, r.Warnings.Count);
        }

        [TestMethod]
        public void HeatFromNvidiasFlag()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) =>
            {
                s.HotSpotC = s.TempC + 28;
                if (i < 340) { s.Flags = GpuLimits.Temperature | GpuLimits.Reliability; s.TempC = 76; s.HotSpotC = 104; s.ClockMhz = 2400; }
            }));
            var v = Find(r, GpuVerdictKind.Heat);
            Assert.IsNotNull(v);
            Assert.AreEqual(2, v.Level);
            Assert.AreEqual("Heat-limited 34% of the time", v.Title);
            Assert.AreEqual("Hot spot (hottest point on the chip) 104 °C, 28 °C above core.", v.Detail);
            CollectionAssert.AreEqual(new[] { "Clean the dust out.", "Improve case airflow.", "Replace the thermal paste (between the chip and its cooler)." }, v.Steps);
            Assert.AreEqual(0.34, v.Share.Value, 1e-9);
            Assert.IsFalse(v.Estimated);
            Assert.AreEqual(28, r.Stats.HotSpotGapC.Value, 1e-9);
        }

        [TestMethod]
        public void HeatNeedsTenPercentAndPasteNeedsABigGap()
        {
            Assert.IsNull(Find(GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { if (i < 99) s.Flags = GpuLimits.Temperature; })), GpuVerdictKind.Heat));
            var v = Find(GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { if (i < 100) s.Flags = GpuLimits.Temperature; })), GpuVerdictKind.Heat);
            Assert.AreEqual("Heat-limited 10% of the time", v.Title);
            Assert.AreEqual("Hot spot (hottest point on the chip) 82 °C, 12 °C above core.", v.Detail);
            Assert.IsFalse(v.Steps.Any(x => x.Contains("thermal paste")));   // a 12 °C gap is normal
        }

        [TestMethod]
        public void HeatWithoutAHotSpotReadingUsesTheCore()
        {
            // RTX 50 cards, and NVML without the sensor library, give no hot spot.
            var r = GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) =>
            {
                s.HotSpotC = null;
                if (i < 200) { s.Flags = GpuLimits.Temperature; s.TempC = 84; }
            }));
            var v = Find(r, GpuVerdictKind.Heat);
            Assert.AreEqual("Heat-limited 20% of the time", v.Title);
            Assert.AreEqual("Core 84 °C.", v.Detail);
            CollectionAssert.AreEqual(new[] { "Clean the dust out.", "Improve case airflow." }, v.Steps);
            Assert.IsNull(r.Stats.HotSpotGapC);
            Assert.IsNull(r.Stats.MaxHotSpotC);
            Assert.IsFalse(GpuCheck.StatsLine(r.Stats).Contains("hot spot"));
        }

        [TestMethod]
        public void NvidiaIsJudgedByItsFlagsNotItsTemperatures()
        {
            // Hot and slower, but the card never said it was slowing down for heat: no estimate on a card with flags.
            var r = GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { if (i < 500) { s.HotSpotC = 108; s.TempC = 90; s.ClockMhz = 2200; } }));
            Assert.IsNull(Find(r, GpuVerdictKind.Heat));
            Assert.AreEqual(0, r.Stats.HeatShare.Value, 1e-9);
        }

        [TestMethod]
        public void PowerBrakeFromOnePercent()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { if (i < 60) s.Flags = GpuLimits.PowerBrake | GpuLimits.HardwareSlowdown; }));
            var v = r.Main;
            Assert.AreEqual(GpuVerdictKind.PowerDelivery, v.Kind);
            Assert.AreEqual(2, v.Level);
            Assert.AreEqual("Power brake 6% of the time", v.Title);
            Assert.AreEqual("The power supply told the card to slow down.", v.Detail);
            CollectionAssert.AreEqual(new[] { "Check the 12V cable at both ends.", "Use separate cables, not one split cable." }, v.Steps);

            // A hardware slowdown without overheating counts too; under 1% doesn't.
            Assert.IsNotNull(Find(GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { if (i < 20) s.Flags = GpuLimits.HardwareSlowdown; })), GpuVerdictKind.PowerDelivery));
            Assert.IsNull(Find(GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { if (i < 9) s.Flags = GpuLimits.PowerBrake; })), GpuVerdictKind.PowerDelivery));
        }

        [TestMethod]
        public void SittingAtThePowerLimitIsNormal()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { s.Flags = GpuLimits.PowerLimit | GpuLimits.Reliability; s.PowerW = 319; }));
            CollectionAssert.AreEqual(new[] { GpuVerdictKind.FullSpeed }, Kinds(r));
            Assert.AreEqual(1, r.Stats.PowerLimitShare.Value, 1e-9);
        }

        [TestMethod]
        public void SlowLinkUnderLoad()
        {
            var gen = GpuCheck.Analyze(Nvidia(), Check(600, (s, i) => s.PcieGen = 1));
            var v = gen.Main;
            Assert.AreEqual(GpuVerdictKind.SlowLink, v.Kind);
            Assert.AreEqual(2, v.Level);
            Assert.AreEqual("PCIe Gen1 under load (can do Gen4)", v.Title);
            Assert.AreEqual("PCIe (the connection between the card and the motherboard) was slower than card and slot allow 100% of the time under load.", v.Detail);
            CollectionAssert.AreEqual(new[] { "Put it in the top long slot.", "Push it all the way in.", "If it's on a riser cable, try without it.", "Set the slot to Auto in the BIOS." }, v.Steps);
            Assert.AreEqual(1, gen.Stats.PcieGen);

            Assert.AreEqual("GPU at x4 under load (can do x16)", GpuCheck.Analyze(Nvidia(), Check(600, (s, i) => s.PcieLanes = 4)).Main.Title);
            Assert.AreEqual("PCIe Gen3 x8 under load (can do Gen4 x16)", GpuCheck.Analyze(Nvidia(), Check(600, (s, i) => { s.PcieGen = 3; s.PcieLanes = 8; })).Main.Title);

            // Half the loaded seconds or more.
            Assert.IsNull(Find(GpuCheck.Analyze(Nvidia(), Check(600, (s, i) => { if (i < 299) s.PcieGen = 1; })), GpuVerdictKind.SlowLink));
            Assert.IsNotNull(Find(GpuCheck.Analyze(Nvidia(), Check(600, (s, i) => { if (i < 300) s.PcieGen = 1; })), GpuVerdictKind.SlowLink));
        }

        [TestMethod]
        public void ALinkSlowOnlyAtIdleOrLightLoadIsIgnored()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(1200, (s, i) =>
            {
                if (i % 4 == 0) { s.Load = 40; s.PcieGen = 1; }                              // light load: counted, but NVIDIA drops the link on purpose
                else if (i % 4 == 1) { s.Load = 5; s.PcieGen = 1; s.Flags = GpuLimits.Idle; } // idle: not counted
                else if (i % 4 == 2) { s.PcieGen = 1; s.Flags = GpuLimits.Idle; }             // busy but flagged idle
            }));
            Assert.IsNull(Find(r, GpuVerdictKind.SlowLink));
            Assert.AreEqual(0, r.Stats.SlowLinkShare.Value, 1e-9);
            Assert.AreEqual(4, r.Stats.PcieGen);
            Assert.AreEqual(16, r.Stats.PcieLanes);
        }

        [TestMethod]
        public void VramFull()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { s.VramTotalMb = 8192; s.VramUsedMb = i < 200 ? 8150 : 6000; }));
            var v = r.Main;
            Assert.AreEqual(GpuVerdictKind.VramFull, v.Kind);
            Assert.AreEqual(1, v.Level);
            Assert.AreEqual("VRAM full (8 of 8 GB)", v.Title);
            Assert.AreEqual("VRAM (video memory) was full 20% of the time. Can cause stutter.", v.Detail);
            CollectionAssert.AreEqual(new[] { "Lower texture quality." }, v.Steps);
            Assert.AreEqual(0, r.Warnings.Count);   // info, not a warning
            Assert.IsNull(Find(GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { s.VramTotalMb = 8192; s.VramUsedMb = i < 99 ? 8150 : 6000; })), GpuVerdictKind.VramFull));
        }

        [TestMethod]
        public void CpuLimited()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { if (i < 400) { s.CpuThread = 100; s.Load = 60; } }));
            var v = Find(r, GpuVerdictKind.CpuLimited);
            Assert.AreEqual(1, v.Level);
            Assert.AreEqual("CPU-limited", v.Title);
            Assert.AreEqual("One CPU thread at 100%, GPU at 60%. A faster graphics card won't help in this game.", v.Detail);
            Assert.AreEqual(0, v.Steps.Count);
            Assert.AreEqual(0.4, v.Share.Value, 1e-9);
            Assert.IsNull(Find(GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { if (i < 299) { s.CpuThread = 100; s.Load = 60; } })), GpuVerdictKind.CpuLimited));
        }

        [TestMethod]
        public void FrameCap()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { if (i < 800) { s.Load = 55; s.CpuThread = 45; s.ClockMhz = 1900; s.Flags = 0; } }));
            CollectionAssert.AreEqual(new[] { GpuVerdictKind.FrameCap }, Kinds(r));
            Assert.AreEqual(0, r.Main.Level);
            Assert.AreEqual("Frame cap or V-Sync on", r.Main.Title);
            Assert.AreEqual("GPU and CPU had time to spare. That's fine. V-Sync keeps frames in step with the screen.", r.Main.Detail);
            Assert.AreEqual(0.8, r.Main.Share.Value, 1e-9);

            // Held back by heat at the same time: that's not a frame cap.
            var hot = GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { if (i < 800) { s.Load = 55; s.CpuThread = 45; s.Flags = GpuLimits.Temperature; } }));
            CollectionAssert.AreEqual(new[] { GpuVerdictKind.Heat }, Kinds(hot));
        }

        [TestMethod]
        public void FrameCapWithoutACpuReadingSaysItCantTell()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(1000, (s, i) => { s.CpuThread = null; if (i < 800) { s.Load = 55; s.Flags = 0; } }));
            Assert.AreEqual(GpuVerdictKind.FrameCap, r.Main.Kind);
            Assert.AreEqual("GPU had time to spare", r.Main.Title);
            Assert.AreEqual("A frame cap, V-Sync or the CPU held it back. No CPU reading to tell which.", r.Main.Detail);
            Assert.IsNull(r.Stats.CpuLimitedShare);
        }

        // ---- cards without limit flags ----

        [TestMethod]
        public void AmdHeatIsEstimatedFromHotSpotAndFallingClock()
        {
            var r = GpuCheck.Analyze(Amd(), Check(1000, (s, i) => { if (i < 300) { s.HotSpotC = 111; s.ClockMhz = 2200; } }, NoFlags));
            var v = r.Main;
            Assert.AreEqual(GpuVerdictKind.Heat, v.Kind);
            Assert.AreEqual("Probably heat-limited 30% of the time", v.Title);
            Assert.IsTrue(v.Estimated);
            Assert.AreEqual("Hot spot (hottest point on the chip) 111 °C, 25 °C above core.", v.Detail);
            Assert.IsFalse(v.Steps.Any(x => x.Contains("thermal paste")));   // the average gap is 24.8 °C: just under the paste limit
            Assert.IsNull(r.Stats.OverheatingShare);
            Assert.IsNull(r.Stats.PowerBrakeShare);
            Assert.IsNull(r.Stats.PowerLimitShare);

            // Hot but holding its clock, or slower but under the limit: not heat.
            Assert.IsNull(Find(GpuCheck.Analyze(Amd(), Check(1000, (s, i) => { if (i < 300) s.HotSpotC = 111; }, NoFlags)), GpuVerdictKind.Heat));
            Assert.IsNull(Find(GpuCheck.Analyze(Amd(), Check(1000, (s, i) => { if (i < 300) { s.HotSpotC = 108; s.ClockMhz = 2200; } }, NoFlags)), GpuVerdictKind.Heat));
        }

        [TestMethod]
        public void AmdWithoutHotSpotUsesTheCore()
        {
            var r = GpuCheck.Analyze(Amd(), Check(1000, (s, i) => { s.HotSpotC = null; if (i < 300) { s.TempC = 96; s.ClockMhz = 2200; } }, NoFlags));
            Assert.AreEqual("Probably heat-limited 30% of the time", r.Main.Title);
            Assert.AreEqual("Core 96 °C.", r.Main.Detail);
        }

        [TestMethod]
        public void IntelHeatFromCoreOrHotSpot()
        {
            var core = GpuCheck.Analyze(Intel(), Check(1000, (s, i) => { s.HotSpotC = null; if (i < 200) { s.TempC = 96; s.ClockMhz = 2000; } }, NoFlags));
            Assert.AreEqual("Probably heat-limited 20% of the time", core.Main.Title);
            Assert.IsTrue(core.Main.Estimated);
            var hot = GpuCheck.Analyze(Intel(), Check(1000, (s, i) => { if (i < 200) { s.HotSpotC = 106; s.ClockMhz = 2000; } }, NoFlags));
            Assert.AreEqual(GpuVerdictKind.Heat, hot.Main.Kind);
        }

        [TestMethod]
        public void AmdAndIntelStayOutOfTheSlowLinkVerdict()
        {
            // Windows never updates their link, so the recorder leaves the live link empty.
            var r = GpuCheck.Analyze(Amd(), Check(600, null, NoFlags));
            CollectionAssert.AreEqual(new[] { GpuVerdictKind.FullSpeed }, Kinds(r));
            Assert.IsNull(r.Stats.SlowLinkShare);
            Assert.IsNull(r.Stats.PcieGen);
            Assert.AreEqual(4, r.Stats.PcieMaxGen);
        }

        // ---- missing values ----

        [TestMethod]
        public void MissingVramTotalPcieLinkAndCpuThread()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(600, (s, i) =>
            {
                s.VramTotalMb = null; s.VramUsedMb = 8150;
                s.PcieGen = null; s.PcieLanes = null; s.PcieMaxGen = null; s.PcieMaxLanes = null;
                s.CpuThread = null; s.PowerLimitW = null; s.MaxClockMhz = null;
            }));
            CollectionAssert.AreEqual(new[] { GpuVerdictKind.FullSpeed }, Kinds(r));
            Assert.IsNull(r.Stats.VramFullShare);
            Assert.IsNull(r.Stats.SlowLinkShare);
            Assert.IsNull(r.Stats.CpuLimitedShare);
            Assert.IsNull(r.Stats.CpuThread);
            Assert.IsNull(r.Stats.PcieMaxGen);
            StringAssert.EndsWith(GpuCheck.StatsLine(r.Stats), " · 300 W · VRAM 8 GB");
        }

        // ---- several at once ----

        [TestMethod]
        public void SeveralVerdictsWorstFirst()
        {
            var r = GpuCheck.Analyze(Nvidia(), Several());
            CollectionAssert.AreEqual(new[]
            {
                GpuVerdictKind.Overheating, GpuVerdictKind.Heat, GpuVerdictKind.PowerDelivery, GpuVerdictKind.SlowLink,
                GpuVerdictKind.VramFull, GpuVerdictKind.CpuLimited,
            }, Kinds(r));
            CollectionAssert.AreEqual(new[] { 3, 2, 2, 2, 1, 1 }, r.Verdicts.Select(v => v.Level).ToList());
            Assert.AreEqual(GpuVerdictKind.Overheating, r.Main.Kind);
            CollectionAssert.AreEqual(new[] { GpuVerdictKind.Overheating, GpuVerdictKind.Heat, GpuVerdictKind.PowerDelivery, GpuVerdictKind.SlowLink },
                r.Warnings.Select(v => v.Kind).ToList());
            Assert.IsFalse(r.Verdicts.Any(v => v.Kind == GpuVerdictKind.FullSpeed));
        }

        /// <summary>Overheating once, heat 15%, power brake 6%, x8 all along, VRAM full 20%, CPU-limited 35%.</summary>
        static List<GpuSample> Several()
        {
            return Check(1000, (s, i) =>
            {
                s.PcieLanes = 8;
                s.VramTotalMb = 8192;
                if (i == 10) s.Flags |= GpuLimits.Overheating | GpuLimits.HardwareSlowdown;
                if (i >= 100 && i < 160) s.Flags |= GpuLimits.PowerBrake | GpuLimits.HardwareSlowdown;
                s.VramUsedMb = i >= 200 && i < 400 ? 8150 : 6000;
                if (i >= 400 && i < 750) { s.CpuThread = 100; s.Load = 60; }
                if (i >= 800 && i < 950) { s.Flags |= GpuLimits.Temperature; s.HotSpotC = 101.4; }
            });
        }

        // ---- the stats line ----

        [TestMethod]
        public void StatsLine()
        {
            var s = new GpuCheckStats
            {
                CountedSeconds = 21 * 60 + 10, Load = 96.2, ClockMhz = 2610.4, PeakClockMhz = 2640, TempC = 74.4, HotSpotC = 86.1,
                PowerW = 310.2, PowerLimitW = 320, VramUsedMb = 9318, VramTotalMb = 16384,
            };
            Assert.AreEqual("21 min · GPU 96% · 2,610 of 2,640 MHz · 74 °C (hot spot 86 °C) · 310 of 320 W · VRAM 9.1 of 16 GB", GpuCheck.StatsLine(s));
            Assert.AreEqual("5 min · GPU 90% · 1,800 MHz · 70 °C", GpuCheck.StatsLine(new GpuCheckStats { CountedSeconds = 300, Load = 90, ClockMhz = 1800, TempC = 70 }));
            Assert.AreEqual("45 s · GPU 90%", GpuCheck.StatsLine(new GpuCheckStats { CountedSeconds = 45, Load = 90 }));
            Assert.AreEqual("", GpuCheck.StatsLine(null));
            Assert.AreEqual("", GpuCheck.StatsLine(new GpuCheckStats()));
        }

        [TestMethod]
        public void StatsLineFromARealCheck()
        {
            var r = GpuCheck.Analyze(Nvidia(), Check(1260));
            Assert.AreEqual("21 min · GPU 97% · 2,630 of 2,650 MHz · 70 °C (hot spot 82 °C) · 300 of 320 W · VRAM 9.1 of 16 GB", GpuCheck.StatsLine(r.Stats));
        }

        [TestMethod]
        public void SameResultsUnderAnyLanguage()
        {
            var samples = Several();
            var line = GpuCheck.StatsLine(GpuCheck.Analyze(Nvidia(), Check(1260)).Stats);
            var invariant = GpuCheck.Analyze(Nvidia(), samples).Verdicts.Select(Text).ToList();
            foreach (var culture in new[] { "de-DE", "fr-FR", "ar-SA" })
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
                Assert.AreEqual(line, GpuCheck.StatsLine(GpuCheck.Analyze(Nvidia(), Check(1260)).Stats), culture);
                CollectionAssert.AreEqual(invariant, GpuCheck.Analyze(Nvidia(), samples).Verdicts.Select(Text).ToList(), culture);
            }
        }

        [TestMethod]
        public void AChecksLengthIsItsGameTime()
        {
            var i = new GpuCheckInfo { Start = new DateTime(2026, 12, 7, 4, 56, 37), End = new DateTime(2026, 12, 7, 5, 7, 37) };
            Assert.AreEqual("11 min", GpuCheck.Minutes(i), "game time not known: the recorded time");
            i.GameSeconds = 8 * 60 + 29;
            Assert.AreEqual("8 min", GpuCheck.Minutes(i));
            i.GameSeconds = 8 * 60 + 30;
            Assert.AreEqual("9 min", GpuCheck.Minutes(i), "rounded like the stats line");
            Assert.AreEqual("9 min", GpuCheck.StatsLine(new GpuCheckStats { CountedSeconds = 8 * 60 + 30 }));
            i.GameSeconds = 45;
            Assert.AreEqual("45 s", GpuCheck.Minutes(i));
            Assert.AreEqual("", GpuCheck.Minutes(null));
        }
    }
}
