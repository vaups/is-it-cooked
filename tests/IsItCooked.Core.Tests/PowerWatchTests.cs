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
    public class PowerWatchTests
    {
        static readonly DateTime Died = new DateTime(2026, 12, 14, 21, 56, 49);
        static readonly DateTime Restart = new DateTime(2026, 12, 14, 22, 31, 0);
        string root, folder, dataDir;

        // A scratch folder, with ISITCOOKED_DATA_DIR pointing there too, so nothing can reach the real
        // %LOCALAPPDATA%\IsItCooked. German settings write 96,5 for 96.5: the file must not.
        [TestInitialize]
        public void Init()
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            root = Path.Combine(Path.GetTempPath(), "IsItCooked.Tests", Guid.NewGuid().ToString("N"));
            folder = Path.Combine(root, "PowerWatch");
            dataDir = Environment.GetEnvironmentVariable(GpuCheckStore.DataDirVariable);
            Environment.SetEnvironmentVariable(GpuCheckStore.DataDirVariable, root);
        }

        [TestCleanup]
        public void Cleanup()
        {
            Environment.SetEnvironmentVariable(GpuCheckStore.DataDirVariable, dataDir);
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            try { Directory.Delete(root, true); } catch { }
        }

        static PowerSample Gaming(DateTime t) { return new PowerSample { Time = t, CpuW = 95, CpuLoad = 35, CpuC = 78, GpuW = 310, GpuLoad = 98, GpuC = 71 }; }
        static PowerSample Desktop(DateTime t) { return new PowerSample { Time = t, CpuW = 30, CpuLoad = 4, CpuC = 42, GpuW = 25, GpuLoad = 3, GpuC = 38 }; }

        /// <summary>A minute of samples, one a second, the last one at <paramref name="end"/>.</summary>
        static List<PowerSample> Minute(DateTime end, Func<DateTime, PowerSample> make)
        {
            return Enumerable.Range(0, 60).Select(i => make(end.AddSeconds(i - 59))).ToList();
        }

        static CrashEvent Reset(DateTime t, string summary = "Lost power / hard reset with no crash dump (hang, power cut, PSU, or reset button)")
        {
            return new CrashEvent { Time = t, Category = "Shutdown", Source = PowerWatch.KernelPower, Id = 41, Severity = 2, Summary = summary };
        }

        static PowerTail Tail(List<PowerSample> samples) { return new PowerTail { Samples = samples }; }

        // ---- what a hard reset was ----

        [TestMethod]
        public void APcThatDiedGamingWasUnderLoad()
        {
            var cut = PowerWatch.Judge(Restart, false, Minute(Died, Gaming));
            Assert.AreEqual(PowerCutKind.UnderLoad, cut.Kind);
            Assert.AreEqual("Under load", cut.What);
            Assert.AreEqual("CPU + GPU 405 W · CPU 35% 78 °C · GPU 98% 71 °C", cut.Before);
            Assert.AreEqual(Died, cut.Last.Time);
            Assert.AreEqual("2026-12-14 22:31", cut.When);
            Assert.AreEqual("21:56:49", cut.Seen, "the same day: the time is enough");
            Assert.AreEqual("2026-12-14 21:56:49", PowerWatch.Judge(Restart.AddDays(1), false, Minute(Died, Gaming)).Seen);
            Assert.AreEqual("", PowerWatch.Judge(Restart, false, null).Seen);
        }

        [TestMethod]
        public void APcThatDiedOnTheDesktopWasIdle()
        {
            var cut = PowerWatch.Judge(Restart, false, Minute(Died, Desktop));
            Assert.AreEqual(PowerCutKind.Idle, cut.Kind);
            Assert.AreEqual("CPU + GPU 55 W · CPU 4% 42 °C · GPU 3% 38 °C", cut.Before);
        }

        [TestMethod]
        public void ALoadSpikeInTheLastSecondsCounts()
        {
            var samples = Minute(Died, Desktop);
            samples[55] = Gaming(samples[55].Time);   // five seconds before the end, then back down
            Assert.AreEqual(PowerCutKind.UnderLoad, PowerWatch.Judge(Restart, false, samples).Kind);
            samples = Minute(Died, Desktop);
            samples[20] = Gaming(samples[20].Time);   // forty seconds before: not what it was doing
            Assert.AreEqual(PowerCutKind.Idle, PowerWatch.Judge(Restart, false, samples).Kind);
        }

        [TestMethod]
        public void ABusyCpuIsLoadWithoutAGraphicsCard()
        {
            var cut = PowerWatch.Judge(Restart, false, Minute(Died, t => new PowerSample { Time = t, CpuW = 140, CpuLoad = 100, CpuC = 88 }));
            Assert.AreEqual(PowerCutKind.UnderLoad, cut.Kind);
            Assert.AreEqual("CPU 140 W · CPU 100% 88 °C", cut.Before);
            cut = PowerWatch.Judge(Restart, false, Minute(Died, t => new PowerSample { Time = t, GpuW = 230, GpuC = 70 }));
            Assert.AreEqual(PowerCutKind.UnderLoad, cut.Kind, "watts alone are enough");
            Assert.AreEqual("GPU 230 W · GPU 70 °C", cut.Before);
        }

        [TestMethod]
        public void TooHotComesBeforeUnderLoad()
        {
            var hotCpu = Minute(Died, Gaming);
            hotCpu[59].CpuC = PowerWatch.CpuTooHot;
            Assert.AreEqual(PowerCutKind.Overheated, PowerWatch.Judge(Restart, false, hotCpu).Kind);
            var hotGpu = Minute(Died, Gaming);
            hotGpu[57].GpuC = PowerWatch.GpuTooHot + 2;
            Assert.AreEqual(PowerCutKind.Overheated, PowerWatch.Judge(Restart, false, hotGpu).Kind);
            var warm = Minute(Died, Gaming);
            warm[59].CpuC = 95; warm[59].GpuC = 88;   // as hot as they run by design
            Assert.AreEqual(PowerCutKind.UnderLoad, PowerWatch.Judge(Restart, false, warm).Kind);
        }

        [TestMethod]
        public void A12VRailThatSagsAtTheEndIsNamed()
        {
            var samples = Minute(Died, Gaming);
            foreach (var s in samples) s.V12 = 12.1;
            samples[58].V12 = 11.3;
            var cut = PowerWatch.Judge(Restart, false, samples);
            Assert.AreEqual(PowerCutKind.RailDropped, cut.Kind);
            Assert.AreEqual("+12V dropped", cut.What);
            StringAssert.EndsWith(cut.Before, " · +12V 11.30 V (usually 12.10)");
        }

        [TestMethod]
        public void ARailThatAlwaysReadsLowHasNotDropped()
        {
            var samples = Minute(Died, Gaming);
            foreach (var s in samples) s.V12 = 11.3;   // boards read a few percent off
            var cut = PowerWatch.Judge(Restart, false, samples);
            Assert.AreEqual(PowerCutKind.UnderLoad, cut.Kind);
            StringAssert.EndsWith(cut.Before, " · +12V 11.30 V");

            var brief = Minute(Died, Gaming).Skip(55).ToList();   // five seconds of watch: nothing to compare with
            foreach (var s in brief) s.V12 = 11.3;
            Assert.AreEqual(PowerCutKind.UnderLoad, PowerWatch.Judge(Restart, false, brief).Kind);
        }

        [TestMethod]
        public void ThePowerButtonMeansItFroze()
        {
            var cut = PowerWatch.Judge(Restart, true, Minute(Died, Gaming));
            Assert.AreEqual(PowerCutKind.Froze, cut.Kind);
            StringAssert.StartsWith(cut.Before, "CPU + GPU 405 W", "the readings still show");
            cut = PowerWatch.Judge(Restart, true, null);
            Assert.AreEqual(PowerCutKind.Froze, cut.Kind);
            Assert.AreEqual(PowerWatch.OffNote, cut.Before);
        }

        [TestMethod]
        public void NothingWatchedOrNothingReadIsNoVerdict()
        {
            var off = PowerWatch.Judge(Restart, false, new List<PowerSample>());
            Assert.AreEqual(PowerCutKind.Unknown, off.Kind);
            Assert.AreEqual("", off.What);
            Assert.AreEqual("Power watch off", off.Before);
            Assert.IsNull(off.Last);

            var temps = PowerWatch.Judge(Restart, false, Minute(Died, t => new PowerSample { Time = t, GpuC = 60 }));
            Assert.AreEqual(PowerCutKind.Unknown, temps.Kind, "no load and no watts: can't tell busy from idle");
            Assert.AreEqual("GPU 60 °C", temps.Before);
            var none = PowerWatch.Judge(Restart, false, Minute(Died, t => new PowerSample { Time = t }));
            Assert.AreEqual("No readings", none.Before);
            Assert.IsNotNull(none.Last);
        }

        // ---- which watch belongs to which hard reset ----

        [TestMethod]
        public void AWatchBelongsToTheHardResetRightAfterIt()
        {
            var earlier = Reset(Restart.AddDays(-3));
            var cuts = PowerWatch.Cuts(new[] { earlier, Reset(Restart), new CrashEvent { Time = Restart, Category = "GPU", Source = "nvlddmkm" } },
                new[] { Tail(Minute(Died, Gaming)) });
            Assert.AreEqual(2, cuts.Count, "hard resets only");
            Assert.AreEqual(Restart, cuts[0].Time, "newest first");
            Assert.AreEqual(PowerCutKind.UnderLoad, cuts[0].Kind);
            Assert.AreEqual(PowerCutKind.Unknown, cuts[1].Kind);
            Assert.AreEqual("Power watch off", cuts[1].Before);
        }

        [TestMethod]
        public void AWatchThatEndedAfterTheLastResetBelongsToNone()
        {
            // The running watch's own file: it ends now.
            var cuts = PowerWatch.Cuts(new[] { Reset(Restart) }, new[] { Tail(Minute(Restart.AddHours(2), Gaming)) });
            Assert.IsNull(cuts.Single().Last);
        }

        [TestMethod]
        public void ABlueScreensRestartTakesItsWatchWithIt()
        {
            var blue = Reset(Restart, "Rebooted after a blue screen (0x9F DRIVER_POWER_STATE_FAILURE)");
            var later = Reset(Restart.AddDays(2));
            var cuts = PowerWatch.Cuts(new[] { blue, later }, new[] { Tail(Minute(Died, Gaming)) });
            Assert.AreEqual(later.Time, cuts.Single().Time, "the blue screen isn't a hard reset");
            Assert.IsNull(cuts[0].Last, "and the watch ended at the blue screen, not at the reset two days on");
        }

        [TestMethod]
        public void OfTwoWatchesBeforeAResetTheLaterOneCounts()
        {
            var cuts = PowerWatch.Cuts(new[] { Reset(Restart) }, new[] { Tail(Minute(Died.AddDays(-1), Desktop)), Tail(Minute(Died, Gaming)), Tail(Minute(Died.AddDays(-2), Desktop)) });
            Assert.AreEqual(Died, cuts.Single().Last.Time);
        }

        [TestMethod]
        public void AWatchIsDroppedWhenThePcRanOnAfterIt()
        {
            DateTime from = DateTime.MinValue, to = DateTime.MinValue;
            int asked = 0;
            Func<DateTime, DateTime, bool> ranOn = (a, b) => { asked++; from = a; to = b; return true; };
            var cuts = PowerWatch.Cuts(new[] { Reset(Restart) }, new[] { Tail(Minute(Died, Gaming)) }, ranOn);
            Assert.IsNull(cuts.Single().Last, "Windows logged things in between: the app had been closed");
            Assert.AreEqual(Died.AddMinutes(1), from, "the PC's own last entries are the same moment");
            Assert.AreEqual(Restart.AddMinutes(-1), to, "so are the first ones of the restart");

            cuts = PowerWatch.Cuts(new[] { Reset(Restart) }, new[] { Tail(Minute(Died, Gaming)) }, (a, b) => false);
            Assert.AreEqual(Died, cuts.Single().Last.Time);

            asked = 0;
            cuts = PowerWatch.Cuts(new[] { Reset(Died.AddSeconds(90)) }, new[] { Tail(Minute(Died, Gaming)) }, ranOn);
            Assert.AreEqual(0, asked, "back on within two minutes: nothing in between to look at");
            Assert.AreEqual(Died, cuts.Single().Last.Time);

            cuts = PowerWatch.Cuts(new[] { Reset(Restart) }, new[] { Tail(Minute(Died, Gaming)) }, (a, b) => { throw new InvalidOperationException(); });
            Assert.AreEqual(Died, cuts.Single().Last.Time, "a log that can't be read doesn't lose the readings");
        }

        [TestMethod]
        public void AResetWithThePowerButtonIsMarked()
        {
            var cuts = PowerWatch.Cuts(new[] { Reset(Restart, PowerWatch.ButtonSummary + " (system was likely frozen)") }, new[] { Tail(Minute(Died, Gaming)) });
            Assert.IsTrue(cuts.Single().Button);
            Assert.AreEqual(PowerCutKind.Froze, cuts[0].Kind);
            Assert.AreEqual(0, PowerWatch.Cuts(null, null).Count);
        }

        // ---- the files ----

        [TestMethod]
        public void ALineReadsBackTheSameOnAnyPc()
        {
            var s = new PowerSample { Time = Died, CpuW = 95.46, CpuLoad = 35.4, CpuC = 78.25, GpuW = 310, GpuLoad = 98, GpuC = 71, V12 = 11.904, V33 = 3.328 };
            string line = PowerWatchStore.Line(s);
            Assert.AreEqual("2026-12-14 21:56:49,95.5,35,78.3,310,98,71,11.904,,3.328", line);
            var back = PowerWatchStore.Parse(line);
            Assert.AreEqual(Died, back.Time);
            Assert.AreEqual(95.5, back.CpuW);
            Assert.AreEqual(98, back.GpuLoad);
            Assert.AreEqual(11.904, back.V12);
            Assert.IsNull(back.V5, "no sensor stays no sensor");
            Assert.AreEqual(3.328, back.V33);
        }

        [TestMethod]
        public void LinesThatAreNotSamplesAreSkipped()
        {
            Assert.IsNull(PowerWatchStore.Parse(PowerWatchStore.Header));
            Assert.IsNull(PowerWatchStore.Parse(""));
            Assert.IsNull(PowerWatchStore.Parse(null));
            Assert.IsNull(PowerWatchStore.Parse("2026-12-14 21:56:49,95.5,35"), "cut off when the power went");
            Assert.IsNull(PowerWatchStore.Parse("yesterday,1,2,3,4,5,6,7,8,9"));
            Assert.IsNull(PowerWatchStore.Parse(new string('\0', 64)));
            var odd = PowerWatchStore.Parse("2026-12-14 21:56:49,NaN,x,,1e999,98,71,,,,later,columns");
            Assert.IsNull(odd.CpuW); Assert.IsNull(odd.CpuLoad); Assert.IsNull(odd.GpuW);
            Assert.AreEqual(98, odd.GpuLoad);
        }

        [TestMethod]
        public void EveryLineIsInTheFileAtOnceAndAStoppedWatchLeavesNothing()
        {
            string path = PowerWatchStore.NewPath(Died, folder);
            using (var log = new PowerWatchLog(path))
            {
                foreach (var s in Minute(Died, Gaming).Skip(57)) log.Write(s);
                // Read while it's still open, as after a power cut: nothing waits in memory.
                var tail = PowerWatchStore.Tails(folder).Single();
                Assert.AreEqual(path, tail.Path);
                Assert.AreEqual(3, tail.Samples.Count);
                Assert.AreEqual(Died, tail.End);
                Assert.AreEqual(310, tail.Samples[2].GpuW);
            }
            Assert.IsFalse(File.Exists(path), "stopped by the app: the PC is fine");
            Assert.AreEqual(0, PowerWatchStore.Tails(folder).Count);
        }

        /// <summary>The lines of a file the watch still has open.</summary>
        static int LineCount(string path)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(f))
            {
                int n = 0;
                while (r.ReadLine() != null) n++;
                return n;
            }
        }

        [TestMethod]
        public void ALongWatchStartsItsFileAgainWithTheLastLines()
        {
            string path = PowerWatchStore.NewPath(Died, folder);
            using (var log = new PowerWatchLog(path, 10))
            {
                for (int i = 0; i < 37; i++)
                {
                    log.Write(Gaming(Died.AddSeconds(i)));
                    Assert.IsTrue(LineCount(path) <= 11, "never more than the title and ten lines");
                }
                var samples = PowerWatchStore.Tails(folder).Single().Samples;
                Assert.AreEqual(Died.AddSeconds(36), samples.Last().Time);
                Assert.IsTrue(samples.Count >= 5, "the lines before the end are still there");
                CollectionAssert.AreEqual(samples.Select(s => s.Time).OrderBy(t => t).ToList(), samples.Select(s => s.Time).ToList());
                Assert.AreEqual(samples.Count, samples.Select(s => s.Time).Distinct().Count(), "none twice");
            }
        }

        [TestMethod]
        public void WatchFilesAreFoundNewestFirstAndOnlyTheNewestStay()
        {
            Directory.CreateDirectory(folder);
            for (int i = 0; i < PowerWatchStore.Keep + 3; i++)
                File.WriteAllLines(PowerWatchStore.NewPath(Died.AddDays(i), folder), new[] { PowerWatchStore.Header, PowerWatchStore.Line(Gaming(Died.AddDays(i))) });
            File.WriteAllText(Path.Combine(folder, "notes.log"), "not a watch");
            File.WriteAllLines(PowerWatchStore.NewPath(Died.AddDays(40), folder), new[] { PowerWatchStore.Header });   // started, never sampled

            string same = PowerWatchStore.NewPath(Died, folder);
            StringAssert.EndsWith(same, "20261214-215649-2.log", "two in the same second get their own files");

            var tails = PowerWatchStore.Tails(folder);
            Assert.AreEqual(PowerWatchStore.Keep - 1, tails.Count, "the newest 20 files, less the empty one");
            Assert.AreEqual(Died.AddDays(PowerWatchStore.Keep + 2), tails[0].End);

            PowerWatchStore.Tidy(folder);
            Assert.AreEqual(PowerWatchStore.Keep + 1, Directory.GetFiles(folder).Length, "20 watches and the file that isn't one");
            Assert.IsTrue(File.Exists(Path.Combine(folder, "notes.log")));
            Assert.AreEqual(0, PowerWatchStore.Tails(Path.Combine(root, "missing")).Count);
            PowerWatchStore.Tidy(Path.Combine(root, "missing"));
        }

        [TestMethod]
        public void TheFolderFollowsTheDataDir()
        {
            Assert.AreEqual(folder, PowerWatchStore.Folder);
        }

        [TestMethod]
        public void ASampleTakesTheReadingsTheTilesShow()
        {
            Func<string, string, string, string, double?, Reading> r = (cat, dev, type, name, v) =>
                new Reading { Category = cat, Device = dev, Type = type, Name = name, Value = v, Min = v, Max = v };
            var list = new List<Reading>
            {
                r("CPU", "AMD Ryzen 7 9800X3D", "Temperature", "Core (Tctl/Tdie)", 78),
                r("CPU", "AMD Ryzen 7 9800X3D", "Power", "Package", 95),
                r("CPU", "AMD Ryzen 7 9800X3D", "Load", "CPU Total", 35),
                r("GPU", "NVIDIA GeForce RTX 4080 SUPER", "Temperature", "GPU Core", 71),
                r("GPU", "NVIDIA GeForce RTX 4080 SUPER", "Power", "GPU Package", 310),
                r("GPU", "NVIDIA GeForce RTX 4080 SUPER", "Load", "GPU Core", 98),
                r("Power", "Nuvoton NCT6701D", "Voltage", "+3.3V", 3.328),
                r("Power", "Nuvoton NCT6701D", "Voltage", "+3V Standby", 3.36),
            };
            var s = PowerSample.From(HardwareSnapshot.From(list, new List<int[]>()), Died);
            Assert.AreEqual("2026-12-14 21:56:49,95,35,78,310,98,71,,,3.328", PowerWatchStore.Line(s));
        }
    }
}
