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
            One(f, "Hardware", "No hardware errors");
            One(f, "Drives", "No disk errors");
        }

        [TestMethod]
        public void BlueScreensInTheRangeAreAProblem()
        {
            var x = Healthy();
            x.Events.Add(Bsod(3)); x.Events.Add(Bsod(170)); x.Events.Add(Bsod(200));
            var b = One(Run(x), "Crashes", "2 blue screens");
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
            var g = One(Run(x), "GPU", "1 GPU crash");
            StringAssert.Contains(g.Detail, "1 black screen too.");
            Assert.AreEqual(3, g.Level);
            StringAssert.EndsWith(g.Detail, "Last: " + Now.AddDays(-10).ToString("yyyy-MM-dd") + ".");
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
            Assert.AreEqual(3, One(Run(x), "Hardware", "2 hardware errors").Level);
        }

        [TestMethod]
        public void DiskWarningsAreCounted()
        {
            var x = Healthy();
            x.Events.Add(Ev("Disk", 1)); x.Events.Add(Ev("Disk", 300));
            Assert.AreEqual(2, One(Run(x), "Drives", "1 disk warning").Level);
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
            Assert.AreEqual(2, One(f, "Drives", "C: 95% full").Level);
            Assert.AreEqual(3, One(f, "Drives", "D: warning").Level);
            Assert.AreEqual(2, One(f, "Drives", "E: hot (70 °C)").Level);
            Assert.IsFalse(f.Any(r => r.Title.StartsWith("F:")), "64 °C is fine");
            var g = One(f, "Drives", "G: apps can't write");
            Assert.AreEqual(3, g.Level);
            // The fix is a command people copy and run themselves; the detail only says what's wrong.
            Assert.AreEqual("icacls G:\\ /grant \"*S-1-5-11:(OI)(CI)M\"", Copied(g));
            Assert.IsFalse(g.Detail.Contains("icacls"));
            StringAssert.Contains(string.Join(" ", g.Steps), "icacls G:\\");
        }

        [TestMethod]
        public void BootTimerTweaksAreFlaggedWithTheUndoCommand()
        {
            var x = Healthy();
            x.BootConfig = "Windows Boot Loader\r\nidentifier {current}\r\nuseplatformtick         Yes\r\ndisabledynamictick      Yes\r\n";
            var t = One(Run(x), "Windows", "2 boot timer tweaks");
            StringAssert.StartsWith(t.Detail, "useplatformtick, disabledynamictick:");
            Assert.AreEqual(2, t.Level);
            Assert.AreEqual("bcdedit /deletevalue useplatformtick; bcdedit /deletevalue disabledynamictick", Copied(t));
            Assert.IsFalse(t.Detail.Contains("bcdedit"));
        }

        [TestMethod]
        public void HibernateFileComesWithTheCommandToTurnItOff()
        {
            var x = Healthy();
            x.HiberfilBytes = 12L << 30;
            var h = One(Run(x), "Drives", "hiberfil.sys");
            Assert.AreEqual("powercfg /h off", Copied(h));
            Assert.IsFalse(h.Detail.Contains("powercfg"));
        }

        /// <summary>The text of the finding's one Copy button.</summary>
        static string Copied(Finding f)
        {
            var copy = f.Actions.Where(a => a.Kind == ActionKind.CopyText).ToList();
            Assert.AreEqual(1, copy.Count, f.Title + ": expected one Copy button");
            return copy[0].Target;
        }

        /// <summary>A PC with every finding the rules know.</summary>
        static FindingInputs EverythingWrong()
        {
            var x = Healthy();
            x.GpuVendor = "NVIDIA"; x.CpuVendor = "AMD";
            x.Events.Add(Bsod(1)); x.Events.Add(HardReset(2)); x.Events.Add(Ev("GPU", 3)); x.Events.Add(Ev("GPU live dump", 3, 0x1B8, 1));
            x.Events.Add(Ev("Hardware", 4)); x.Events.Add(Ev("Disk", 5));
            x.Events.Add(new CrashEvent { Time = Now.AddDays(-3), Category = "App crash", Source = "Application Error", Id = 1000, Summary = "cs2.exe crashed in nvwgf2umx.dll (0xc0000005)" });
            x.Drives.Add(Drive("C:", 1000, 50));
            var d = Drive("D:", 2000, 1500, health: "Warning", temp: "70 °C"); d.Disk = "Disk 1: Samsung SSD 990 PRO 2TB (fw 4B2QJXD7)"; d.Kind = "NVMe SSD"; x.Drives.Add(d);
            var w = Drive("G:"); w.WriteProblem = true; w.UserWrite = "NO (only admins can write here)"; x.Drives.Add(w);
            x.BootConfig = "useplatformclock Yes";
            x.BiosDate = Now.AddYears(-2);
            x.HasIgpu = true;
            x.LiveKernelReportBytes = 3L << 30; x.HiberfilBytes = 12L << 30;
            x.RunningDrivers.AddRange(new[] { "WinRing0x64", "RTCore64", "CorsairLLAccess64" });
            return x;
        }

        [TestMethod]
        public void EveryProblemHasStepsAndButtons()
        {
            var f = Run(EverythingWrong());
            Assert.AreEqual(16, f.Count, string.Join(" | ", f.Select(r => r.Title)));
            foreach (var r in f.Where(r => r.Level > 0))
            {
                Assert.IsTrue(r.Steps.Count >= 2, r.Title + ": " + r.Steps.Count + " steps");
                Assert.IsTrue(r.Actions.Count >= 1, r.Title + ": no buttons");
                Assert.IsTrue(r.Actions.Count <= 4, r.Title + ": " + r.Actions.Count + " buttons is too many to scan");
            }
        }

        [TestMethod]
        public void GoodNewsHasNoStepsOrButtons()
        {
            foreach (var r in Run(Healthy()))
            {
                Assert.AreEqual(0, r.Steps.Count, r.Title);
                Assert.AreEqual(0, r.Actions.Count, r.Title);
            }
        }

        [TestMethod]
        public void StepsAndButtonsFollowTheWordingRules()
        {
            foreach (var r in Run(EverythingWrong()))
            {
                foreach (var s in r.Steps)
                {
                    Assert.IsTrue(char.IsUpper(s[0]) && s.EndsWith(".") || s.StartsWith("Run: "), r.Title + ": \"" + s + "\" should be a short sentence");
                    Assert.IsTrue(s.Length <= 120, r.Title + ": step too long: " + s);
                    Assert.IsFalse(s.Contains("(s)"), r.Title + ": " + s);
                }
                foreach (var a in r.Actions)
                {
                    int words = a.Label.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
                    Assert.IsTrue(words >= 1 && words <= 3, r.Title + ": button \"" + a.Label + "\" should be 1-3 words");
                    Assert.IsFalse(string.IsNullOrWhiteSpace(a.Target), r.Title + ": " + a.Label);
                }
                Assert.AreEqual(r.Actions.Count, r.Actions.Select(a => a.Label).Distinct().Count(), r.Title + ": two buttons with the same name");
            }
        }

        [TestMethod]
        public void ButtonsGoOnlyToTheLinkTableOrToPagesOfTheApp()
        {
            // The web links, and Steam's "Verify game files" for the games the app knows.
            var urls = LinkTable.All.Select(l => l.Url).Concat(Games.All.Select(g => LinkTable.SteamValidate(g.SteamAppId))).ToList();
            foreach (var r in Run(EverythingWrong()))
                foreach (var a in r.Actions)
                {
                    if (a.Kind == ActionKind.OpenUrl) CollectionAssert.Contains(urls, a.Target, r.Title + ": " + a.Label);
                    if (a.Kind == ActionKind.OpenPage)
                        Assert.IsTrue(PageIds.All.Contains(a.Target), r.Title + ": no page " + a.Target);
                }
        }

        [TestMethod]
        public void MovedCommandsAreNoLongerInTheDetails()
        {
            foreach (var r in Run(EverythingWrong()))
                foreach (var word in new[] { "icacls", "bcdedit", "powercfg", "Details: Crashes" })
                    Assert.IsFalse((r.Detail ?? "").Contains(word), r.Title + ": " + r.Detail);
        }

        [TestMethod]
        public void AnOldBiosIsAWarning()
        {
            var x = Healthy();
            x.BiosDate = Now.AddMonths(-10);
            Assert.AreEqual(2, One(Run(x), "Firmware", "Old BIOS (Feb 6, 2026)").Level);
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
            Assert.AreEqual(1, One(Run(x), "GPU", "Integrated graphics on").Level);
        }

        /// <summary>A desktop with the screen on the motherboard and an RTX card in an x4 slot with its power limit at 80%.</summary>
        static GpuQuickInputs SlowGpuSetup()
        {
            var card = new GpuAdapter
            {
                Name = "NVIDIA GeForce RTX 4080 SUPER", VendorId = GpuKinds.Nvidia, DeviceId = 0x2702, Kind = GpuKind.Card, Screens = 0,
                LinkGen = 4, LinkWidth = 4, MaxLinkGen = 4, MaxLinkWidth = 16, SlotMaxWidth = 4, Load = 1, PowerLimitW = 256, DefaultPowerLimitW = 320
            };
            var igpu = new GpuAdapter { Name = "AMD Radeon(TM) Graphics", VendorId = GpuKinds.Amd, Kind = GpuKind.Integrated, Screens = 1 };
            return new GpuQuickInputs { Adapters = new List<GpuAdapter> { card, igpu } };
        }

        [TestMethod]
        public void TheGpuQuickChecksRunWithTheScan()
        {
            var x = Healthy();
            x.Gpu = SlowGpuSetup();
            var f = Run(x);
            Assert.AreEqual(2, One(f, "GPU", "Screen on motherboard").Level);
            Assert.AreEqual(2, One(f, "GPU", "GPU at x4 (can do x16)").Level);
            Assert.AreEqual(2, One(f, "GPU", "Power limit 80%").Level);
            // They read the PC as it is now, so the time range doesn't hide them.
            Assert.AreEqual(3, Run(x.WithRange(Now.AddDays(-1))).Count(r => r.Area == "GPU" && r.Level == 2));
            foreach (var r in f.Where(r => r.Area == "GPU"))
                foreach (var s in r.Steps)
                    Assert.IsTrue(char.IsUpper(s[0]) && s.EndsWith(".") && s.Length <= 120, r.Title + ": " + s);
        }

        [TestMethod]
        public void NoIntegratedGraphicsTipWhileAScreenIsOnTheMotherboard()
        {
            var x = Healthy();
            x.HasIgpu = true;
            x.Gpu = SlowGpuSetup();
            Assert.IsFalse(Run(x).Any(r => r.Title == "Integrated graphics on"), "turning it off would black out that screen");

            x.Gpu.Adapters[0].Screens = 1; x.Gpu.Adapters[1].Screens = 0;   // the screen moved to the card
            Assert.AreEqual(1, One(Run(x), "GPU", "Integrated graphics on").Level);
            Assert.IsFalse(Run(x).Any(r => r.Title.StartsWith("Screen")));
        }

        [TestMethod]
        public void AHealthyGpuSetupAddsNothing()
        {
            var x = Healthy();
            x.Gpu = SlowGpuSetup();
            var card = x.Gpu.Adapters[0];
            card.Screens = 1; x.Gpu.Adapters[1].Screens = 0;
            card.LinkWidth = 16; card.SlotMaxWidth = 16; card.PowerLimitW = 320;
            Assert.IsFalse(Run(x).Any(r => r.Area == "GPU"), string.Join(" | ", Run(x).Select(r => r.Title)));
        }

        [TestMethod]
        public void BigDiagnosticFilesAreReported()
        {
            var x = Healthy();
            x.LiveKernelReportBytes = 3L << 30; x.HiberfilBytes = 12L << 30;
            var f = Run(x);
            Assert.AreEqual(2, One(f, "Drives", "3.0 GB of old GPU dumps").Level);
            Assert.AreEqual(1, One(f, "Drives", "hiberfil.sys: 12.0 GB").Level);
            x.LiveKernelReportBytes = 1L << 29; x.HiberfilBytes = 4L << 30;
            Assert.IsFalse(Run(x).Any(r => r.Title.Contains("GPU dumps") || r.Title.Contains("hiberfil")));
        }

        [TestMethod]
        public void ThreeOrMoreHardwareToolDriversAreAWarning()
        {
            var x = Healthy();
            x.RunningDrivers.AddRange(new[] { "WinRing0x64", "RTCore64", "disk", "Tcpip" });
            Assert.IsFalse(Run(x).Any(f => f.Area == "Software"), "two is fine");
            x.RunningDrivers.Add("CorsairLLAccess64");
            var s = One(Run(x), "Software", "3 RGB and monitoring drivers");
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
