// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class HealthSummaryTests
    {
        static Finding F(int level, string area, string title = null) { return new Finding(level, area, title ?? area + " " + level, "detail"); }
        static CardState Card(List<CardState> cards, string title) { return cards.Single(c => c.Title == title); }

        [TestMethod]
        public void LevelsHaveWordsAndTones()
        {
            Assert.AreEqual("Not cooked", Levels.Verdict(0));
            Assert.AreEqual("Not cooked", Levels.Verdict(1));
            Assert.AreEqual("Getting toasty", Levels.Verdict(2));
            Assert.AreEqual("Cooked", Levels.Verdict(3));
            Assert.AreEqual("Checking...", Levels.Verdict(Levels.Unknown));
            Assert.AreEqual(Tone.Good, Levels.ToTone(0));
            Assert.AreEqual(Tone.Info, Levels.ToTone(1));
            Assert.AreEqual(Tone.Warn, Levels.ToTone(2));
            Assert.AreEqual(Tone.Bad, Levels.ToTone(3));
            Assert.AreEqual(Tone.Muted, Levels.ToTone(Levels.Unknown));
        }

        [TestMethod]
        public void SetupProblemsDoNotMakeThePcCooked()
        {
            Assert.AreEqual("Verdict: not cooked", HealthSummary.VerdictTitle(new[] { F(3, "Windows"), F(3, "Firmware"), F(2, "Software"), F(1, "Crashes") }));
            Assert.AreEqual("Verdict: getting toasty", HealthSummary.VerdictTitle(new[] { F(2, "Drives"), F(3, "Windows") }));
            Assert.AreEqual("Verdict: cooked (but fixable)", HealthSummary.VerdictTitle(new[] { F(0, "Crashes"), F(3, "Hardware") }));
            Assert.AreEqual("Verdict: not cooked", HealthSummary.VerdictTitle(new Finding[0]));
        }

        [TestMethod]
        public void CardsTakeTheWorstFindingOfTheirArea()
        {
            var cards = HealthSummary.Cards(new List<Finding> { F(0, "Crashes", "fine"), F(3, "Crashes", "3 blue screens"), F(2, "Drives", "C: nearly full"), F(0, "Hardware") });
            CollectionAssert.AreEqual(new[] { "Stability", "Graphics", "Hardware errors", "Drives", "Windows setup" }, cards.Select(c => c.Title).ToArray());
            Assert.AreEqual(3, Card(cards, "Stability").Level);
            Assert.AreEqual("Cooked", Card(cards, "Stability").Headline);
            Assert.AreEqual("3 blue screens", Card(cards, "Stability").Detail);
            Assert.AreEqual("The CPU, memory controller and PCIe bus reported no errors.", Card(cards, "Hardware errors").Detail);
            Assert.AreEqual(Tone.Warn, Card(cards, "Drives").Tone);
            Assert.AreEqual("No GPU hangs or driver errors logged.", Card(cards, "Graphics").Detail);
            Assert.AreEqual("No risky tweaks, old firmware or tool pile-up found.", Card(cards, "Windows setup").Detail);
        }

        [TestMethod]
        public void OneGpuHiccupKeepsGraphicsGreen()
        {
            var cards = HealthSummary.Cards(new List<Finding> { F(1, "GPU", "The GPU driver reset once") });
            Assert.AreEqual(0, Card(cards, "Graphics").Level);
            Assert.AreEqual("The GPU driver reset once", Card(cards, "Graphics").Detail);
            Assert.AreEqual(2, Card(HealthSummary.Cards(new List<Finding> { F(2, "GPU") }), "Graphics").Level);
        }

        [TestMethod]
        public void WindowsSetupIsAtMostAmber()
        {
            var cards = HealthSummary.Cards(new List<Finding> { F(3, "Firmware", "BIOS from 2019") });
            Assert.AreEqual(2, Card(cards, "Windows setup").Level);
            Assert.AreEqual("BIOS from 2019", Card(cards, "Windows setup").Detail);
        }

        [TestMethod]
        public void StatusLineCountsProblemsAndWarnings()
        {
            var line = HealthSummary.StatusLine(new List<Finding> { F(3, "Crashes"), F(3, "Drives"), F(2, "GPU"), F(1, "Windows") }, new DateTime(2026, 12, 6, 9, 5, 0));
            Assert.AreEqual("Scan finished 09:05. 2 problem(s), 1 warning(s).", line);
        }

        [TestMethod]
        public void TimeRangesParseAndDefaultToAYear()
        {
            Assert.AreSame(TimeRange.Year, TimeRange.Default);
            Assert.AreSame(TimeRange.Week, TimeRange.Parse("7d"));
            Assert.AreSame(TimeRange.Everything, TimeRange.Parse(" ALL "));
            Assert.AreSame(TimeRange.Default, TimeRange.Parse(null));
            Assert.AreSame(TimeRange.Default, TimeRange.Parse("42d"));
            var now = new DateTime(2026, 12, 6, 12, 0, 0);
            Assert.AreEqual(now.AddHours(-24), TimeRange.Day.Cutoff(now));
            Assert.AreEqual(DateTime.MinValue, TimeRange.Everything.Cutoff(now));
            Assert.AreEqual(1, TimeRange.Day.Days);
            Assert.AreEqual(180, TimeRange.HalfYear.Days);
            Assert.AreEqual(365, TimeRange.Year.Days);
            Assert.IsTrue(TimeRange.Everything.Days >= 36500);
            CollectionAssert.AllItemsAreUnique(TimeRange.Presets.Select(p => p.Id).ToList());
        }

        [TestMethod]
        public void ThemeSettingParsesSafely()
        {
            Assert.AreEqual(ThemeChoice.Dark, AppSettings.ParseTheme("dark"));
            Assert.AreEqual(ThemeChoice.Light, AppSettings.ParseTheme("Light"));
            Assert.AreEqual(ThemeChoice.System, AppSettings.ParseTheme(null));
            Assert.AreEqual(ThemeChoice.System, AppSettings.ParseTheme("purple"));
            Assert.AreEqual(ThemeChoice.System, AppSettings.ParseTheme("7"));
        }

        [TestMethod]
        public void PageNumbersFrom1xOpenTheSameScreens()
        {
            Assert.AreEqual("overview", PageIds.Parse("0"));
            Assert.AreEqual("crashes", PageIds.Parse("1"));
            Assert.AreEqual("hardware/cpu", PageIds.Parse("2"));
            Assert.AreEqual("hardware/gpu", PageIds.Parse("3"));
            Assert.AreEqual("hardware/fans", PageIds.Parse("7"));
            Assert.AreEqual("tests/cpu", PageIds.Parse("8"));
            Assert.AreEqual("tests/drive", PageIds.Parse("10"));
            Assert.AreEqual("about", PageIds.Parse("11"));
            Assert.AreEqual("overview", PageIds.Parse("12"));
            Assert.AreEqual("overview", PageIds.Parse("-1"));
        }

        [TestMethod]
        public void PageNamesWork()
        {
            Assert.AreEqual("hardware/gpu", PageIds.Parse("hardware/gpu"));
            Assert.AreEqual("hardware/gpu", PageIds.Parse(@" Hardware\GPU "));
            Assert.AreEqual("hardware/cpu", PageIds.Parse("hardware"));
            Assert.AreEqual("tests/memory", PageIds.Parse("tests/memory/"));
            Assert.AreEqual("settings", PageIds.Parse("settings"));
            Assert.AreEqual("overview", PageIds.Parse(""));
            Assert.AreEqual("overview", PageIds.Parse(null));
            Assert.AreEqual("overview", PageIds.Parse("hardware/toaster"));
            Assert.AreEqual("hardware", PageIds.Section("hardware/gpu"));
            Assert.AreEqual("gpu", PageIds.Tab("hardware/gpu"));
            Assert.IsNull(PageIds.Tab("about"));
        }
    }
}
