// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class FindingRulesTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 6, 12, 0, 0);

        [TestInitialize]
        public void Init() { System.Threading.Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture; }

        static FindingInputs Healthy() { return new FindingInputs { Now = Now, BiosDate = Now.AddMonths(-2) }; }

        static CrashEvent Bsod(int daysAgo) { return new CrashEvent { Time = Now.AddDays(-daysAgo), Category = "BSOD", Source = "Microsoft-Windows-WER-SystemErrorReporting", Id = 1001, Severity = 2, Summary = "0x0000007e" }; }
        static CrashEvent HardReset(int daysAgo, string summary = "Hard reset or power loss") { return new CrashEvent { Time = Now.AddDays(-daysAgo), Category = "Shutdown", Source = "Microsoft-Windows-Kernel-Power", Id = 41, Severity = 2, Summary = summary }; }
        static CrashEvent Ev(string category, int daysAgo, int id = 0, int severity = 2) { return new CrashEvent { Time = Now.AddDays(-daysAgo), Category = category, Source = "test", Id = id, Severity = severity, Summary = category }; }
        static DriveRow Drive(string letter = "C:", double sizeGB = 1000, double freeGB = 500, string health = "Healthy", string temp = "40 °C") { return new DriveRow { Letter = letter, SizeGB = sizeGB, FreeGB = freeGB, Health = health, Temp = temp, Disk = "Test SSD", UserWrite = "yes" }; }

        static List<Finding> Run(FindingInputs x) { return FindingRules.Evaluate(x); }
        static Finding One(List<Finding> f, string area, string titleStart)
        {
            var m = f.Where(x => x.Area == area && x.Title.StartsWith(titleStart)).ToList();
            Assert.AreEqual(1, m.Count, "expected one '" + titleStart + "' in: " + string.Join(" | ", f.Select(x => x.Title)));
            return m[0];
        }

        [TestMethod]
        public void AHealthyPcGetsOnlyGoodNews()
        {
            var f = Run(Healthy());
            Assert.IsTrue(f.All(x => x.Level == 0), string.Join(" | ", f.Select(x => x.Level + " " + x.Title)));
            One(f, "Crashes", "No blue screens");
            One(f, "Hardware", "No WHEA");
            One(f, "Drives", "No disk, NTFS or NVMe errors");
        }

        [TestMethod]
        public void BlueScreensInTheLast180DaysAreAProblem()
        {
            var x = Healthy();
            x.Events.Add(Bsod(3)); x.Events.Add(Bsod(170)); x.Events.Add(Bsod(200));
            var b = One(Run(x), "Crashes", "2 blue screen(s) in the last 180 days");
            Assert.AreEqual(3, b.Level);
            StringAssert.Contains(b.Detail, Now.AddDays(-3).ToString("yyyy-MM-dd HH:mm"));
            Assert.IsFalse(b.Detail.Contains("NVIDIA"));
        }

        [TestMethod]
        public void ANvidiaCrashDumpIsNamed()
        {
            var x = Healthy();
            x.Events.Add(Bsod(3));
            x.Dumps.Add(new DumpInfo { FileTime = Now.AddDays(-3), FaultModule = "nvlddmkm.sys", FaultLabel = "nvlddmkm.sys+0x26c151" });
            StringAssert.Contains(One(Run(x), "Crashes", "1 blue screen").Detail, "points at the NVIDIA driver (nvlddmkm.sys+0x26c151)");
        }

        [TestMethod]
        public void OneHardResetIsAWarningTwoAreAProblem()
        {
            var x = Healthy();
            x.Events.Add(HardReset(5)); x.Events.Add(HardReset(6, "Rebooted after a crash"));
            Assert.AreEqual(2, One(Run(x), "Crashes", "1 hard reset").Level, "\"Rebooted after...\" is not a hard reset");
            x.Events.Add(HardReset(7));
            Assert.AreEqual(3, One(Run(x), "Crashes", "2 hard reset").Level);
        }

        [TestMethod]
        public void GpuErrorsAndBlackScreensAreCounted()
        {
            var x = Healthy();
            x.Events.Add(Ev("GPU", 10));
            x.Events.Add(Ev("GPU live dump", 11, 0x1B8, 1));
            x.Events.Add(Ev("GPU live dump", 12, 0x141, 1));   // a recovered hang: logged, but not counted on its own
            x.Events.Add(Ev("GPU", 400));
            var g = One(Run(x), "GPU", "1 GPU hang/driver error(s) and 1 black-screen capture(s)");
            Assert.AreEqual(3, g.Level);
            StringAssert.EndsWith(g.Detail, Now.AddDays(-10).ToString("yyyy-MM-dd"));
        }

        [TestMethod]
        public void NoGpuFindingWithoutGpuTrouble()
        {
            var x = Healthy();
            x.Events.Add(Ev("GPU live dump", 12, 0x141, 1));
            Assert.IsFalse(Run(x).Any(f => f.Area == "GPU"));
        }

        [TestMethod]
        public void WheaErrorsAreAProblem()
        {
            var x = Healthy();
            x.Events.Add(Ev("Hardware", 1)); x.Events.Add(Ev("Hardware", 2));
            Assert.AreEqual(3, One(Run(x), "Hardware", "2 WHEA hardware error(s)").Level);
        }

        [TestMethod]
        public void DiskWarningsAreCounted()
        {
            var x = Healthy();
            x.Events.Add(Ev("Disk", 1)); x.Events.Add(Ev("Disk", 300));
            Assert.AreEqual(2, One(Run(x), "Drives", "1 disk/storage warning(s)").Level);
        }

        [TestMethod]
        public void DriveProblemsAreReported()
        {
            var x = Healthy();
            x.Drives.Add(Drive("C:", 1000, 50));                     // 95% full
            x.Drives.Add(Drive("D:", 2000, 1500, health: "Warning"));
            x.Drives.Add(Drive("E:", 1000, 900, temp: "70 °C"));
            x.Drives.Add(Drive("F:", 1000, 950, temp: "64 °C"));
            var w = Drive("G:"); w.WriteProblem = true; w.UserWrite = "NO (only admins can write here)"; x.Drives.Add(w);
            var f = Run(x);
            Assert.AreEqual(2, One(f, "Drives", "C: is 95% full (50 GB free)").Level);
            Assert.AreEqual(3, One(f, "Drives", "D: reports health: Warning").Level);
            Assert.AreEqual(2, One(f, "Drives", "E: is running hot (70 °C)").Level);
            Assert.IsFalse(f.Any(r => r.Title.StartsWith("F:")), "64 °C is fine");
            var g = One(f, "Drives", "G:\\ is not writable by normal apps");
            Assert.AreEqual(3, g.Level);
            StringAssert.Contains(g.Detail, "icacls G:\\ /grant \"*S-1-5-11:(OI)(CI)M\"");
        }

        [TestMethod]
        public void BootTimerTweaksAreFlaggedWithTheUndoCommand()
        {
            var x = Healthy();
            x.BootConfig = "Windows Boot Loader\r\nidentifier {current}\r\nuseplatformtick         Yes\r\ndisabledynamictick      Yes\r\n";
            var t = One(Run(x), "Windows", "Boot timer tweaks set: useplatformtick, disabledynamictick");
            Assert.AreEqual(2, t.Level);
            StringAssert.Contains(t.Detail, "bcdedit /deletevalue useplatformtick ; bcdedit /deletevalue disabledynamictick");
        }

        [TestMethod]
        public void AnOldBiosIsAWarning()
        {
            var x = Healthy();
            x.BiosDate = Now.AddMonths(-10);
            Assert.AreEqual(2, One(Run(x), "Firmware", "BIOS is from " + x.BiosDate.ToString("yyyy-MM-dd")).Level);
            x.BiosDate = Now.AddMonths(-8);
            Assert.IsFalse(Run(x).Any(f => f.Area == "Firmware"));
            x.BiosDate = DateTime.MinValue;   // unknown
            Assert.IsFalse(Run(x).Any(f => f.Area == "Firmware"));
        }

        [TestMethod]
        public void IntegratedGraphicsIsATip()
        {
            var x = Healthy();
            x.HasIgpu = true;
            Assert.AreEqual(1, One(Run(x), "GPU", "CPU integrated graphics is enabled").Level);
        }

        [TestMethod]
        public void BigDiagnosticFilesAreReported()
        {
            var x = Healthy();
            x.LiveKernelReportBytes = 3L << 30; x.HiberfilBytes = 12L << 30;
            var f = Run(x);
            Assert.AreEqual(2, One(f, "Drives", "3.0 GB of old GPU/kernel diagnostic dumps").Level);
            Assert.AreEqual(1, One(f, "Drives", "hiberfil.sys uses 12.0 GB on C:").Level);
            x.LiveKernelReportBytes = 1L << 29; x.HiberfilBytes = 4L << 30;
            Assert.IsFalse(Run(x).Any(r => r.Title.Contains("diagnostic dumps") || r.Title.Contains("hiberfil")));
        }

        [TestMethod]
        public void ThreeOrMoreHardwareToolDriversAreAWarning()
        {
            var x = Healthy();
            x.RunningDrivers.AddRange(new[] { "WinRing0x64", "RTCore64", "disk", "Tcpip" });
            Assert.IsFalse(Run(x).Any(f => f.Area == "Software"), "two is fine");
            x.RunningDrivers.Add("CorsairLLAccess64");
            var s = One(Run(x), "Software", "3 low-level hardware-access drivers");
            Assert.AreEqual(2, s.Level);
            StringAssert.StartsWith(s.Detail, "WinRing0x64, RTCore64, CorsairLLAccess64.");
        }

        [TestMethod]
        public void WorstFindingsComeFirstAndTiesKeepTheirOrder()
        {
            var x = Healthy();
            x.HasIgpu = true;                              // 1
            x.Events.Add(Ev("Hardware", 1));                // 3
            x.Drives.Add(Drive("C:", 1000, 50));           // 2
            x.Events.Add(Bsod(1));                         // 3, added before the WHEA finding
            var levels = Run(x).Select(f => f.Level).ToList();
            CollectionAssert.AreEqual(levels.OrderByDescending(l => l).ToList(), levels);
            var problems = Run(x).Where(f => f.Level == 3).Select(f => f.Area).ToList();
            CollectionAssert.AreEqual(new[] { "Crashes", "Hardware" }, problems);
        }

        [TestMethod]
        public void MissingInputsDoNotCrash()
        {
            var f = FindingRules.Evaluate(new FindingInputs { Now = Now, Events = null, Drives = null, Dumps = null, BootConfig = null, RunningDrivers = null });
            Assert.AreEqual(3, f.Count);
        }
    }
}
