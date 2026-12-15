// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace IsItCooked
{
    public class CrashEvent
    {
        public DateTime Time;
        public string Category;   // BSOD, Shutdown, Hardware, GPU, GPU live dump, Disk, App crash, Info
        public string Source;
        public int Id;
        public int Severity;      // 2 = critical, 1 = warning, 0 = info
        public string Summary;
        public string Detail;
        /// <summary>App crashes: Windows Error Reporting's id, shared by the event and the report of one crash. Otherwise null.</summary>
        public string ReportId;
        /// <summary>App crashes of the games the app knows: the error reports and crash dumps it is in. Otherwise null.</summary>
        public List<string> Files;
    }

    public static class EventScanner
    {
        /// <summary>
        /// The oldest entry in Windows' System log after the last <see cref="Scan"/>: nothing older can be found. A Windows
        /// upgrade or a full log starts it again. Null when it couldn't be read.
        /// </summary>
        public static DateTime? LogStart { get; private set; }

        /// <summary>Crash-related events from the last <paramref name="days"/> days, or from everything Windows still has when it is 0 or less. Newest first.</summary>
        public static List<CrashEvent> Scan(int days)
        {
            LogStart = Oldest("System");
            var list = new List<CrashEvent>();
            // timediff is in milliseconds; with no limit the condition is left out.
            string recent = days > 0 ? "TimeCreated[timediff(@SystemTime) <= " + (long)days * 24 * 3600 * 1000 + "] and " : "";
            string sys = "*[System[" + recent + "(" +
                "(Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41) or (Provider[@Name='EventLog'] and EventID=6008) or " +
                "Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] or Provider[@Name='Microsoft-Windows-WHEA-Logger'] or " +
                "Provider[@Name='nvlddmkm'] or (Provider[@Name='Display'] and EventID=4101) or " +
                "((Provider[@Name='disk'] or Provider[@Name='Microsoft-Windows-Ntfs'] or Provider[@Name='stornvme'] or Provider[@Name='storahci'] or " +
                "Provider[@Name='Microsoft-Windows-StorPort'] or Provider[@Name='volmgr']) and (Level=1 or Level=2 or Level=3)))]]";
            Query("System", sys, list);
            // Program crashes, and freezes Windows ended (only the games' are kept: see Classify).
            string app = "*[System[" + recent + "((Provider[@Name='Application Error'] and EventID=1000) or (Provider[@Name='Application Hang'] and EventID=1002))]]";
            Query("Application", app, list);
            ScanWer(days, list);
            // The games' crashes that only an error report or a crash dump has.
            GameCrashFiles.AddTo(list, days > 0 ? DateTime.Now.AddDays(-days) : DateTime.MinValue);
            return list.OrderByDescending(e => e.Time).ToList();
        }

        /// <summary>
        /// Whether Windows wrote anything to its System or Application log between two times. A PC that lost power
        /// writes nothing until it starts again; one that runs usually does within the hour, but can be quiet for longer.
        /// A log that can't be read counts as nothing written.
        /// </summary>
        public static bool AnyBetween(DateTime from, DateTime to)
        {
            const string utc = "yyyy-MM-ddTHH:mm:ss.fffZ";
            var inv = CultureInfo.InvariantCulture;
            string xpath = "*[System[TimeCreated[@SystemTime>='" + from.ToUniversalTime().ToString(utc, inv) + "' and @SystemTime<='" +
                           to.ToUniversalTime().ToString(utc, inv) + "']]]";
            foreach (var log in new[] { "System", "Application" })
            {
                try
                {
                    using (var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, xpath)))
                    using (var r = reader.ReadEvent())
                        if (r != null) return true;
                }
                catch { }
            }
            return false;
        }

        /// <summary>When the log's first entry was written: logs are read oldest first, so one read is enough.</summary>
        static DateTime? Oldest(string log)
        {
            try
            {
                using (var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, "*")))
                using (var r = reader.ReadEvent())
                    return r != null ? r.TimeCreated : null;
            }
            catch { return null; }
        }

        static void Query(string log, string xpath, List<CrashEvent> list)
        {
            try
            {
                using (var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, xpath)))
                {
                    EventRecord r;
                    while ((r = reader.ReadEvent()) != null)
                    {
                        using (r)
                        {
                            var e = Classify(r);
                            if (e != null) list.Add(e);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                list.Add(new CrashEvent { Time = DateTime.Now, Category = "Info", Source = log, Summary = "Could not read " + log + " log: " + ex.Message });
            }
        }

        static Dictionary<string, string> Data(EventRecord r, out List<string> unnamed)
        {
            var d = new Dictionary<string, string>();
            unnamed = new List<string>();
            try
            {
                var x = new XmlDocument();
                x.LoadXml(r.ToXml());
                foreach (XmlNode n in x.GetElementsByTagName("Data"))
                {
                    var name = n.Attributes != null && n.Attributes["Name"] != null ? n.Attributes["Name"].Value : null;
                    if (string.IsNullOrEmpty(name)) unnamed.Add(n.InnerText); else d[name] = n.InnerText;
                }
            }
            catch { }
            return d;
        }

        static string Msg(EventRecord r)
        {
            try { return r.FormatDescription() ?? ""; } catch { return ""; }
        }

        static string FirstLine(string s)
        {
            s = (s ?? "").Trim();
            int i = s.IndexOfAny(new[] { '\r', '\n' });
            return i > 0 ? s.Substring(0, i) : s;
        }

        static CrashEvent Classify(EventRecord r)
        {
            var e = new CrashEvent();
            e.Time = r.TimeCreated ?? DateTime.MinValue;
            e.Source = r.ProviderName;
            e.Id = r.Id;
            List<string> raw;
            var d = Data(r, out raw);
            string msg = Msg(r);
            e.Detail = msg + Environment.NewLine + string.Join(Environment.NewLine, d.Select(kv => "  " + kv.Key + " = " + kv.Value).Concat(raw.Select(v => "  " + v)).ToArray());
            string p = r.ProviderName;
            if (p == "Microsoft-Windows-Kernel-Power")
            {
                uint bc = 0; string s;
                if (d.TryGetValue("BugcheckCode", out s)) uint.TryParse(s, out bc);
                string btn; d.TryGetValue("PowerButtonTimestamp", out btn);
                e.Category = "Shutdown"; e.Severity = 2;
                if (bc != 0) e.Summary = string.Format("Rebooted after a blue screen (0x{0:X} {1})", bc, BugChecks.Name(bc));
                else if (!string.IsNullOrEmpty(btn) && btn != "0") e.Summary = PowerWatch.ButtonSummary + " (system was likely frozen)";
                else e.Summary = "Lost power / hard reset with no crash dump (hang, power cut, PSU, or reset button)";
            }
            else if (p == "EventLog") { e.Category = "Shutdown"; e.Severity = 1; e.Summary = FirstLine(msg); }
            else if (p == "Microsoft-Windows-WER-SystemErrorReporting")
            {
                e.Category = "BSOD"; e.Severity = 2;
                var m = Regex.Match(msg, @"0x([0-9a-fA-F]{8})");
                if (r.Id == 1001 && m.Success)
                {
                    uint code = uint.Parse(m.Groups[1].Value, NumberStyles.HexNumber);
                    e.Summary = string.Format("Blue screen 0x{0:X} {1}", code, BugChecks.Name(code));
                }
                else e.Summary = FirstLine(msg);
            }
            else if (p == "Microsoft-Windows-WHEA-Logger")
            {
                e.Category = "Hardware"; e.Severity = (r.Level == 1 || r.Level == 2) ? 2 : 1;
                e.Summary = "WHEA hardware error: " + FirstLine(msg);
            }
            else if (p == "nvlddmkm")
            {
                e.Category = "GPU"; e.Severity = 2;
                string payload = string.Join(" | ", raw.Where(v => !string.IsNullOrEmpty(v)).ToArray());
                if (r.Id == 153) e.Summary = "NVIDIA driver: GPU error/reset (" + payload + ")";
                else if (r.Id == 14) e.Summary = "NVIDIA driver: GPU fault reported (" + payload + ")";
                else e.Summary = "NVIDIA driver event " + r.Id + " (" + payload + ")";
            }
            else if (p == "Display") { e.Category = "GPU"; e.Severity = 2; e.Summary = "Display driver stopped responding and recovered (TDR)"; }
            else if (p == "volmgr" && (r.Id == 161 || r.Id == 162 || r.Id == 46 || r.Id == 45))
            {
                e.Category = "Info"; e.Severity = r.Id == 162 ? 0 : 1;
                e.Summary = r.Id == 162 ? "Crash dump was written successfully" : "Crash dump problem: " + FirstLine(msg);
            }
            else if (p == "Application Error")
            {
                e.Category = "App crash"; e.Severity = 0;
                string app = raw.Count > 0 ? raw[0] : (d.ContainsKey("AppName") ? d["AppName"] : "?");
                string mod = raw.Count > 3 ? raw[3] : (d.ContainsKey("ModuleName") ? d["ModuleName"] : "?");
                string code = raw.Count > 6 ? raw[6] : (d.ContainsKey("ExceptionCode") ? d["ExceptionCode"] : "?");
                if (raw.Count == 0 && d.Count > 0) { d.TryGetValue("AppName", out app); d.TryGetValue("ModuleName", out mod); d.TryGetValue("ExceptionCode", out code); }
                e.Summary = app + " crashed in " + mod + " (0x" + (code ?? "").Replace("0x", "") + ")";
                // The same id as the crash's error report (Report.wer), so the two count once. Older Windows: the 13th value.
                string id;
                if (!d.TryGetValue("IntegratorReportId", out id) && raw.Count > 12) id = raw[12];
                e.ReportId = id;
            }
            else if (p == "Application Hang")
            {
                string app = d.ContainsKey("AppName") ? d["AppName"] : raw.Count > 0 ? raw[0] : null;
                // Every program's freezes would bury the crashes on the Crashes page; only the games' are useful.
                if (!Games.All.Any(g => string.Equals(g.ExeName, app, StringComparison.OrdinalIgnoreCase))) return null;
                e.Category = "App crash"; e.Severity = 0;
                e.Summary = GameCrashes.HangSummary(app);
                string id;
                if (!d.TryGetValue("ReportId", out id) && raw.Count > 6) id = raw[6];
                e.ReportId = id;
            }
            else { e.Category = "Disk"; e.Severity = r.Level <= 2 ? 2 : 1; e.Summary = FirstLine(msg); }
            return e;
        }

        /// <summary>Windows Error Reporting kernel reports hold the true time of live dumps (GPU hangs, black screens).</summary>
        static void ScanWer(int days, List<CrashEvent> list)
        {
            var seen = new HashSet<string>();
            DateTime cutoff = days > 0 ? DateTime.Now.AddDays(-days) : DateTime.MinValue;
            foreach (var root in new[] { @"C:\ProgramData\Microsoft\Windows\WER\ReportArchive", @"C:\ProgramData\Microsoft\Windows\WER\ReportQueue" })
            {
                string[] dirs;
                try { dirs = Directory.GetDirectories(root, "Kernel_*"); } catch { continue; }
                foreach (var dir in dirs)
                {
                    try
                    {
                        string f = Path.Combine(dir, "Report.wer");
                        if (!File.Exists(f)) continue;
                        var kv = new Dictionary<string, string>();
                        foreach (var line in File.ReadAllLines(f))
                        {
                            int i = line.IndexOf('=');
                            if (i > 0) kv[line.Substring(0, i)] = line.Substring(i + 1);
                        }
                        string et, type, code;
                        if (!kv.TryGetValue("EventTime", out et) || !kv.TryGetValue("EventType", out type)) continue;
                        DateTime t = DateTime.FromFileTime(long.Parse(et));
                        if (t < cutoff) continue;
                        kv.TryGetValue("Sig[0].Value", out code);
                        uint c = 0; uint.TryParse(code ?? "0", NumberStyles.HexNumber, null, out c);
                        string key = t.ToString("s") + code;
                        if (!seen.Add(key)) continue;
                        var ps = new List<string>();
                        for (int k = 1; k <= 4; k++) { string v; if (kv.TryGetValue("Sig[" + k + "].Value", out v)) ps.Add(v); }
                        bool bsod = type == "BlueScreen";
                        list.Add(new CrashEvent
                        {
                            Time = t, Source = "WER " + type, Id = (int)c,
                            Category = bsod ? "BSOD" : "GPU live dump",
                            Severity = bsod || BugChecks.IsGpuHang(c) ? 2 : 1,
                            Summary = (bsod ? "Blue screen" : "Live kernel event") + string.Format(" 0x{0:X} {1}", c, BugChecks.Name(c)),
                            Detail = (BugChecks.Hint(c) ?? "") + Environment.NewLine + "Parameters: " + string.Join(", ", ps.ToArray()) + Environment.NewLine + "Report: " + dir
                        });
                    }
                    catch { }
                }
            }
        }
    }
}
