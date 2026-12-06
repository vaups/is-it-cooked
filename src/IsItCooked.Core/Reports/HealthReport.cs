// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace IsItCooked
{
    /// <summary>What goes into "Save full report".</summary>
    public class ReportInput
    {
        public DateTime Created = DateTime.Now;
        public string Inventory = "";
        public IList<Finding> Findings = new List<Finding>();
        public IList<Reading> Readings = new List<Reading>();
        public IList<DumpInfo> Dumps = new List<DumpInfo>();
        public IList<CrashEvent> Events = new List<CrashEvent>();
        public IList<string> TestLogs = new List<string>();
    }

    /// <summary>The plain-text report people attach to a bug report or send to a friend who knows PCs.</summary>
    public static class HealthReport
    {
        public static string FileName(DateTime now) { return "IsItCooked-report-" + now.ToString("yyyyMMdd-HHmm") + ".txt"; }

        public static string Build(ReportInput r)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Is It Cooked? report " + r.Created).AppendLine().AppendLine(r.Inventory).AppendLine("FINDINGS");
            foreach (var f in r.Findings) sb.AppendLine("[" + f.Icon + "] " + f.Area + ": " + f.Title).AppendLine("    " + f.Detail);
            sb.AppendLine().AppendLine("SENSORS (current / min / max)");
            foreach (var s in r.Readings)
                sb.AppendLine(string.Format("{0,-8} {1,-30} {2,-34} {3,12} {4,12} {5,12}", s.Category, s.Device, s.Name, s.Fmt(s.Value), s.Fmt(s.Min), s.Fmt(s.Max)));
            sb.AppendLine().AppendLine("CRASH DUMPS");
            foreach (var d in r.Dumps) sb.AppendLine(DumpAnalyzer.Format(d));
            sb.AppendLine("EVENTS (excluding app crashes)");
            foreach (var e in r.Events.Where(x => x.Category != "App crash"))
                sb.AppendLine(e.Time.ToString("yyyy-MM-dd HH:mm:ss") + "  " + (e.Category ?? "").PadRight(14) + e.Summary);
            sb.AppendLine().AppendLine("TEST LOGS");
            foreach (var log in r.TestLogs) sb.AppendLine(log);
            return sb.ToString();
        }
    }
}
