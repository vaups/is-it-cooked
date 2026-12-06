// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using IsItCooked.Services;

namespace IsItCooked.Pages
{
    public partial class DriveTestTab : UserControl
    {
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        AppState State { get { return AppState.Current; } }

        public DriveTestTab()
        {
            InitializeComponent();
            TestView.Attach(State.Tests.DiskLog, Log);
            State.DrivesChanged += ShowDrives;
            if (State.HasScanned) ShowDrives();
            timer.Tick += (s, e) => Refresh();
            Loaded += (s, e) => { Refresh(); timer.Start(); };
            Unloaded += (s, e) => timer.Stop();
        }

        void ShowDrives()
        {
            var drives = State.Drives;
            DriveTable.ItemsSource = drives.Select(d => new DriveView(d)).ToList();
            NoDrives.Text = drives.Count == 0 ? "No drives found." : "";
            NoDrives.Visibility = drives.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            string selected = DrivePick.SelectedItem as string;
            var letters = drives.Select(d => d.Letter).ToList();
            DrivePick.ItemsSource = letters;
            if (letters.Count > 0) DrivePick.SelectedItem = selected != null && letters.Contains(selected) ? selected : letters[0];
        }

        void Refresh_Click(object sender, RoutedEventArgs e) { State.RefreshDrives(); }

        void Start_Click(object sender, RoutedEventArgs e)
        {
            string letter = DrivePick.SelectedItem as string;
            var size = SizePick.SelectedItem as ComboBoxItem;
            if (letter == null || size == null) return;
            State.Tests.StartDisk(letter + "\\", long.Parse((string)size.Tag));
            Refresh();
        }

        void Stop_Click(object sender, RoutedEventArgs e)
        {
            var d = State.Tests.Disk;
            if (d != null) d.Stop = true;
        }

        void Refresh()
        {
            var d = State.Tests.Disk;
            bool running = d != null && d.Running;
            StartButton.IsEnabled = !running;
            StopButton.IsEnabled = running;
            ResultTile.Show(TestView.Result(d != null, running, d == null ? 0 : d.Errors));
            ProgressTile.Show(TestView.Text("Progress", d == null ? "-" : (d.Progress * 100).ToString("0") + " %", ""));
            PhaseTile.Show(TestView.Text("Phase", d == null ? "-" : d.Phase, ""));
            Progress.Value = d == null ? 0 : Math.Min(100, d.Progress * 100);
        }

        /// <summary>A drive as the table shows it.</summary>
        public sealed class DriveView
        {
            public DriveView(DriveRow r)
            {
                Letter = r.Letter; Label = r.Label; Disk = r.Disk; Kind = r.Kind; Health = r.Health; Temp = r.Temp;
                PowerOn = r.PowerOnHours; UserWrite = r.UserWrite;
                Space = string.Format("{0:0} / {1:0} GB", r.FreeGB, r.SizeGB);
                SpaceTone = r.SizeGB > 0 && r.FreeGB / r.SizeGB < 0.10 ? Tone.Warn : Tone.Normal;
                HealthTone = r.Health == "Healthy" ? Tone.Good : Tone.Bad;
                WriteTone = r.WriteProblem ? Tone.Bad : Tone.Good;
            }
            public string Letter { get; }
            public string Label { get; }
            public string Space { get; }
            public Tone SpaceTone { get; }
            public string Disk { get; }
            public string Kind { get; }
            public string Health { get; }
            public Tone HealthTone { get; }
            public string Temp { get; }
            public string PowerOn { get; }
            public string UserWrite { get; }
            public Tone WriteTone { get; }

            /// <summary>What a screen reader says for the row.</summary>
            public override string ToString() { return Letter + " " + Label + ", " + Health + ", " + Space + " free, " + Disk; }
        }
    }
}
