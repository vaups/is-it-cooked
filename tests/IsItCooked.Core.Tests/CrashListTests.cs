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
    public class CrashListTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 6, 12, 0, 0);

        [TestInitialize]
        public void Init() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        static CrashEvent Ev(string category, int daysAgo, int severity = 2)
        {
            return new CrashEvent { Time = Now.AddDays(-daysAgo), Category = category, Source = "src", Severity = severity, Summary = category + " " + daysAgo, Detail = "more" };
        }

        static DumpInfo Dump(int daysAgo, bool crashTimeKnown = true)
        {
            return new DumpInfo { Path = @"C:\Windows\Minidump\120626-01.dmp", FileTime = Now.AddDays(-daysAgo - 1), CrashTime = crashTimeKnown ? Now.AddDays(-daysAgo) : (DateTime?)null, BugCheck = 0x7E, FaultLabel = "nvlddmkm.sys (NVIDIA graphics driver)" };
        }

        [TestMethod]
        public void NewestFirstAndOnlyInsideTheRange()
        {
            var rows = CrashList.Build(new[] { Ev("BSOD", 10), Ev("GPU", 2, 1), Ev("Disk", 400) }, new[] { Dump(5) }, Now.AddDays(-30), false);
            CollectionAssert.AreEqual(new[] { "GPU", "Crash dump", "BSOD" }, rows.Select(r => r.Type).ToArray());
            Assert.AreEqual(2, rows[0].Level);
            Assert.AreEqual(Tone.Warn, rows[0].Tone);
            Assert.AreEqual(3, rows[1].Level);
        }

        [TestMethod]
        public void AppCrashesOnlyWhenAskedFor()
        {
            var events = new[] { Ev("App crash", 1, 1), Ev("BSOD", 1) };
            Assert.AreEqual(1, CrashList.Build(events, null, DateTime.MinValue, false).Count);
            Assert.AreEqual(2, CrashList.Build(events, null, DateTime.MinValue, true).Count);
        }

        [TestMethod]
        public void DumpRowsNameTheStopCodeAndTheDriver()
        {
            var row = CrashList.Build(null, new[] { Dump(3) }, DateTime.MinValue, false).Single();
            Assert.AreEqual("120626-01.dmp", row.Source);
            StringAssert.StartsWith(row.What, "0x7E ");
            StringAssert.EndsWith(row.What, "→ nvlddmkm.sys (NVIDIA graphics driver)");
            Assert.AreEqual(Now.AddDays(-3), row.Time);
            Assert.AreEqual(Now.AddDays(-4), new CrashRow(Dump(3, false)).Time);   // file time when the dump has no crash time
            Assert.AreEqual("2026-12-03 12:00", row.When);
        }

        [TestMethod]
        public void EventDetailsUseWindowsLineEndings()
        {
            var e = Ev("BSOD", 1); e.Detail = "line 1\nline 2";
            Assert.AreEqual("BSOD 1" + Environment.NewLine + Environment.NewLine + "line 1" + Environment.NewLine + "line 2", new CrashRow(e).Details());
        }

        [TestMethod]
        public void ReportHasEverySection()
        {
            var text = HealthReport.Build(new ReportInput
            {
                Created = Now,
                Inventory = "CPU: test",
                Findings = new List<Finding> { new Finding(2, "Drives", "C: is nearly full", "Free some space.") },
                Readings = new List<Reading> { new Reading { Category = "CPU", Device = "Ryzen", Type = "Temperature", Name = "Tctl", Unit = "°C", Value = 60, Min = 40, Max = 70 } },
                Events = new List<CrashEvent> { Ev("BSOD", 1), Ev("App crash", 1, 1) },
                TestLogs = new List<string> { "cpu log", "mem log", "disk log" }
            });
            foreach (var part in new[] { "Is It Cooked? report", "CPU: test", "FINDINGS", "[WARN] Drives: C: is nearly full", "SENSORS (current / min / max)", "60.0 °C", "CRASH DUMPS", "EVENTS (excluding app crashes)", "BSOD 1", "TEST LOGS", "mem log" })
                StringAssert.Contains(text, part);
            Assert.IsFalse(text.Contains("App crash 1"), "app crashes stay out of the report");
            Assert.AreEqual("IsItCooked-report-20261206-1200.txt", HealthReport.FileName(Now));
        }
    }
}
