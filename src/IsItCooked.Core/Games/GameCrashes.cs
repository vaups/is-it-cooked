// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace IsItCooked
{
    /// <summary>Where a game crash was seen. One crash can be in several places; it still counts once.</summary>
    public enum CrashOrigin { EventLog, ErrorReport, GameDump, SteamDump }

    /// <summary>One crash (or freeze) of a game, from Windows' log, an error report or a crash dump.</summary>
    public sealed class GameCrash
    {
        public DateTime Time;
        /// <summary>The game stopped responding and Windows closed it, rather than crashing.</summary>
        public bool Hang;
        /// <summary>The module it crashed in, as a file name ("nvwgf2umx.dll"), or null when unknown.</summary>
        public string Module;
        /// <summary>The exception code (0xC0000005 is an access violation), or 0 when unknown.</summary>
        public uint Code;
        /// <summary>Windows Error Reporting's id: the event and the report of one crash share it. Null when unknown.</summary>
        public string ReportId;
        /// <summary>Where this record came from (for a merged crash: the first of them).</summary>
        public CrashOrigin Origin;
        /// <summary>The error reports and crash dumps it is in.</summary>
        public List<string> Files = new List<string>();
        /// <summary>The event it was read from (its summary is the one-line description).</summary>
        public CrashEvent Event;

        readonly HashSet<CrashOrigin> origins = new HashSet<CrashOrigin>();
        /// <summary>Every place this crash was seen.</summary>
        public IReadOnlyCollection<CrashOrigin> Origins { get { if (origins.Count == 0) origins.Add(Origin); return origins; } }
        internal void Saw(CrashOrigin o) { if (origins.Count == 0) origins.Add(Origin); origins.Add(o); }

        public bool FromDump { get { return Origins.Contains(CrashOrigin.GameDump) || Origins.Contains(CrashOrigin.SteamDump); } }
    }

    /// <summary>
    /// A game's own crashes: read from the events <see cref="EventScanner"/> found (Windows' log, error reports and the game's
    /// crash dumps all arrive as "App crash" events), with one crash counted once however many places it shows up in. No I/O.
    /// </summary>
    public static class GameCrashes
    {
        /// <summary>The category <see cref="EventScanner"/> gives every program crash and freeze.</summary>
        public const string AppCrash = "App crash";
        /// <summary>The <see cref="CrashEvent.Source"/> of crash dumps the game and Steam write.</summary>
        public const string GameDumpSource = "Game dump", SteamDumpSource = "Steam dump";
        /// <summary>Records of one crash are at most this far apart (a dump is written a moment before Windows logs the crash).</summary>
        public static readonly TimeSpan SameCrash = TimeSpan.FromMinutes(2);

        static readonly Regex Crashed = new Regex(@"^(?<app>.+?) crashed in (?<module>.*) \(0x(?<code>[0-9A-Fa-f]*)\)\s*$", RegexOptions.CultureInvariant);
        static readonly Regex Hung = new Regex(@"^(?<app>.+?) stopped responding", RegexOptions.CultureInvariant);

        /// <summary>"cs2.exe crashed in client.dll (0xc0000005)": the same words Windows' "Application Error" events get.</summary>
        public static string CrashSummary(string exe, string module, uint code)
        {
            return exe + " crashed in " + (string.IsNullOrEmpty(module) ? "?" : module) + " (0x" + code.ToString("x8", CultureInfo.InvariantCulture) + ")";
        }

        /// <summary>"cs2.exe stopped responding".</summary>
        public static string HangSummary(string exe) { return exe + " stopped responding"; }

        /// <summary>The crash this event records, if it is a crash or freeze of <paramref name="game"/>; otherwise null.</summary>
        public static GameCrash FromEvent(CrashEvent e, GameProfile game)
        {
            if (e == null || game == null || e.Category != AppCrash) return null;
            string s = e.Summary ?? "";
            var m = Crashed.Match(s);
            bool hang = false;
            if (!m.Success) { m = Hung.Match(s); hang = m.Success; if (!hang) return null; }
            if (!string.Equals(m.Groups["app"].Value.Trim(), game.ExeName, StringComparison.OrdinalIgnoreCase)) return null;
            var c = new GameCrash { Time = e.Time, Hang = hang, ReportId = CleanId(e.ReportId), Origin = OriginOf(e.Source), Event = e };
            if (!hang)
            {
                c.Module = CleanModule(m.Groups["module"].Value);
                uint code;
                if (uint.TryParse(m.Groups["code"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) c.Code = code;
            }
            if (e.Files != null) c.Files.AddRange(e.Files.Where(f => !string.IsNullOrEmpty(f)));
            return c;
        }

        public static CrashOrigin OriginOf(string source)
        {
            if (source == GameDumpSource) return CrashOrigin.GameDump;
            if (source == SteamDumpSource) return CrashOrigin.SteamDump;
            if ((source ?? "").StartsWith("WER ", StringComparison.Ordinal)) return CrashOrigin.ErrorReport;
            return CrashOrigin.EventLog;
        }

        /// <summary>
        /// Whether two records are the same crash: the same Windows report id; otherwise from different places, close in
        /// time, both crashes or both freezes, and (unless one is a dump, which names the module the error started in) not
        /// naming different modules. Two records from one place are two crashes: each place records a crash once.
        /// </summary>
        public static bool Same(GameCrash a, GameCrash b)
        {
            if (a == null || b == null || a.Hang != b.Hang) return false;
            if (a.ReportId != null && b.ReportId != null && string.Equals(a.ReportId, b.ReportId, StringComparison.OrdinalIgnoreCase)) return true;
            if (a.Origins.Intersect(b.Origins).Any()) return false;
            if ((a.Time - b.Time).Duration() > SameCrash) return false;
            if (a.FromDump || b.FromDump) return true;
            return a.Module == null || b.Module == null || string.Equals(a.Module, b.Module, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Adds what <paramref name="other"/> knows (its files, and the module and code when <paramref name="crash"/> lacks them).</summary>
        public static void Absorb(GameCrash crash, GameCrash other)
        {
            foreach (var o in other.Origins) crash.Saw(o);
            foreach (var f in other.Files) if (!crash.Files.Contains(f, StringComparer.OrdinalIgnoreCase)) crash.Files.Add(f);
            if (crash.Module == null) crash.Module = other.Module;
            if (crash.Code == 0) crash.Code = other.Code;
            if (crash.ReportId == null) crash.ReportId = other.ReportId;
        }

        /// <summary>Each crash once, newest first. Windows' log goes first, so a crash keeps the event the Crashes page shows.</summary>
        public static List<GameCrash> Merge(IEnumerable<GameCrash> records)
        {
            var merged = new List<GameCrash>();
            foreach (var r in (records ?? Enumerable.Empty<GameCrash>()).Where(r => r != null).OrderBy(r => r.Origin).ThenBy(r => r.Time))
            {
                var same = merged.Where(m => Same(m, r)).OrderBy(m => (m.Time - r.Time).Duration()).FirstOrDefault();
                if (same != null) { Absorb(same, r); continue; }
                var copy = new GameCrash { Time = r.Time, Hang = r.Hang, Module = r.Module, Code = r.Code, ReportId = r.ReportId, Origin = r.Origin, Event = r.Event };
                copy.Files.AddRange(r.Files);
                foreach (var o in r.Origins) copy.Saw(o);
                merged.Add(copy);
            }
            return merged.OrderByDescending(c => c.Time).ToList();
        }

        /// <summary>The game's crashes from <paramref name="since"/> on, each once, newest first.</summary>
        public static List<GameCrash> Find(IEnumerable<CrashEvent> events, GameProfile game, DateTime since)
        {
            return Merge((events ?? Enumerable.Empty<CrashEvent>()).Select(e => FromEvent(e, game))).Where(c => c.Time >= since).ToList();
        }

        static string CleanModule(string m)
        {
            m = (m ?? "").Trim();
            return m.Length == 0 || m == "?" || m.Equals("unknown", StringComparison.OrdinalIgnoreCase) ? null : m;
        }

        static string CleanId(string id)
        {
            Guid g;
            return Guid.TryParse((id ?? "").Trim(), out g) && g != Guid.Empty ? g.ToString("D") : null;
        }

        // ---- likely causes ----

        /// <summary>GPU errors and hardware (WHEA) errors this close to a crash are counted as part of it.</summary>
        public static readonly TimeSpan Near = TimeSpan.FromMinutes(5);

        /// <summary>A blue screen or hard reset this close to a game crash puts the PC first.</summary>
        public static readonly TimeSpan SameDay = TimeSpan.FromHours(24);

        /// <summary>A blue screen, or a restart Windows didn't plan (Kernel-Power 41).</summary>
        static bool PcCrash(CrashEvent e)
        {
            return e.Category == "BSOD" || (e.Category == "Shutdown" && e.Source == "Microsoft-Windows-Kernel-Power");
        }

        /// <summary>The start of the file names of each maker's user-mode graphics driver (the part a game loads).</summary>
        static readonly KeyValuePair<string, string[]>[] GpuDriverDlls =
        {
            new KeyValuePair<string, string[]>("NVIDIA", new[] { "nvwgf2um", "nvldumd", "nvgpucomp", "nvoglv", "nvd3dum", "nvapi" }),
            new KeyValuePair<string, string[]>("AMD", new[] { "amdxx", "atidxx", "amdxc", "amdvlk", "atio6axx", "atiumd" }),
            new KeyValuePair<string, string[]>("Intel", new[] { "igd", "igc64", "igvk" }),
        };

        /// <summary>The overlays that hook into games, by the DLL they put in the game.</summary>
        static readonly OverlayHook[] Overlays =
        {
            new OverlayHook("gameoverlayrenderer64.dll", "Steam overlay", "Steam"),
            new OverlayHook("discordhook64.dll", "Discord overlay", "Discord"),
            new OverlayHook("rtsshooks64.dll", "RivaTuner overlay", "RivaTuner"),
            new OverlayHook("graphics-hook64.dll", "OBS game capture", "OBS"),
            new OverlayHook("nvspcap64.dll", "NVIDIA overlay", "the NVIDIA app"),
        };

        /// <summary>DXGI_ERROR_DEVICE_REMOVED, _HUNG, _RESET and _DRIVER_INTERNAL_ERROR: the game lost the GPU.</summary>
        static readonly uint[] GpuLost = { 0x887A0005, 0x887A0006, 0x887A0007, 0x887A0020 };
        /// <summary>STATUS_NO_MEMORY, STATUS_COMMITMENT_LIMIT and E_OUTOFMEMORY.</summary>
        static readonly uint[] NoMemory = { 0xC0000017, 0xC000012D, 0x8007000E };
        /// <summary>Access violation, illegal and privileged instruction, heap corruption: what flipped bits in RAM look like.</summary>
        static readonly uint[] BadMemory = { 0xC0000005, 0xC000001D, 0xC0000096, 0xC0000374 };

        /// <summary>"NVIDIA", "AMD" or "Intel" when the module is part of that maker's graphics driver; otherwise null.</summary>
        public static string GpuDriverMaker(string module)
        {
            if (string.IsNullOrEmpty(module)) return null;
            foreach (var maker in GpuDriverDlls)
                if (maker.Value.Any(p => module.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return maker.Key;
            return null;
        }

        /// <summary>The overlay this module belongs to, or null.</summary>
        public static OverlayHook Overlay(string module)
        {
            return string.IsNullOrEmpty(module) ? null : Overlays.FirstOrDefault(o => o.Dll.Equals(module, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// The likely cause of one crash, in this order: a crash inside the GPU driver or the game losing the GPU; out of
        /// memory; a GPU error or a hardware (WHEA) error at the same time; an access violation after the memory test found
        /// errors; a crash inside an overlay; a blue screen or hard reset the same day; otherwise unknown.
        /// </summary>
        public static CrashDiagnosis Diagnose(GameCrash c, IEnumerable<CrashEvent> events, bool memoryTestFailed)
        {
            string maker = GpuDriverMaker(c.Module);
            if (maker != null)
                return new CrashDiagnosis(GameCrashCause.GpuDriver, "GPU driver", "Crashed in the " + maker + " driver (" + c.Module + ").") { GpuMaker = maker };
            if (GpuLost.Contains(c.Code)) return new CrashDiagnosis(GameCrashCause.GpuDriver, "GPU driver", "The game lost the GPU: the driver reset it.");
            if (NoMemory.Contains(c.Code)) return new CrashDiagnosis(GameCrashCause.OutOfMemory, "Out of memory", "Windows ran out of memory for the game.");

            var all = (events ?? Enumerable.Empty<CrashEvent>()).Where(e => e != null).ToList();
            var near = all.Where(e => (e.Time - c.Time).Duration() <= Near).ToList();
            if (near.Any(e => e.Category == "GPU" || e.Category == "GPU live dump"))
                return new CrashDiagnosis(GameCrashCause.GpuDriver, "GPU driver", "A GPU error at the same time.");
            if (near.Any(e => e.Category == "Hardware"))
                return new CrashDiagnosis(GameCrashCause.UnstableRam, "Unstable RAM", "A hardware error (WHEA) at the same time.");
            if (memoryTestFailed && !c.Hang && BadMemory.Contains(c.Code))
                return new CrashDiagnosis(GameCrashCause.UnstableRam, "Unstable RAM", "The memory test found errors.");

            var overlay = Overlay(c.Module);
            if (overlay != null)
                return new CrashDiagnosis(GameCrashCause.Overlay, overlay.Name, "Crashed in the " + overlay.Name + " (" + c.Module + ").") { Overlay = overlay };
            // A PC that blue-screens or resets the same day: the game is a victim, not the cause.
            if (all.Any(e => PcCrash(e) && (e.Time - c.Time).Duration() <= SameDay))
                return new CrashDiagnosis(GameCrashCause.PcCrashes, "PC crashes", "The PC crashed the same day.");
            return new CrashDiagnosis(GameCrashCause.Unknown, "Unknown cause",
                c.Hang ? "Stopped responding." : c.Module != null ? "Crashed in " + c.Module + " (" + LinkTable.Hex(c.Code) + ")." : "No details.");
        }

        /// <summary>
        /// One finding per likely cause, the commonest first, with what to do and the buttons. The titles are the causes:
        /// the count and the crashes are on screen already.
        /// </summary>
        public static List<Finding> Findings(IList<GameCrash> crashes, IEnumerable<CrashEvent> events, GameProfile game, string gpuVendor, bool memoryTestFailed)
        {
            return Causes(crashes, events, memoryTestFailed).Select(g => CauseFinding(g, game, gpuVendor)).ToList();
        }

        /// <summary>The crashes grouped by likely cause: the commonest first, then the one easiest to act on, then the latest.</summary>
        static List<IGrouping<string, KeyValuePair<GameCrash, CrashDiagnosis>>> Causes(IList<GameCrash> crashes, IEnumerable<CrashEvent> events, bool memoryTestFailed)
        {
            var list = (events ?? Enumerable.Empty<CrashEvent>()).ToList();
            return (crashes ?? new List<GameCrash>())
                .Select(c => new KeyValuePair<GameCrash, CrashDiagnosis>(c, Diagnose(c, list, memoryTestFailed)))
                .GroupBy(x => x.Value.Label)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.First().Value.Cause).ThenByDescending(g => g.Max(x => x.Key.Time))
                .ToList();
        }

        static Finding CauseFinding(IGrouping<string, KeyValuePair<GameCrash, CrashDiagnosis>> g, GameProfile game, string gpuVendor)
        {
            var d = g.First().Value;
            var f = new Finding(d.Cause == GameCrashCause.UnstableRam ? 3 : 2, Area, d.Label,
                string.Join(" ", g.Select(x => x.Value.Detail).Distinct().ToArray()));
            return Advice.GameCrash(f, d, game.SteamAppId, gpuVendor);
        }

        /// <summary>The findings' area: the Overview's "What we found" and the report group them under it.</summary>
        public const string Area = "Games";

        /// <summary>"CS2": the short name people use (the profile's id when it has none).</summary>
        public static string ShortName(GameProfile game) { return game.ShortName ?? game.Id.ToUpperInvariant(); }

        /// <summary>The page with the game's crashes.</summary>
        public static string Page { get { return PageIds.Games + "/" + PageIds.GameTabs[0]; } }

        /// <summary>
        /// The Overview's line for the game's crashes in the range ("3 CS2 crashes"): a warning with the likeliest cause's steps,
        /// a button to the game's Crashes tab and the cause's buttons. Null when there are none.
        /// </summary>
        public static Finding Overview(GameProfile game, IList<GameCrash> crashes, IEnumerable<CrashEvent> events, string gpuVendor, DateTime now)
        {
            if (crashes == null || crashes.Count == 0) return null;
            var likeliest = Causes(crashes, events, false)[0];
            var top = CauseFinding(likeliest, game, gpuVendor);
            string name = ShortName(game);
            bool unknown = likeliest.First().Value.Cause == GameCrashCause.Unknown;
            var f = new Finding(2, Area, Dates.Count(crashes.Count, name + " crash", name + " crashes"),
                (unknown ? "Cause unknown." : "Likely cause: " + top.Title + ".") + " Last: " + Dates.Short(crashes.Max(c => c.Time), now) + ".");
            f.Steps.AddRange(top.Steps);
            f.Actions.Add(FindingAction.Page("Show crashes", Page));
            f.Actions.AddRange(top.Actions.Take(3));
            return f;
        }

        /// <summary>"3 crashes", or "None".</summary>
        public static string CountText(int count) { return count == 0 ? "None" : Dates.Count(count, "crash", "crashes"); }

        /// <summary>"Last: 2 days ago".</summary>
        public static string LastText(DateTime last, DateTime now) { return "Last: " + Dates.Span(now - last) + " ago"; }

        /// <summary>The crashes as short rows: when, and the likely cause.</summary>
        public static List<GameCrashRow> Rows(IList<GameCrash> crashes, IEnumerable<CrashEvent> events, bool memoryTestFailed, DateTime now)
        {
            var list = (events ?? Enumerable.Empty<CrashEvent>()).ToList();
            return (crashes ?? new List<GameCrash>()).Select(c => new GameCrashRow(c, Diagnose(c, list, memoryTestFailed), now)).ToList();
        }

        /// <summary>The report's lines for each game: the count, then each crash with its likely cause, summary and files.</summary>
        public static IEnumerable<string> ReportLines(IEnumerable<CrashEvent> events, DateTime since)
        {
            var list = (events ?? Enumerable.Empty<CrashEvent>()).ToList();
            foreach (var game in Games.All)
            {
                var crashes = Find(list, game, since);
                yield return game.Name + ": " + (crashes.Count == 0 ? "no crashes" : Dates.Count(crashes.Count, "crash", "crashes"));
                foreach (var c in crashes)
                {
                    var d = Diagnose(c, list, false);
                    yield return "  " + c.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "  " + (c.Hang ? "Froze. " : "") + d.Label + ": " + d.Detail;
                    if (c.Event != null && !string.IsNullOrEmpty(c.Event.Summary)) yield return "      " + c.Event.Summary;
                    foreach (var f in c.Files) yield return "      " + f;
                }
            }
        }
    }

    public enum GameCrashCause { GpuDriver, UnstableRam, OutOfMemory, Overlay, PcCrashes, Unknown }

    /// <summary>The likely cause of a game crash, and why.</summary>
    public sealed class CrashDiagnosis
    {
        public CrashDiagnosis(GameCrashCause cause, string label, string detail) { Cause = cause; Label = label; Detail = detail; }

        public GameCrashCause Cause { get; }
        /// <summary>A few words: "GPU driver", "Steam overlay", "Unstable RAM".</summary>
        public string Label { get; }
        /// <summary>One plain sentence on why: "Crashed in the NVIDIA driver (nvwgf2umx.dll)."</summary>
        public string Detail { get; }
        /// <summary>Whose driver it crashed in ("NVIDIA"), when it did.</summary>
        public string GpuMaker { get; set; }
        /// <summary>The overlay it crashed in, when it did.</summary>
        public OverlayHook Overlay { get; set; }
    }

    /// <summary>An overlay that hooks into games: its DLL, its name and the app it comes with.</summary>
    public sealed class OverlayHook
    {
        public OverlayHook(string dll, string name, string app) { Dll = dll; Name = name; App = app; }
        public string Dll { get; }
        /// <summary>"Steam overlay".</summary>
        public string Name { get; }
        /// <summary>"Steam", "the NVIDIA app".</summary>
        public string App { get; }
    }

    /// <summary>A crash as the Games page lists it: "Dec 5, 21:14", "GPU driver".</summary>
    public sealed class GameCrashRow
    {
        public GameCrashRow(GameCrash c, CrashDiagnosis d, DateTime now)
        {
            Crash = c;
            Cause = (c.Hang ? "Froze: " : "") + d.Label;
            When = Dates.Short(c.Time, now) + ", " + c.Time.ToString("HH:mm", CultureInfo.InvariantCulture);
            var lines = new List<string>();
            if (c.Event != null && !string.IsNullOrEmpty(c.Event.Summary)) lines.Add(c.Event.Summary);
            lines.Add(d.Detail);
            lines.AddRange(c.Files);
            Detail = string.Join(Environment.NewLine, lines.ToArray());
        }

        public GameCrash Crash { get; }
        public string When { get; }
        public string Cause { get; }
        /// <summary>What it crashed in, why the cause, and its dumps and reports: shown on click.</summary>
        public string Detail { get; }
        public Tone Tone { get { return Tone.Warn; } }

        /// <summary>What a screen reader says for the row.</summary>
        public override string ToString() { return When + ": " + Cause; }
    }
}
