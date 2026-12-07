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
    public class GpuCheckRecorderTests
    {
        [TestInitialize]
        public void Init() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        const string Rtx = "NVIDIA GeForce RTX 4080 SUPER", Cpu = "AMD Ryzen 7 9800X3D", Igpu = "AMD Radeon(TM) Graphics", Radeon = "AMD Radeon RX 7900 XTX";
        static readonly DateTime T0 = new DateTime(2026, 12, 20, 19, 2, 11);

        static Reading R(string cat, string dev, string type, string name, double? v, string unit = "")
        {
            return new Reading { Category = cat, Device = dev, Type = type, Name = name, Unit = unit, Value = v };
        }

        /// <summary>NVML's link and limit readings, as HwMonitor puts them on the card on every update.</summary>
        static IEnumerable<Reading> Nvml(string device, ulong reasons = GpuLimits.Reliability, int gen = 4, int lanes = 16)
        {
            var s = new NvmlState { LinkGen = gen, LinkWidth = lanes, MaxLinkGen = 4, MaxLinkWidth = 16, Reasons = reasons };
            return HwMonitor.NvmlLinkReadings(s, device, new Reading[0]);
        }

        /// <summary>One update with the sensor library, as on the test PC: the Ryzen's built-in graphics listed first.</summary>
        static List<Reading> Lhm(double load = 97, ulong reasons = GpuLimits.Reliability)
        {
            var list = new List<Reading>
            {
                R("CPU", Cpu, "Load", "CPU Total", 30, "%"),
                R("CPU", Cpu, "Load", "CPU Core Max", 88, "%"),
                R("CPU", Cpu, "Load", "CPU Core #1", 88, "%"),
                R("CPU", Cpu, "Load", "CPU Core #2", 20, "%"),
                R("GPU", Igpu, "Load", "GPU Core", 3, "%"),
                R("GPU", Igpu, "Temperature", "GPU Core", 45, "°C"),
                R("GPU", Igpu, "Data", "GPU Memory Total", 512.0 * 1048576, "bytes"),
                R("GPU", Rtx, "Load", "GPU Core", load, "%"),
                R("GPU", Rtx, "Load", "GPU Memory Controller", 40, "%"),
                R("GPU", Rtx, "Clock", "GPU Memory", 11502, "MHz"),
                R("GPU", Rtx, "Clock", "GPU Core", 2610, "MHz"),
                R("GPU", Rtx, "Temperature", "GPU Memory Junction", 76, "°C"),
                R("GPU", Rtx, "Temperature", "GPU Core", 70, "°C"),
                R("GPU", Rtx, "Temperature", "GPU Hot Spot", 82, "°C"),
                R("GPU", Rtx, "Power", "GPU Package", 305.5, "W"),
                R("GPU", Rtx, "Data", "GPU Memory Used", 9318.0 * 1048576, "bytes"),
                R("GPU", Rtx, "Data", "GPU Memory Total", 16376.0 * 1048576, "bytes"),
                R("Fans", Rtx, "Control", "GPU Fan 1", 45, "%"),
            };
            list.AddRange(Nvml(Rtx, reasons));
            return list;
        }

        /// <summary>One update without the sensor library: NVML's rows as HwMonitor turns them into readings, and Windows' CPU rows (clocks only).</summary>
        static List<Reading> NvmlOnly()
        {
            string dev = "GPU - " + Rtx;
            var list = new List<Reading>
            {
                R("CPU", "Windows counters", "Load", "Total load", 25, "%"),
                R("CPU", "Windows counters", "Clock", "CPU 0 (core 0) effective clock", 4500, "MHz"),
                R("GPU", dev, "Temperature", "GPU temperature", 65, "°C"),
                R("GPU", dev, "Info", "GPU power", null, "250,3 W / 320 W limit"),
                R("GPU", dev, "Clock", "GPU core clock", 2610, "MHz"),
                R("GPU", dev, "Clock", "GPU memory clock", 11502, "MHz"),
                R("GPU", dev, "Info", "GPU load / mem ctrl", null, "57 % / 12 %"),
                R("GPU", dev, "Load", "GPU fan", 30, "%"),
                R("GPU", dev, "Info", "GPU VRAM used", null, "9318 / 16376 MB"),
                R("GPU", dev, "Info", "GPU P-state", null, "P0"),
            };
            list.AddRange(Nvml(dev, GpuLimits.Temperature | GpuLimits.PowerLimit, 1, 8));
            return list;
        }

        // ---- one second ----

        [TestMethod]
        public void BuildsASampleFromTheSensorLibrary()
        {
            var s = GpuCheckRecorder.ToSample(Lhm(), Rtx);
            Assert.AreEqual(97, s.Load);
            Assert.AreEqual(2610, s.ClockMhz);          // the core, not the memory clock
            Assert.AreEqual(70, s.TempC);
            Assert.AreEqual(82, s.HotSpotC);
            Assert.AreEqual(305.5, s.PowerW);
            Assert.AreEqual(9318, s.VramUsedMb.Value, 1e-6);   // bytes to MB
            Assert.AreEqual(16376, s.VramTotalMb.Value, 1e-6);
            Assert.AreEqual(4, s.PcieGen);
            Assert.AreEqual(16, s.PcieLanes);
            Assert.AreEqual(GpuLimits.Reliability, s.Flags);
            Assert.AreEqual(88, s.CpuThread);
            Assert.IsNull(s.MaxClockMhz);   // once-per-check values are the recorder's
            Assert.IsNull(s.PcieMaxGen);
        }

        [TestMethod]
        public void RebuildsTheLimitBitmaskFromTheFlagReadings()
        {
            var s = GpuCheckRecorder.ToSample(Lhm(97, GpuLimits.Temperature | GpuLimits.PowerLimit | GpuLimits.Overheating), Rtx);
            Assert.AreEqual(GpuLimits.Temperature | GpuLimits.PowerLimit | GpuLimits.Overheating, s.Flags);
            Assert.IsTrue(s.Has(GpuLimits.Overheating));
            Assert.AreEqual(0UL, GpuCheckRecorder.ToSample(Lhm(97, 0), Rtx).Flags);   // read, none set
        }

        [TestMethod]
        public void OnlyTheMainCardCounts()
        {
            var s = GpuCheckRecorder.ToSample(Lhm(), Igpu);
            Assert.AreEqual(3, s.Load);
            Assert.AreEqual(45, s.TempC);
            Assert.AreEqual(512, s.VramTotalMb.Value, 1e-6);
            Assert.IsNull(s.HotSpotC);
            Assert.IsNull(s.Flags);      // NVML's flags belong to the NVIDIA card
            Assert.IsNull(s.PcieGen);

            var r = new GpuCheckRecorder(new GpuCheckInfo(), T0);
            r.Add(Lhm(), Rtx, T0.AddSeconds(1));
            Assert.AreEqual(Rtx, r.Info.Gpu);
            Assert.AreEqual(97, r.Samples[0].Load);
            Assert.AreEqual(70, r.Samples[0].TempC);
        }

        [TestMethod]
        public void WithoutTheSensorLibraryReadsNvmlsRows()
        {
            var s = GpuCheckRecorder.ToSample(NvmlOnly(), "GPU - " + Rtx);
            Assert.AreEqual(57, s.Load);              // from "57 % / 12 %", not the fan's 30 %
            Assert.AreEqual(2610, s.ClockMhz);
            Assert.AreEqual(65, s.TempC);
            Assert.IsNull(s.HotSpotC);
            Assert.AreEqual(250.3, s.PowerW.Value, 1e-9);   // Windows' decimal comma
            Assert.AreEqual(9318, s.VramUsedMb);
            Assert.AreEqual(16376, s.VramTotalMb);
            Assert.AreEqual(1, s.PcieGen);
            Assert.AreEqual(8, s.PcieLanes);
            Assert.AreEqual(GpuLimits.Temperature | GpuLimits.PowerLimit, s.Flags);
            Assert.IsNull(s.CpuThread);               // Windows' thread rows are clocks only: the recorder's own counters fill it in

            var r = new GpuCheckRecorder(new GpuCheckInfo(), T0);
            r.Add(NvmlOnly(), "GPU - " + Rtx, T0.AddSeconds(1));
            Assert.AreEqual(Rtx, r.Info.Gpu);         // the card's name without NVML's prefix
        }

        [TestMethod]
        public void BusiestCpuThread()
        {
            Assert.AreEqual(88, GpuCheckRecorder.BusiestThread(Lhm()));
            var perThread = new List<Reading>
            {
                R("CPU", Cpu, "Load", "CPU Total", 50, "%"),
                R("CPU", Cpu, "Load", "CPU Core #1 Thread #1", 40, "%"),
                R("CPU", Cpu, "Load", "CPU Core #3 Thread #2", 96, "%"),
                R("CPU", Cpu, "Load", "CPU Core #2 Thread #1", null, "%"),
                R("GPU", Rtx, "Load", "CPU Core #9", 100, "%"),   // not a CPU reading
            };
            Assert.AreEqual(96, GpuCheckRecorder.BusiestThread(perThread));
            Assert.AreEqual(100, GpuCheckRecorder.BusiestThread(new[] { R("CPU", Cpu, "Load", "CPU Core Max", 104, "%") }));
            Assert.IsNull(GpuCheckRecorder.BusiestThread(NvmlOnly()));
            Assert.IsNull(GpuCheckRecorder.BusiestThread(new Reading[0]));
        }

        [TestMethod]
        public void NothingReadGivesAnEmptySample()
        {
            var s = GpuCheckRecorder.ToSample(null, null);
            Assert.IsNull(s.Load);
            Assert.IsNull(s.Flags);
            Assert.IsFalse(GpuCheck.IsCounted(s));
        }

        // ---- recording ----

        [TestMethod]
        public void RecordsOneSamplePerUpdateWithGaps()
        {
            var r = new GpuCheckRecorder(new GpuCheckInfo { Gpu = Rtx }, T0);
            foreach (double t in new[] { 1, 2, 4, 5.4, 5.6, 6.45, 6.5 })
                r.Add(Lhm(), Rtx, T0.AddSeconds(t));
            // A missed update (3) stays a gap; two updates in one second never share it.
            CollectionAssert.AreEqual(new[] { 1, 2, 4, 5, 6, 7, 8 }, r.Samples.Select(s => s.Time).ToList());
        }

        [TestMethod]
        public void OncePerCheckValuesGoInEverySample()
        {
            var r = new GpuCheckRecorder(new GpuCheckInfo { Gpu = Rtx }, T0) { MaxClockMhz = 3105, PowerLimitW = 320, PcieMaxGen = 4, PcieMaxLanes = 16 };
            for (int i = 1; i <= 3; i++) r.Add(Lhm(), Rtx, T0.AddSeconds(i));
            foreach (var s in r.Samples)
            {
                Assert.AreEqual(3105, s.MaxClockMhz);
                Assert.AreEqual(320, s.PowerLimitW);
                Assert.AreEqual(4, s.PcieMaxGen);
                Assert.AreEqual(16, s.PcieMaxLanes);
            }
        }

        [TestMethod]
        public void CountsGameTimeAndKnowsWhenItsTooShort()
        {
            var r = new GpuCheckRecorder(new GpuCheckInfo { Gpu = Rtx }, T0);
            for (int i = 1; i <= 100; i++) r.Add(Lhm(5), Rtx, T0.AddSeconds(i));     // desktop
            for (int i = 101; i <= 279; i++) r.Add(Lhm(97), Rtx, T0.AddSeconds(i));  // 179 s of game
            var p = r.Progress;
            Assert.IsTrue(p.Running);
            Assert.AreEqual(179, p.CountedSeconds);
            Assert.AreEqual(97, p.Load);
            Assert.AreEqual(70, p.TempC);
            Assert.IsTrue(r.TooShort);
            Assert.IsNull(r.Samples[0].GameInFront, "made by hand, not by Start: the window in front isn't read");
            r.Add(Lhm(97), Rtx, T0.AddSeconds(280));
            Assert.IsFalse(r.TooShort);
        }

        [TestMethod]
        public void SecondsWithTheGameInFrontCountAtAnyLoad()
        {
            string front = "chrome.exe", leader = "chrome.exe";
            var r = new GpuCheckRecorder(new GpuCheckInfo { Gpu = Rtx }, T0) { FrontProgram = () => front, Leader = () => leader };
            for (int i = 1; i <= 60; i++) r.Add(Lhm(12), Rtx, T0.AddSeconds(i));      // the browser, before the game
            Assert.AreEqual(60, r.Progress.CountedSeconds, "the browser leads, so it's the game so far");
            front = "cs2.exe";
            for (int i = 61; i <= 120; i++) r.Add(Lhm(18), Rtx, T0.AddSeconds(i));    // a capped game; the browser still leads
            Assert.AreEqual(60, r.Progress.CountedSeconds);
            leader = "cs2.exe";
            for (int i = 121; i <= 300; i++) r.Add(Lhm(18), Rtx, T0.AddSeconds(i));
            Assert.AreEqual(240, r.Progress.CountedSeconds, "the game leads: its earlier seconds count, the browser's don't");
            Assert.IsFalse(r.TooShort);
            front = "IsItCooked.exe";
            for (int i = 301; i <= 320; i++) r.Add(Lhm(18), Rtx, T0.AddSeconds(i));   // back in the app to press Stop
            front = null;
            r.Add(Lhm(18), Rtx, T0.AddSeconds(321));                                   // nothing in front (the lock screen)
            r.Stop(T0.AddSeconds(322));

            Assert.AreEqual("cs2.exe", r.Info.Game);
            Assert.AreEqual(240, r.Progress.CountedSeconds);
            var s = r.Samples;
            Assert.IsFalse(s[0].GameInFront.Value);
            Assert.IsTrue(s[100].GameInFront.Value);
            Assert.IsFalse(s[310].GameInFront.Value);
            Assert.IsFalse(s.Last().GameInFront.Value);
            Assert.AreEqual(240, GpuCheck.Analyze(r.ToFile()).CountedSeconds);
        }

        [TestMethod]
        public void TheHeadersGameDecidesWhatsInFront()
        {
            var r = new GpuCheckRecorder(new GpuCheckInfo { Gpu = Rtx, Game = "eldenring.exe" }, T0)
            {
                FrontProgram = () => "eldenring.exe", Leader = () => { throw new InvalidOperationException(); },
            };
            for (int i = 1; i <= 200; i++) r.Add(Lhm(10), Rtx, T0.AddSeconds(i));
            r.Stop(T0.AddSeconds(201));
            Assert.AreEqual("eldenring.exe", r.Info.Game);
            Assert.AreEqual(200, r.Progress.CountedSeconds);
        }

        [TestMethod]
        public void StopsByItselfAfterAnHour()
        {
            var r = new GpuCheckRecorder(new GpuCheckInfo { Gpu = Rtx }, T0);
            for (int i = 1; i <= GpuCheck.MaxSeconds + 10; i++) r.Add(Lhm(), Rtx, T0.AddSeconds(i));
            Assert.IsTrue(r.Done);
            Assert.AreEqual(T0.AddSeconds(GpuCheck.MaxSeconds), r.Info.End);
            Assert.AreEqual(GpuCheck.MaxSeconds - 1, r.Samples.Count);
            Assert.AreEqual(GpuCheck.MaxSeconds - 1, r.Samples.Last().Time);
            Assert.IsFalse(r.Progress.Running);
            Assert.AreEqual(TimeSpan.FromHours(1), r.Progress.Elapsed);
            Assert.AreEqual(TimeSpan.FromHours(1), r.Info.Duration);
        }

        [TestMethod]
        public void StopIsSafeTwiceAndEndsRecording()
        {
            var r = new GpuCheckRecorder(new GpuCheckInfo { Gpu = Rtx }, T0);
            r.Add(Lhm(), Rtx, T0.AddSeconds(1));
            r.Stop(T0.AddSeconds(2));
            r.Stop(T0.AddSeconds(9));
            r.Add(Lhm(), Rtx, T0.AddSeconds(3));
            Assert.IsTrue(r.Done);
            Assert.AreEqual(T0.AddSeconds(2), r.Info.End);
            Assert.AreEqual(1, r.Samples.Count);
            Assert.AreEqual(1, r.ToFile().Samples.Count);
            Assert.AreSame(r.Info, r.ToFile().Info);
        }

        [TestMethod]
        public void ARecordedCheckAnalyzes()
        {
            var r = new GpuCheckRecorder(new GpuCheckInfo { Gpu = Rtx }, T0) { PcieMaxGen = 4, PcieMaxLanes = 16, PowerLimitW = 320 };
            for (int i = 1; i <= 300; i++) r.Add(Lhm(), Rtx, T0.AddSeconds(i));
            r.Stop(T0.AddSeconds(301));
            var result = GpuCheck.Analyze(r.ToFile());
            Assert.AreEqual(300, result.CountedSeconds);
            Assert.AreEqual(GpuVerdictKind.FullSpeed, result.Main.Kind);
            Assert.AreEqual("5 min · GPU 97% · 2,610 of 2,610 MHz · 70 °C (hot spot 82 °C) · 306 of 320 W · VRAM 9.1 of 16 GB", GpuCheck.StatsLine(result.Stats));
        }

        // ---- the header, from what Start read ----

        static GpuCheckSetup TwoCards()
        {
            return new GpuCheckSetup
            {
                Adapters =
                {
                    new GpuAdapter { Name = Igpu, VendorId = GpuKinds.Amd, DeviceId = 0x13C0, Kind = GpuKind.Integrated, MaxLinkGen = 4, MaxLinkWidth = 16 },
                    new GpuAdapter { Name = Rtx, VendorId = GpuKinds.Nvidia, DeviceId = 0x2702, Kind = GpuKind.Card, MaxLinkGen = 4, MaxLinkWidth = 16 },
                    new GpuAdapter { Name = Radeon, VendorId = GpuKinds.Amd, DeviceId = 0x744C, Kind = GpuKind.Card, MaxLinkGen = 4, MaxLinkWidth = 16 },
                },
                Drivers =
                {
                    new DriverInfo { Device = Igpu, Vendor = "AMD", Version = "32.0.12033.1030" },
                    new DriverInfo { Device = Rtx, Vendor = "NVIDIA", Version = "32.0.15.9144" },
                    new DriverInfo { Device = Radeon, Vendor = "AMD", Version = "32.0.21025.1024" },
                },
                // NVML's "possible in this slot": the card is in a slot wired x8.
                NvmlCard = new NvmlState { MaxLinkGen = 4, MaxLinkWidth = 8, EnforcedPowerLimitW = 320 },
                NvmlName = Rtx, NvmlDriver = "591.44", NvmlMaxClockMhz = 3105, Bios = "F12",
            };
        }

        [TestMethod]
        public void HeaderForAnNvidiaCard()
        {
            var r = new GpuCheckRecorder(new GpuCheckInfo { App = "2.1.0" }, T0);
            r.UseSetup(TwoCards());
            r.Add(Lhm(), Rtx, T0.AddSeconds(1));
            var info = r.Info;
            Assert.AreEqual(Rtx, info.Gpu);
            Assert.AreEqual(GpuKinds.Nvidia, info.VendorId);
            Assert.AreEqual(0x2702, info.DeviceId);
            Assert.AreEqual("591.44", info.Driver);
            Assert.AreEqual("F12", info.Bios);
            var s = r.Samples[0];
            Assert.AreEqual(3105, s.MaxClockMhz);
            Assert.AreEqual(320, s.PowerLimitW);
            Assert.AreEqual(4, s.PcieMaxGen);
            Assert.AreEqual(8, s.PcieMaxLanes);   // NVML's, already limited by the slot
        }

        [TestMethod]
        public void HeaderForAnotherCardIgnoresNvml()
        {
            // An AMD card is the main one; NVML reads the NVIDIA card next to it, so none of its values apply.
            var list = Lhm();
            list.Add(R("GPU", Radeon, "Load", "GPU Core", 99, "%"));
            var r = new GpuCheckRecorder(new GpuCheckInfo(), T0);
            r.UseSetup(TwoCards());
            r.Add(list, Radeon, T0.AddSeconds(1));
            var info = r.Info;
            Assert.AreEqual(Radeon, info.Gpu);
            Assert.AreEqual(GpuKinds.Amd, info.VendorId);
            Assert.AreEqual(0x744C, info.DeviceId);
            Assert.AreEqual("32.0.21025.1024", info.Driver);
            var s = r.Samples[0];
            Assert.AreEqual(99, s.Load);
            Assert.IsNull(s.MaxClockMhz);
            Assert.IsNull(s.PowerLimitW);
            Assert.IsNull(s.Flags);
            Assert.IsNull(s.PcieGen);
            Assert.AreEqual(4, s.PcieMaxGen);     // Windows' maximum
            Assert.AreEqual(16, s.PcieMaxLanes);
        }

        [TestMethod]
        public void ValuesSetByHandStay()
        {
            var r = new GpuCheckRecorder(new GpuCheckInfo { Driver = "590.00" }, T0) { PowerLimitW = 250 };
            r.UseSetup(TwoCards());
            r.Add(Lhm(), Rtx, T0.AddSeconds(1));
            Assert.AreEqual("590.00", r.Info.Driver);
            Assert.AreEqual(250, r.Samples[0].PowerLimitW);
            Assert.AreEqual(3105, r.Samples[0].MaxClockMhz);
        }
    }
}
