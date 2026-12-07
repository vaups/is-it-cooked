// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace IsItCooked
{
    /// <summary>
    /// Works out a GPU check's result from its samples alone: which seconds count as game time, the stats and the verdicts
    /// (section 4 of the plan). No I/O, so old checks get the newest rules each time they're opened.
    /// All text uses the invariant culture: results read the same under any Windows language setting.
    /// </summary>
    public static class GpuCheck
    {
        /// <summary>A second counts as game time from this GPU load, so the desktop doesn't skew the result. To be tuned.</summary>
        public const double CountedLoad = 30;
        /// <summary>Under this much game time a check isn't saved: "Too short. Play for 5+ min."</summary>
        public const int MinCountedSeconds = 180;
        /// <summary>A check stops by itself after this long.</summary>
        public const int MaxSeconds = 3600;

        /// <summary>The second is game time. The one rule the recorder, the analysis and the charts share.</summary>
        public static bool IsCounted(GpuSample s)
        {
            return s != null && s.Load.HasValue && s.Load.Value >= CountedLoad;
        }

        public static GpuCheckResult Analyze(GpuCheckFile check)
        {
            return Analyze(check != null ? check.Info : null, check != null ? (IList<GpuSample>)check.Samples : null);
        }

        /// <summary>The counted seconds, stats and verdicts, worst first.</summary>
        public static GpuCheckResult Analyze(GpuCheckInfo info, IList<GpuSample> samples)
        {
            // Placeholder until 2.1A: counts the seconds and says Full speed.
            var list = (samples ?? new List<GpuSample>()).Where(s => s != null).ToList();
            var r = new GpuCheckResult { Info = info ?? new GpuCheckInfo(), Samples = list };
            r.Counted = list.Select(IsCounted).ToArray();
            r.CountedSeconds = r.Counted.Count(c => c);
            r.TooShort = r.CountedSeconds < MinCountedSeconds;
            r.Stats = new GpuCheckStats { Seconds = list.Count, CountedSeconds = r.CountedSeconds };
            if (!r.TooShort) r.Verdicts.Add(new GpuVerdict(GpuVerdictKind.FullSpeed, 0, "Full speed", ""));
            return r;
        }

        /// <summary>
        /// "21 min · GPU 96% · 2,610 of 2,640 MHz · 74 °C (hot spot 86 °C) · 310 of 320 W · VRAM 9.1 of 16 GB". Leaves out
        /// what wasn't read.
        /// </summary>
        public static string StatsLine(GpuCheckStats s)
        {
            return "";   // placeholder until 2.1A
        }
    }
}
