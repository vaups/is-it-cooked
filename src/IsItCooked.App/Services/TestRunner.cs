// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Text;
using System.Threading;

namespace IsItCooked.Services
{
    /// <summary>A stability test's log: kept for the report, and shown live on its tab.</summary>
    public sealed class TestLog
    {
        readonly StringBuilder text = new StringBuilder();

        /// <summary>A new line, on the UI thread.</summary>
        public event Action<string> LineAdded;

        public void Add(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + message;
            lock (text) text.AppendLine(line);
            AppState.Ui(() => { var h = LineAdded; if (h != null) h(line); });
        }

        public string Text { get { lock (text) return text.ToString(); } }
    }

    /// <summary>The three stability tests. Each runs on its own background thread; the tabs read their counters once a second.</summary>
    public sealed class TestRunner
    {
        public CpuTest Cpu { get; private set; }
        public MemTest Memory { get; private set; }
        public DiskTest Disk { get; private set; }

        public TestLog CpuLog { get; } = new TestLog();
        public TestLog MemoryLog { get; } = new TestLog();
        public TestLog DiskLog { get; } = new TestLog();

        public bool AnyRunning
        {
            get { return (Cpu != null && Cpu.Running) || (Memory != null && Memory.Running) || (Disk != null && Disk.Running); }
        }

        public bool StartCpu(bool oneCoreAtATime, int minutes, int secondsPerCore)
        {
            if (Cpu != null && Cpu.Running) return false;
            Cpu = new CpuTest { CycleCores = oneCoreAtATime, DurationSeconds = minutes * 60, SecondsPerCore = secondsPerCore, Log = CpuLog.Add };
            Start(Cpu.Run, "CPU test");
            return true;
        }

        /// <summary>Runs until stopped; a watchdog stops it after <paramref name="minutes"/>.</summary>
        public bool StartMemory(long megabytes, int minutes)
        {
            if (Memory != null && Memory.Running) return false;
            var test = new MemTest { SizeMB = megabytes, Passes = 0, Log = MemoryLog.Add };
            Memory = test;
            Start(test.Run, "Memory test");
            Start(() =>
            {
                var until = DateTime.Now.AddMinutes(minutes);
                Thread.Sleep(2000);   // let it start
                while (test.Running && !test.Stop)
                {
                    if (DateTime.Now >= until) test.Stop = true;
                    Thread.Sleep(1000);
                }
            }, "Memory test timer");
            return true;
        }

        public bool StartDisk(string root, long megabytes)
        {
            if ((Disk != null && Disk.Running) || string.IsNullOrEmpty(root)) return false;
            Disk = new DiskTest { Root = root, SizeMB = megabytes, Log = DiskLog.Add };
            Start(Disk.Run, "Drive test");
            return true;
        }

        static void Start(ThreadStart work, string name) { new Thread(work) { IsBackground = true, Name = name }.Start(); }

        public void StopAll()
        {
            if (Cpu != null) Cpu.Stop = true;
            if (Memory != null) Memory.Stop = true;
            if (Disk != null) Disk.Stop = true;
        }
    }
}
