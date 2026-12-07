// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class RecordingCsvTests
    {
        const string Rtx = "NVIDIA GeForce RTX 4080 SUPER", Cpu = "AMD Ryzen 7 9800X3D", Igpu = "AMD Radeon(TM) Graphics";
        static readonly DateTime T0 = new DateTime(2026, 12, 20, 19, 2, 11);

        [TestInitialize]
        public void Init() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        [TestCleanup]
        public void Cleanup() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        // Three seconds as 2.0's "Record to CSV" writes them; 19:02:13 was missed and the third has no CPU reading.
        const string Tiny =
            "Time,\"AMD Ryzen 7 9800X3D / CPU Core Max (%)\",\"AMD Radeon(TM) Graphics / GPU Core (%)\",\"AMD Radeon(TM) Graphics / GPU Core (°C)\"," +
            "\"NVIDIA GeForce RTX 4080 SUPER / GPU Core (%)\",\"NVIDIA GeForce RTX 4080 SUPER / GPU Core (MHz)\",\"NVIDIA GeForce RTX 4080 SUPER / GPU Core (°C)\"," +
            "\"NVIDIA GeForce RTX 4080 SUPER / GPU Hot Spot (°C)\",\"NVIDIA GeForce RTX 4080 SUPER / GPU Package (W)\"," +
            "\"NVIDIA GeForce RTX 4080 SUPER / GPU Memory Used (bytes)\",\"NVIDIA GeForce RTX 4080 SUPER / GPU Memory Total (bytes)\"," +
            "\"NVIDIA GeForce RTX 4080 SUPER / PCIe gen ()\",\"NVIDIA GeForce RTX 4080 SUPER / PCIe lanes ()\"," +
            "\"NVIDIA GeForce RTX 4080 SUPER / Limited by: Idle ()\",\"NVIDIA GeForce RTX 4080 SUPER / Limited by: Temperature ()\"\r\n" +
            "2026-12-20 19:02:11,88,3,45,97,2610,70,82,305.5,9770631168,17171480576,4,16,0,0\r\n" +
            "2026-12-20 19:02:12,90,2,45,98,2595,71,84,310,9770631168,17171480576,4,16,0,1\r\n" +
            "2026-12-20 19:02:14,,4,46,5,210,50,55,30,1048576000,17171480576,1,16,1,0\r\n";

        [TestMethod]
        public void ReadsATinyRecording()
        {
            var check = RecordingCsv.Read(Tiny, maxClockMhz: 3105, powerLimitW: 320, pcieMaxGen: 4, pcieMaxLanes: 16);
            Assert.AreEqual(Rtx, check.Info.Gpu);   // the main card is guessed; the built-in Radeon is left out
            Assert.AreEqual(T0, check.Info.Start);
            Assert.AreEqual(T0.AddSeconds(4), check.Info.End);
            CollectionAssert.AreEqual(new[] { 0, 1, 3 }, check.Samples.Select(s => s.Time).ToArray());

            var a = check.Samples[0];
            Assert.AreEqual(97, a.Load);
            Assert.AreEqual(2610, a.ClockMhz);
            Assert.AreEqual(70, a.TempC);
            Assert.AreEqual(82, a.HotSpotC);
            Assert.AreEqual(305.5, a.PowerW);
            Assert.AreEqual(9318, a.VramUsedMb.Value, 1e-9);
            Assert.AreEqual(16376, a.VramTotalMb.Value, 1e-9);
            Assert.AreEqual(4, a.PcieGen);
            Assert.AreEqual(16, a.PcieLanes);
            Assert.AreEqual(0UL, a.Flags);
            Assert.AreEqual(88, a.CpuThread);
            Assert.AreEqual(3105, a.MaxClockMhz);
            Assert.AreEqual(320, a.PowerLimitW);
            Assert.AreEqual(4, a.PcieMaxGen);
            Assert.AreEqual(16, a.PcieMaxLanes);

            Assert.AreEqual(GpuLimits.Temperature, check.Samples[1].Flags);
            var c = check.Samples[2];
            Assert.AreEqual(GpuLimits.Idle, c.Flags);
            Assert.AreEqual(1000, c.VramUsedMb.Value, 1e-9);
            Assert.AreEqual(1, c.PcieGen);
            Assert.IsNull(c.CpuThread);   // an empty cell was not read that second
        }

        [TestMethod]
        public void AnEmptyFileGivesAnEmptyCheck()
        {
            Assert.AreEqual(0, RecordingCsv.Read(null).Samples.Count);
            Assert.AreEqual(0, RecordingCsv.Read("").Samples.Count);
            Assert.AreEqual(0, RecordingCsv.Read(Tiny.Substring(0, Tiny.IndexOf('\n') + 1)).Samples.Count);
        }

        [TestMethod]
        public void ARecordingGivesTheSameSamplesAsTheLiveCheck()
        {
            var csv = new StringWriter();
            var live = new GpuCheckRecorder(new GpuCheckInfo { Gpu = Rtx, Start = T0 }, T0) { MaxClockMhz = 3105, PowerLimitW = 320, PcieMaxGen = 4, PcieMaxLanes = 16 };
            using (var writer = new SensorCsv(csv))
                for (int i = 0; i < 200; i++)
                {
                    var update = Update(i);
                    writer.Write(update, T0.AddSeconds(i));
                    live.Add(update, Rtx, T0.AddSeconds(i));
                }
            live.Stop(T0.AddSeconds(200));

            var read = RecordingCsv.Read(csv.ToString(), maxClockMhz: 3105, powerLimitW: 320, pcieMaxGen: 4, pcieMaxLanes: 16);
            var want = live.ToFile();
            Assert.AreEqual(want.Info.Gpu, read.Info.Gpu);
            Assert.AreEqual(want.Info.End, read.Info.End);
            Assert.AreEqual(want.Samples.Count, read.Samples.Count);
            for (int i = 0; i < want.Samples.Count; i++) Same(want.Samples[i], read.Samples[i], i);

            var result = GpuCheck.Analyze(read);
            Assert.IsFalse(result.TooShort);
            Assert.AreEqual(GpuVerdictKind.FullSpeed, result.Verdicts.Single().Kind);
        }

        /// <summary>One update with the sensor library and NVML's link and limit rows, as on the test PC.</summary>
        static List<Reading> Update(int i)
        {
            var list = new List<Reading>
            {
                R("CPU", Cpu, "Load", "CPU Total", 30, "%"),
                R("CPU", Cpu, "Load", "CPU Core #1 Thread #1", 70 + i % 7, "%"),
                R("CPU", Cpu, "Load", "CPU Core #1 Thread #2", 20, "%"),
                R("CPU", Cpu, "Clock", "CPU Core #1", 5225.125, "MHz"),
                R("GPU", Igpu, "Load", "GPU Core", 3, "%"),
                R("GPU", Igpu, "Data", "GPU Memory Total", 512.0 * 1048576, "bytes"),
                R("GPU", Rtx, "Load", "GPU Core", 95 + i % 4, "%"),
                R("GPU", Rtx, "Load", "GPU Memory Controller", 40, "%"),
                R("GPU", Rtx, "Clock", "GPU Core", 2600 + (i % 5) * 7.5, "MHz"),
                R("GPU", Rtx, "Temperature", "GPU Core", 70, "°C"),
                R("GPU", Rtx, "Temperature", "GPU Hot Spot", 82.25, "°C"),
                R("GPU", Rtx, "Power", "GPU Package", 305.5, "W"),
                R("GPU", Rtx, "Data", "GPU Memory Used", (9000.0 + i) * 1048576, "bytes"),
                R("GPU", Rtx, "Data", "GPU Memory Total", 16376.0 * 1048576, "bytes"),
                R("Fans", Rtx, "Control", "GPU Fan 1", 45, "%"),
            };
            var s = new NvmlState { LinkGen = 4, LinkWidth = 16, MaxLinkGen = 4, MaxLinkWidth = 16, Reasons = i % 50 == 0 ? GpuLimits.Idle : GpuLimits.Reliability };
            list.AddRange(HwMonitor.NvmlLinkReadings(s, Rtx, list));
            return list;
        }

        static Reading R(string cat, string dev, string type, string name, double v, string unit)
        {
            return new Reading { Category = cat, Device = dev, Type = type, Name = name, Unit = unit, Value = v };
        }

        static void Same(GpuSample want, GpuSample got, int i)
        {
            string at = " at sample " + i.ToString(CultureInfo.InvariantCulture);
            Assert.AreEqual(want.Time, got.Time, "Time" + at);
            Assert.AreEqual(want.Load, got.Load, "Load" + at);
            Assert.AreEqual(want.ClockMhz, got.ClockMhz, "ClockMhz" + at);
            Assert.AreEqual(want.MaxClockMhz, got.MaxClockMhz, "MaxClockMhz" + at);
            Assert.AreEqual(want.TempC, got.TempC, "TempC" + at);
            Assert.AreEqual(want.HotSpotC, got.HotSpotC, "HotSpotC" + at);
            Assert.AreEqual(want.PowerW, got.PowerW, "PowerW" + at);
            Assert.AreEqual(want.PowerLimitW, got.PowerLimitW, "PowerLimitW" + at);
            Assert.AreEqual(want.VramUsedMb.Value, got.VramUsedMb.Value, 1e-6, "VramUsedMb" + at);
            Assert.AreEqual(want.VramTotalMb.Value, got.VramTotalMb.Value, 1e-6, "VramTotalMb" + at);
            Assert.AreEqual(want.PcieGen, got.PcieGen, "PcieGen" + at);
            Assert.AreEqual(want.PcieLanes, got.PcieLanes, "PcieLanes" + at);
            Assert.AreEqual(want.PcieMaxGen, got.PcieMaxGen, "PcieMaxGen" + at);
            Assert.AreEqual(want.PcieMaxLanes, got.PcieMaxLanes, "PcieMaxLanes" + at);
            Assert.AreEqual(want.CpuThread, got.CpuThread, "CpuThread" + at);
            Assert.AreEqual(want.Flags, got.Flags, "Flags" + at);
        }
    }
}
