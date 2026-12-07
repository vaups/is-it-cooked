// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.Linq;

namespace IsItCooked
{
    /// <summary>The last few minutes of every sensor, for the live graphs. Safe to fill on the sensor thread and read on the UI thread.</summary>
    public class SensorHistory
    {
        readonly Dictionary<string, Queue<double>> values = new Dictionary<string, Queue<double>>();

        /// <summary>How many readings are kept per sensor (one per second).</summary>
        public int Capacity { get; }

        public SensorHistory(int capacity = 120) { Capacity = capacity; }

        public void Add(IEnumerable<Reading> readings)
        {
            lock (values)
                foreach (var r in readings)
                {
                    if (!r.Value.HasValue || r.Type == "Info" || r.RecordOnly) continue;   // nothing to graph: not in the sensor table
                    Queue<double> q;
                    if (!values.TryGetValue(r.Key, out q)) values[r.Key] = q = new Queue<double>(Capacity + 1);
                    q.Enqueue(r.Value.Value);
                    while (q.Count > Capacity) q.Dequeue();
                }
        }

        /// <summary>Oldest first. Empty when the sensor has no history yet.</summary>
        public double[] Get(string key)
        {
            lock (values)
            {
                Queue<double> q;
                return key != null && values.TryGetValue(key, out q) ? q.ToArray() : new double[0];
            }
        }

        public void Clear() { lock (values) values.Clear(); }

        public int Count { get { lock (values) return values.Count; } }

        public IList<string> Keys { get { lock (values) return values.Keys.ToList(); } }
    }
}
