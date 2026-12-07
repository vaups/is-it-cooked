// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    /// <summary>The rules of the Games > Checklist tab, with inputs built by hand.</summary>
    [TestClass]
    public class GameChecklistTests
    {
        [TestInitialize]
        public void Init() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        static void Is(CheckRow row, int level, string status, string value)
        {
            Assert.AreEqual(level, row.Level, row.ToString());
            Assert.AreEqual(status, row.Status, row.ToString());
            Assert.AreEqual(value, row.Value, row.ToString());
        }

        [TestMethod]
        public void GameModeIsOnUnlessTurnedOff()
        {
            Is(GameChecklist.GameMode(null), 0, "OK", "On");   // not set: Windows' default
            Assert.IsTrue(GameChecklist.GameMode(null).Tip.Contains("default"));
            Is(GameChecklist.GameMode(1), 0, "OK", "On");
            Is(GameChecklist.GameMode(0), 1, "Note", "Off");
            Is(GameChecklist.GameMode(7), -1, "Unknown", "");
            Is(GameChecklist.GameMode(GameChecklist.Unreadable), -1, "Unknown", "");
            Assert.AreEqual("Couldn't read", GameChecklist.GameMode(GameChecklist.Unreadable).Tip);
            Assert.AreEqual("ms-settings:gaming-gamemode", GameChecklist.GameMode(0).Action.Target);
        }

        [TestMethod]
        public void GpuSchedulingIsSaidAsFoundAndNeverAWarning()
        {
            Is(GameChecklist.GpuScheduling(2), 0, "OK", "On");
            Is(GameChecklist.GpuScheduling(1), 0, "OK", "Off");
            Is(GameChecklist.GpuScheduling(null), 0, "OK", "Default");
            Assert.IsTrue(GameChecklist.GpuScheduling(null).Tip.Contains("driver decide"));
            Is(GameChecklist.GpuScheduling(0), -1, "Unknown", "");
            Assert.AreEqual("Value 0", GameChecklist.GpuScheduling(0).Tip);
            Is(GameChecklist.GpuScheduling(GameChecklist.Unreadable), -1, "Unknown", "");
            foreach (int? v in new int?[] { null, 0, 1, 2, 3, GameChecklist.Unreadable })
                Assert.IsTrue(GameChecklist.GpuScheduling(v).Level < 2, "never a warning: " + v);
            Assert.AreEqual("ms-settings:display-advancedgraphics", GameChecklist.GpuScheduling(2).Action.Target);
        }

        [TestMethod]
        public void PowerSaverIsAWarning()
        {
            Is(GameChecklist.PowerPlan(GameChecklist.PowerSaver, "Power saver", false), 2, "Warning", "Power saver");
            Is(GameChecklist.PowerPlan(GameChecklist.Balanced, "Balanced", false), 0, "OK", "Balanced");
            Is(GameChecklist.PowerPlan(GameChecklist.HighPerformance, null, false), 0, "OK", "High performance");
            Is(GameChecklist.PowerPlan(GameChecklist.UltimatePerformance, "", false), 0, "OK", "Ultimate Performance");
            // Windows' own name in the user's language wins; the GUID is in the tooltip.
            var german = GameChecklist.PowerPlan(GameChecklist.PowerSaver, "Energiesparmodus", false);
            Is(german, 2, "Warning", "Energiesparmodus");
            Assert.AreEqual("a1841308-3541-4fab-bc81-f71556f20b4a", german.Tip);
            var custom = Guid.NewGuid();
            Is(GameChecklist.PowerPlan(custom, null, false), 0, "OK", "Custom");
            Is(GameChecklist.PowerPlan(custom, "My plan", false), 0, "OK", "My plan");
            Is(GameChecklist.PowerPlan(null, null, false), -1, "Unknown", "");
            Assert.AreEqual("ms-settings:powersleep", GameChecklist.PowerPlan(GameChecklist.Balanced, null, false).Action.Target);
        }

        [TestMethod]
        public void OnBatteryIsAWarning()
        {
            var row = GameChecklist.PowerPlan(GameChecklist.Balanced, "Balanced", true);
            Is(row, 2, "Warning", "Balanced, on battery");
            StringAssert.Contains(row.Tip, "charger");
            StringAssert.Contains(row.Tip, GameChecklist.Balanced.ToString());
        }

        [TestMethod]
        public void FindsToolsByProcessNameOnly()
        {
            var running = new[] { "explorer", "DISCORD", "obs64.exe", "Discord", "iCUE", "cs2", "steam", "gameoverlayui", "IsItCooked", "RTSS", "MSIAfterburner" };
            CollectionAssert.AreEqual(new[] { "Discord", "RTSS", "OBS" }, GameChecklist.Running(running, GameChecklist.Overlays));
            CollectionAssert.AreEqual(new[] { "iCUE", "MSI Afterburner" }, GameChecklist.Running(running, GameChecklist.RgbAndMonitoring));
            Assert.AreEqual(0, GameChecklist.Running(null, GameChecklist.Overlays).Count);
            Assert.AreEqual(0, GameChecklist.Running(new[] { "", null, "  " }, GameChecklist.Overlays).Count);
            // A name that only contains a known one doesn't count.
            Assert.AreEqual(0, GameChecklist.Running(new[] { "Discordia", "myobs64", "NotRTSS" }, GameChecklist.Overlays).Count);
        }

        [TestMethod]
        public void SeveralToolsAtOnceIsAWarning()
        {
            var rows = Rows(new ChecklistInputs { Processes = new List<string>() });
            Is(Row(rows, GameChecklist.OverlaysId), 0, "OK", "None");
            Is(Row(rows, GameChecklist.RgbId), 0, "OK", "None");

            rows = Rows(new ChecklistInputs { Processes = new List<string> { "Discord", "iCUE" } });
            Is(Row(rows, GameChecklist.OverlaysId), 0, "OK", "Discord");
            Is(Row(rows, GameChecklist.RgbId), 0, "OK", "iCUE");
            Assert.IsNull(Row(rows, GameChecklist.OverlaysId).Tip);

            rows = Rows(new ChecklistInputs { Processes = new List<string> { "Discord", "NVIDIA Overlay", "GameBar", "SignalRgb", "ArmouryCrate.Service", "HWiNFO64" } });
            Is(Row(rows, GameChecklist.OverlaysId), 2, "Warning", "Discord, NVIDIA overlay, Xbox Game Bar");
            Is(Row(rows, GameChecklist.RgbId), 2, "Warning", "Armoury Crate, SignalRGB, HWiNFO");
            Assert.IsNotNull(Row(rows, GameChecklist.RgbId).Tip);
            Assert.IsNull(Row(rows, GameChecklist.OverlaysId).Action);
        }

        [TestMethod]
        public void ToolListsAreClean()
        {
            var apps = GameChecklist.Overlays.Concat(GameChecklist.RgbAndMonitoring).ToList();
            Assert.AreEqual(apps.Count, apps.Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "each tool once");
            var processes = apps.SelectMany(a => a.Processes).ToList();
            Assert.AreEqual(processes.Count, processes.Distinct(StringComparer.OrdinalIgnoreCase).Count(), "each process name in one tool only");
            foreach (var p in processes)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(p));
                Assert.IsFalse(p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase), p);
            }
            // The game, Steam and this app are never "tools".
            foreach (var never in new[] { "cs2", "steam", "steamwebhelper", "gameoverlayui", "IsItCooked", "explorer" })
                Assert.IsFalse(processes.Contains(never, StringComparer.OrdinalIgnoreCase), never);
            foreach (var spec in new[] { "Discord", "NVIDIA overlay", "Xbox Game Bar", "RTSS", "OBS", "Overwolf", "Medal" })
                Assert.IsTrue(GameChecklist.Overlays.Any(a => a.Name == spec), spec);
            foreach (var spec in new[] { "iCUE", "Armoury Crate", "SignalRGB", "Razer Synapse", "G HUB", "NZXT CAM", "L-Connect", "HWiNFO" })
                Assert.IsTrue(GameChecklist.RgbAndMonitoring.Any(a => a.Name == spec), spec);
        }

        [TestMethod]
        public void TemperatureThresholdsMatchTheOverview()
        {
            Is(GameChecklist.Temps(new PlayTemps(true, 79.4, 79.4)), 0, "OK", "CPU 79° · GPU 79°");
            Is(GameChecklist.Temps(new PlayTemps(true, 80, 60)), 2, "Warning", "CPU 80° · GPU 60°");
            Is(GameChecklist.Temps(new PlayTemps(true, 89.4, 87.4)), 2, "Warning", "CPU 89° · GPU 87°");
            Is(GameChecklist.Temps(new PlayTemps(true, 89.6, 60)), 3, "Problem", "CPU 90° · GPU 60°");   // as shown
            Is(GameChecklist.Temps(new PlayTemps(true, 60, 87.5)), 3, "Problem", "CPU 60° · GPU 88°");
            Is(GameChecklist.Temps(new PlayTemps(true, 90, 60)), 3, "Problem", "CPU 90° · GPU 60°");
            Is(GameChecklist.Temps(new PlayTemps(true, 60, 88)), 3, "Problem", "CPU 60° · GPU 88°");
            Is(GameChecklist.Temps(new PlayTemps(true, null, 70)), 0, "OK", "GPU 70°");
            Is(GameChecklist.Temps(new PlayTemps(true, 70, null)), 0, "OK", "CPU 70°");
        }

        [TestMethod]
        public void TemperaturesWaitForTheGame()
        {
            var waiting = GameChecklist.Temps(PlayTemps.None);
            Is(waiting, -1, "Waiting", "");
            Assert.AreEqual("Keep this page open while you play.", waiting.Tip);
            Is(GameChecklist.Temps(null), -1, "Waiting", "");
            Is(GameChecklist.Temps(new PlayTemps(true, null, null)), -1, "No data", "");
        }

        [TestMethod]
        public void RemembersTheHottestOnlyWhileTheGameRuns()
        {
            bool running = false;
            int asked = 0;
            var t = new GameTemps(() => { asked++; return running; });
            var start = new DateTime(2026, 12, 6, 20, 0, 0);
            t.Add(95, 95, start);
            Assert.IsFalse(t.Peak.Seen);
            Assert.IsNull(t.Peak.Cpu);

            running = true;
            t.Add(70, 60, start.AddSeconds(1));   // asked 1 s ago: still "not running"
            Assert.IsFalse(t.Peak.Seen);
            t.Add(70, 60, start.AddSeconds(5));
            Assert.IsTrue(t.Peak.Seen);
            t.Add(82, 58, start.AddSeconds(6));
            t.Add(75, 66, start.AddSeconds(7));
            t.Add(255, 0, start.AddSeconds(8));   // glitches
            t.Add(double.NaN, null, start.AddSeconds(9));
            Assert.AreEqual(82, t.Peak.Cpu);
            Assert.AreEqual(66, t.Peak.Gpu);
            Assert.AreEqual(2, asked, "the process list is read every 5 seconds, not every reading");

            running = false;
            t.Add(99, 99, start.AddSeconds(10));
            Assert.AreEqual(82, t.Peak.Cpu, "the game closed");
            Assert.IsTrue(t.Peak.Seen);

            var broken = new GameTemps(() => { throw new InvalidOperationException(); });
            broken.Add(70, 70, start);
            Assert.IsFalse(broken.Peak.Seen);
        }

        static Reading R(string cat, string dev, string type, string name, double? v, string unit = "")
        {
            return new Reading { Category = cat, Device = dev, Type = type, Name = name, Unit = unit, Value = v, Min = v, Max = v };
        }

        [TestMethod]
        public void ReadsTheSameTemperaturesAsTheOverview()
        {
            var sets = new[]
            {
                // The sensor library: integrated graphics listed first, the card is the main GPU.
                new List<Reading>
                {
                    R("CPU", "AMD Ryzen 7 7800X3D", "Temperature", "Core (Tctl/Tdie)", 72, "°C"),
                    R("CPU", "AMD Ryzen 7 7800X3D", "Load", "CPU Total", 35, "%"),
                    R("GPU", "AMD Radeon(TM) Graphics", "Temperature", "GPU Core", 50, "°C"),
                    R("GPU", "NVIDIA GeForce RTX 4070", "Temperature", "GPU Core", 83, "°C"),
                    R("GPU", "NVIDIA GeForce RTX 4070", "Temperature", "GPU Hot Spot", 96, "°C"),
                },
                // HWiNFO's names.
                new List<Reading>
                {
                    R("CPU", "Intel Core i7-13700K", "Temperature", "CPU Package", 81, "°C"),
                    R("CPU", "Intel Core i7-13700K", "Temperature", "Core Max", 85, "°C"),
                    R("GPU", "NVIDIA GeForce RTX 3080", "Temperature", "GPU Temperature", 67, "°C"),
                },
            };
            foreach (var list in sets)
            {
                var s = HardwareSnapshot.From(list, new List<int[]>());
                string card = s.Temperatures.Headline;
                StringAssert.Contains(card, "CPU " + Math.Round(GameTemps.CpuTemperature(s).Value) + "°");
                StringAssert.Contains(card, "GPU " + Math.Round(GameTemps.GpuTemperature(s).Value) + "°");
            }
            Assert.AreEqual(83, GameTemps.GpuTemperature(HardwareSnapshot.From(sets[0], new List<int[]>())));

            // No temperature sensor: the default graph is the load, which isn't a temperature.
            var loadOnly = HardwareSnapshot.From(new List<Reading> { R("CPU", "CPU", "Load", "CPU Total", 35, "%") }, new List<int[]>());
            Assert.IsNull(GameTemps.CpuTemperature(loadOnly));
            Assert.IsNull(GameTemps.GpuTemperature(loadOnly));
            Assert.IsNull(GameTemps.CpuTemperature(null));
        }

        [TestMethod]
        public void MemoryTestStates()
        {
            Assert.AreEqual(MemoryTestState.NotRun, GameChecklist.MemoryState(false, false, 0, 0));
            Assert.AreEqual(MemoryTestState.Running, GameChecklist.MemoryState(true, true, 0, 1));
            Assert.AreEqual(MemoryTestState.Running, GameChecklist.MemoryState(true, true, 2, 1));
            Assert.AreEqual(MemoryTestState.Pass, GameChecklist.MemoryState(true, false, 0, 3));
            Assert.AreEqual(MemoryTestState.Fail, GameChecklist.MemoryState(true, false, 1, 3));
            Assert.AreEqual(MemoryTestState.NotRun, GameChecklist.MemoryState(true, false, 0, 0), "ended before testing anything");

            Is(GameChecklist.Memory(MemoryTestState.NotRun, 0), -1, "Not run", "");
            Is(GameChecklist.Memory(MemoryTestState.Running, 0), -1, "Running", "");
            Is(GameChecklist.Memory(MemoryTestState.Running, 2), 3, "Problem", "FAIL, 2 errors");
            Is(GameChecklist.Memory(MemoryTestState.Pass, 0), 0, "OK", "PASS");
            Is(GameChecklist.Memory(MemoryTestState.Fail, 1), 3, "Problem", "FAIL, 1 error");
            var open = GameChecklist.Memory(MemoryTestState.NotRun, 0).Action;
            Assert.AreEqual(ActionKind.OpenPage, open.Kind);
            Assert.AreEqual("tests/memory", open.Target);
            Assert.AreEqual("tests/memory", PageIds.Parse(open.Target));
        }

        [TestMethod]
        public void EveryRowHasAStatusAndAtMostOneButtonThatOpens()
        {
            var inputs = new[]
            {
                new ChecklistInputs(),
                new ChecklistInputs { GameMode = 0, GpuScheduling = 2, PowerPlan = GameChecklist.PowerSaver, OnBattery = true,
                    Processes = new List<string> { "Discord", "obs64", "iCUE", "lghub" }, Temps = new PlayTemps(true, 95, 90),
                    Memory = MemoryTestState.Fail, MemoryErrors = 4 },
            };
            foreach (var x in inputs)
            {
                var rows = GameChecklist.Evaluate(x);
                CollectionAssert.AreEqual(new[] { "gamemode", "hags", "power", "overlays", "rgb", "temps", "memory" }, rows.Select(r => r.Id).ToArray());
                foreach (var r in rows)
                {
                    Assert.IsFalse(string.IsNullOrEmpty(r.Name));
                    Assert.IsFalse(string.IsNullOrEmpty(r.Status), r.Id);
                    Assert.AreNotEqual(r.Status, r.Value, "no repeats: " + r.Id);
                    foreach (var text in new[] { r.Name, r.Status, r.Value, r.Tip ?? "" })
                        Assert.IsFalse(text.Contains("(s)"), text);
                    if (r.Action == null) continue;
                    Assert.IsFalse(string.IsNullOrEmpty(r.Action.Label));
                    if (r.Action.Kind == ActionKind.OpenUrl) Assert.IsTrue(LinkTable.CanOpen(r.Action.Target), r.Action.Target);
                    else Assert.IsTrue(PageIds.All.Contains(r.Action.Target), r.Action.Target);
                }
            }
            Assert.AreEqual(-1, GameChecklist.Evaluate(null).Single(r => r.Id == "temps").Level);
        }

        [TestMethod]
        public void ReadsThisPcWithoutChangingIt()
        {
            // Read only: registry keys opened for reading, the power API and process names. It must never throw.
            var x = GameChecklist.Read();
            Assert.IsNotNull(x);
            Assert.IsTrue(x.Processes.Count > 0);
            Assert.AreEqual(7, GameChecklist.Evaluate(x).Count);
        }

        static List<CheckRow> Rows(ChecklistInputs x) { return GameChecklist.Evaluate(x); }

        static CheckRow Row(List<CheckRow> rows, string id) { return rows.Single(r => r.Id == id); }
    }
}
