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
    public class CrashTimelineTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 6, 12, 0, 0);   // a Sunday

        [TestInitialize]
        public void Init() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        static CrashEvent Ev(DateTime t, string category = "BSOD", int severity = 2)
        {
            return new CrashEvent { Time = t, Category = category, Source = "src", Severity = severity, Summary = category + " " + t.ToString("MM-dd"), Detail = "more" };
        }

        static CrashEvent Bsod(DateTime t) { return new CrashEvent { Time = t, Category = "BSOD", Source = "Microsoft-Windows-WER-SystemErrorReporting", Id = 1001, Severity = 2, Summary = "0x116" }; }

        static CrashRow Row(DateTime t, string category = "BSOD", int severity = 2) { return new CrashRow(Ev(t, category, severity)); }

        static SystemChange Driver(DateTime t, string name) { return new SystemChange { Time = t, Kind = ChangeKind.GpuDriver, Key = "gpu-10de-2702", Name = name }; }

        /// <summary>Kernel-Power 41 (serious) or EventLog 6008 "the previous shutdown was unexpected" (a warning).</summary>
        static CrashEvent Reboot(DateTime t, string source)
        {
            bool kp = source == "Microsoft-Windows-Kernel-Power";
            return new CrashEvent { Time = t, Category = "Shutdown", Source = source, Id = kp ? 41 : 6008, Severity = kp ? 2 : 1, Summary = "reboot" };
        }

        static DumpInfo Dump(DateTime crash, DateTime file) { return new DumpInfo { Path = @"C:\Windows\Minidump\" + crash.ToString("HHmmss") + ".dmp", CrashTime = crash, FileTime = file, BugCheck = 0xBE }; }

        [TestMethod]
        public void TheBarsFitTheRange()
        {
            var day = CrashTimeline.Build(null, null, TimeRange.Day.Cutoff(Now), Now);
            Assert.AreEqual(TimelineUnit.Hour, day.Unit);
            Assert.AreEqual(25, day.Buckets.Count);
            Assert.AreEqual(TimelineUnit.Day, CrashTimeline.Build(null, null, TimeRange.Month.Cutoff(Now), Now).Unit);
            Assert.AreEqual(181, CrashTimeline.Build(null, null, TimeRange.HalfYear.Cutoff(Now), Now).Buckets.Count);
            Assert.AreEqual(TimelineUnit.Day, CrashTimeline.Build(null, null, DateTime.MinValue, Now).Unit, "nothing on record: the last 30 days");
            Assert.AreEqual(TimelineUnit.Week, CrashTimeline.Build(new[] { Row(Now.AddDays(-700)) }, null, DateTime.MinValue, Now).Unit);
            Assert.AreEqual(TimelineUnit.Month, CrashTimeline.Build(new[] { Row(Now.AddYears(-5)) }, null, DateTime.MinValue, Now).Unit);
            Assert.AreEqual("", day.Summary(Now), "the empty chart says so itself");
        }

        [TestMethod]
        public void BarsCountEventsByKindAndCarryTheChanges()
        {
            var rows = new List<CrashRow>
            {
                Row(new DateTime(2026, 12, 1, 9, 0, 0)),                    // serious
                Row(new DateTime(2026, 12, 1, 22, 0, 0), "Disk", 1),        // warning
                Row(new DateTime(2026, 12, 1, 23, 0, 0), "App crash", 0),   // other
                Row(new DateTime(2026, 12, 1, 23, 5, 0), "Info", 0),        // a note, not an event
                Row(new DateTime(2026, 10, 1)),                             // before the range
            };
            var changes = new List<SystemChange> { Driver(new DateTime(2026, 11, 20, 18, 4, 0), "NVIDIA driver 581.80"), Driver(new DateTime(2026, 9, 1), "NVIDIA driver 566.03") };
            var t = CrashTimeline.Build(rows, changes, TimeRange.Month.Cutoff(Now), Now);
            Assert.AreEqual(TimelineUnit.Day, t.Unit);
            Assert.AreEqual("day", t.UnitName);
            Assert.AreEqual(3, t.Total);
            Assert.AreEqual(3, t.Max);

            var dec1 = t.Buckets.Single(b => b.Start == new DateTime(2026, 12, 1));
            Assert.AreEqual(1, dec1.Serious);
            Assert.AreEqual(1, dec1.Warnings);
            Assert.AreEqual(1, dec1.Other);
            Assert.AreEqual(new DateTime(2026, 12, 2), dec1.End);
            Assert.AreEqual("Dec 1: 1 crash, 1 warning, 1 app crash.", dec1.Describe(Now));

            Assert.AreEqual(1, t.Changes.Count, "only the changes inside the range");
            var nov20 = t.Buckets.Single(b => b.Start == new DateTime(2026, 11, 20));
            Assert.AreEqual("Nov 20: none. NVIDIA driver 581.80 installed.", nov20.Describe(Now));
            Assert.AreEqual("1 crash, 1 warning, 1 app crash. Last one Dec 1.", t.Summary(Now));
        }

        [TestMethod]
        public void EachCrashCountsOnce()
        {
            var day = new DateTime(2026, 12, 4);
            const string power = "Microsoft-Windows-Kernel-Power";
            var events = new List<CrashEvent>
            {
                // A hard reset after GPU errors: the GPU errors count, the reset's two entries count once.
                Ev(day.AddHours(17).AddMinutes(13), "GPU"),
                Ev(day.AddHours(17).AddMinutes(13).AddSeconds(3), "GPU"),
                Reboot(day.AddHours(17).AddMinutes(14).AddSeconds(11), power),
                Reboot(day.AddHours(17).AddMinutes(14).AddSeconds(20), "EventLog"),
                // A blue screen: its dump (below), then the reboot's entries, with two from Windows Error Reporting.
                Reboot(day.AddHours(20).AddMinutes(23).AddSeconds(18), power),
                Reboot(day.AddHours(20).AddMinutes(23).AddSeconds(27), "EventLog"),
                Bsod(day.AddHours(20).AddMinutes(23).AddSeconds(27)),
                Bsod(day.AddHours(20).AddMinutes(23).AddSeconds(27)),
                // Another blue screen four minutes later counts apart.
                Reboot(day.AddHours(20).AddMinutes(27).AddSeconds(5), power),
                Bsod(day.AddHours(20).AddMinutes(27).AddSeconds(9)),
                // "The previous shutdown was unexpected" on its own stays a warning.
                Reboot(day.AddHours(23), "EventLog"),
                Ev(day.AddHours(23).AddMinutes(1), "Info", 0),
            };
            var dumps = new List<DumpInfo>
            {
                Dump(day.AddHours(20).AddMinutes(22).AddSeconds(48), day.AddHours(20).AddMinutes(23).AddSeconds(11)),
                Dump(day.AddHours(20).AddMinutes(26).AddSeconds(30), day.AddHours(20).AddMinutes(27)),
            };
            var rows = CrashList.Build(events, dumps, DateTime.MinValue, false);
            Assert.AreEqual(14, rows.Count, "the list keeps every row");

            var t = CrashTimeline.Build(rows, null, TimeRange.Month.Cutoff(Now), Now);
            var dec4 = t.Buckets.Single(b => b.Start == day);
            Assert.AreEqual("Dec 4: 5 crashes, 1 warning.", dec4.Describe(Now), "2 GPU errors, 1 hard reset, 2 blue screens");
            CollectionAssert.AreEqual(dumps.Select(d => d.CrashTime.Value).ToList(), dec4.Rows.Where(r => r.Dump != null).Select(r => r.Time).ToList(),
                "a blue screen counts as its dump, at the crash time");
            Assert.AreEqual(5, CrashTimeline.OnePerCrash(rows.Where(r => r.Event == null || r.Event.Category != "GPU")).Count, "without the GPU errors: 1 reset, 2 blue screens, 1 warning, 1 note");

            var report = HealthReport.Build(new ReportInput { Created = Now, Range = TimeRange.Month, Events = events, Dumps = dumps });
            StringAssert.Contains(report, "2026-12-04    6  ######   (5 serious, 1 warning)");
        }

        [TestMethod]
        public void HourAndWeekBarsHaveClearLabels()
        {
            var h = CrashTimeline.Build(new[] { Row(new DateTime(2026, 12, 6, 9, 30, 0)) }, null, TimeRange.Day.Cutoff(Now), Now);
            var nine = h.Buckets.Single(b => b.Total == 1);
            Assert.AreEqual("Dec 6, 09:00", nine.Label);
            Assert.AreEqual(new DateTime(2026, 12, 6, 10, 0, 0), nine.End);

            var w = CrashTimeline.Build(new[] { Row(Now.AddDays(-700)), Row(new DateTime(2026, 12, 2)) }, null, DateTime.MinValue, Now);
            Assert.AreEqual(DayOfWeek.Monday, w.Buckets[0].Start.DayOfWeek);
            Assert.AreEqual("Week of Nov 30", w.Buckets.Last().Label);
            Assert.AreEqual(2, w.Total);
        }

        [TestMethod]
        public void GpuChecksAreMarkersInsideTheRange()
        {
            var checks = new List<GpuCheckMarker>
            {
                new GpuCheckMarker { Time = new DateTime(2026, 12, 1, 19, 2, 11), Path = "dec1.csv", Title = "Full speed" },
                new GpuCheckMarker { Time = new DateTime(2026, 11, 20, 21, 0, 0), Path = "nov20.csv", Title = "Heat-limited 34% of the time", Level = 2 },
                new GpuCheckMarker { Time = new DateTime(2026, 10, 1), Path = "old.csv", Title = "Full speed" },   // before the range
                new GpuCheckMarker { Time = Now.AddHours(2), Path = "later.csv", Title = "Full speed" },           // after now
                null,
            };
            var changes = new List<SystemChange> { Driver(new DateTime(2026, 11, 20, 18, 4, 0), "NVIDIA driver 581.80") };
            var t = CrashTimeline.Build(new[] { Row(new DateTime(2026, 12, 1, 9, 0, 0)) }, changes, checks, TimeRange.Month.Cutoff(Now), Now);

            CollectionAssert.AreEqual(new[] { "nov20.csv", "dec1.csv" }, t.Checks.Select(c => c.Path).ToList(), "inside the range, oldest first");
            Assert.AreEqual(2, t.Buckets.Sum(b => b.Checks.Count));
            Assert.AreEqual(1, t.Changes.Count, "a check is not a change, so never a \"since\" range");
            Assert.AreEqual(1, t.Total, "nor a crash");
            Assert.AreEqual("Dec 1: 1 crash. GPU check: Full speed.", t.Buckets.Single(b => b.Start == new DateTime(2026, 12, 1)).Describe(Now));
            Assert.AreEqual("Nov 20: none. NVIDIA driver 581.80 installed. GPU check: Heat-limited 34% of the time.",
                t.Buckets.Single(b => b.Start == new DateTime(2026, 11, 20)).Describe(Now), "in the order they happened");

            var hours = CrashTimeline.Build(null, null, new[] { new GpuCheckMarker { Time = new DateTime(2026, 12, 6, 9, 30, 0), Path = "x.csv" } }, TimeRange.Day.Cutoff(Now), Now);
            var nine = hours.Buckets.Single(b => b.Checks.Count == 1);
            Assert.AreEqual("Dec 6, 09:00", nine.Label);
            Assert.AreEqual("Dec 6, 09:00: none. GPU check.", nine.Describe(Now), "a check without a verdict yet");

            Assert.AreEqual(0, CrashTimeline.Build(null, changes, TimeRange.Month.Cutoff(Now), Now).Checks.Count, "the overload without checks places none");
            Assert.AreEqual(0, CrashTimeline.Build(null, null, null, TimeRange.Month.Cutoff(Now), Now).Checks.Count);
        }

        [TestMethod]
        public void TheHiddenNoteCountsOnlyOlderEvents()
        {
            var events = new List<CrashEvent> { Ev(Now.AddDays(-200)), Ev(Now.AddDays(-190), "App crash"), Ev(Now.AddDays(-185), "Info", 0), Ev(Now.AddDays(-3)) };
            var dumps = new List<DumpInfo> { new DumpInfo { Path = @"C:\Windows\Minidump\a.dmp", FileTime = Now.AddDays(-250) } };
            var cutoff = TimeRange.HalfYear.Cutoff(Now);
            Assert.AreEqual(2, CrashList.CountBefore(events, dumps, cutoff, false));
            Assert.AreEqual(3, CrashList.CountBefore(events, dumps, cutoff, true));
            Assert.AreEqual("2 older hidden", CrashList.HiddenNote(2));
            Assert.AreEqual("1 older hidden", CrashList.HiddenNote(1));
            Assert.AreEqual("", CrashList.HiddenNote(0));
        }

        [TestMethod]
        public void TheLogStartIsNotedOnlyInsideTheRange()
        {
            var cutoff = TimeRange.HalfYear.Cutoff(Now);
            Assert.AreEqual("Logs start Oct 15", CrashList.LogStartNote(new DateTime(2026, 10, 15, 8, 0, 0), cutoff, Now));
            Assert.AreEqual("", CrashList.LogStartNote(cutoff.AddHours(5), cutoff, Now), "a few hours in: nothing worth saying");
            Assert.AreEqual("", CrashList.LogStartNote(cutoff.AddDays(-30), cutoff, Now));
            Assert.AreEqual("", CrashList.LogStartNote(null, cutoff, Now));
        }

        [TestMethod]
        public void FindingsAndCardsFollowTheRange()
        {
            var x = new FindingInputs { Now = Now, BiosDate = Now.AddMonths(-2) };
            x.Events.Add(Bsod(Now.AddDays(-40)));
            x.Events.Add(Bsod(Now.AddDays(-20)));
            x.Dumps.Add(new DumpInfo { FileTime = Now.AddDays(-40), FaultModule = "nvlddmkm.sys", FaultLabel = "nvlddmkm.sys+0x1" });
            Assert.IsTrue(FindingRules.Evaluate(x).Any(f => f.Title == "2 blue screens"));

            var month = FindingRules.Evaluate(x.WithRange(TimeRange.Month.Cutoff(Now)));
            Assert.IsTrue(month.Any(f => f.Title == "1 blue screen"));
            Assert.IsFalse(month.Any(f => f.Detail.Contains("nvlddmkm")), "the dump is older than the range");
            Assert.AreEqual(2, x.Events.Count, "the scan results are not changed");

            var since = TimeRange.OnDate(Now.AddDays(-10));
            var quiet = FindingRules.Evaluate(x.WithRange(since.Cutoff(Now)));
            Assert.IsTrue(quiet.Any(f => f.Title == "No blue screens" && f.Level == 0));
            var cards = HealthSummary.Cards(quiet);
            Assert.AreEqual("Stable", cards.Single(c => c.Title == HealthSummary.Stability).Headline);
            Assert.AreEqual("Stable", cards.Single(c => c.Title == HealthSummary.Graphics).Headline);
        }

        [TestMethod]
        public void TheReportUsesTheRangeAndListsTheChanges()
        {
            var events = new List<CrashEvent> { Ev(Now.AddDays(-200), "BSOD"), Ev(new DateTime(2026, 12, 1, 9, 0, 0)), Ev(new DateTime(2026, 12, 1, 22, 0, 0), "Disk", 1), Ev(Now.AddDays(-2), "App crash") };
            var changes = new List<SystemChange>
            {
                new SystemChange { Time = new DateTime(2026, 11, 20, 18, 4, 0), Kind = ChangeKind.GpuDriver, Key = "gpu-10de-2702", Name = "NVIDIA driver 581.80", Current = true, Detail = "RTX: driver 32.0.15.8180 (581.80)." },
                new SystemChange { Time = new DateTime(2026, 11, 2), Kind = ChangeKind.Bios, Key = "bios", Name = "BIOS F13e", Current = true, Approximate = true, Detail = "BIOS version F13e." },
            };
            var text = HealthReport.Build(new ReportInput { Created = Now, Range = TimeRange.Month, Events = events, Changes = changes });
            StringAssert.Contains(text, "Time range: 30 days (from 2026-11-06 12:00)");
            StringAssert.Contains(text, "1 older event left out");
            StringAssert.Contains(text, "CRASH TIMELINE");
            StringAssert.Contains(text, "2026-12-01    2  ##   (1 serious, 1 warning)");
            StringAssert.Contains(text, "DRIVER, BIOS AND WINDOWS CHANGES (newest first)");
            StringAssert.Contains(text, "2026-11-20 18:04  NVIDIA driver 581.80         [in use now] RTX: driver 32.0.15.8180 (581.80).");
            StringAssert.Contains(text, "[date = first seen]");
            Assert.IsTrue(text.IndexOf("NVIDIA driver 581.80", StringComparison.Ordinal) < text.IndexOf("BIOS F13e", StringComparison.Ordinal), "newest first");
            Assert.IsFalse(text.Contains("BSOD " + Now.AddDays(-200).ToString("MM-dd")), "events before the range stay out");
            Assert.IsFalse(text.Contains("App crash"), "app crashes stay out");

            var all = HealthReport.Build(new ReportInput { Created = Now, Range = TimeRange.Everything, Events = events });
            StringAssert.Contains(all, "Time range: All time" + Environment.NewLine);
            StringAssert.Contains(all, "None found.");
            Assert.IsFalse(all.Contains("older event"));
        }
    }
}
