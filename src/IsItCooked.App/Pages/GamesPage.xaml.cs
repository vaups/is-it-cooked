// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Windows;
using System.Windows.Controls;
using IsItCooked.Services;

namespace IsItCooked.Pages
{
    /// <summary>A tab of the Games page. <see cref="Show"/> runs on the UI thread after each look for the game.</summary>
    public interface IGameTab
    {
        /// <summary>The game as found on this PC; never null (the tabs are hidden when the game isn't installed).</summary>
        void Show(GameInstall game);
    }

    public partial class GamesPage : Page
    {
        AppState State { get { return AppState.Current; } }
        readonly GameProfile profile = Games.Cs2;
        bool reading;
        DateTime lastScan;

        /// <summary>The game as last found, or null.</summary>
        public GameInstall Game { get; private set; }

        public GamesPage()
        {
            InitializeComponent();
            Header.Title = profile.Name;
            lastScan = State.HasScanned ? State.ScannedAt : DateTime.MinValue;
            // A Rescan looks for the game again (installed or moved since).
            State.ResultsChanged += () =>
            {
                if (State.HasScanned && State.ScannedAt != lastScan) { lastScan = State.ScannedAt; Find(); }
            };
            Find();
        }

        /// <summary>"crashes", "checklist" or "autoexec" (from ISITCOOKED_PAGE or a finding's button).</summary>
        public void SelectTab(string name)
        {
            int i = Array.IndexOf(PageIds.GameTabs, (name ?? "").ToLowerInvariant());
            if (i >= 0) Tabs.SelectedIndex = i;
        }

        void Find()
        {
            if (reading) return;
            reading = true;
            GameInstall found = null;
            bool hasSteam = false;
            State.Background("Looking for " + profile.Name, () => { hasSteam = Steam.Root() != null; found = profile.Find(); }, ok =>
            {
                reading = false;
                Game = ok ? found : null;
                Missing.Text = Game != null ? "" : !ok ? "Couldn't read" : hasSteam ? "Not installed" : "Steam not found";
                Missing.Visibility = Game == null ? Visibility.Visible : Visibility.Collapsed;
                Tabs.Visibility = Game == null ? Visibility.Collapsed : Visibility.Visible;
                if (Game == null) return;
                foreach (TabItem t in Tabs.Items)
                {
                    var tab = t.Content as IGameTab;
                    if (tab != null) tab.Show(Game);
                }
            });
        }
    }
}
