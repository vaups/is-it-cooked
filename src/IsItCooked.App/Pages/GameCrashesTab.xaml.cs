// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Windows;
using System.Windows.Controls;
using IsItCooked.Services;

namespace IsItCooked.Pages
{
    /// <summary>
    /// The game's crashes in the app's time range. Everything comes from the last scan (<see cref="AppState.Events"/>: Windows'
    /// log, error reports and the game's crash dumps), so a range change redraws at once without reading anything again.
    /// </summary>
    public partial class GameCrashesTab : UserControl, IGameTab
    {
        AppState State { get { return AppState.Current; } }
        GameInstall game;

        public GameCrashesTab()
        {
            InitializeComponent();
            // A scan or a new range.
            State.ResultsChanged += Redraw;
        }

        public void Show(GameInstall found)
        {
            game = found;
            Redraw();
        }

        void Redraw()
        {
            if (game == null) return;
            if (!State.HasScanned)
            {
                CountText.Text = "Scanning...";
                LastText.Visibility = RowsPanel.Visibility = CausesSection.Visibility = Visibility.Collapsed;
                return;
            }
            var now = DateTime.Now;
            var profile = game.Profile;
            var crashes = GameCrashes.Find(State.Events, profile, State.Cutoff);
            // A memory test that found errors this session makes RAM the likely cause of an access violation.
            var memory = State.Tests.Memory;
            bool memoryFailed = memory != null && memory.Errors > 0;

            CountText.Text = GameCrashes.CountText(crashes.Count);
            Details.Visibility = Visibility.Collapsed;
            bool any = crashes.Count > 0;
            LastText.Visibility = RowsPanel.Visibility = CausesSection.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            if (!any)
            {
                Rows.ItemsSource = null;
                CausesList.Findings = null;
                return;
            }
            LastText.Text = GameCrashes.LastText(crashes[0].Time, now);
            Rows.ItemsSource = GameCrashes.Rows(crashes, State.Events, memoryFailed, now);
            CausesList.Findings = GameCrashes.Findings(crashes, State.Events, profile, SystemInfo.GpuVendor, memoryFailed);
        }

        /// <summary>A row's details (what it crashed in, the cause, the dump and report files) only once it is clicked.</summary>
        void Rows_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var row = Rows.SelectedItem as GameCrashRow;
            Details.Text = row == null ? "" : row.Detail;
            Details.Visibility = row == null ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
