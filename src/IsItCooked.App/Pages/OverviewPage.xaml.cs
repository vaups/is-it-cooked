// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using IsItCooked.Components;
using IsItCooked.Services;
using Microsoft.Win32;

namespace IsItCooked.Pages
{
    public partial class OverviewPage : Page
    {
        AppState State { get { return AppState.Current; } }
        readonly StatusCard[] cards;

        public OverviewPage()
        {
            InitializeComponent();
            cards = Cards.Children.OfType<StatusCard>().ToArray();
            for (int i = 0; i < cards.Length; i++)
                cards[i].Show(new CardState(HealthSummary.CardTitles[i], Levels.Unknown, ""));

            State.ResultsChanged += ShowScan;
            State.Sensors.Updated += ShowTemperatures;
            State.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(AppState.Scanning)) RescanButton.IsEnabled = !State.Scanning; };
            SizeChanged += (s, e) => Cards.Columns = e.NewSize.Width >= 900 ? 3 : 2;
            // A click on a bar opens Crashes & errors at those events.
            TimelinePanel.Activated += b => State.ShowCrashes(b.Start, b.End);
            if (State.HasScanned) ShowScan();
            if (State.Sensors.Latest != null) ShowTemperatures(State.Sensors.Latest);
        }

        void ShowScan()
        {
            if (!State.HasScanned) return;
            var now = DateTime.Now;
            var range = State.Range;
            Header.Title = HealthSummary.VerdictTitle(State.Findings);
            foreach (var card in HealthSummary.Cards(State.Findings, range.Phrase(now)))
            {
                int i = Array.IndexOf(HealthSummary.CardTitles, card.Title);
                if (i >= 0) cards[i].Show(card);
            }
            FindingsList.ItemsSource = State.Findings.Select(f => new FindingView(f)).ToList();
            NothingYet.Text = State.Findings.Count == 0 ? "Nothing to report." : "";
            NothingYet.Visibility = State.Findings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Inventory.Text = State.Inventory.TrimEnd();

            var cutoff = range.Cutoff(now);
            var rows = CrashList.Build(State.Events, State.Dumps, cutoff, false);
            TimelinePanel.Show(CrashTimeline.Build(rows, State.Changes, cutoff, now), now);
            ShowInsight();
        }

        void ShowInsight()
        {
            var insight = State.Insight;
            InsightPanel.Visibility = insight == null ? Visibility.Collapsed : Visibility.Visible;
            if (insight == null) return;
            InsightText.Text = insight.Text;
            InsightStrip.Background = Brand.For(insight.Tone);
            // Already showing only the events since that change: no need for the button.
            var since = TimeRange.SinceChange(insight.Change, DateTime.Now);
            InsightButton.Visibility = State.Range.Id == since.Id ? Visibility.Collapsed : Visibility.Visible;
        }

        void InsightButton_Click(object sender, RoutedEventArgs e)
        {
            if (State.Insight != null) State.SetRange(TimeRange.SinceChange(State.Insight.Change, DateTime.Now));
        }

        void ShowTemperatures(HardwareSnapshot snapshot)
        {
            int i = Array.IndexOf(HealthSummary.CardTitles, HealthSummary.Temperatures);
            if (i >= 0 && snapshot.Temperatures != null) cards[i].Show(snapshot.Temperatures);
        }

        void Rescan_Click(object sender, RoutedEventArgs e) { State.Rescan(); }

        void Save_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Filter = "Text file (*.txt)|*.txt",
                FileName = HealthReport.FileName(DateTime.Now),
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
            var latest = State.Sensors.Latest;
            var input = new ReportInput
            {
                Created = DateTime.Now,
                Inventory = State.Inventory,
                Range = State.Range,
                Findings = State.Findings,
                Readings = latest != null ? latest.Readings : new List<Reading>(),
                Dumps = State.Dumps,
                Events = State.Events,
                Changes = State.Changes,
                TestLogs = new[] { State.Tests.CpuLog.Text, State.Tests.MemoryLog.Text, State.Tests.DiskLog.Text },
            };
            try
            {
                File.WriteAllText(dlg.FileName, HealthReport.Build(input));
                State.Status = "Report saved to " + dlg.FileName;
            }
            catch (Exception ex) { State.Status = "Couldn't save the report: " + ex.Message; }
        }

        /// <summary>A finding as the list shows it (bindings need properties).</summary>
        public sealed class FindingView
        {
            public FindingView(Finding f) { Title = f.Title; Detail = f.Detail ?? ""; Tone = Levels.ToTone(f.Level); }
            public string Title { get; }
            public string Detail { get; }
            public bool HasDetail { get { return Detail.Length > 0; } }
            public Tone Tone { get; }
        }
    }
}
