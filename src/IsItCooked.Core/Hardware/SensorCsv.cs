// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace IsItCooked
{
    /// <summary>
    /// "Record to CSV": one line per second with every sensor, so the last lines before a crash can be read afterwards.
    /// The columns are fixed by the first line; sensors that appear later are left out, ones that disappear stay empty.
    /// </summary>
    public sealed class SensorCsv : IDisposable
    {
        readonly TextWriter writer;
        List<string> keys;
        bool closed;

        public string Path { get; }

        public SensorCsv(string path) : this(new StreamWriter(path), path) { }

        public SensorCsv(TextWriter writer, string path = null) { this.writer = writer; Path = path; }

        public static string DefaultPath(DateTime now)
        {
            return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "IsItCooked-sensors-" + now.ToString("yyyyMMdd-HHmmss") + ".csv");
        }

        public void Write(IList<Reading> list, DateTime time)
        {
            lock (writer)
            {
                if (closed) return;
                try
                {
                    if (keys == null)
                    {
                        var first = list.Where(r => r.Value.HasValue).GroupBy(r => r.Key).Select(g => g.First()).ToList();
                        keys = first.Select(r => r.Key).ToList();
                        writer.WriteLine("Time," + string.Join(",", first.Select(r => "\"" + (r.Device + " / " + r.Name + " (" + r.Unit + ")").Replace("\"", "'") + "\"")));
                    }
                    var map = new Dictionary<string, Reading>();
                    foreach (var r in list) map[r.Key] = r;
                    writer.WriteLine(time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "," + string.Join(",", keys.Select(key =>
                    {
                        Reading r;
                        return map.TryGetValue(key, out r) && r.Value.HasValue ? r.Value.Value.ToString("0.###", CultureInfo.InvariantCulture) : "";
                    })));
                    writer.Flush();
                }
                catch { }   // a full disk or a pulled USB stick must not stop the sensors
            }
        }

        public void Dispose()
        {
            lock (writer)
            {
                if (closed) return;
                closed = true;
                try { writer.Dispose(); } catch { }
            }
        }
    }
}
