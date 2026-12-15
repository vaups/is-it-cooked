// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class HealthReportTests
    {
        static Finding WithEverything()
        {
            var f = new Finding(3, "Drives", "G: apps can't write", "NO (only admins can write here)");
            f.Steps.Add("Open PowerShell as administrator.");
            f.Steps.Add("Run: icacls G:\\ /grant \"*S-1-5-11:(OI)(CI)M\"");
            f.Actions.Add(FindingAction.Link(LinkTable.FreeUpSpace));
            f.Actions.Add(FindingAction.Copy("Copy command", "icacls G:\\ /grant \"*S-1-5-11:(OI)(CI)M\""));
            f.Actions.Add(FindingAction.Page("Drive details", "hardware/storage"));
            return f;
        }

        [TestMethod]
        public void AFindingIsDescribedWithNumberedStepsThenItsLinksCommandsAndPages()
        {
            CollectionAssert.AreEqual(new[]
            {
                "NO (only admins can write here)",
                "1. Open PowerShell as administrator.",
                "2. Run: icacls G:\\ /grant \"*S-1-5-11:(OI)(CI)M\"",
                "Free up space: " + LinkTable.FreeUpSpace.Url,
                "Command: icacls G:\\ /grant \"*S-1-5-11:(OI)(CI)M\"",
                "In the app: Drive details",
            }, HealthReport.Describe(WithEverything()).ToList());
        }

        [TestMethod]
        public void GoodNewsIsOneLineInTheReport()
        {
            Assert.AreEqual(0, HealthReport.Describe(new Finding(0, "Crashes", "No blue screens", "")).Count());
            var bare = new Finding(2, "Drives", "x", null) { Steps = null, Actions = null };
            Assert.AreEqual(0, HealthReport.Describe(bare).Count(), "missing lists don't crash");
        }

        [TestMethod]
        public void HardResetsInTheRangeAreListedWithTheirLastReadings()
        {
            var created = new DateTime(2026, 12, 15, 12, 0, 0);
            var input = new ReportInput { Created = created, Range = TimeRange.OnDate(new DateTime(2026, 12, 1)) };
            Assert.IsFalse(HealthReport.Build(input).Contains("HARD RESETS"), "none: no section");

            input.PowerCuts = new List<PowerCut>
            {
                new PowerCut { Time = new DateTime(2026, 12, 14, 22, 31, 0), Kind = PowerCutKind.UnderLoad, Before = "CPU + GPU 405 W · CPU 35% 78 °C · GPU 98% 71 °C",
                               Last = new PowerSample { Time = new DateTime(2026, 12, 14, 21, 56, 49) } },
                new PowerCut { Time = new DateTime(2026, 12, 10, 8, 0, 0), Before = PowerWatch.OffNote },
                new PowerCut { Time = new DateTime(2026, 11, 1, 8, 0, 0), Before = PowerWatch.OffNote },
            };
            string report = HealthReport.Build(input);
            StringAssert.Contains(report, "HARD RESETS (restart time, then the power watch's last readings before it)" + Environment.NewLine +
                "2026-12-14 22:31  Under load    2026-12-14 21:56:49  CPU + GPU 405 W · CPU 35% 78 °C · GPU 98% 71 °C" + Environment.NewLine +
                "2026-12-10 08:00                Power watch off" + Environment.NewLine + Environment.NewLine);
            Assert.IsFalse(report.Contains("2026-11-01 08:00"), "before the time range");
        }

        [TestMethod]
        public void TheSavedReportListsStepsAndLinksUnderEachFinding()
        {
            var report = HealthReport.Build(new ReportInput
            {
                Created = new DateTime(2026, 12, 6, 12, 0, 0),
                Findings = new List<Finding> { WithEverything(), new Finding(0, "Crashes", "No blue screens", "") },
            });
            StringAssert.Contains(report, "[PROBLEM] Drives: G: apps can't write" + Environment.NewLine +
                                          "    NO (only admins can write here)" + Environment.NewLine +
                                          "    1. Open PowerShell as administrator." + Environment.NewLine);
            StringAssert.Contains(report, "    Free up space: https://support.microsoft.com/");
            StringAssert.Contains(report, "    Command: icacls G:\\");
            StringAssert.Contains(report, "[OK] Crashes: No blue screens" + Environment.NewLine + Environment.NewLine + "CRASH TIMELINE");
        }

        [TestMethod]
        public void TheReportSaysWhenWindowsLogsStartInsideTheRange()
        {
            var now = new DateTime(2026, 12, 6, 12, 0, 0);
            var r = new ReportInput { Created = now, Range = TimeRange.HalfYear, LogStart = new DateTime(2026, 11, 20, 9, 30, 0) };
            StringAssert.Contains(HealthReport.Build(r), "Windows' logs start 2026-11-20 09:30: nothing older to look at.");
            r.LogStart = now.AddYears(-1);
            Assert.IsFalse(HealthReport.Build(r).Contains("logs start"));
            r.LogStart = null;
            Assert.IsFalse(HealthReport.Build(r).Contains("logs start"));
        }
    }
}
