// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using IsItCooked.Services;

namespace IsItCooked.Pages
{
    public partial class AboutPage : Page
    {
        public AboutPage()
        {
            InitializeComponent();
            AppName.Text = AppInfo.Name;
            VersionText.Text = "Version " + AppInfo.Version;
        }

        void KoFi_Click(object sender, RoutedEventArgs e) { Links.Open(AppInfo.DonateUrl); }
        void GitHub_Click(object sender, RoutedEventArgs e) { Links.Open(AppInfo.RepoUrl); }
        void Tutorial_Click(object sender, RoutedEventArgs e) { Links.Open(AppInfo.RepoUrl + "/blob/main/docs/TUTORIAL.md"); }
        void Report_Click(object sender, RoutedEventArgs e) { Links.Open(AppInfo.RepoUrl + "/issues/new/choose"); }
    }
}
