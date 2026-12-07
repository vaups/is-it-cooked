// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace IsItCooked
{
    /// <summary>
    /// Finds the games' crashes outside Windows' event log, as "App crash" events: Windows Error Reporting's reports
    /// (AppCrash_cs2.exe_* and AppHang_cs2.exe_* with a Report.wer), the dumps the game writes itself
    /// (game\bin\win64\cs2_&lt;date&gt;_&lt;time&gt;_&lt;n&gt;_&lt;reason&gt;.mdmp) and the dumps Steam writes for it
    /// (&lt;Steam&gt;\dumps\crash_cs2.exe_&lt;date&gt;_&lt;n&gt;.dmp). Games often catch their own crashes, so Windows may never
    /// log them. A crash seen in several places stays one event.
    /// Anti-cheat safety: only files on disk are read, after the game wrote them. The game's process is never touched,
    /// and no game or Steam file is changed.
    /// </summary>
    public static class GameCrashFiles
    {
        public static readonly string[] WerRoots = { @"C:\ProgramData\Microsoft\Windows\WER\ReportArchive", @"C:\ProgramData\Microsoft\Windows\WER\ReportQueue" };

        /// <summary>Adds every known game's crashes from <paramref name="since"/> on to <paramref name="events"/>. Never throws.</summary>
        public static void AddTo(List<CrashEvent> events, DateTime since)
        {
            string steam = null;
            try { steam = Steam.Root(); } catch { }
            foreach (var game in Games.All)
            {
                try
                {
                    var found = new List<CrashEvent>();
                    found.AddRange(Reports(game, WerRoots, since));
                    var install = game.Find();
                    if (install != null) found.AddRange(Dumps(game, Path.Combine(install.Folder, game.ExeFolder), game.ProcessName + "_*.mdmp", GameCrashes.GameDumpSource, since));
                    if (steam != null) found.AddRange(Dumps(game, Path.Combine(steam, "dumps"), "crash_" + game.ExeName + "_*.dmp", GameCrashes.SteamDumpSource, since));
                    MergeInto(events, found, game);
                }
                catch { }
            }
        }

        /// <summary>
        /// Adds each found crash unless the list has it already (see <see cref="GameCrashes.Same"/>); then the found file is
        /// noted on the event that has it, so the Crashes page still shows one row per crash.
        /// </summary>
        public static void MergeInto(List<CrashEvent> events, IEnumerable<CrashEvent> found, GameProfile game)
        {
            var known = events.Select(e => GameCrashes.FromEvent(e, game)).Where(c => c != null).ToList();
            foreach (var e in found.OrderBy(f => GameCrashes.OriginOf(f.Source)).ThenBy(f => f.Time))
            {
                var c = GameCrashes.FromEvent(e, game);
                if (c == null) continue;
                // A file already on the list is the same crash, whatever else matches.
                if (e.Files != null && e.Files.Count > 0 &&
                    events.Any(x => x.Files != null && e.Files.Any(f => x.Files.Contains(f, StringComparer.OrdinalIgnoreCase)))) continue;
                var same = known.Where(k => GameCrashes.Same(k, c)).OrderBy(k => (k.Time - c.Time).Duration()).FirstOrDefault();
                if (same == null) { events.Add(e); known.Add(c); continue; }
                GameCrashes.Absorb(same, c);
                var into = same.Event;
                if (into.Files == null) into.Files = new List<string>();
                foreach (var file in e.Files ?? new List<string>())
                {
                    if (into.Files.Contains(file, StringComparer.OrdinalIgnoreCase)) continue;
                    into.Files.Add(file);
                    into.Detail = (into.Detail ?? "").TrimEnd() + Environment.NewLine + "Also in: " + file;
                }
            }
        }

        /// <summary>The game's crash and freeze reports in Windows Error Reporting's folders. Unreadable ones are skipped.</summary>
        public static List<CrashEvent> Reports(GameProfile game, IEnumerable<string> roots, DateTime since)
        {
            var list = new List<CrashEvent>();
            // Windows shortens long exe names in the folder name, so the folder only narrows it down; Report.wer decides.
            string name = game.ExeName.Length > 16 ? game.ExeName.Substring(0, 16) : game.ExeName;
            foreach (var root in roots)
            {
                foreach (var kind in new[] { "AppCrash_", "AppHang_" })
                {
                    string[] dirs;
                    try { dirs = Directory.GetDirectories(root, kind + name + "*"); } catch { continue; }
                    foreach (var dir in dirs)
                    {
                        try
                        {
                            var e = FromReport(File.ReadAllLines(Path.Combine(dir, "Report.wer")), game, dir);
                            if (e != null && e.Time >= since) list.Add(e);
                        }
                        catch { }
                    }
                }
            }
            return list;
        }

        /// <summary>
        /// A Report.wer's lines as an event, or null when it isn't a crash or freeze of this game. The signature fields are
        /// found by name, since a crash (APPCRASH) and a buffer overrun (BEX64) put the exception code in different places.
        /// </summary>
        public static CrashEvent FromReport(IEnumerable<string> lines, GameProfile game, string folder)
        {
            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines ?? Enumerable.Empty<string>())
            {
                int i = line.IndexOf('=');
                if (i > 0) kv[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
            }
            string type = Get(kv, "EventType") ?? "";
            bool hang = type.StartsWith("AppHang", StringComparison.OrdinalIgnoreCase);
            bool crash = type.Equals("APPCRASH", StringComparison.OrdinalIgnoreCase) || type.StartsWith("BEX", StringComparison.OrdinalIgnoreCase);
            long stamp;
            if (!hang && !crash || !long.TryParse(Get(kv, "EventTime"), NumberStyles.Integer, CultureInfo.InvariantCulture, out stamp) || stamp <= 0) return null;

            var sig = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int n = 0; n < 16; n++)
            {
                string label = Get(kv, "Sig[" + n + "].Name"), value = Get(kv, "Sig[" + n + "].Value");
                if (label != null && value != null) sig[label] = value;
            }
            string app = Get(sig, "Application Name") ?? Get(kv, "Sig[0].Value") ?? Get(kv, "NsAppName");
            if (!string.Equals(app, game.ExeName, StringComparison.OrdinalIgnoreCase)) return null;
            uint code = 0;
            string hex = Get(sig, "Exception Code");
            if (hex != null) uint.TryParse(hex.Replace("0x", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code);

            return new CrashEvent
            {
                Time = DateTime.FromFileTime(stamp),
                Category = GameCrashes.AppCrash,
                Source = "WER " + type,
                Severity = 0,
                Summary = hang ? GameCrashes.HangSummary(game.ExeName) : GameCrashes.CrashSummary(game.ExeName, Get(sig, "Fault Module Name"), code),
                Detail = "Windows Error Reporting: " + folder,
                ReportId = Get(kv, "IntegratorReportIdentifier") ?? Get(kv, "ReportIdentifier"),
                Files = new List<string> { folder },
            };
        }

        /// <summary>The crash dumps in a folder that are this game's (by the program the dump itself names). Unreadable ones are skipped.</summary>
        public static List<CrashEvent> Dumps(GameProfile game, string folder, string pattern, string source, DateTime since)
        {
            var list = new List<CrashEvent>();
            string[] files;
            try { files = Directory.GetFiles(folder, pattern); } catch { return list; }
            foreach (var path in files)
            {
                try
                {
                    var written = File.GetLastWriteTime(path);
                    if (written < since) continue;   // older than the range: not worth opening
                    var e = FromDump(Minidump.Read(path), game, path, source, written);
                    if (e != null && e.Time >= since) list.Add(e);
                }
                catch { }
            }
            return list;
        }

        /// <summary>A crash dump as an event, or null when it isn't a dump of this game.</summary>
        public static CrashEvent FromDump(MinidumpInfo info, GameProfile game, string path, string source, DateTime written)
        {
            if (info == null || !string.Equals(info.MainModule, game.ExeName, StringComparison.OrdinalIgnoreCase)) return null;
            return new CrashEvent
            {
                Time = info.Time ?? written,
                Category = GameCrashes.AppCrash,
                Source = source,
                Severity = 0,
                Summary = GameCrashes.CrashSummary(game.ExeName, info.FaultModule, info.Code),
                Detail = (source == GameCrashes.SteamDumpSource ? "Crash dump written by Steam: " : "Crash dump written by the game: ") + path,
                Files = new List<string> { path },
            };
        }

        static string Get(Dictionary<string, string> d, string key)
        {
            string v;
            return d.TryGetValue(key, out v) && !string.IsNullOrWhiteSpace(v) ? v : null;
        }
    }
}
