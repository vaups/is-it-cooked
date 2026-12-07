// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using IsItCooked.Services;
using Microsoft.Win32;

namespace IsItCooked.Pages
{
    public partial class CrashesPage : Page
    {
        AppState State { get { return AppState.Current; } }
        List<CrashRow> rows = new List<CrashRow>();

        public CrashesPage()
        {
            InitializeComponent();
            State.ResultsChanged += Fill;
            State.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(AppState.Scanning)) RescanButton.IsEnabled = !State.Scanning; };
            TimelinePanel.Activated += b => SelectPeriod(b.Start, b.End);
            if (State.HasScanned) Fill();
        }

        void Fill()
        {
            if (!State.HasScanned) return;
            var now = DateTime.Now;
            var cutoff = State.Cutoff;
            rows = CrashList.Build(State.Events, State.Dumps, cutoff, AppCrashes.IsChecked == true);
            Table.ItemsSource = rows;
            TimelinePanel.Show(CrashTimeline.Build(rows, State.Changes, cutoff, now), now);
            Details.Text = rows.Count == 0 ? "Nothing recorded " + State.Range.Phrase(now) + "." : "Select a row to see the details.";
        }

        /// <summary>Selects the newest row between the two times and scrolls to it (a click on a timeline bar).</summary>
        public void SelectPeriod(DateTime from, DateTime to)
        {
            var row = rows.FirstOrDefault(r => r.Time >= from && r.Time < to);
            if (row == null)
            {
                Details.Text = "Nothing recorded between " + from.ToString("MMM d, HH:mm") + " and " + to.ToString("MMM d, HH:mm") + ".";
                return;
            }
            Table.SelectedItem = row;
            // The page may have only just been opened: scroll once the table has its rows laid out.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                Table.ScrollIntoView(row);
                Table.UpdateLayout();
                var cell = Table.ItemContainerGenerator.ContainerFromItem(row) as DataGridRow;
                if (cell != null) cell.Focus();
            }));
        }

        void AppCrashes_Changed(object sender, RoutedEventArgs e)
        {
            RangeBar.IncludeAppCrashes = AppCrashes.IsChecked == true;
            RangeBar.Refresh();
            Fill();
        }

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
