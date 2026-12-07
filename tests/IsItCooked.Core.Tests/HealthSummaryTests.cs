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
            Assert.AreEqual("Not cooked", HealthSummary.Verdict(new[] { F(3, "Windows"), F(3, "Firmware"), F(2, "Software"), F(1, "Crashes") }));
            Assert.AreEqual("Getting toasty", HealthSummary.Verdict(new[] { F(2, "Drives"), F(3, "Windows") }));
            Assert.AreEqual("Cooked", HealthSummary.Verdict(new[] { F(0, "Crashes"), F(3, "Hardware") }));
            Assert.AreEqual("Not cooked", HealthSummary.Verdict(new Finding[0]));
            // A game's crashes are listed to fix, but the verdict is about the PC.
            Assert.AreEqual("Not cooked", HealthSummary.Verdict(new[] { F(2, "Games"), F(0, "GPU") }));
            Assert.AreEqual(1, HealthSummary.ToFix(new[] { F(2, "Games") }).Count);
        }

        [TestMethod]
        public void CardsShowTheWorstFindingAsTheirFact()
        {
            var cards = HealthSummary.Cards(new List<Finding> { F(0, "Crashes", "No blue screens"), F(2, "Crashes", "1 hard reset"), F(3, "Crashes", "3 blue screens"),
                F(2, "Drives", "C: 95% full"), F(0, "Hardware") });
            CollectionAssert.AreEqual(new[] { "Stability", "Graphics", "Hardware errors", "Drives", "Windows setup" }, cards.Select(c => c.Title).ToArray());
            Assert.AreEqual(3, Card(cards, "Stability").Level);
            Assert.AreEqual("3 blue screens", Card(cards, "Stability").Headline);
            Assert.AreEqual("1 hard reset", Card(cards, "Stability").Detail);
            Assert.AreEqual("Problem", Card(cards, "Stability").Status);
            Assert.AreEqual("None", Card(cards, "Hardware errors").Headline);
            Assert.AreEqual("", Card(cards, "Hardware errors").Detail);
            Assert.AreEqual(Tone.Warn, Card(cards, "Drives").Tone);
            Assert.AreEqual("Stable", Card(cards, "Graphics").Headline);
            Assert.AreEqual("Fine", Card(cards, "Windows setup").Headline);
        }

        [TestMethod]
        public void MoreThanTwoFindingsAreCounted()
        {
            var cards = HealthSummary.Cards(new List<Finding> { F(2, "Drives", "C: 95% full"), F(3, "Drives", "D: failing"), F(2, "Drives", "E: hot (61 °C)"), F(2, "Drives", "F: apps can't write") });
            Assert.AreEqual("D: failing", Card(cards, "Drives").Headline);
            Assert.AreEqual("C: 95% full, +2 more", Card(cards, "Drives").Detail);
        }

        [TestMethod]
        public void OneGpuHiccupKeepsGraphicsGreen()
        {
            var cards = HealthSummary.Cards(new List<Finding> { F(1, "GPU", "1 GPU crash") });
            Assert.AreEqual(0, Card(cards, "Graphics").Level);
            Assert.AreEqual("Stable", Card(cards, "Graphics").Headline);
            Assert.AreEqual(2, Card(HealthSummary.Cards(new List<Finding> { F(2, "GPU") }), "Graphics").Level);
        }

        [TestMethod]
        public void WindowsSetupIsAtMostAmber()
        {
            var cards = HealthSummary.Cards(new List<Finding> { F(3, "Firmware", "Old BIOS (Mar 4, 2019)") });
            Assert.AreEqual(2, Card(cards, "Windows setup").Level);
            Assert.AreEqual("Old BIOS (Mar 4, 2019)", Card(cards, "Windows setup").Headline);
        }

        [TestMethod]
        public void TheHeaderCountsWhatToFix()
        {
            var findings = new List<Finding> { F(3, "Crashes"), F(1, "Windows"), F(3, "Drives"), F(2, "GPU"), F(0, "Hardware") };
            Assert.AreEqual("3 things to fix", HealthSummary.ToFixLine(findings));
            CollectionAssert.AreEqual(new[] { 3, 3, 2 }, HealthSummary.ToFix(findings).Select(f => f.Level).ToArray());
            Assert.AreEqual("1 thing to fix", HealthSummary.ToFixLine(new List<Finding> { F(2, "GPU") }));
            Assert.AreEqual("", HealthSummary.ToFixLine(new List<Finding> { F(1, "GPU"), F(0, "Drives") }));
            Assert.AreEqual("Scanned 09:05", HealthSummary.Scanned(new DateTime(2026, 12, 6, 9, 5, 0)));
        }

        [TestMethod]
        public void TimeRangesParseAndDefaultTo180Days()
        {
            Assert.AreSame(TimeRange.HalfYear, TimeRange.Default);
            Assert.AreSame(TimeRange.Week, TimeRange.Parse("7d"));
            Assert.AreSame(TimeRange.Everything, TimeRange.Parse(" ALL "));
            Assert.AreSame(TimeRange.Default, TimeRange.Parse(null));
            Assert.AreSame(TimeRange.Default, TimeRange.Parse("42d"));
            var now = new DateTime(2026, 12, 6, 12, 0, 0);
            Assert.AreEqual(now.AddHours(-24), TimeRange.Day.Cutoff(now));
            Assert.AreEqual(DateTime.MinValue, TimeRange.Everything.Cutoff(now));
            Assert.AreEqual(now.AddDays(-180), TimeRange.HalfYear.Cutoff(now));
            CollectionAssert.AreEqual(new[] { "24h", "7d", "30d", "90d", "180d", "all" }, TimeRange.Presets.Select(p => p.Id).ToArray());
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
