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
    public class HardwareSnapshotTests
    {
        [TestInitialize]
        public void Init() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        static Reading R(string cat, string dev, string type, string name, double? v, string unit = "")
        {
            return new Reading { Category = cat, Device = dev, Type = type, Name = name, Unit = unit, Value = v, Min = v, Max = v };
        }

        /// <summary>A reading from the motherboard's own sensor chips.</summary>
        static Reading B(string cat, string dev, string type, string name, double? v, string unit = "")
        {
            var r = R(cat, dev, type, name, v, unit); r.Board = true; return r;
        }

        static List<Reading> GamingPc()
        {
            return new List<Reading>
            {
                R("CPU", "AMD Ryzen 7 7800X3D", "Temperature", "Core (Tctl/Tdie)", 72, "°C"),
                R("CPU", "AMD Ryzen 7 7800X3D", "Power", "Package", 80, "W"),
                R("CPU", "AMD Ryzen 7 7800X3D", "Load", "CPU Total", 35, "%"),
                R("CPU", "AMD Ryzen 7 7800X3D", "Clock", "Core #1", 4800, "MHz"),
                R("CPU", "AMD Ryzen 7 7800X3D", "Clock", "Core #2", 4700, "MHz"),
                R("CPU", "AMD Ryzen 7 7800X3D", "Load", "CPU Core #1", 50, "%"),
                R("CPU", "AMD Ryzen 7 7800X3D", "Load", "CPU Core #2", 40, "%"),
                R("CPU", "AMD Ryzen 7 7800X3D", "Temperature", "Core #1", 91, "°C"),
                R("CPU", "AMD Ryzen 7 7800X3D", "Voltage", "Core #1 VID", 1.2, "V"),
                R("GPU", "AMD Radeon(TM) Graphics", "Temperature", "GPU Core", 50, "°C"),
                R("GPU", "NVIDIA GeForce RTX 4070", "Temperature", "GPU Core", 83, "°C"),
                R("GPU", "NVIDIA GeForce RTX 4070", "Temperature", "GPU Hot Spot", 96, "°C"),
                R("GPU", "NVIDIA GeForce RTX 4070", "Power", "GPU Package", 180, "W"),
                R("Memory", "Total Memory", "Load", "Memory", 93, "%"),
                R("Storage", "Samsung SSD 990 PRO", "Temperature", "Temperature", 64, "°C"),
                R("Storage", "WD Blue", "Temperature", "Temperature", 41, "°C"),
                R("Storage", "Samsung SSD 990 PRO", "Level", "Life", 45, "%"),
                R("Storage", "Samsung SSD 990 PRO", "Data", "Data Written", 2e12, "bytes"),
                R("Storage", "WD Blue", "Data", "Data Written", 1e12, "bytes"),
                R("Power", "Nuvoton NCT6799D", "Voltage", "+12V", 11.2, "V"),
                R("Fans", "Nuvoton NCT6799D", "Fan", "Fan #1", 0, "RPM"),
                R("Fans", "Nuvoton NCT6799D", "Fan", "Fan #2", 1200, "RPM"),
                R("Fans", "NVIDIA GeForce RTX 4070", "Control", "GPU Fan", 45, "%"),
            };
        }

        static TileState Tile(HardwareSnapshot s, string cat, string label) { return s.Tiles[cat].Single(t => t.Label == label); }

        [TestMethod]
        public void EveryTabHasItsTilesInOrder()
        {
            var s = HardwareSnapshot.From(new List<Reading>(), new List<int[]>());
            foreach (var cat in HardwareSnapshot.Categories)
                CollectionAssert.AreEqual(HardwareSnapshot.TileLabels[cat], s.Tiles[cat].Select(t => t.Label).ToArray(), cat);
            Assert.AreEqual("n/a", Tile(s, "CPU", "Temperature").Value);
            Assert.AreEqual(Tone.Muted, Tile(s, "CPU", "Temperature").Tone);
            Assert.AreEqual("0 of 0", Tile(s, "Fans", "Fans spinning").Value);
        }

        [TestMethod]
        public void TheDedicatedGraphicsCardComesFirst()
        {
            var s = HardwareSnapshot.From(GamingPc(), new List<int[]>());
            Assert.AreEqual("NVIDIA GeForce RTX 4070", s.MainGpu);
            Assert.AreEqual("83.0 °C", Tile(s, "GPU", "Temperature").Value);
            Assert.AreEqual(Tone.Warn, Tile(s, "GPU", "Temperature").Tone);
            Assert.AreEqual(Tone.Warn, Tile(s, "GPU", "Hot spot").Tone);
            var rows = s.RowsFor("GPU");
            Assert.AreEqual("NVIDIA GeForce RTX 4070", rows.First().Device);
            Assert.AreEqual("AMD Radeon(TM) Graphics", rows.Last().Device);
        }

        [TestMethod]
        public void PowerSupplyRailsGetATileEach()
        {
            var list = new List<Reading>
            {
                B("Power", "Nuvoton NCT6799D", "Voltage", "Vcore", 1.2, "V"),
                B("Power", "Nuvoton NCT6799D", "Voltage", "+12V", 12.096, "V"),
                B("Power", "Nuvoton NCT6799D", "Voltage", "+5V", 4.6, "V"),
                B("Power", "Nuvoton NCT6799D", "Voltage", "+5VSB", 5.1, "V"),
                B("Power", "Nuvoton NCT6799D", "Voltage", "+3V Standby", 3.36, "V"),
                B("Power", "Nuvoton NCT6799D", "Voltage", "+3.3V", 3.328, "V"),
            };
            var s = HardwareSnapshot.From(list, new List<int[]>());
            Assert.AreEqual("12.096 V", Tile(s, "Power", "+12V rail").Value);
            Assert.AreEqual(Tone.Good, Tile(s, "Power", "+12V rail").Tone);
            Assert.AreEqual(Tone.Bad, Tile(s, "Power", "+5V rail").Tone, "4.6 V is more than 5% under");
            Assert.AreEqual("3.328 V", Tile(s, "Power", "+3.3V rail").Value);
            Assert.AreEqual(Tone.Good, Tile(s, "Power", "+3.3V rail").Tone);
            Assert.AreEqual(5.0, HardwareSnapshot.Rail(list, 5).Value.Value - 4.6 + 5.0, 0.001, "+5V, not the standby rail next to it");

            // A board without the rails (many have only +3.3V), and a channel that isn't scaled for the board.
            var bare = new List<Reading>
            {
                B("Power", "Nuvoton NCT6701D", "Voltage", "+3.3V", 3.328, "V"),
                B("Power", "Nuvoton NCT6701D", "Voltage", "+3V Standby", 3.36, "V"),
                B("Power", "Nuvoton NCT6701D", "Voltage", "+12V", 1.016, "V"),
                B("Power", "Nuvoton NCT6701D", "Voltage", "Voltage #5", 5.0, "V"),
            };
            s = HardwareSnapshot.From(bare, new List<int[]>());
            Assert.AreEqual(Tone.Muted, Tile(s, "Power", "+12V rail").Tone, "1 V on a 12 V rail is no reading: the PC would be off");
            Assert.AreEqual(Tone.Muted, Tile(s, "Power", "+5V rail").Tone);
            Assert.AreEqual(Tone.Good, Tile(s, "Power", "+3.3V rail").Tone);
            Assert.IsNull(s.Rail12); Assert.IsNull(s.Rail5);
            Assert.AreEqual(3.328, s.Rail33.Value);

            // A power supply with a data cable reports its own rails.
            var digital = new List<Reading> { R("Power", "Corsair HX1000i", "Voltage", "+12V", 12.03, "V"), R("Power", "Corsair HX1000i", "Voltage", "+5V", 5.02, "V") };
            s = HardwareSnapshot.From(digital, new List<int[]>());
            Assert.AreEqual(12.03, s.Rail12.Value);
            Assert.AreEqual(Tone.Good, Tile(s, "Power", "+5V rail").Tone);
        }

        [TestMethod]
        public void TilesUseTheRightThresholds()
        {
            var s = HardwareSnapshot.From(GamingPc(), new List<int[]>());
            Assert.AreEqual("72.0 °C", Tile(s, "CPU", "Temperature").Value);
            Assert.AreEqual(Tone.Good, Tile(s, "CPU", "Temperature").Tone);
            Assert.AreEqual(Tone.Warn, Tile(s, "Memory", "RAM load").Tone);
            Assert.AreEqual("64.0 °C", Tile(s, "Storage", "Hottest drive").Value);
            Assert.AreEqual("Samsung SSD 990 PRO", Tile(s, "Storage", "Hottest drive").Sub);
            Assert.AreEqual(Tone.Warn, Tile(s, "Storage", "Hottest drive").Tone);
            Assert.AreEqual(Tone.Warn, Tile(s, "Storage", "Life left").Tone);   // 45 % left: amber
            Assert.AreEqual("3.00 TB", Tile(s, "Storage", "Total written").Value);
            Assert.AreEqual("260 W", Tile(s, "Power", "CPU + GPU").Value);
            Assert.AreEqual(Tone.Bad, Tile(s, "Power", "+12V rail").Tone);
            Assert.AreEqual("1 of 2", Tile(s, "Fans", "Fans spinning").Value);
            Assert.AreEqual("Fan #2", Tile(s, "Fans", "Fastest fan").Sub);
            Assert.AreEqual("45.0 %", Tile(s, "Fans", "GPU fan").Value);
        }

        [TestMethod]
        public void TemperaturesCardTakesTheWorstPart()
        {
            var s = HardwareSnapshot.From(GamingPc(), new List<int[]>());
            Assert.AreEqual(2, s.Temperatures.Level);
            Assert.AreEqual("CPU 72° · GPU 83° · Drive 64°", s.Temperatures.Headline);
            Assert.AreEqual("", s.Temperatures.Detail);

            var hot = GamingPc(); hot.Add(R("Storage", "Old HDD", "Temperature", "Temperature", 71, "°C"));
            Assert.AreEqual(3, HardwareSnapshot.From(hot, new List<int[]>()).Temperatures.Level);
        }

        [TestMethod]
        public void MissingCpuTemperatureLinksToTheFix()
        {
            var s = HardwareSnapshot.From(new List<Reading> { R("GPU", "NVIDIA GeForce RTX 4070", "Temperature", "GPU Core", 60, "°C") }, new List<int[]>());
            Assert.AreEqual(0, s.Temperatures.Level);
            Assert.AreEqual("GPU 60°", s.Temperatures.Headline);
            Assert.AreEqual("CPU: turn on", s.Temperatures.Detail);
            Assert.AreEqual("hardware/cpu", s.Temperatures.Link);
            var none = HardwareSnapshot.From(new List<Reading>(), new List<int[]>()).Temperatures;
            Assert.AreEqual("No data", none.Headline);
            Assert.AreEqual(Levels.Unknown, none.Level);
        }

        [TestMethod]
        public void SensorTableIsSortedByDeviceTypeAndNumber()
        {
            var list = new List<Reading>
            {
                R("CPU", "CPU A", "Clock", "Core #10", 1, "MHz"),
                R("CPU", "CPU A", "Clock", "Core #2", 1, "MHz"),
                R("CPU", "CPU A", "Temperature", "Core #1", 50, "°C"),
                R("CPU", "CPU A", "Temperature", "Core #1", 51, "°C"),   // same sensor twice: shown once
                R("CPU", "CPU A", "Mystery", "Thing", 1),
                R("CPU", "CPU A", "Load", "CPU Total", 5, "%"),
            };
            var rows = HardwareSnapshot.From(list, new List<int[]>()).RowsFor("CPU");
            CollectionAssert.AreEqual(new[] { "Core #1", "Core #2", "Core #10", "CPU Total", "Thing" }, rows.Select(r => r.Name).ToArray());
        }

        [TestMethod]
        public void PowerTabAddsCpuAndGpuPower()
        {
            var rows = HardwareSnapshot.From(GamingPc(), new List<int[]>()).RowsFor("Power").Select(r => r.Name).ToList();
            CollectionAssert.Contains(rows, "+12V");
            CollectionAssert.Contains(rows, "Package");
            CollectionAssert.Contains(rows, "GPU Package");
        }

        [TestMethod]
        public void CoreRowsMatchSensorsToCores()
        {
            var s = HardwareSnapshot.From(GamingPc(), new List<int[]> { new[] { 0 }, new[] { 1 } });
            Assert.AreEqual(2, s.Cores.Count);
            Assert.AreEqual("Core 0", s.Cores[0].Core);
            Assert.AreEqual("50.0 %", s.Cores[0].Load);
            Assert.AreEqual("4,800 MHz", s.Cores[0].Clock);
            Assert.AreEqual("1.200 V", s.Cores[0].Voltage);
            Assert.AreEqual("91.0 °C", s.Cores[0].Temperature);
            Assert.AreEqual(Tone.Bad, s.Cores[0].TemperatureTone);
            Assert.AreEqual("-", s.Cores[1].Temperature);
            Assert.AreEqual("-", s.Cores[1].Voltage);
        }

        [TestMethod]
        public void EachTabHasSomethingToGraph()
        {
            var s = HardwareSnapshot.From(GamingPc(), new List<int[]>());
            Assert.AreEqual("Core (Tctl/Tdie)", s.DefaultGraph["CPU"].Name);
            Assert.AreEqual("NVIDIA GeForce RTX 4070", s.DefaultGraph["GPU"].Device);
            Assert.AreEqual("Samsung SSD 990 PRO", s.DefaultGraph["Storage"].Device);
            Assert.AreEqual("Fan #2", s.DefaultGraph["Fans"].Name);
        }

        [TestMethod]
        public void TableColoursOnlyHotTemperatures()
        {
            Assert.AreEqual(Tone.Bad, HardwareSnapshot.ValueTone(R("CPU", "x", "Temperature", "Core", 95)));
            Assert.AreEqual(Tone.Warn, HardwareSnapshot.ValueTone(R("CPU", "x", "Temperature", "Core", 85)));
            Assert.AreEqual(Tone.Normal, HardwareSnapshot.ValueTone(R("CPU", "x", "Temperature", "Core", 60)));
            Assert.AreEqual(Tone.Normal, HardwareSnapshot.ValueTone(R("Storage", "x", "Temperature", "Critical Temperature", 95)));
            Assert.AreEqual(Tone.Normal, HardwareSnapshot.ValueTone(R("CPU", "x", "Power", "Package", 200)));
        }

        [TestMethod]
        public void HistoryKeepsTheLastReadings()
        {
            var h = new SensorHistory(3);
            for (int i = 1; i <= 5; i++) h.Add(new[] { R("CPU", "x", "Temperature", "Core", i), R("CPU", "x", "Info", "Name", 1), R("CPU", "x", "Load", "Total", null) });
            CollectionAssert.AreEqual(new[] { 3.0, 4.0, 5.0 }, h.Get("CPU|x|Temperature|Core"));
            Assert.AreEqual(0, h.Get("CPU|x|Info|Name").Length);
            Assert.AreEqual(0, h.Get(null).Length);
            Assert.AreEqual(1, h.Count);
        }

        [TestMethod]
        public void CsvKeepsTheColumnsOfTheFirstLine()
        {
            var w = new StringWriter();
            using (var csv = new SensorCsv(w))
            {
                csv.Write(new List<Reading> { R("CPU", "Ryzen", "Temperature", "Tctl", 61.25, "°C"), R("GPU", "RTX", "Load", "GPU \"Core\"", 3) }, new DateTime(2026, 12, 6, 20, 1, 2));
                csv.Write(new List<Reading> { R("GPU", "RTX", "Load", "GPU \"Core\"", 4), R("Fans", "x", "Fan", "New", 900) }, new DateTime(2026, 12, 6, 20, 1, 3));
                csv.Dispose();
                csv.Write(new List<Reading>(), DateTime.Now);   // after closing: ignored, no exception
            }
            var lines = w.ToString().Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
            Assert.AreEqual(3, lines.Length);
            Assert.AreEqual("Time,\"Ryzen / Tctl (°C)\",\"RTX / GPU 'Core' ()\"", lines[0]);
            Assert.AreEqual("2026-12-06 20:01:02,61.25,3", lines[1]);
            Assert.AreEqual("2026-12-06 20:01:03,,4", lines[2]);
        }

        const string Rtx = "NVIDIA GeForce RTX 4080 SUPER";

        static List<Reading> WithLink(NvmlState s)
        {
            var list = new List<Reading> { R("GPU", Rtx, "Temperature", "GPU Core", 34, "°C") };
            list.AddRange(HwMonitor.NvmlLinkReadings(s, Rtx, list));
            return list;
        }

        [TestMethod]
        public void GpuTabShowsLinkAndLimitsAsText()
        {
            var rows = HardwareSnapshot.From(WithLink(new NvmlState { LinkGen = 1, LinkWidth = 16, MaxLinkGen = 4, MaxLinkWidth = 16, Reasons = 0x1 }), new List<int[]>()).RowsFor("GPU");
            CollectionAssert.AreEqual(new[] { "GPU Core", "Limited by", "PCIe link" }, rows.Select(r => r.Name).ToArray(), "the numbers for the CSV stay out of the table");
            Assert.AreEqual("Idle", rows[1].Fmt(rows[1].Value));
            Assert.AreEqual("Gen1 x16 (idle)", rows[2].Fmt(rows[2].Value), "every card drops to Gen1 at idle: not a fault");

            var busy = HardwareSnapshot.From(WithLink(new NvmlState { LinkGen = 1, LinkWidth = 16, MaxLinkGen = 4, MaxLinkWidth = 16, Reasons = 0x4 }), new List<int[]>()).RowsFor("GPU");
            var link = busy.Single(r => r.Name == "PCIe link");
            Assert.AreEqual("Gen1 x16 (max Gen4)", link.Fmt(link.Value), "slow while not idle");

            Assert.AreEqual("Gen4 x16", Nvml.LinkText(4, 16, 4, 16));
            Assert.AreEqual("Gen4 x16", Nvml.LinkText(4, 16, 4, 16, true));
            Assert.AreEqual("Gen1 x16 (idle)", Nvml.LinkText(1, 16, 4, 16, true));
            Assert.AreEqual("Gen1 x16 (max Gen4)", Nvml.LinkText(1, 16, 4, 16));
            Assert.AreEqual("Gen4 x8 (max x16)", Nvml.LinkText(4, 8, 4, 16));
            Assert.AreEqual("Gen1 x8 (idle, max x16)", Nvml.LinkText(1, 8, 4, 16, true), "fewer lanes still shows");
            Assert.AreEqual("Gen1 x4 (max Gen4 x16)", Nvml.LinkText(1, 4, 4, 16));
            Assert.AreEqual("None", Nvml.LimitText(0));
            Assert.AreEqual("Power limit, Temperature", Nvml.LimitText(0x24));
            Assert.AreEqual("Overheating", Nvml.LimitText(0x48), "hardware slowdown is implied");
            Assert.AreEqual("Reliability", Nvml.LimitText(0x400));
            Assert.AreEqual("Other", Nvml.LimitText(0x1000));
        }

        [TestMethod]
        public void LinkAndLimitsAreAddedOnce()
        {
            Assert.AreEqual(0, HwMonitor.NvmlLinkReadings(new NvmlState(), Rtx, null).Count, "NVML gave nothing");
            var lib = new List<Reading>
            {
                new Reading { Category = "GPU", Device = Rtx, Type = "Info", Name = "GPU PCIe Link Width", Unit = "x16" },
                new Reading { Category = "GPU", Device = Rtx, Type = "Info", Name = "GPU Limited by", Unit = "Power" },
            };
            Assert.AreEqual(0, HwMonitor.NvmlLinkReadings(new NvmlState { LinkGen = 4, LinkWidth = 16, Reasons = 0 }, Rtx, lib).Count, "the library already has them");
            var other = HwMonitor.NvmlLinkReadings(new NvmlState { LinkGen = 4, LinkWidth = 16, Reasons = 0 }, "Another card", lib);
            Assert.AreEqual(2, other.Count(r => !r.RecordOnly), "another card's readings don't count");
        }

        [TestMethod]
        public void CsvRecordsLanesAndLimitsAsNumbers()
        {
            var w = new StringWriter();
            using (var csv = new SensorCsv(w))
            {
                csv.Write(WithLink(new NvmlState { LinkGen = 1, LinkWidth = 16, MaxLinkGen = 4, MaxLinkWidth = 16, Reasons = 0x1 }), new DateTime(2026, 12, 6, 20, 1, 2));
                csv.Write(WithLink(new NvmlState { LinkGen = 4, LinkWidth = 8, MaxLinkGen = 4, MaxLinkWidth = 16, Reasons = 0x24 }), new DateTime(2026, 12, 6, 20, 1, 3));
            }
            var lines = w.ToString().Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
            var head = lines[0].Split(',').ToList();
            Func<string, int> col = name => head.FindIndex(h => h == "\"" + Rtx + " / " + name + " ()\"");
            var idle = lines[1].Split(','); var load = lines[2].Split(',');
            Assert.AreEqual("1", idle[col("PCIe gen")]);
            Assert.AreEqual("16", idle[col("PCIe lanes")]);
            Assert.AreEqual("4", load[col("PCIe gen")]);
            Assert.AreEqual("8", load[col("PCIe lanes")]);
            Assert.AreEqual("1", idle[col("Limited by: Idle")]);
            Assert.AreEqual("0", load[col("Limited by: Idle")]);
            Assert.AreEqual("1", load[col("Limited by: Power limit")]);
            Assert.AreEqual("1", load[col("Limited by: Temperature")]);
            Assert.AreEqual(Nvml.LimitReasons.Length, head.Count(h => h.Contains("/ Limited by: ")), "one 0/1 column per reason");
            Assert.IsFalse(head.Any(h => h.Contains("/ PCIe link") || h.Contains("/ Limited by ")), "the text rows have no number");
        }

        /// <summary>A board as the sensor library can see it: fan speeds it can't read, an empty thermistor header, unnamed inputs.</summary>
        static List<Reading> UnreadableBoard()
        {
            return new List<Reading>
            {
                R("GPU", Rtx, "Temperature", "GPU Core", 36, "°C"),
                R("GPU", Rtx, "Fan", "GPU Fan 1", 0, "RPM"),
                R("Fans", Rtx, "Fan", "GPU Fan 1", 0, "RPM"),
                B("Fans", "Nuvoton NCT6701D", "Control", "Fan #1", 69, "%"),
                B("Fans", "Nuvoton NCT6701D", "Fan", "Fan #1", 0, "RPM"),
                B("Fans", "Nuvoton NCT6701D", "Fan", "Fan #2", 0, "RPM"),
                B("Power", "Nuvoton NCT6701D", "Temperature", "Temperature #1", 37, "°C"),
                B("Power", "Nuvoton NCT6701D", "Temperature", "Temperature #5", 87, "°C"),
                B("Power", "Embedded Controller", "Temperature", "Motherboard", 28, "°C"),
                B("Power", "Embedded Controller", "Temperature", "T Sensor", -62, "°C"),
                R("Memory", "G Skill", "Temperature", "Thermal Sensor Critical Low Limit", -40, "°C"),
                R("Storage", "SSD", "Temperature", "Temperature", 127, "°C"),
            };
        }

        [TestMethod]
        public void ChannelsThatReadNothingRealAreHidden()
        {
            var list = UnreadableBoard();
            HwMonitor.HideUnreadable(list, new HashSet<string>());
            CollectionAssert.AreEqual(
                new[] { "Fan: Fan #1", "Fan: Fan #2", "Temperature: Temperature #1", "Temperature: Temperature #5", "Temperature: T Sensor", "Temperature: Temperature" },
                list.Where(r => r.RecordOnly).Select(r => r.Type + ": " + r.Name).ToArray(),
                "the card's own fan can stand still, the fan's duty is real, a limit is a setting");
        }

        [TestMethod]
        public void AFanThatHasTurnedStaysWhenItStops()
        {
            var spun = new HashSet<string>();
            var on = new List<Reading> { B("Fans", "Nuvoton", "Fan", "Fan #1", 900, "RPM") };
            HwMonitor.HideUnreadable(on, spun);
            var off = new List<Reading> { B("Fans", "Nuvoton", "Fan", "Fan #1", 0, "RPM"), B("Fans", "Nuvoton", "Fan", "Fan #2", 0, "RPM") };
            HwMonitor.HideUnreadable(off, spun);
            Assert.IsFalse(on[0].RecordOnly);
            Assert.IsFalse(off[0].RecordOnly, "stopped, not missing");
            Assert.IsTrue(off[1].RecordOnly, "never turned: an empty header");
        }

        [TestMethod]
        public void UnnamedTemperaturesStayWhenTheBoardHasNoNamedOnes()
        {
            var list = new List<Reading>
            {
                B("Power", "Nuvoton", "Temperature", "Temperature #1", 37, "°C"),
                B("Power", "Embedded Controller", "Temperature", "T Sensor", -62, "°C"),   // the only named one reads nothing
                R("Power", "Corsair HX1000i", "Temperature", "Case", 40, "°C"),            // named, but not the board's
                R("Fans", "Corsair HX1000i", "Fan", "Fan", 0, "RPM"),
            };
            HwMonitor.HideUnreadable(list, new HashSet<string>());
            Assert.IsFalse(list[0].RecordOnly);
            Assert.IsTrue(list[1].RecordOnly);
            Assert.IsFalse(list[2].RecordOnly || list[3].RecordOnly, "a power supply's own fan does stand still");
        }

        [TestMethod]
        public void HiddenChannelsLeaveTheTableTheTilesAndTheReportButNotTheCsv()
        {
            var list = UnreadableBoard();
            HwMonitor.HideUnreadable(list, new HashSet<string>());
            var s = HardwareSnapshot.From(list, new List<int[]>());
            CollectionAssert.AreEqual(new[] { "GPU Fan 1", "Fan #1" }, s.RowsFor("Fans").Select(r => r.Name).ToArray());
            CollectionAssert.AreEqual(new[] { "Motherboard" }, s.RowsFor("Power").Select(r => r.Name).ToArray());
            Assert.AreEqual("0 of 1", Tile(s, "Fans", "Fans spinning").Value, "the card's own fan, standing still");
            Assert.AreEqual("n/a", Tile(s, "Storage", "Hottest drive").Value, "127 °C is no drive temperature");

            string report = HealthReport.Build(new ReportInput { Readings = list });
            StringAssert.Contains(report, "Motherboard");
            Assert.IsFalse(report.Contains("T Sensor") || report.Contains("Temperature #5"), report);

            var w = new StringWriter();
            using (var csv = new SensorCsv(w)) csv.Write(list, new DateTime(2026, 12, 14, 22, 43, 0));
            StringAssert.Contains(w.ToString(), "Nuvoton NCT6701D / Fan #2 (RPM)", "a fan that starts later still has its column");
        }

        [TestMethod]
        public void HistoryLeavesOutRecordOnlyReadings()
        {
            var h = new SensorHistory();
            h.Add(WithLink(new NvmlState { LinkGen = 4, LinkWidth = 16, Reasons = 0 }));
            Assert.AreEqual(1, h.Count, "only GPU Core can be graphed");
        }
    }
}
