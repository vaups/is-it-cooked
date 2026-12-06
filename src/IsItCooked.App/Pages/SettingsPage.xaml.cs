// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using IsItCooked.Services;

namespace IsItCooked.Pages
{
    public partial class SettingsPage : Page
    {
        bool ready;

        public SettingsPage()
        {
            InitializeComponent();
            DataContext = AppState.Current;
            var theme = AppSettings.Theme;
            ThemeSystem.IsChecked = theme == ThemeChoice.System;
            ThemeLight.IsChecked = theme == ThemeChoice.Light;
            ThemeDark.IsChecked = theme == ThemeChoice.Dark;
            AutoCheck.IsChecked = AppSettings.CheckForUpdates;
            RangeBox.ItemsSource = TimeRange.Presets;
            RangeBox.SelectedItem = AppSettings.DefaultRange;
            ready = true;
        }

        void Theme_Checked(object sender, RoutedEventArgs e)
        {
            if (!ready) return;
            var choice = ThemeLight.IsChecked == true ? ThemeChoice.Light : ThemeDark.IsChecked == true ? ThemeChoice.Dark : ThemeChoice.System;
            AppSettings.Theme = choice;
            ThemeService.Apply(choice);
        }

        void AutoCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (ready) AppSettings.CheckForUpdates = AutoCheck.IsChecked == true;
        }

        void RangeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var range = RangeBox.SelectedItem as TimeRange;
            if (ready && range != null) AppSettings.DefaultRange = range;
        }
    }
}
