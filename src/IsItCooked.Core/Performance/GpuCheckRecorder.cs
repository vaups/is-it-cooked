// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace IsItCooked
{
    /// <summary>
    /// Records a GPU check: one <see cref="GpuSample"/> per sensor update, for the main graphics card. The sensor thread calls
    /// <see cref="Add"/>; the window reads <see cref="Progress"/>. It counts game time and stops by itself after
    /// <see cref="GpuCheck.MaxSeconds"/>. It only reads: nothing on the PC changes, and nothing is saved here
    /// (<see cref="GpuCheckStore.Save"/> does that). Safe to use from two threads.
    /// </summary>
    public sealed class GpuCheckRecorder
    {
        readonly object gate = new object();
        readonly GpuCheckInfo info;
        readonly DateTime started;
        readonly List<GpuSample> samples = new List<GpuSample>();
        bool done;

        /// <summary>
        /// A recorder with its header filled in by the caller; it reads nothing from the PC. For tests and the command line.
        /// </summary>
        public GpuCheckRecorder(GpuCheckInfo info, DateTime now)
        {
            this.info = info ?? new GpuCheckInfo();
            if (this.info.Start == default(DateTime)) this.info.Start = now;
            started = now;
        }

        /// <summary>
        /// Starts a check now. Reads what stays the same for the whole check (the card's name and IDs, driver, BIOS, NVML's
        /// maximum clock and power limit, the PCIe maximum) and starts watching which program uses the GPU. Never throws.
        /// Can take a few seconds (Windows' GPU counters took 4.5 s to open on the test PC): call it off the UI thread.
        /// </summary>
        public static GpuCheckRecorder Start(string note, DateTime now)
        {
            // Placeholder until 2.1A: reads nothing.
            return new GpuCheckRecorder(new GpuCheckInfo { App = AppInfo.Version, Start = now, Note = note ?? "" }, now);
        }

        /// <summary>The header so far. The end time and the game are filled in when it stops.</summary>
        public GpuCheckInfo Info { get { return info; } }

        /// <summary>One sensor update (on the sensor thread). <paramref name="mainGpu"/> is <see cref="HardwareSnapshot.MainGpu"/>.</summary>
        public void Add(IList<Reading> readings, string mainGpu, DateTime now)
        {
            // Placeholder until 2.1A: records nothing, but stops after the limit like the real one.
            lock (gate)
            {
                if (done) return;
                if ((now - started).TotalSeconds >= GpuCheck.MaxSeconds) Finish(now);
            }
        }

        /// <summary>Stops it now (the Stop button). Safe to call twice.</summary>
        public void Stop(DateTime now)
        {
            lock (gate) if (!done) Finish(now);
        }

        void Finish(DateTime now)
        {
            done = true;
            info.End = now;
        }

        /// <summary>Stopped, by <see cref="Stop"/> or by itself after <see cref="GpuCheck.MaxSeconds"/>.</summary>
        public bool Done { get { lock (gate) return done; } }

        public GpuCheckProgress Progress
        {
            get
            {
                lock (gate)
                {
                    var last = samples.LastOrDefault();
                    return new GpuCheckProgress
                    {
                        Running = !done,
                        Elapsed = (done ? info.End : DateTime.Now) - started,
                        CountedSeconds = samples.Count(GpuCheck.IsCounted),
                        Load = last != null ? last.Load : null,
                        TempC = last != null ? last.TempC : null,
                    };
                }
            }
        }

        /// <summary>Under <see cref="GpuCheck.MinCountedSeconds"/> of game time: it won't be saved.</summary>
        public bool TooShort { get { lock (gate) return samples.Count(GpuCheck.IsCounted) < GpuCheck.MinCountedSeconds; } }

        /// <summary>A copy of the samples so far.</summary>
        public List<GpuSample> Samples { get { lock (gate) return samples.ToList(); } }

        /// <summary>The check to save: the header (with the end time and the game) and a copy of the samples.</summary>
        public GpuCheckFile ToFile()
        {
            lock (gate) return new GpuCheckFile { Info = info, Samples = samples.ToList() };
        }
    }
}
