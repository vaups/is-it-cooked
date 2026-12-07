// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using IsItCooked.Services;

namespace IsItCooked.Pages
{
    public partial class MemoryTestTab : UserControl
    {
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        TestRunner Tests { get { return AppState.Current.Tests; } }

        public MemoryTestTab()
        {
            InitializeComponent();
            long total = (long)(Native.Memory().ullTotalPhys >> 20);
            Megabytes.Maximum = Math.Max(256, total);
            Megabytes.Value = Math.Min(Megabytes.Maximum, Math.Max(256, MemTest.SuggestedMB()));
            TestView.Attach(Tests.MemoryLog, Log);
            timer.Tick += (s, e) => Refresh();
            Loaded += (s, e) => { Refresh(); timer.Start(); };
            Unloaded += (s, e) => timer.Stop();
        }

        void AllFree_Click(object sender, RoutedEventArgs e)
        {
            Megabytes.Value = Math.Min(Megabytes.Maximum, Math.Max(256, MemTest.SuggestedMB()));
        }

        void Start_Click(object sender, RoutedEventArgs e)
        {
            Tests.StartMemory(TestView.Number(Megabytes, 1024), TestView.Number(Minutes, 30));
            Refresh();
        }

        void Stop_Click(object sender, RoutedEventArgs e)
        {
            var m = Tests.Memory;
            if (m != null) m.Stop = true;
        }

        void Refresh()
        {
            var m = Tests.Memory;
            bool running = m != null && m.Running;
            StartButton.IsEnabled = !running;
            StopButton.IsEnabled = running;
            // Stopped before the first pass began: nothing was tested, so no PASS (the Games checklist says "Not run" too).
            ResultTile.Show(TestView.Result(m != null && (running || m.Pass > 0 || m.Errors > 0), running, m == null ? 0 : m.Errors));
            ElapsedTile.Show(TestView.Text("Elapsed", m == null ? "-" : TestView.Elapsed(m.Started), m == null ? "" : m.Phase));
            PassesTile.Show(TestView.Text("Passes", m == null ? "-" : Math.Max(0, m.Pass - (running ? 1 : 0)).ToString(),
                m == null ? "" : m.GBps > 0 ? m.GBps.ToString("0.0") + " GB/s" : ""));
            Progress.Value = m != null && m.BlocksTotal > 0 ? Math.Min(100, m.BlocksDone * 100.0 / m.BlocksTotal) : 0;
        }
    }
}
