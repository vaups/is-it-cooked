// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace IsItCooked
{
    /// <summary>"No GPU crashes since NVIDIA driver 621.47 (Dec 6)": a change after which crashes stopped, or started.</summary>
    public sealed class Insight
    {
        public string Text = "";
        /// <summary>The numbers behind it, for a tooltip and the report: "3 in the 16 days before."</summary>
        public string Detail = "";
        public SystemChange Change;
        /// <summary>True when crashes stopped after the change; false when they started.</summary>
        public bool Better;
        public Tone Tone { get { return Better ? Tone.Good : Tone.Warn; } }
    }

    /// <summary>Compares crashes before and after the GPU driver, BIOS and Windows version in use now. No I/O.</summary>
    public static class ChangeInsight
    {
        /// <summary>Events closer together than this are one crash (a blue screen writes several log entries and a dump).</summary>
        static readonly TimeSpan SameCrash = TimeSpan.FromMinutes(10);

        static readonly string[] GpuDriverFiles = { "nvlddmkm", "amdkmd", "atikm", "igdkmd", "dxgkrnl", "dxgmms" };

        public static bool IsGpuCrash(CrashEvent e)
        {
            return e.Category == "GPU" || (e.Category == "GPU live dump" && e.Severity >= 2);
        }

        public static bool IsCrash(CrashEvent e)
        {
            return e.Category == "BSOD" || e.Category == "Hardware" || (e.Category == "Shutdown" && e.Severity >= 2) || IsGpuCrash(e);
        }

        static bool IsGpuDump(DumpInfo d)
        {
            string m = d.FaultModule ?? "";
            return GpuDriverFiles.Any(p => m.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// The newest change in use now (GPU driver, BIOS, Windows upgrade) after which crashes clearly stopped or started, or
        /// null. <paramref name="oldestData"/> is the oldest log entry the scan saw: "none before" only counts if the logs go back that far.
        /// </summary>
        public static Insight Find(IEnumerable<CrashEvent> events, IEnumerable<DumpInfo> dumps, IEnumerable<SystemChange> changes, DateTime oldestData, DateTime now)
        {
            var ev = (events ?? Enumerable.Empty<CrashEvent>()).ToList();
            var dm = (dumps ?? Enumerable.Empty<DumpInfo>()).ToList();
            var candidates = (changes ?? Enumerable.Empty<SystemChange>())
                .Where(c => c.Current && c.Kind != ChangeKind.WindowsUpdate && c.Time <= now && c.Time > now.AddDays(-365))
                .OrderByDescending(c => c.Time);
            foreach (var c in candidates)
            {
                bool gpu = c.Kind == ChangeKind.GpuDriver;
                var times = ev.Where(e => gpu ? IsGpuCrash(e) : IsCrash(e)).Select(e => e.Time)
                    .Concat(dm.Where(d => !gpu || IsGpuDump(d)).Select(d => d.CrashTime ?? d.FileTime)).ToList();
                TimeSpan since = now - c.Time;
                TimeSpan window = TimeSpan.FromDays(Math.Max(7, Math.Min(60, Math.Ceiling(since.TotalDays))));
                int before = Crashes(times.Where(t => t >= c.Time - window && t < c.Time));
                int after = Crashes(times.Where(t => t >= c.Time && t <= now));
                string windowText = "the " + Dates.Count((int)window.TotalDays, "day") + " before";
                string firstSeen = c.Approximate ? " Date: when the app first saw it." : "";

                if (before > 0 && after == 0 && since.TotalDays >= 2)
                    return new Insight
                    {
                        Change = c, Better = true,
                        Text = "No " + (gpu ? "GPU crashes" : "crashes") + " since " + c.SinceText(now),
                        Detail = before + " in " + windowText + "." + firstSeen,
                    };
                if (after >= 2 && before == 0 && oldestData <= c.Time - window)
                    return new Insight
                    {
                        Change = c, Better = false,
                        Text = (gpu ? Dates.Count(after, "GPU crash", "GPU crashes") : Dates.Count(after, "crash", "crashes")) + " since " + c.SinceText(now) + ", none before",
                        Detail = "None in " + windowText + ". " +
                                 (gpu ? "The new driver may be the cause." : c.Kind == ChangeKind.Bios ? "The BIOS update may be the cause." : "The Windows upgrade may be the cause.") + firstSeen,
                    };
            }
            return null;
        }

        /// <summary>Counts crashes, treating entries within a few minutes of each other as one.</summary>
        static int Crashes(IEnumerable<DateTime> times)
        {
            int n = 0;
            DateTime last = DateTime.MinValue;
            foreach (var t in times.OrderBy(x => x))
            {
                if (n == 0 || t - last > SameCrash) n++;
                last = t;
            }
            return n;
        }
    }
}
