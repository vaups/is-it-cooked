// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace IsItCooked
{
    /// <summary>One Overview card: what it covers, how bad it is, and one plain-English line.</summary>
    public class CardState
    {
        public string Title { get; }
        public int Level { get; }
        public string Headline { get; }
        public string Detail { get; }
        public Tone Tone { get { return Levels.ToTone(Level); } }

        public CardState(string title, int level, string detail)
        {
            Title = title; Level = level; Headline = Levels.Verdict(level); Detail = detail ?? "";
        }
    }

    /// <summary>Turns the findings of a scan into the Overview's verdict, cards and status line.</summary>
    public static class HealthSummary
    {
        public const string Stability = "Stability", Graphics = "Graphics", HardwareErrors = "Hardware errors", Drives = "Drives",
            Temperatures = "Temperatures", WindowsSetup = "Windows setup";

        /// <summary>The cards in the order the Overview shows them.</summary>
        public static readonly string[] CardTitles = { Stability, Graphics, HardwareErrors, Drives, Temperatures, WindowsSetup };

        /// <summary>Settings and tool pile-up are worth fixing, but they don't make the PC itself cooked.</summary>
        static readonly string[] SetupAreas = { "Windows", "Firmware", "Software" };

        public static int WorstLevel(IEnumerable<Finding> findings)
        {
            return findings.Where(f => Array.IndexOf(SetupAreas, f.Area) < 0).Select(f => f.Level).DefaultIfEmpty(0).Max();
        }

        public static string VerdictTitle(IEnumerable<Finding> findings)
        {
            int worst = WorstLevel(findings);
            return worst >= 3 ? "Verdict: cooked (but fixable)" : worst == 2 ? "Verdict: getting toasty" : "Verdict: not cooked";
        }

        public static string StatusLine(IList<Finding> findings, DateTime finished)
        {
            return string.Format("Scan finished {0:HH:mm}. {1} problem(s), {2} warning(s).", finished,
                findings.Count(f => f.Level == 3), findings.Count(f => f.Level == 2));
        }

        /// <summary>
        /// Every card except Temperatures, which comes from the live sensors (see <see cref="HardwareSnapshot.Temperatures"/>).
        /// <paramref name="rangePhrase"/> ("in the last 30 days") ends the "nothing found" lines; null leaves it out.
        /// </summary>
        public static List<CardState> Cards(IList<Finding> findings, string rangePhrase = null)
        {
            Func<string[], Finding> worst = areas => findings.Where(f => areas.Contains(f.Area)).OrderByDescending(f => f.Level).FirstOrDefault();
            var cards = new List<CardState>();

            var st = worst(new[] { "Crashes" });
            cards.Add(new CardState(Stability, st == null ? 0 : st.Level, st == null ? "No blue screens or hard resets" + (rangePhrase == null ? " recorded" : " " + rangePhrase) + "." : st.Title));

            // One GPU hiccup is normal; only repeated problems colour the card.
            var gp = worst(new[] { "GPU" });
            cards.Add(new CardState(Graphics, gp == null || gp.Level < 2 ? 0 : gp.Level, gp == null ? "No GPU hangs or driver errors" + (rangePhrase == null ? " logged" : " " + rangePhrase) + "." : gp.Title));

            var hw = worst(new[] { "Hardware" });
            cards.Add(new CardState(HardwareErrors, hw == null ? 0 : hw.Level,
                hw == null ? "" : hw.Level == 0 ? "The CPU, memory controller and PCIe bus reported no errors." : hw.Title));

            var dr = worst(new[] { "Drives" });
            cards.Add(new CardState(Drives, dr == null ? 0 : dr.Level,
                dr == null ? "" : dr.Level == 0 ? "All drives report healthy with no errors." : dr.Title));

            var ws = worst(SetupAreas);
            cards.Add(new CardState(WindowsSetup, ws == null ? 0 : Math.Min(ws.Level, 2), ws == null ? "No risky tweaks, old firmware or tool pile-up found." : ws.Title));
            return cards;
        }
    }
}
