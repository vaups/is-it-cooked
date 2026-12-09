// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    /// <summary>Where a GPU check shows up outside Tests &gt; GPU: the Overview's findings, the saved report and the Games checklist.</summary>
    [TestClass]
    public class GpuCheckReportTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 20, 12, 0, 0);

        [TestInitialize]
        public void Init() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        [TestCleanup]
        public void Done() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        /// <summary>A saved NVIDIA check of cs2.exe, 1,000 s at full load; <paramref name="hotSeconds"/> of them heat-limited.</summary>
        static GpuCheckResult Check(DateTime start, int hotSeconds, string game = "cs2.exe")
        {
            var info = new GpuCheckInfo
            {
                App = "2.1.0", Start = start, End = start.AddSeconds(1000), Gpu = "NVIDIA GeForce RTX 4080 SUPER", VendorId = GpuKinds.Nvidia, DeviceId = 0x2702,
                Driver = "591.44", Bios = "F12", Game = game, Path = @"C:\Checks\" + start.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv",
            };
            var samples = new List<GpuSample>();
            for (int t = 0; t < 1000; t++)
            {
                bool hot = t < hotSeconds;
                samples.Add(new GpuSample
                {
                    Time = t, Load = 97, ClockMhz = hot ? 2400 : 2610 + (t % 5) * 10, MaxClockMhz = 3105, TempC = hot ? 76 : 70, HotSpotC = hot ? 104 : 82,
                    PowerW = 300, PowerLimitW = 320, VramUsedMb = 9318, VramTotalMb = 16376, PcieGen = 4, PcieLanes = 16, PcieMaxGen = 4, PcieMaxLanes = 16,
                    CpuThread = 70, Flags = hot ? GpuLimits.Temperature | GpuLimits.Reliability : GpuLimits.Reliability,
                });
            }
            return GpuCheck.Analyze(info, samples);
        }

        // ---- the Overview's findings ----

        [TestMethod]
        public void TheLatestChecksWarningsAreFindingsWhileItIsInTheRange()
        {
            var heat = Check(new DateTime(2026, 12, 19, 19, 2, 0), 340);
            var found = GpuCheck.Findings(heat, Now.AddDays(-7));
            Assert.AreEqual(1, found.Count);
            Assert.AreEqual(GpuVerdictKind.Heat, found[0].Kind);
            Assert.AreEqual("GPU", found[0].Area);
            Assert.IsTrue(found[0].Level >= 2);
        }

        [TestMethod]
        public void ACheckOutsideTheRangeOrAtFullSpeedAddsNoFinding()
        {
            Assert.AreEqual(0, GpuCheck.Findings(Check(new DateTime(2026, 12, 1, 19, 0, 0), 340), Now.AddDays(-7)).Count);
            var fine = Check(new DateTime(2026, 12, 19, 19, 0, 0), 0);
            Assert.AreEqual(GpuVerdictKind.FullSpeed, fine.Main.Kind);
            Assert.AreEqual(0, GpuCheck.Findings(fine, Now.AddDays(-7)).Count);
            Assert.AreEqual(0, GpuCheck.Findings(null, Now.AddDays(-7)).Count);
        }

        // ---- the saved report ----

        static ReportInput Input(GpuCheckResult latest, GpuCheckResult before, params GpuCheckResult[] others)
        {
            var all = new[] { latest, before }.Concat(others).Where(x => x != null).OrderByDescending(x => x.Info.Start).ToList();
            return new ReportInput
            {
                Created = Now, Range = TimeRange.Month, LatestGpuCheck = latest, PreviousGpuCheck = before,
                GpuChecks = all.Select(x => x.Info).ToList(), GpuCheckMarkers = all.Select(GpuCheckMarker.From).ToList(),
            };
        }

        static List<string> Lines(ReportInput r) { return HealthReport.GpuCheckLines(r, r.Range.Cutoff(r.Created)).ToList(); }

        [TestMethod]
        public void TheReportSaysHowToRunACheckWhenThereIsNone()
        {
            CollectionAssert.AreEqual(new[] { "None yet. Run one on Tests > GPU while you play." }, Lines(new ReportInput { Created = Now }));
            StringAssert.Contains(HealthReport.Build(new ReportInput { Created = Now }), "GPU CHECK");
        }

        [TestMethod]
        public void TheReportHasTheLatestCheckItsStepsWhatChangedAndEachCheckInTheRange()
        {
            var latest = Check(new DateTime(2026, 12, 19, 19, 2, 0), 340);
            latest.Info.Note = "Mirage, high settings";
            var before = Check(new DateTime(2026, 12, 10, 19, 0, 0), 0);
            var old = Check(new DateTime(2026, 10, 1, 19, 0, 0), 0);   // before the month: not listed
            var lines = Lines(Input(latest, before, old));

            Assert.AreEqual("Latest: 2026-12-19 19:02, 17 min, cs2.exe, NVIDIA GeForce RTX 4080 SUPER, driver 591.44, BIOS F12", lines[0]);
            Assert.AreEqual("Note: Mirage, high settings", lines[1]);
            Assert.AreEqual(GpuCheck.StatsLine(latest.Stats), lines[2]);
            int heat = lines.FindIndex(l => l.EndsWith("] Heat-limited 34% of the time", StringComparison.Ordinal));
            Assert.IsTrue(heat > 2, string.Join("\n", lines));
            Assert.IsTrue(lines[heat + 1].StartsWith("    ", StringComparison.Ordinal), "the detail and steps follow, indented");
            Assert.IsTrue(lines.Any(l => l.StartsWith("    1. ", StringComparison.Ordinal)), "numbered steps");

            string since = lines.Single(l => l.StartsWith("Since ", StringComparison.Ordinal));
            StringAssert.StartsWith(since, "Since 2026-12-10 19:00: ");
            StringAssert.Contains(since, "Heat-limited");
            Assert.IsTrue(lines.Any(l => l.StartsWith("    Heat-limited: new", StringComparison.Ordinal)), string.Join("\n", lines));

            int listed = lines.IndexOf("Checks in the time range: 2");
            Assert.IsTrue(listed > 0, string.Join("\n", lines));
            Assert.AreEqual("2026-12-19 19:02  17 min  cs2.exe           Heat-limited 34% of the time", lines[listed + 1]);
            Assert.AreEqual("2026-12-10 19:00  17 min  cs2.exe           Full speed", lines[listed + 2]);
            Assert.AreEqual(listed + 3, lines.Count);
        }

        [TestMethod]
        public void APinnedCheckAndAnUnknownGameShowInTheList()
        {
            var latest = Check(new DateTime(2026, 12, 19, 19, 2, 0), 0, game: "");
            latest.Info.Pinned = true;
            var lines = Lines(Input(latest, null));
            Assert.AreEqual("Latest: 2026-12-19 19:02, 17 min, NVIDIA GeForce RTX 4080 SUPER, driver 591.44, BIOS F12", lines[0]);
            Assert.IsFalse(lines.Any(l => l.StartsWith("Since ", StringComparison.Ordinal)));
            Assert.AreEqual("2026-12-19 19:02  17 min  -                 Full speed  [pinned]", lines.Last());
        }

        [TestMethod]
        public void TheReportGivesGameTimeLikeTheResult()
        {
            var latest = Check(new DateTime(2026, 12, 19, 19, 2, 0), 0);
            latest.Info.End = latest.Info.Start.AddMinutes(11);   // recorded for 11 minutes,
            latest.Info.GameSeconds = 8 * 60;                      // 8 of them in the game
            var lines = Lines(Input(latest, null));
            StringAssert.StartsWith(lines[0], "Latest: 2026-12-19 19:02, 8 min, ");
            StringAssert.StartsWith(lines.Last(), "2026-12-19 19:02   8 min  ");
        }

        [TestMethod]
        public void TheReportSectionIsTheSameUnderAnyLanguageSetting()
        {
            Func<string> build = () =>
            {
                var latest = Check(new DateTime(2026, 12, 19, 19, 2, 0), 340);
                var before = Check(new DateTime(2026, 12, 10, 19, 0, 0), 0);
                return string.Join("\n", Lines(Input(latest, before)));
            };
            string invariant = build();
            foreach (var name in new[] { "de-DE", "fi-FI", "ar-SA", "hi-IN" })
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo(name);
                Assert.AreEqual(invariant, build(), name);
            }
        }

        // ---- the Games checklist ----

        [TestMethod]
        public void TheHottestInGameRowLeadsToTheGpuCheck()
        {
            var row = GameChecklist.Temps(new PlayTemps(true, 60, 70));
            Assert.AreEqual(ActionKind.OpenPage, row.Action.Kind);
            Assert.AreEqual(PageIds.GpuCheck, row.Action.Target);
            StringAssert.EndsWith(row.Tip, "Run a GPU check while you play.");
            Assert.AreEqual(PageIds.GpuCheck, GameChecklist.Temps(PlayTemps.None).Action.Target);
        }
    }
}
