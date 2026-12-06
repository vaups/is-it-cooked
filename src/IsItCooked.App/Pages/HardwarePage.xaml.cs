// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Windows.Controls;
using IsItCooked.Services;

namespace IsItCooked.Pages
{
    public partial class HardwarePage : Page
    {
        static readonly string[] Headers = { "CPU", "GPU", "Memory", "Storage", "Power", "Fans" };

        public HardwarePage()
        {
            InitializeComponent();
            for (int i = 0; i < HardwareSnapshot.Categories.Length; i++)
                Tabs.Items.Add(new TabItem { Header = Headers[i], Content = new HardwareTab(HardwareSnapshot.Categories[i]) });
            Tabs.SelectedIndex = 0;
            AppState.Current.Sensors.Updated += s => { if (IsVisible) ShowCurrent(s); };
        }

        HardwareTab Current { get { var t = Tabs.SelectedItem as TabItem; return t == null ? null : t.Content as HardwareTab; } }

        void ShowCurrent(HardwareSnapshot s)
        {
            var tab = Current;
            if (tab != null && s != null) tab.Show(s);
        }

        /// <summary>"cpu", "gpu", "memory", "storage", "power" or "fans" (from ISITCOOKED_PAGE).</summary>
        public void SelectTab(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            int i = Array.FindIndex(HardwareSnapshot.Categories, c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) Tabs.SelectedIndex = i;
        }

        void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.OriginalSource != Tabs) return;
            ShowCurrent(AppState.Current.Sensors.Latest);
        }
    }
}
