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
    /// One running power watch: a line per second in %LOCALAPPDATA%\IsItCooked\PowerWatch, pushed to the disk itself each
    /// time, so the lines are still there after the power goes. A watch that is stopped deletes its file: only one that
    /// was cut off is evidence. The file never grows past <see cref="MaxLines"/>: it starts again with its last
    /// <see cref="KeepLines"/>.
    /// </summary>
    public sealed class PowerWatchLog : IDisposable
    {
        /// <summary>About five and a half hours, a little over 1 MB.</summary>
        public const int MaxLines = 20000;
        /// <summary>Ten minutes: enough to tell what was usual before the end.</summary>
        public const int KeepLines = 600;

        readonly FileStream stream;
        readonly StreamWriter writer;
        readonly Queue<string> recent = new Queue<string>();
        readonly int maxLines;
        int lines;
        bool closed;

        public string Path { get; }

        public PowerWatchLog(string path, int maxLines = MaxLines)
        {
            Path = path;
            this.maxLines = Math.Max(maxLines, 2);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.WriteLine(PowerWatchStore.Header);
        }

        public void Write(PowerSample s)
        {
            lock (recent)
            {
                if (closed) return;
                try
                {
                    string line = PowerWatchStore.Line(s);
                    recent.Enqueue(line);
                    while (recent.Count > Math.Min(KeepLines, maxLines / 2)) recent.Dequeue();
                    if (++lines > maxLines)
                    {
                        writer.Flush();
                        stream.SetLength(0);
                        writer.WriteLine(PowerWatchStore.Header);
                        foreach (var kept in recent) writer.WriteLine(kept);
                        lines = recent.Count;
                    }
                    else writer.WriteLine(line);
                    writer.Flush();
                    stream.Flush(true);   // past Windows' cache, onto the drive: a power cut comes without warning
                }
                catch { }   // a full disk must not stop the sensors
            }
        }

        /// <summary>A stop the app chose: the PC is fine, so the file goes.</summary>
        public void Dispose()
        {
            lock (recent)
            {
                if (closed) return;
                closed = true;
                try { writer.Dispose(); } catch { }
                try { File.Delete(Path); } catch { }
            }
        }
    }

    /// <summary>
    /// The power watch's files: yyyyMMdd-HHmmss.log, a title line and then "time,cpuw,cpuload,cpuc,gpuw,gpuload,gpuc,v12,v5,v33"
    /// per second (invariant culture, empty where there is no sensor). A later version may add columns at the end.
    /// Files left behind are watches that didn't stop by themselves; the newest <see cref="Keep"/> stay.
    /// </summary>
    public static class PowerWatchStore
    {
        public const string Header = "# Is It Cooked? power watch: time,cpuw,cpuload,cpuc,gpuw,gpuload,gpuc,v12,v5,v33";
        public const int Keep = 20;
        /// <summary>How much of a file's end is read: about an hour.</summary>
        public const int TailBytes = 256 * 1024;

        const string DateFormat = "yyyy-MM-dd HH:mm:ss";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly Regex FileName = new Regex(@"^\d{8}-\d{6}(-\d{1,4})?\.log$", RegexOptions.IgnoreCase);

        /// <summary>DataDir\PowerWatch (see <see cref="GpuCheckStore.DataDir"/>).</summary>
        public static string Folder { get { return System.IO.Path.Combine(GpuCheckStore.DataDir, "PowerWatch"); } }

        /// <summary>A file name nothing uses yet: two watches can start in the same second.</summary>
        public static string NewPath(DateTime now, string folder = null)
        {
            folder = folder ?? Folder;
            string stamp = now.ToString("yyyyMMdd-HHmmss", Inv);
            string path = System.IO.Path.Combine(folder, stamp + ".log");
            for (int n = 2; File.Exists(path) && n < 10000; n++) path = System.IO.Path.Combine(folder, stamp + "-" + n.ToString(Inv) + ".log");
            return path;
        }

        static string Num(double? v, string format) { return v.HasValue && !double.IsNaN(v.Value) && !double.IsInfinity(v.Value) ? v.Value.ToString(format, Inv) : ""; }

        public static string Line(PowerSample s)
        {
            return string.Join(",", new[]
            {
                s.Time.ToString(DateFormat, Inv), Num(s.CpuW, "0.#"), Num(s.CpuLoad, "0"), Num(s.CpuC, "0.#"),
                Num(s.GpuW, "0.#"), Num(s.GpuLoad, "0"), Num(s.GpuC, "0.#"), Num(s.V12, "0.###"), Num(s.V5, "0.###"), Num(s.V33, "0.###")
            });
        }

        /// <summary>A line back into a sample; null for the title, a half-written line or anything else that isn't one.</summary>
        public static PowerSample Parse(string line)
        {
            if (string.IsNullOrWhiteSpace(line) || line[0] == '#') return null;
            var c = line.Trim().Split(',');
            DateTime time;
            if (c.Length < 10 || !DateTime.TryParseExact(c[0], DateFormat, Inv, DateTimeStyles.None, out time)) return null;
            Func<int, double?> n = i =>
            {
                double v;
                return double.TryParse(c[i], NumberStyles.Float, Inv, out v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : (double?)null;
            };
            return new PowerSample { Time = time, CpuW = n(1), CpuLoad = n(2), CpuC = n(3), GpuW = n(4), GpuLoad = n(5), GpuC = n(6), V12 = n(7), V5 = n(8), V33 = n(9) };
        }

        static IEnumerable<string> Files(string folder)
        {
            try
            {
                return Directory.GetFiles(folder, "*.log").Where(p => FileName.IsMatch(System.IO.Path.GetFileName(p)))
                    .OrderByDescending(p => System.IO.Path.GetFileName(p), StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch { return new string[0]; }
        }

        /// <summary>
        /// The end of every watch file there is, newest first. The running watch's own file is one of them; it ends now,
        /// after every restart Windows has logged, so <see cref="PowerWatch.Cuts"/> matches it to none.
        /// </summary>
        public static List<PowerTail> Tails(string folder = null)
        {
            var tails = new List<PowerTail>();
            foreach (var path in Files(folder ?? Folder).Take(Keep))
            {
                var tail = new PowerTail { Path = path };
                try
                {
                    using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        bool whole = f.Length <= TailBytes;
                        if (!whole) f.Seek(-TailBytes, SeekOrigin.End);
                        using (var r = new StreamReader(f, Encoding.UTF8))
                        {
                            if (!whole) r.ReadLine();   // the line the read started in the middle of
                            string line;
                            while ((line = r.ReadLine()) != null)
                            {
                                var s = Parse(line);
                                if (s != null) tail.Samples.Add(s);
                            }
                        }
                    }
                }
                catch { }
                // A clock set back mid-watch would put the end in the wrong place.
                tail.Samples = tail.Samples.OrderBy(s => s.Time).ToList();
                if (tail.Samples.Count > 0) tails.Add(tail);
            }
            return tails;
        }

        /// <summary>Deletes all but the newest <see cref="Keep"/> files. A file another copy of the app has open stays.</summary>
        public static void Tidy(string folder = null)
        {
            foreach (var path in Files(folder ?? Folder).Skip(Keep))
                try { File.Delete(path); } catch { }
        }
    }
}
