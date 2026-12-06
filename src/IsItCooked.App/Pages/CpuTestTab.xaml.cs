// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using IsItCooked.Services;

namespace IsItCooked.Pages
{
    public partial class CpuTestTab : UserControl
    {
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly ObservableCollection<CoreResult> cores = new ObservableCollection<CoreResult>();
        TestRunner Tests { get { return AppState.Current.Tests; } }

        public CpuTestTab()
        {
            InitializeComponent();
            CoreTable.ItemsSource = cores;
            TestView.Attach(Tests.CpuLog, Log);
            timer.Tick += (s, e) => Refresh();
            Loaded += (s, e) => { Refresh(); timer.Start(); };
            Unloaded += (s, e) => timer.Stop();
        }

        void Mode_Changed(object sender, RoutedEventArgs e)
        {
            if (SecondsPerCore != null) SecondsPerCore.IsEnabled = OneCore.IsChecked == true;
        }

        void Start_Click(object sender, RoutedEventArgs e)
        {
            cores.Clear();
            Tests.StartCpu(OneCore.IsChecked == true, TestView.Number(Minutes, 30), TestView.Number(SecondsPerCore, 60));
            Refresh();
        }

        void Stop_Click(object sender, RoutedEventArgs e)
        {
            var c = Tests.Cpu;
            if (c != null) c.Stop = true;
        }

        void Refresh()
        {
            var c = Tests.Cpu;
            bool running = c != null && c.Running;
            StartButton.IsEnabled = !running;
            StopButton.IsEnabled = running;
            ResultTile.Show(TestView.Result(c != null, running, c == null ? 0 : c.Errors));
            ElapsedTile.Show(TestView.Text("Elapsed", c == null ? "-" : TestView.Elapsed(c.Started), c == null ? "" : c.Phase));
            WorkTile.Show(TestView.Text("Calculations checked", c == null ? "-" : c.Iterations.ToString("N0"), "verified work units"));

            if (c != null && c.Cores != null && c.CoreErrors != null && c.CoreMaxMHz != null)
            {
                if (cores.Count != c.Cores.Count)
                {
                    cores.Clear();
                    for (int i = 0; i < c.Cores.Count; i++)
                        cores.Add(new CoreResult("Core " + i, string.Join(", ", c.Cores[i].Select(x => x.ToString()).ToArray())));
                }
                for (int i = 0; i < c.Cores.Count; i++) cores[i].Update(c.CoreErrors[i], c.CoreMaxMHz[i]);
            }
            NoCores.Visibility = cores.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        public sealed class CoreResult : ObservableObject
        {
            public CoreResult(string core, string logical) { Core = core; Logical = logical; }
            public string Core { get; }
            public string Logical { get; }
            string errors = "0", maxClock = "";
            Tone tone = Tone.Good;
            public string Errors { get { return errors; } private set { SetProperty(ref errors, value); } }
            public Tone ErrorTone { get { return tone; } private set { SetProperty(ref tone, value); } }
            public string MaxClock { get { return maxClock; } private set { SetProperty(ref maxClock, value); } }

            public void Update(int errorCount, double maxMHz)
            {
                Errors = errorCount.ToString();
                ErrorTone = errorCount > 0 ? Tone.Bad : Tone.Good;
                MaxClock = maxMHz > 0 ? maxMHz.ToString("N0") + " MHz" : "";
            }

            /// <summary>What a screen reader says for the row.</summary>
            public override string ToString() { return Core + ": " + Errors + " error(s)" + (MaxClock == "" ? "" : ", highest clock " + MaxClock); }
        }
    }
}
