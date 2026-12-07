// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class TimeRangeTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 6, 12, 0, 0);

        // Month names must stay English whatever the PC's language is.
        [TestInitialize]
        public void Init() { Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE"); }

        [TestCleanup]
        public void Done() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        static SystemChange Driver(DateTime time, string version, bool current)
        {
            return new SystemChange { Time = time, Kind = ChangeKind.GpuDriver, Key = "gpu-10de-2702", Name = GpuDrivers.Name("NVIDIA", version), Current = current };
        }

        [TestMethod]
        public void ADateRangeStartsAtMidnightAndIsRemembered()
        {
            var r = TimeRange.OnDate(new DateTime(2026, 11, 20, 15, 30, 0));
            Assert.AreEqual("since:2026-11-20", r.Id);
            Assert.AreEqual("Since Nov 20, 2026", r.Label);
            Assert.IsTrue(r.IsSince);
            Assert.IsNull(r.ChangeKey);
            Assert.IsFalse(r.NeedsResolving);
            Assert.AreEqual(new DateTime(2026, 11, 20), r.Cutoff(Now));
            Assert.AreEqual("since Nov 20", r.Phrase(Now));
            Assert.AreEqual("since Nov 20, 2025", TimeRange.OnDate(new DateTime(2025, 11, 20)).Phrase(Now));

            var back = TimeRange.Parse("since:2026-11-20");
            Assert.AreEqual(r.Id, back.Id);
            Assert.AreEqual(r.Start, back.Start);
        }

        [TestMethod]
        public void PresetsReadAsSentences()
        {
            Assert.AreEqual("in the last 30 days", TimeRange.Month.Phrase(Now));
            Assert.AreEqual("in the last 24 hours", TimeRange.Day.Phrase(Now));
            Assert.AreEqual("on record", TimeRange.Everything.Phrase(Now));
            Assert.IsFalse(TimeRange.Month.IsSince);
        }

        [TestMethod]
        public void AChangeRangeFollowsTheDriverInUseNow()
        {
            var old = Driver(new DateTime(2026, 9, 1), "32.0.15.7000", false);
            var cur = Driver(new DateTime(2026, 11, 20, 18, 4, 0), "32.0.15.8180", true);
            var r = TimeRange.SinceChange(cur, Now);
            Assert.AreEqual("since:gpu-10de-2702", r.Id);
            Assert.AreEqual("Since NVIDIA driver 581.80 (Nov 20)", r.Label);
            Assert.AreEqual(cur.Time, r.Cutoff(Now));
            Assert.AreEqual("since Nov 20", r.Phrase(Now));

            // What the app reads from Settings at start, before the scan has dated anything.
            var saved = TimeRange.Parse(r.Id);
            Assert.IsTrue(saved.NeedsResolving);
            Assert.AreEqual("Since the GPU driver install", saved.Label);
            Assert.AreEqual(TimeRange.Default.Cutoff(Now), saved.Cutoff(Now));
            Assert.AreEqual("in the last 180 days", saved.Phrase(Now));

            Assert.AreEqual(cur.Time, saved.Resolve(new[] { old, cur }, Now).Start);
            Assert.IsNull(saved.Resolve(new[] { old }, Now), "that driver isn't in use any more");
            Assert.AreSame(TimeRange.Week, TimeRange.Week.Resolve(null, Now));
        }

        [TestMethod]
        public void UnknownIdsGiveTheDefault()
        {
            Assert.AreSame(TimeRange.Default, TimeRange.Parse("since:"));
            Assert.AreSame(TimeRange.Default, TimeRange.Parse("since:2026-13-45"));
            Assert.AreSame(TimeRange.Default, TimeRange.Parse("since:gpu-zzzz-1234"));
            Assert.AreSame(TimeRange.Default, TimeRange.Parse("since:windows-update"), "monthly updates are markers, not ranges");
            Assert.AreEqual("since:windows", TimeRange.Parse("SINCE:Windows").Id);
            Assert.AreEqual("Since the last Windows upgrade", TimeRange.Parse("since:windows").Label);
            Assert.AreEqual("since:bios", TimeRange.Parse("since:bios").Id);
        }

        [TestMethod]
        public void DatesReadNaturally()
        {
            Assert.AreEqual("Dec 6", Dates.Short(new DateTime(2026, 12, 6), Now));
            Assert.AreEqual("Dec 6, 2025", Dates.Short(new DateTime(2025, 12, 6), Now));
            Assert.AreEqual("Dec 6, 2026", Dates.Long(Now));
            Assert.AreEqual("1 minute", Dates.Span(TimeSpan.FromSeconds(20)));
            Assert.AreEqual("5 hours", Dates.Span(TimeSpan.FromHours(5.5)));
            Assert.AreEqual("1 day", Dates.Span(TimeSpan.FromHours(30)));
            Assert.AreEqual("9 days", Dates.Span(TimeSpan.FromDays(9.2)));
            Assert.AreEqual("3 months", Dates.Span(TimeSpan.FromDays(95)));
            Assert.AreEqual("2 years", Dates.Span(TimeSpan.FromDays(800)));
            Assert.AreEqual("1 event", Dates.Count(1, "event"));
            Assert.AreEqual("0 events", Dates.Count(0, "event"));
        }
    }
}
