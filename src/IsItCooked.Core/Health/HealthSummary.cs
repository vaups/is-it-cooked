// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace IsItCooked
{
    /// <summary>One Overview card: what it covers, how bad it is, and one fact in big type.</summary>
    public class CardState
    {
        public string Title { get; }
        public int Level { get; }
        /// <summary>The fact: "1 blue screen", "None", "GPU 29°".</summary>
        public string Headline { get; }
        /// <summary>A smaller second fact ("2 hard resets", "CPU: turn on"), or "".</summary>
        public string Detail { get; }
        /// <summary>The page <see cref="Detail"/> opens when clicked ("hardware/cpu"), or null.</summary>
        public string Link { get; }
        public Tone Tone { get { return Levels.ToTone(Level); } }
        /// <summary>The status in a word, so it never rests on colour alone.</summary>
        public string Status { get { return Levels.Word(Level); } }

        public CardState(string title, int level, string headline, string detail = "", string link = null)
        {
            Title = title; Level = level; Headline = headline ?? ""; Detail = detail ?? ""; Link = link;
        }
    }

    /// <summary>Turns the findings of a scan into the Overview's verdict, "things to fix" and cards.</summary>
    public static class HealthSummary
    {
        public const string Stability = "Stability", Graphics = "Graphics", HardwareErrors = "Hardware errors", Drives = "Drives",
            Temperatures = "Temperatures", WindowsSetup = "Windows setup";

        /// <summary>The cards in the order the Overview shows them.</summary>
        public static readonly string[] CardTitles = { Stability, Graphics, HardwareErrors, Drives, Temperatures, WindowsSetup };

        /// <summary>Settings and tool pile-up are worth fixing, but they don't make the PC itself cooked.</summary>
        static readonly string[] SetupAreas = { "Windows", "Firmware", "Software" };
        /// <summary>Nor do a game's crashes: a game can crash on a healthy PC, and a GPU or hardware error behind them counts on its own.</summary>
        static readonly string[] NotThePc = SetupAreas.Concat(new[] { "Games" }).ToArray();

        public static int WorstLevel(IEnumerable<Finding> findings)
        {
            return findings.Where(f => Array.IndexOf(NotThePc, f.Area) < 0).Select(f => f.Level).DefaultIfEmpty(0).Max();
        }

        /// <summary>"Cooked", "Getting toasty" or "Not cooked".</summary>
        public static string Verdict(IEnumerable<Finding> findings) { return Levels.Verdict(WorstLevel(findings)); }

        /// <summary>What "What we found" lists: problems and warnings, worst first.</summary>
        public static List<Finding> ToFix(IEnumerable<Finding> findings)
        {
            return findings.Where(f => f.Level >= 2).OrderByDescending(f => f.Level).ToList();
        }

        /// <summary>"2 things to fix", or "" when there are none.</summary>
        public static string ToFixLine(IEnumerable<Finding> findings)
        {
            int n = ToFix(findings).Count;
            return n == 0 ? "" : Dates.Count(n, "thing") + " to fix";
        }

        /// <summary>"Scanned 18:16".</summary>
        public static string Scanned(DateTime finished) { return "Scanned " + finished.ToString("HH:mm"); }

        /// <summary>Every card except Temperatures, which comes from the live sensors (see <see cref="HardwareSnapshot.Temperatures"/>).</summary>
        public static List<CardState> Cards(IList<Finding> findings)
        {
            return new List<CardState>
            {
                Card(findings, Stability, new[] { "Crashes" }, "Stable", 3),
                Card(findings, Graphics, new[] { "GPU" }, "Stable", 3),
                Card(findings, HardwareErrors, new[] { "Hardware" }, "None", 3),
                Card(findings, Drives, new[] { "Drives" }, "Healthy", 3),
                Card(findings, WindowsSetup, SetupAreas, "Fine", 2),
            };
        }

        /// <summary>The worst problem or warning in the areas in big type, the next one under it; one word when there are none.</summary>
        static CardState Card(IList<Finding> findings, string title, string[] areas, string fine, int maxLevel)
        {
            var bad = ToFix(findings.Where(f => areas.Contains(f.Area)));
            if (bad.Count == 0) return new CardState(title, 0, fine);
            string next = bad.Count < 2 ? "" : bad[1].Title + (bad.Count > 2 ? ", +" + (bad.Count - 2) + " more" : "");
            return new CardState(title, Math.Min(bad[0].Level, maxLevel), bad[0].Title, next);
        }
    }
}
