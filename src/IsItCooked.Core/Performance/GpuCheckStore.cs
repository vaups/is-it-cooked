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
    /// <summary>
    /// The saved GPU checks: one plain-text CSV file per check in %LOCALAPPDATA%\IsItCooked\GpuChecks, named after its start
    /// (yyyyMMdd-HHmmss.csv). Keeps the newest <see cref="Keep"/> unpinned checks; pinned ones stay until deleted by hand.
    /// Files from other people are only read: over <see cref="MaxFileBytes"/> they're refused, bad lines are skipped, and
    /// nothing in them is run or opened. Methods that take a folder use <see cref="Folder"/> when it's null.
    /// The format: a title line, "# key: value" header lines, the column names, then one line per second. Columns are found
    /// by name, so a later version can add or reorder them; unknown header keys and columns are ignored. Numbers and dates
    /// use the invariant culture, so a file reads the same on any PC.
    /// </summary>
    public static class GpuCheckStore
    {
        /// <summary>Puts the app's data somewhere else, so tests and manual testing never touch the real folder.</summary>
        public const string DataDirVariable = "ISITCOOKED_DATA_DIR";
        /// <summary>How many unpinned checks are kept.</summary>
        public const int Keep = 50;
        /// <summary>Bigger files are refused. An hour-long check is about 250 KB.</summary>
        public const long MaxFileBytes = 5L * 1024 * 1024;

        const string Title = "# Is It Cooked? GPU check";
        const string Columns = "time,counted,load,clock,maxclock,temp,hotspot,power,powerlimit,vram,vramtotal,pciegen,pcielanes,pciemaxgen,pciemaxlanes,cputhread,flags,gamefront";
        const string DateFormat = "yyyy-MM-dd HH:mm:ss";
        static readonly string[] DateFormats = { DateFormat, "yyyy-MM-ddTHH:mm:ss" };
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        /// <summary>UTF-8 with a byte order mark, so Excel shows a note's accents.</summary>
        static readonly Encoding FileEncoding = new UTF8Encoding(true);
        /// <summary>A saved check: yyyyMMdd-HHmmss.csv, or yyyyMMdd-HHmmss-2.csv when two started in the same second.</summary>
        static readonly Regex CheckName = new Regex(@"^(\d{8}-\d{6})(-\d{1,4})?\.csv$", RegexOptions.IgnoreCase);
        /// <summary>"NVIDIA GeForce RTX 4080 SUPER [10DE:2702]".</summary>
        static readonly Regex GpuIds = new Regex(@"^(.*?)\s*\[([0-9A-Fa-f]{1,4}):([0-9A-Fa-f]{1,4})\]$");
        /// <summary>CR, LF, next line, and Unicode's line and paragraph separators (U+2028, U+2029).</summary>
        static readonly Regex LineBreaks = new Regex("[\r\n\u0085" + (char)0x2028 + (char)0x2029 + "]+");
        /// <summary>One change at a time to the folder from this app (the sensor thread saves while the window pins).</summary>
        static readonly object Gate = new object();

        /// <summary>%LOCALAPPDATA%\IsItCooked, or the folder in ISITCOOKED_DATA_DIR. The uninstaller removes it.</summary>
        public static string DataDir
        {
            get
            {
                string over = Environment.GetEnvironmentVariable(DataDirVariable);
                if (!string.IsNullOrWhiteSpace(over)) return over.Trim();
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IsItCooked");
            }
        }

        /// <summary>Where the checks are: DataDir\GpuChecks.</summary>
        public static string Folder { get { return Path.Combine(DataDir, "GpuChecks"); } }

        /// <summary>Text as one line of plain text, as the file keeps a note: line breaks and other control characters become spaces.</summary>
        public static string OneLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length);
            foreach (char ch in LineBreaks.Replace(text, " ")) sb.Append(char.IsControl(ch) ? ' ' : ch);
            return sb.ToString().Trim();
        }

        // ---- the file format, without the disk ----

        /// <summary>Writes the header lines, then the column names and one line per sample.</summary>
        public static void Write(TextWriter w, GpuCheckFile check)
        {
            if (w == null || check == null) return;
            var i = check.Info ?? new GpuCheckInfo();
            w.WriteLine(Title);
            w.WriteLine(HeaderLine("format", GpuCheckInfo.CurrentFormat.ToString(Inv)));
            w.WriteLine(HeaderLine("app", i.App));
            w.WriteLine(HeaderLine("start", i.Start.ToString(DateFormat, Inv)));
            w.WriteLine(HeaderLine("end", i.End.ToString(DateFormat, Inv)));
            w.WriteLine(HeaderLine("gpu", GpuText(i)));
            w.WriteLine(HeaderLine("driver", i.Driver));
            w.WriteLine(HeaderLine("bios", i.Bios));
            w.WriteLine(HeaderLine("game", i.Game));
            w.WriteLine(HeaderLine("note", i.Note));
            w.WriteLine(HeaderLine("pinned", i.Pinned ? "yes" : "no"));
            w.WriteLine(HeaderLine("gameseconds", GameSeconds(check.Samples).ToString(Inv)));
            w.WriteLine(Columns);
            foreach (var s in check.Samples ?? new List<GpuSample>())
            {
                if (s == null) continue;
                // "counted" is for people reading the file in Excel; analysis works it out again.
                w.WriteLine(string.Join(",", s.Time.ToString(Inv), GpuCheck.IsCounted(s) ? "1" : "0",
                    Num(s.Load), Num(s.ClockMhz), Num(s.MaxClockMhz), Num(s.TempC), Num(s.HotSpotC), Num(s.PowerW), Num(s.PowerLimitW),
                    Num(s.VramUsedMb), Num(s.VramTotalMb), Num(s.PcieGen), Num(s.PcieLanes), Num(s.PcieMaxGen), Num(s.PcieMaxLanes),
                    Num(s.CpuThread), s.Flags.HasValue ? s.Flags.Value.ToString(Inv) : "", s.GameInFront.HasValue ? (s.GameInFront.Value ? "1" : "0") : ""));
            }
        }

        /// <summary>A check from its text, or null when it isn't a check file. Bad lines are skipped.</summary>
        public static GpuCheckFile Read(TextReader r)
        {
            return Parse(r, true);
        }

        /// <summary>The check, or only its header (up to the column line) when <paramref name="samples"/> is false.</summary>
        static GpuCheckFile Parse(TextReader r, bool samples)
        {
            if (r == null || !IsTitle(r.ReadLine())) return null;
            var check = new GpuCheckFile();
            Dictionary<string, int> columns = null;
            int cells = 0, last = -1;
            string line;
            while ((line = r.ReadLine()) != null)
            {
                if (line.Trim().Length == 0) continue;
                if (line.StartsWith("#", StringComparison.Ordinal))
                {
                    if (columns == null) ReadHeader(check.Info, line);   // a comment among the samples is skipped
                    continue;
                }
                if (columns == null)
                {
                    var names = line.Split(',');
                    cells = names.Length;
                    columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    for (int k = 0; k < names.Length; k++)
                    {
                        string name = names[k].Trim();
                        if (name.Length > 0 && !columns.ContainsKey(name)) columns[name] = k;
                    }
                    if (!samples) break;
                    continue;
                }
                var s = ReadSample(line, columns, cells);
                if (s == null || s.Time <= last) continue;   // a bad line, or a second out of order
                last = s.Time;
                check.Samples.Add(s);
            }
            if (samples) check.Info.GameSeconds = GameSeconds(check.Samples);   // the samples, not the header, have the last word
            return check;
        }

        static int GameSeconds(IEnumerable<GpuSample> samples)
        {
            return (samples ?? Enumerable.Empty<GpuSample>()).Count(GpuCheck.IsCounted);
        }

        static bool IsTitle(string line)
        {
            return line != null && line.TrimStart('﻿').StartsWith(Title, StringComparison.Ordinal);
        }

        static void ReadHeader(GpuCheckInfo info, string line)
        {
            string key = HeaderKey(line);
            if (key == null) return;
            string value = line.Substring(line.IndexOf(':') + 1).Trim();
            if (key != "note") value = value.TrimEnd(',').TrimEnd();   // Excel pads every row with commas when it saves
            DateTime t;
            int n;
            switch (key)
            {
                case "format": if (int.TryParse(value, NumberStyles.Integer, Inv, out n)) info.Format = n; break;
                case "app": info.App = OneLine(value); break;
                case "start": if (DateTime.TryParseExact(value, DateFormats, Inv, DateTimeStyles.None, out t)) info.Start = t; break;
                case "end": if (DateTime.TryParseExact(value, DateFormats, Inv, DateTimeStyles.None, out t)) info.End = t; break;
                case "gpu": ReadGpu(info, OneLine(value)); break;
                case "driver": info.Driver = OneLine(value); break;
                case "bios": info.Bios = OneLine(value); break;
                case "game": info.Game = OneLine(value); break;
                case "note": info.Note = OneLine(value); break;
                case "pinned": info.Pinned = value.Equals("yes", StringComparison.OrdinalIgnoreCase) || value.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                case "gameseconds": if (int.TryParse(value, NumberStyles.Integer, Inv, out n) && n >= 0) info.GameSeconds = n; break;
            }
        }

        /// <summary>"note" for "# note: Mirage", or null for a line that isn't a header line.</summary>
        static string HeaderKey(string line)
        {
            if (line == null || !line.StartsWith("#", StringComparison.Ordinal)) return null;
            int colon = line.IndexOf(':');
            return colon < 0 ? null : line.Substring(1, colon - 1).Trim().ToLowerInvariant();
        }

        static string HeaderLine(string key, string value)
        {
            string v = OneLine(value);
            return "# " + key + ":" + (v.Length > 0 ? " " + v : "");
        }

        static string GpuText(GpuCheckInfo i)
        {
            string name = OneLine(i.Gpu);
            if (i.VendorId == 0 && i.DeviceId == 0) return name;
            return (name + " [" + (i.VendorId & 0xFFFF).ToString("X4", Inv) + ":" + (i.DeviceId & 0xFFFF).ToString("X4", Inv) + "]").Trim();
        }

        static void ReadGpu(GpuCheckInfo info, string value)
        {
            var m = GpuIds.Match(value);
            if (!m.Success) { info.Gpu = value; return; }
            info.Gpu = m.Groups[1].Value.Trim();
            info.VendorId = int.Parse(m.Groups[2].Value, NumberStyles.HexNumber, Inv);
            info.DeviceId = int.Parse(m.Groups[3].Value, NumberStyles.HexNumber, Inv);
        }

        /// <summary>One sample line, or null when it's bad: the wrong number of cells, no time, or a number that doesn't read.</summary>
        static GpuSample ReadSample(string line, Dictionary<string, int> columns, int count)
        {
            var c = line.Split(',');
            if (c.Length != count) return null;
            int? time;
            if (!Cell(c, columns, "time", out time) || !time.HasValue || time.Value < 0) return null;
            var s = new GpuSample { Time = time.Value };
            bool ok = Cell(c, columns, "load", out s.Load) && Cell(c, columns, "clock", out s.ClockMhz) && Cell(c, columns, "maxclock", out s.MaxClockMhz) &&
                Cell(c, columns, "temp", out s.TempC) && Cell(c, columns, "hotspot", out s.HotSpotC) && Cell(c, columns, "power", out s.PowerW) &&
                Cell(c, columns, "powerlimit", out s.PowerLimitW) && Cell(c, columns, "vram", out s.VramUsedMb) && Cell(c, columns, "vramtotal", out s.VramTotalMb) &&
                Cell(c, columns, "pciegen", out s.PcieGen) && Cell(c, columns, "pcielanes", out s.PcieLanes) &&
                Cell(c, columns, "pciemaxgen", out s.PcieMaxGen) && Cell(c, columns, "pciemaxlanes", out s.PcieMaxLanes) &&
                Cell(c, columns, "cputhread", out s.CpuThread) && Cell(c, columns, "flags", out s.Flags) &&
                Cell(c, columns, "gamefront", out s.GameInFront);
            return ok ? s : null;
        }

        /// <summary>The cell's text, or null when the column isn't in the file or the cell is empty.</summary>
        static string Text(string[] cells, Dictionary<string, int> columns, string name)
        {
            int k;
            if (!columns.TryGetValue(name, out k)) return null;
            string v = cells[k].Trim();
            return v.Length == 0 ? null : v;
        }

        static bool Cell(string[] cells, Dictionary<string, int> columns, string name, out double? value)
        {
            value = null;
            string v = Text(cells, columns, name);
            if (v == null) return true;
            double d;
            if (!double.TryParse(v, NumberStyles.Float, Inv, out d) || double.IsNaN(d) || double.IsInfinity(d)) return false;
            value = d;
            return true;
        }

        static bool Cell(string[] cells, Dictionary<string, int> columns, string name, out int? value)
        {
            value = null;
            string v = Text(cells, columns, name);
            if (v == null) return true;
            int n;
            if (!int.TryParse(v, NumberStyles.Integer, Inv, out n)) return false;
            value = n;
            return true;
        }

        static bool Cell(string[] cells, Dictionary<string, int> columns, string name, out ulong? value)
        {
            value = null;
            string v = Text(cells, columns, name);
            if (v == null) return true;
            ulong n;
            if (!ulong.TryParse(v, NumberStyles.Integer, Inv, out n)) return false;
            value = n;
            return true;
        }

        /// <summary>"1" or "0".</summary>
        static bool Cell(string[] cells, Dictionary<string, int> columns, string name, out bool? value)
        {
            value = null;
            string v = Text(cells, columns, name);
            if (v == null) return true;
            if (v != "1" && v != "0") return false;
            value = v == "1";
            return true;
        }

        /// <summary>Up to two decimals: an hour stays about 250 KB.</summary>
        static string Num(double? v)
        {
            return v.HasValue && !double.IsNaN(v.Value) && !double.IsInfinity(v.Value) ? v.Value.ToString("0.##", Inv) : "";
        }

        static string Num(int? v) { return v.HasValue ? v.Value.ToString(Inv) : ""; }

        // ---- the folder ----

        /// <summary>Every saved check's header, newest first. Samples are read only for a check whose header lacks its game time.</summary>
        public static List<GpuCheckInfo> List(string folder = null)
        {
            var list = new List<GpuCheckInfo>();
            foreach (var path in CheckFiles(folder ?? Folder))
            {
                var check = ReadFile(path, false);
                if (check != null && !check.Info.GameSeconds.HasValue) check = ReadFile(path, true) ?? check;
                if (check != null) list.Add(check.Info);
            }
            return list.OrderByDescending(i => i.Start).ThenByDescending(i => i.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>A saved check with its samples, or null (missing, too big, not a check file).</summary>
        public static GpuCheckFile Load(string path)
        {
            return ReadFile(path, true);
        }

        /// <summary>Saves a new check, then keeps the newest <see cref="Keep"/> unpinned ones. Returns its path, or null when it couldn't be written.</summary>
        public static string Save(GpuCheckFile check, string folder = null)
        {
            // Someone else's check (Open file…) is shown, never added to the list.
            if (check == null || check.Info == null || check.Info.ReadOnly) return null;
            check.Info.GameSeconds = GameSeconds(check.Samples);
            folder = folder ?? Folder;
            string tmp = null;
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    tmp = Path.Combine(folder, "~" + Guid.NewGuid().ToString("N") + ".tmp");
                    using (var w = new StreamWriter(tmp, false, FileEncoding)) Write(w, check);
                    string name = check.Info.Start.ToString("yyyyMMdd-HHmmss", Inv);
                    for (int n = 1; n < 1000; n++)
                    {
                        string path = Path.Combine(folder, name + (n == 1 ? "" : "-" + n.ToString(Inv)) + ".csv");
                        if (File.Exists(path)) continue;
                        try { File.Move(tmp, path); }
                        catch (IOException) when (File.Exists(path)) { continue; }   // another program took the name meanwhile
                        check.Info.Path = path;
                        Prune(folder, path);
                        return path;
                    }
                    return null;
                }
                catch (Exception e) when (IsFileError(e)) { return null; }
                finally { DeleteQuietly(tmp); }
            }
        }

        /// <summary>Pins or unpins a saved check. False when it couldn't be changed.</summary>
        public static bool SetPinned(string path, bool pinned)
        {
            return SetHeader(path, "pinned", pinned ? "yes" : "no");
        }

        /// <summary>Pins or unpins a check from <see cref="List"/>, and updates it. False for someone else's check (<see cref="GpuCheckInfo.ReadOnly"/>).</summary>
        public static bool SetPinned(GpuCheckInfo check, bool pinned)
        {
            if (check == null || check.ReadOnly || !SetPinned(check.Path, pinned)) return false;
            check.Pinned = pinned;
            return true;
        }

        /// <summary>Adds, changes or (with an empty note) removes a saved check's note. False when it couldn't be changed.</summary>
        public static bool SetNote(string path, string note)
        {
            return SetHeader(path, "note", OneLine(note));
        }

        /// <summary>Changes the note of a check from <see cref="List"/>, and updates it. False for someone else's check.</summary>
        public static bool SetNote(GpuCheckInfo check, string note)
        {
            if (check == null || check.ReadOnly || !SetNote(check.Path, note)) return false;
            check.Note = OneLine(note);
            return true;
        }

        /// <summary>Deletes one check. False when it couldn't be deleted.</summary>
        public static bool Delete(string path)
        {
            lock (Gate)
            {
                if (!IsCheckFile(path)) return false;
                try
                {
                    File.Delete(path);
                    return !File.Exists(path);
                }
                catch (Exception e) when (IsFileError(e)) { return false; }
            }
        }

        /// <summary>Deletes a check from <see cref="List"/>. False for someone else's check.</summary>
        public static bool Delete(GpuCheckInfo check)
        {
            return check != null && !check.ReadOnly && Delete(check.Path);
        }

        /// <summary>Deletes every check, pinned ones too (Clear all). Returns how many it deleted.</summary>
        public static int ClearAll(string folder = null)
        {
            lock (Gate)
            {
                int n = 0;
                foreach (var path in CheckFiles(folder ?? Folder)) if (Delete(path)) n++;
                return n;
            }
        }

        /// <summary>Deletes the oldest unpinned checks beyond <see cref="Keep"/>. Returns how many it deleted.</summary>
        public static int Prune(string folder = null)
        {
            return Prune(folder, null);
        }

        /// <summary>As above, never deleting <paramref name="keep"/>: the check just saved.</summary>
        static int Prune(string folder, string keep)
        {
            lock (Gate)
            {
                int n = 0;
                foreach (var old in List(folder).Where(i => !i.Pinned).Skip(Keep))
                    if (!string.Equals(old.Path, keep, StringComparison.OrdinalIgnoreCase) && Delete(old.Path)) n++;
                return n;
            }
        }

        /// <summary>
        /// Copies a check to Documents (or <paramref name="toFolder"/>) as IsItCooked-gpu-check-&lt;date&gt;.csv, ready to send.
        /// Returns the copy's path, or null.
        /// </summary>
        public static string Export(string path, string toFolder = null)
        {
            var check = ReadFile(path, false);
            if (check == null) return null;
            try
            {
                string folder = string.IsNullOrWhiteSpace(toFolder) ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : toFolder;
                if (string.IsNullOrEmpty(folder)) return null;
                Directory.CreateDirectory(folder);
                string name = "IsItCooked-gpu-check-" + check.Info.Start.ToString("yyyyMMdd-HHmm", Inv);
                for (int n = 1; n < 1000; n++)
                {
                    string copy = Path.Combine(folder, name + (n == 1 ? "" : "-" + n.ToString(Inv)) + ".csv");
                    if (File.Exists(copy)) continue;
                    try { File.Copy(path, copy, false); return copy; }
                    catch (IOException) when (File.Exists(copy)) { }   // taken meanwhile: try the next name
                }
            }
            catch (Exception e) when (IsFileError(e)) { }
            return null;
        }

        /// <summary>
        /// A check file someone sent (Open file…): read-only (<see cref="GpuCheckInfo.ReadOnly"/>) and never added to the list.
        /// Null when it's too big, unreadable or not a check file.
        /// </summary>
        public static GpuCheckFile Open(string path)
        {
            var check = ReadFile(path, true);
            if (check != null) check.Info.ReadOnly = true;
            return check;
        }

        // ---- files ----

        /// <summary>Reads a check file, refusing one over <see cref="MaxFileBytes"/>. Never throws.</summary>
        static GpuCheckFile ReadFile(string path, bool samples)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return null;
                var f = new FileInfo(path);
                if (!f.Exists || f.Length > MaxFileBytes) return null;
                GpuCheckFile check;
                using (var r = new StreamReader(path, Encoding.UTF8, true)) check = Parse(r, samples);
                if (check == null) return null;
                check.Info.Path = path;
                if (check.Info.Start == default(DateTime)) check.Info.Start = NameTime(path) ?? f.LastWriteTime;
                return check;
            }
            catch (Exception e) when (IsFileError(e)) { return null; }
        }

        /// <summary>The start in a saved check's name (20261220-190211.csv), or null.</summary>
        static DateTime? NameTime(string path)
        {
            var m = CheckName.Match(Path.GetFileName(path) ?? "");
            DateTime t;
            return m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMdd-HHmmss", Inv, DateTimeStyles.None, out t) ? t : (DateTime?)null;
        }

        /// <summary>The files in a folder named like saved checks.</summary>
        static List<string> CheckFiles(string folder)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return new List<string>();
                return Directory.GetFiles(folder, "*.csv").Where(p => CheckName.IsMatch(Path.GetFileName(p))).ToList();
            }
            catch (Exception e) when (IsFileError(e)) { return new List<string>(); }
        }

        /// <summary>
        /// A saved check: named like one and starting with the title line. The only files the store changes or deletes, so an
        /// exported copy (IsItCooked-gpu-check-…) or anything else in the folder is left alone.
        /// </summary>
        static bool IsCheckFile(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !CheckName.IsMatch(Path.GetFileName(path)) || !File.Exists(path)) return false;
                using (var r = new StreamReader(path, Encoding.UTF8, true))
                {
                    var head = new char[Title.Length];
                    int n = r.ReadBlock(head, 0, head.Length);
                    return IsTitle(new string(head, 0, n));
                }
            }
            catch (Exception e) when (IsFileError(e)) { return false; }
        }

        /// <summary>Changes one header line and keeps every other line as it is (a newer version's too): a temporary file, then a swap.</summary>
        static bool SetHeader(string path, string key, string value)
        {
            string tmp = null;
            lock (Gate)
            {
                try
                {
                    if (!IsCheckFile(path) || new FileInfo(path).Length > MaxFileBytes) return false;
                    var lines = File.ReadAllLines(path, Encoding.UTF8).ToList();
                    int end = 1;   // the header runs up to the column line
                    while (end < lines.Count && (lines[end].Trim().Length == 0 || lines[end].StartsWith("#", StringComparison.Ordinal))) end++;
                    string line = HeaderLine(key, value);
                    bool found = false;
                    for (int k = 1; k < end; k++)
                        if (HeaderKey(lines[k]) == key) { lines[k] = line; found = true; }
                    if (!found) lines.Insert(end, line);

                    tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.WriteAllLines(tmp, lines, FileEncoding);
                    try { File.Replace(tmp, path, null); }
                    catch (IOException) { File.Copy(tmp, path, true); }   // some drives (FAT32, network shares) can't swap files in one step
                    return true;
                }
                catch (Exception e) when (IsFileError(e)) { return false; }
                finally { DeleteQuietly(tmp); }
            }
        }

        static void DeleteQuietly(string path)
        {
            try { if (path != null && File.Exists(path)) File.Delete(path); }
            catch (Exception e) when (IsFileError(e)) { }
        }

        static bool IsFileError(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException || e is NotSupportedException || e is ArgumentException;
        }
    }
}
