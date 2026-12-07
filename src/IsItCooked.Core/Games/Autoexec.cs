// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IsItCooked
{
    public enum AutoexecKind { Number, Choice }

    public sealed class AutoexecChoice
    {
        public AutoexecChoice(string value, string label) { Value = value; Label = label; }
        /// <summary>What the file says, such as "2".</summary>
        public string Value { get; }
        public string Label { get; }
    }

    /// <summary>
    /// One setting the Autoexec form offers: a console variable, a short label, why a player would want it, and the values
    /// it takes. The form's empty value means "unchanged": the app writes no line for it, so the game keeps its own setting.
    /// </summary>
    public sealed class AutoexecSetting
    {
        public string Command;
        public string Label;
        /// <summary>Why a player would set it (the tooltip).</summary>
        public string Why;
        public AutoexecKind Kind;
        public double Min;
        public double Max;
        /// <summary>Limits where 0 means "no limit": 0 is allowed below <see cref="Min"/>.</summary>
        public bool ZeroAllowed;
        /// <summary>Decimals kept when writing; 0 for whole numbers (others are rejected, not rounded).</summary>
        public int Decimals;
        public IReadOnlyList<AutoexecChoice> Choices = new AutoexecChoice[0];

        /// <summary>The values allowed, as shown next to a rejected one: "0 or 30-1000", "0.01-3". Null for a choice.</summary>
        public string Range
        {
            get
            {
                if (Kind == AutoexecKind.Choice) return null;
                string range = Text(Min) + "-" + Text(Max);
                return ZeroAllowed ? "0 or " + range : range;
            }
        }

        /// <summary>
        /// The value as it is written to the file ("144", "1.05"), or null when <paramref name="text"/> isn't allowed. Quotes
        /// around it are fine, and so is a decimal comma. Blank text is not a value: the caller treats it as "unchanged".
        /// </summary>
        public string Normalize(string text)
        {
            if (text == null) return null;
            string t = text.Trim();
            if (t.Length >= 2 && t[0] == '"' && t[t.Length - 1] == '"') t = t.Substring(1, t.Length - 2).Trim();
            if (t.Length == 0) return null;
            if (Kind == AutoexecKind.Choice)
            {
                var exact = Choices.FirstOrDefault(c => c.Value == t);
                if (exact != null) return exact.Value;
                double n;
                if (!TryNumber(t, out n)) return null;
                var same = Choices.FirstOrDefault(c => double.Parse(c.Value, CultureInfo.InvariantCulture) == n);
                return same == null ? null : same.Value;
            }
            double v;
            if (!TryNumber(t, out v)) return null;
            if (Decimals == 0 && v != Math.Floor(v)) return null;
            v = Math.Round(v, Decimals, MidpointRounding.AwayFromZero);
            if (v == 0) v = 0;   // "-0" is 0
            bool inRange = v >= Min && v <= Max;
            if (!inRange && !(ZeroAllowed && v == 0)) return null;
            return Text(v);
        }

        string Text(double v)
        {
            return v.ToString(Decimals == 0 ? "0" : "0." + new string('#', Decimals), CultureInfo.InvariantCulture);
        }

        /// <summary>A plain number: digits, one decimal point or comma, an optional minus. No exponents, no thousands separators.</summary>
        static bool TryNumber(string t, out double v)
        {
            v = 0;
            if (t.IndexOf('.') < 0 && t.Count(ch => ch == ',') == 1) t = t.Replace(',', '.');
            if (!Regex.IsMatch(t, @"^[-+]?(\d+\.?\d*|\.\d+)$")) return false;
            return double.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v)
                   && !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }

    /// <summary>
    /// An autoexec.cfg split into lines, each kept with its own line ending, so the lines the app doesn't manage are written
    /// back exactly as they were and in the same order. A managed line is a simple <c>command value</c> line, with or without
    /// quotes and a trailing <c>// comment</c>; lines with several commands (<c>a 1; b 2</c>), binds and aliases are never changed.
    /// </summary>
    public sealed class AutoexecText
    {
        // command, whitespace, one value (quoted, or a run without spaces, quotes, ';' or "//"), then only whitespace or a comment.
        static readonly Regex Setting = new Regex(
            @"^(?<lead>\s*)(?<cmd>[A-Za-z_][A-Za-z0-9_]*)(?<sep>\s+)(?<val>""[^""]*""|(?:(?!//)[^\s;""])+)(?<rest>\s*(?://.*)?)$",
            RegexOptions.CultureInvariant);

        sealed class Line
        {
            public string Text;
            public string End;
        }

        readonly List<Line> lines = new List<Line>();
        readonly string newline;

        AutoexecText(string text)
        {
            text = text ?? "";
            int start = 0;
            while (start < text.Length)
            {
                int nl = text.IndexOf('\n', start);
                if (nl < 0) { lines.Add(new Line { Text = text.Substring(start), End = "" }); break; }
                int end = nl > start && text[nl - 1] == '\r' ? nl - 1 : nl;
                lines.Add(new Line { Text = text.Substring(start, end - start), End = text.Substring(end, nl + 1 - end) });
                start = nl + 1;
            }
            var first = lines.FirstOrDefault(l => l.End.Length > 0);
            newline = first != null ? first.End : "\r\n";
        }

        public static AutoexecText Parse(string text) { return new AutoexecText(text); }

        public override string ToString() { return string.Concat(lines.Select(l => l.Text + l.End)); }

        /// <summary>The value the file sets for <paramref name="command"/>, without quotes: the last line wins, as in the game. Null when it isn't set.</summary>
        public string Value(string command)
        {
            string found = null;
            foreach (var l in lines)
            {
                var m = Match(l, command);
                if (m != null) found = Unquote(m.Groups["val"].Value);
            }
            return found;
        }

        /// <summary>
        /// Sets each setting to its value (as <see cref="AutoexecSetting.Normalize"/> gives it), or removes its lines when the
        /// value is null. A value the file already has leaves its lines untouched; a changed one updates every line that sets
        /// it, keeping the quotes and the comment; a new one goes on a new line at the end. Returns how many lines changed.
        /// </summary>
        public int Apply(IEnumerable<KeyValuePair<AutoexecSetting, string>> values)
        {
            int changes = 0;
            foreach (var pair in values)
            {
                var setting = pair.Key;
                string value = pair.Value;
                var matches = lines.Select(l => new { Line = l, Match = Match(l, setting.Command) }).Where(x => x.Match != null).ToList();
                if (value == null)
                {
                    foreach (var x in matches) lines.Remove(x.Line);
                    changes += matches.Count;
                    continue;
                }
                if (matches.Count == 0)
                {
                    var last = lines.LastOrDefault();
                    if (last != null && last.End.Length == 0) last.End = newline;
                    lines.Add(new Line { Text = setting.Command + " " + value, End = newline });
                    changes++;
                    continue;
                }
                if (setting.Normalize(Unquote(matches.Last().Match.Groups["val"].Value)) == value) continue;
                foreach (var x in matches)
                {
                    var g = x.Match.Groups["val"];
                    if (Unquote(g.Value) == value) continue;
                    string token = g.Value.StartsWith("\"", StringComparison.Ordinal) ? "\"" + value + "\"" : value;
                    x.Line.Text = x.Line.Text.Substring(0, g.Index) + token + x.Line.Text.Substring(g.Index + g.Length);
                    changes++;
                }
            }
            return changes;
        }

        static Match Match(Line l, string command)
        {
            var m = Setting.Match(l.Text);
            return m.Success && string.Equals(m.Groups["cmd"].Value, command, StringComparison.OrdinalIgnoreCase) ? m : null;
        }

        static string Unquote(string v)
        {
            return v.Length >= 2 && v[0] == '"' && v[v.Length - 1] == '"' ? v.Substring(1, v.Length - 2) : v;
        }
    }

    /// <summary>What the form would write: the new file text and how many lines change.</summary>
    public sealed class AutoexecPlan
    {
        public string Text;
        public int Changes;
        /// <summary>Settings whose text isn't allowed. They are left as the file has them, and the plan must not be saved.</summary>
        public List<AutoexecSetting> Invalid = new List<AutoexecSetting>();
    }

    /// <summary>The current autoexec.cfg as read: its text (empty when there is none), or a short error.</summary>
    public sealed class AutoexecRead
    {
        public bool Exists;
        public string Text = "";
        public string Error;
        internal Encoding Encoding;
    }

    public sealed class AutoexecBackup
    {
        public string Name;
        public DateTime Time;
        /// <summary>1, or 2, 3... for later backups in the same second.</summary>
        public int Number;
    }

    /// <summary>The result of a save or restore: a short error, or null; and the backup made first, if there was a file to back up.</summary>
    public sealed class AutoexecResult
    {
        public string Error;
        public string Backup;
        public bool Ok { get { return Error == null; } }
    }

    /// <summary>
    /// Reads and writes the player's autoexec.cfg. The only game file the app changes, and only on the player's click: it is
    /// written in the game's config folder only, after a timestamped backup in the same folder (".bak", so the game never
    /// runs it). A restore backs up the current file first, so it can be undone too. Writes go to a temporary file in the
    /// folder that then replaces the old one, so a failure never leaves half a file. Nothing here touches the game's process.
    /// </summary>
    public static class Autoexec
    {
        public const string FileName = "autoexec.cfg";

        /// <summary>
        /// Steam launch option that runs the file at every start. CS2's engine runs "exec autoexec.cfg" by itself (the string is
        /// in engine2.dll; SteamTracking/GameTracking-CS2, game/bin/win64/engine2_strings.txt, checked 2026-12-06), but players
        /// report saved settings loading over it, so the launch option is offered as the sure way. The app never edits Steam's files.
        /// </summary>
        public const string LaunchOption = "+exec autoexec";

        /// <summary>A config file is a few KB; anything this big isn't one.</summary>
        const int MaxBytes = 1024 * 1024;

        static readonly Regex BackupPattern = new Regex(@"^autoexec\.cfg\.(?<time>\d{8}-\d{6})(?:-(?<n>\d+))?\.bak$",
                                                         RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Counter-Strike 2's form. Every command exists in CS2 today, needs no sv_cheats and is saved by the game (archive).
        /// Sources, checked 2026-12-06:
        /// - Valve Developer Community, "List of Counter-Strike 2 console commands and variables"
        ///   (https://developer.valvesoftware.com/wiki/List_of_Counter-Strike_2_console_commands_and_variables, build 9832).
        /// - The current build's convar list with ranges and flags: SteamTracking/GameTracking-CS2, DumpSource2/convars.txt
        ///   (build 2000944, Nov 17 2026; game version 1.42.0.1).
        /// The ranges are the game's own (min/max in convars.txt); the FPS limits have none, so 30-1000 keeps out typos.
        /// </summary>
        public static readonly IReadOnlyList<AutoexecSetting> Cs2 = new[]
        {
            // "Frame rate limiter. 0=no limit." Flags: archive, release.
            Number("fps_max", "FPS limit", "A limit keeps the PC cooler and quieter. 0 = no limit.", 30, 1000, 0, zero: true),
            // "Frame rate limiter while the game UI is displayed. 0=no limit." Flags: archive. The game's default is no limit.
            Number("fps_max_ui", "Menu FPS limit", "Menus run without a limit: a low one saves heat and fan noise. 0 = no limit.", 30, 1000, 0, zero: true),
            // "Show frame time (FPS) in the HUD. 0=never, 1=only if poor, 2=always". Flags: archive, release. Default 1.
            Choice("cl_hud_telemetry_frametime_show", "FPS counter", "Shows when the PC can't keep up.",
                   new AutoexecChoice("0", "Never"), new AutoexecChoice("1", "When low"), new AutoexecChoice("2", "Always")),
            // "Longest preferred ping to dedicated servers for games". Min 25, max 350, archive. Default 150.
            Number("mm_dedicated_search_maxping", "Max ping", "Matchmaking prefers servers under this ping: less lag.", 25, 350, 0),
            // "Mouse sensitivity." Min 0.0001, max 8, archive.
            Number("sensitivity", "Sensitivity", "Keeps your aim the same after a reset or on another PC.", 0.0001, 8, 6),
            // "Additional mouse sensitivity scale factor applied when FOV is zoomed in." Min 0.01, max 3, archive.
            Number("zoom_sensitivity_ratio", "Scope sensitivity", "Sensitivity when scoped, relative to the normal one.", 0.01, 3, 6),
            // "Sound volume". Min 0, max 1, archive.
            Number("volume", "Volume", "Master volume: 0 = mute, 1 = full.", 0, 1, 2),
        };

        static AutoexecSetting Number(string command, string label, string why, double min, double max, int decimals, bool zero = false)
        {
            return new AutoexecSetting { Command = command, Label = label, Why = why, Kind = AutoexecKind.Number, Min = min, Max = max, Decimals = decimals, ZeroAllowed = zero };
        }

        static AutoexecSetting Choice(string command, string label, string why, params AutoexecChoice[] choices)
        {
            return new AutoexecSetting { Command = command, Label = label, Why = why, Kind = AutoexecKind.Choice, Choices = choices };
        }

        public static string PathIn(string folder) { return Path.Combine(folder, FileName); }

        /// <summary>
        /// The new text for <paramref name="current"/> with the form's values: <paramref name="input"/> gives each setting's
        /// text, blank for "unchanged" (its lines are removed, so the game keeps its own setting).
        /// </summary>
        public static AutoexecPlan Plan(string current, IEnumerable<AutoexecSetting> settings, Func<AutoexecSetting, string> input)
        {
            var plan = new AutoexecPlan();
            var values = new List<KeyValuePair<AutoexecSetting, string>>();
            foreach (var s in settings)
            {
                string text = input(s);
                if (string.IsNullOrWhiteSpace(text)) { values.Add(new KeyValuePair<AutoexecSetting, string>(s, null)); continue; }
                string v = s.Normalize(text);
                if (v == null) plan.Invalid.Add(s);
                else values.Add(new KeyValuePair<AutoexecSetting, string>(s, v));
            }
            var file = AutoexecText.Parse(current);
            plan.Changes = file.Apply(values);
            plan.Text = file.ToString();
            return plan;
        }

        /// <summary>The file in <paramref name="folder"/>. No file is not an error: the text is empty.</summary>
        public static AutoexecRead Read(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return new AutoexecRead { Error = "Folder not found" };
            return ReadFile(PathIn(folder));
        }

        /// <summary>"autoexec.cfg.20261207-153000.bak"; the second one in the same second is "...-153000-2.bak".</summary>
        public static string BackupName(DateTime time, int number = 1)
        {
            return "autoexec.cfg." + time.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + (number > 1 ? "-" + number.ToString(CultureInfo.InvariantCulture) : "") + ".bak";
        }

        /// <summary>The name the next backup at <paramref name="time"/> gets: the first one not already taken.</summary>
        public static string NextBackupName(string folder, DateTime time)
        {
            for (int n = 1; ; n++)
            {
                string name = BackupName(time, n);
                if (!File.Exists(Path.Combine(folder, name))) return name;
            }
        }

        /// <summary>The backups in the folder, newest first. Only names the app makes count.</summary>
        public static List<AutoexecBackup> Backups(string folder)
        {
            var list = new List<AutoexecBackup>();
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return list;
                foreach (var path in Directory.GetFiles(folder, "autoexec.cfg.*.bak"))
                {
                    string name = Path.GetFileName(path);
                    var b = ParseBackup(name);
                    if (b != null) list.Add(b);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return list.OrderByDescending(b => b.Time).ThenByDescending(b => b.Number).ToList();
        }

        /// <summary>
        /// Writes <paramref name="text"/> as the folder's autoexec.cfg, after backing up the current file. Refuses when the file
        /// changed since it was read as <paramref name="expected"/>, so an edit made in another program is never lost.
        /// </summary>
        public static AutoexecResult Save(string folder, string expected, string text, DateTime now)
        {
            var current = Read(folder);
            if (current.Error != null) return Fail(current.Error);
            if (current.Text != (expected ?? "")) return Fail("Changed outside the app");
            var encoding = current.Encoding ?? new UTF8Encoding(false);
            return Replace(folder, current.Exists, now, tmp => File.WriteAllText(tmp, text ?? "", encoding));
        }

        /// <summary>Puts a backup back as autoexec.cfg, after backing up the current file (that backup undoes the restore).</summary>
        public static AutoexecResult Restore(string folder, string backup, DateTime now)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return Fail("Folder not found");
            if (backup == null || ParseBackup(backup) == null || Path.GetFileName(backup) != backup) return Fail("Backup not found");
            string source = Path.Combine(folder, backup);
            byte[] bytes;
            try
            {
                if (!File.Exists(source)) return Fail("Backup not found");
                if (new FileInfo(source).Length > MaxBytes) return Fail("File too big");
                bytes = File.ReadAllBytes(source);
            }
            catch (Exception e) when (IsFileError(e)) { return Fail("Couldn't read"); }
            return Replace(folder, File.Exists(PathIn(folder)), now, tmp => File.WriteAllBytes(tmp, bytes));
        }

        /// <summary>Backs up the current file (when there is one), writes the new one to a temporary file, then swaps it in.</summary>
        static AutoexecResult Replace(string folder, bool exists, DateTime now, Action<string> write)
        {
            string path = PathIn(folder);
            string backup = null;
            string tmp = Path.Combine(folder, "autoexec.cfg." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                if (exists && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0) return Fail("Read-only file");
                if (exists) backup = CopyToBackup(folder, now);
                write(tmp);
                if (exists)
                {
                    try { File.Replace(tmp, path, null); }
                    catch (IOException)
                    {
                        // Some drives (FAT32, exFAT, network shares) can't swap files in one step: copy over the old one instead.
                        File.Copy(tmp, path, true);
                    }
                }
                else File.Move(tmp, path);
                return new AutoexecResult { Backup = backup };
            }
            catch (UnauthorizedAccessException) { return new AutoexecResult { Error = "Access denied", Backup = backup }; }
            catch (Exception e) when (IsFileError(e)) { return new AutoexecResult { Error = "Couldn't write", Backup = backup }; }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception e) when (IsFileError(e)) { }
            }
        }

        /// <summary>Copies autoexec.cfg to a new backup. File.Copy without overwrite: an existing backup is never replaced.</summary>
        static string CopyToBackup(string folder, DateTime now)
        {
            for (int n = 1; n < 1000; n++)
            {
                string name = BackupName(now, n);
                string target = Path.Combine(folder, name);
                if (File.Exists(target)) continue;
                try { File.Copy(PathIn(folder), target, false); return name; }
                catch (IOException) when (File.Exists(target)) { }   // taken a moment ago: try the next number
            }
            throw new IOException("No free backup name");
        }

        static AutoexecRead ReadFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return new AutoexecRead();
                if (new FileInfo(path).Length > MaxBytes) return new AutoexecRead { Exists = true, Error = "File too big" };
                Encoding encoding;
                string text = Decode(File.ReadAllBytes(path), out encoding);
                return new AutoexecRead { Exists = true, Text = text, Encoding = encoding };
            }
            catch (Exception e) when (IsFileError(e)) { return new AutoexecRead { Error = "Couldn't read" }; }
        }

        /// <summary>
        /// Reads the bytes as UTF-8 (with or without a BOM), UTF-16 with a BOM, or else the Windows code page, and gives the
        /// encoding to write it back the same way, so the lines the app doesn't change keep their bytes.
        /// </summary>
        static string Decode(byte[] b, out Encoding encoding)
        {
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) { encoding = Encoding.Unicode; return encoding.GetString(b, 2, b.Length - 2); }
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) { encoding = Encoding.BigEndianUnicode; return encoding.GetString(b, 2, b.Length - 2); }
            bool bom = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF;
            try
            {
                string text = new UTF8Encoding(false, true).GetString(b, bom ? 3 : 0, b.Length - (bom ? 3 : 0));
                encoding = new UTF8Encoding(bom);
                return text;
            }
            catch (DecoderFallbackException)
            {
                encoding = Encoding.Default;
                return encoding.GetString(b);
            }
        }

        static AutoexecBackup ParseBackup(string name)
        {
            var m = BackupPattern.Match(name ?? "");
            DateTime time;
            if (!m.Success || !DateTime.TryParseExact(m.Groups["time"].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
                return null;
            int n = 1;
            if (m.Groups["n"].Success && !int.TryParse(m.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out n)) return null;
            return new AutoexecBackup { Name = name, Time = time, Number = n };
        }

        static AutoexecResult Fail(string error) { return new AutoexecResult { Error = error }; }

        static bool IsFileError(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException || e is NotSupportedException || e is ArgumentException;
        }
    }
}
