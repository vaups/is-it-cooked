// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace IsItCooked
{
    /// <summary>The hottest temperatures seen while the game ran. Null means not read.</summary>
    public sealed class PlayTemps
    {
        public PlayTemps(bool seen, double? cpu, double? gpu) { Seen = seen; Cpu = cpu; Gpu = gpu; }

        /// <summary>The game was seen running while the app read the sensors.</summary>
        public bool Seen { get; }
        public double? Cpu { get; }
        public double? Gpu { get; }

        public static readonly PlayTemps None = new PlayTemps(false, null, null);
    }

    /// <summary>
    /// Remembers the hottest CPU and GPU temperatures while a game runs, for this app session only: in memory, never saved.
    /// The sensor thread hands it every reading. Whether the game runs is asked every few seconds by process name only
    /// (<see cref="GameProfile.IsRunning"/>): the game's process is never opened.
    /// </summary>
    public sealed class GameTemps
    {
        /// <summary>How often to look for the game: the process list is read, so not every second.</summary>
        public static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);
        /// <summary>Readings at or above this are sensor glitches (some report 127 or 255), not heat.</summary>
        public const double Implausible = 150;

        readonly Func<bool> isRunning;
        readonly object gate = new object();
        DateTime checkedAt = DateTime.MinValue;
        bool running, seen;
        double? cpu, gpu;

        public GameTemps(Func<bool> isRunning) { this.isRunning = isRunning ?? (() => false); }

        /// <summary>Called with each sensor reading (on the sensor thread).</summary>
        public void Add(HardwareSnapshot s, DateTime now) { Add(CpuTemperature(s), GpuTemperature(s), now); }

        public void Add(double? cpuC, double? gpuC, DateTime now)
        {
            if (now - checkedAt >= CheckEvery || now < checkedAt)
            {
                try { running = isRunning(); } catch { running = false; }
                checkedAt = now;
            }
            if (!running) return;
            lock (gate)
            {
                seen = true;
                cpu = Hotter(cpu, cpuC);
                gpu = Hotter(gpu, gpuC);
            }
        }

        /// <summary>What has been seen so far. Safe from any thread.</summary>
        public PlayTemps Peak { get { lock (gate) return new PlayTemps(seen, cpu, gpu); } }

        static double? Hotter(double? best, double? now)
        {
            if (!now.HasValue || double.IsNaN(now.Value) || now.Value <= 0 || now.Value >= Implausible) return best;
            return best.HasValue && best.Value >= now.Value ? best : now;
        }

        /// <summary>The CPU temperature the app shows everywhere (the Overview card, the CPU tab's first tile), or null.</summary>
        public static double? CpuTemperature(HardwareSnapshot s) { return Temperature(s, HardwareSnapshot.Cpu); }

        /// <summary>The main graphics card's temperature, as the Overview card and the GPU tab show it, or null.</summary>
        public static double? GpuTemperature(HardwareSnapshot s) { return Temperature(s, HardwareSnapshot.Gpu); }

        // HardwareSnapshot graphs that temperature by default and falls back to the load when there is none, so its
        // default graph is the temperature whenever it is one. Reusing it keeps the sensor names in one place.
        static double? Temperature(HardwareSnapshot s, string category)
        {
            Reading r;
            if (s == null || !s.DefaultGraph.TryGetValue(category, out r) || r == null) return null;
            if (r.Type != "Temperature" || !r.Value.HasValue) return null;
            return r.Value.Value;
        }
    }
}
