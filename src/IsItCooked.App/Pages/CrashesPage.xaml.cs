// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using IsItCooked.Services;
using Microsoft.Win32;

namespace IsItCooked.Pages
{
    public partial class CrashesPage : Page
    {
        AppState State { get { return AppState.Current; } }

        public CrashesPage()
        {
            InitializeComponent();
            RangeBox.ItemsSource = TimeRange.Presets;
            RangeBox.SelectedItem = State.CrashRange;
            State.ScanFinished += Fill;
            State.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(AppState.Scanning)) RescanButton.IsEnabled = !State.Scanning; };
            if (State.HasScanned) Fill();
        }

        void Fill()
        {
            if (!State.HasScanned) return;
            var range = State.CrashRange;
            var rows = CrashList.Build(State.Events, State.Dumps, range.Cutoff(DateTime.Now), AppCrashes.IsChecked == true);
            Table.ItemsSource = rows;
            Details.Text = rows.Count == 0 ? "Nothing recorded in this period." : "Select a row to see the details.";
        }

        void RangeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var range = RangeBox.SelectedItem as TimeRange;
            if (range == null || !IsLoaded && range == State.CrashRange) return;
            State.CrashRange = range;
            // The scan reads a year of logs; a longer range needs a new scan to show the older entries.
            if (State.HasScanned && range.Days > State.ScannedDays) State.Rescan();
            else Fill();
        }

        void AppCrashes_Changed(object sender, RoutedEventArgs e) { Fill(); }

        void Rescan_Click(object sender, RoutedEventArgs e) { State.Rescan(); }

        void Table_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var row = Table.SelectedItem as CrashRow;
            if (row != null) Details.Text = row.Details();
        }

        void OpenDump_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "Crash dumps (*.dmp)|*.dmp", InitialDirectory = @"C:\Windows\Minidump" };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            string path = dlg.FileName, text = null;
            State.Background("Reading " + System.IO.Path.GetFileName(path), () => text = DumpAnalyzer.Format(DumpAnalyzer.Analyze(path)), ok =>
            {
                if (ok) Details.Text = text.Replace("\r", "").Replace("\n", Environment.NewLine);
            });
        }
    }
}
