// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace IsItCooked
{
    /// <summary>
    /// Two GPU checks side by side: the change in each number, the verdicts that are new, gone, better or worse, the driver,
    /// BIOS and Windows changes in between (stated as facts, never as the cause), and a note when the card or game differs.
    /// </summary>
    public static class GpuCheckCompare
    {
        /// <summary>
        /// <paramref name="older"/> is the earlier check. <paramref name="changes"/> are the driver, BIOS and Windows changes
        /// the last scan found (the app's AppState.Changes); the caller passes them in, so this reads nothing.
        /// </summary>
        public static GpuCheckComparison Compare(GpuCheckResult older, GpuCheckResult newer, IEnumerable<SystemChange> changes)
        {
            return new GpuCheckComparison { Older = older, Newer = newer };   // placeholder until 2.1B
        }

        /// <summary>The check to compare <paramref name="check"/> with by default: the newest earlier check of the same game, or null.</summary>
        public static GpuCheckInfo Previous(GpuCheckInfo check, IEnumerable<GpuCheckInfo> all)
        {
            return null;   // placeholder until 2.1B
        }

        /// <summary>"Heat-limited 34% → 0% · Hot spot 104 → 88 °C": the biggest changes, for the "vs last check" line. Empty when nothing changed.</summary>
        public static string Line(GpuCheckComparison c)
        {
            return "";   // placeholder until 2.1B
        }
    }
}
