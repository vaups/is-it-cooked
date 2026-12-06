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
            Header.Title = "About " + AppInfo.Name;
            AppName.Text = AppInfo.Name;
            VersionText.Text = "Version " + AppInfo.Version + "  ·  Find out before it is.";
            LicenseText.Text = AppInfo.Name + " is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License " +
                "as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. It is distributed in " +
                "the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR " +
                "PURPOSE. The source code is on GitHub.";
        }

        void KoFi_Click(object sender, RoutedEventArgs e) { Links.Open(AppInfo.DonateUrl); }
        void GitHub_Click(object sender, RoutedEventArgs e) { Links.Open(AppInfo.RepoUrl); }
        void Tutorial_Click(object sender, RoutedEventArgs e) { Links.Open(AppInfo.RepoUrl + "/blob/main/docs/TUTORIAL.md"); }
        void Report_Click(object sender, RoutedEventArgs e) { Links.Open(AppInfo.RepoUrl + "/issues/new/choose"); }
    }
}
