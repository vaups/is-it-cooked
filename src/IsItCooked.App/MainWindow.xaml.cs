// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Threading;
using IsItCooked.Components;
using IsItCooked.Pages;
using IsItCooked.Services;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Controls;

namespace IsItCooked
{
    public partial class MainWindow : FluentWindow
    {
        readonly PageProvider pages = new PageProvider();
        AppState State { get { return AppState.Current; } }

        public MainWindow()
        {
            InitializeComponent();
            DataContext = State;
            ThemeService.Init(this);

            // Fit small or scaled screens: a 1080p screen at 150% leaves about 1280 x 690 for apps.
            var work = SystemParameters.WorkArea;
            MinWidth = Math.Min(MinWidth, work.Width); MinHeight = Math.Min(MinHeight, work.Height);
            Width = Math.Min(Width, work.Width); Height = Math.Min(Height, work.Height);

            AdminText.Text = State.IsAdmin ? "● Admin" : "● Limited mode";
            AdminText.Foreground = State.IsAdmin ? Brand.Good : Brand.Warn;
            AdminText.ToolTip = State.IsAdmin ? null : "Some sensors, crash dumps and drive details need admin.";
            RestartAsAdmin.Visibility = State.IsAdmin ? Visibility.Collapsed : Visibility.Visible;

            // Screen readers read the status line out when it changes (WPF doesn't raise the live-region event by itself).
            State.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName != nameof(AppState.Status)) return;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                    (UIElementAutomationPeer.FromElement(StatusText) ?? UIElementAutomationPeer.CreatePeerForElement(StatusText))
                        ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged)));
            };

            Nav.SetPageProviderService(pages);
            // The Games page too: its checklist notes temperatures while the game runs.
            Nav.Navigated += (s, e) => State.Sensors.Wanted = e.Page is OverviewPage || e.Page is HardwarePage || e.Page is GamesPage;
            // A click on the Overview's timeline opens Crashes & errors at that bar's events.
            State.ShowCrashesRequested += (from, to) =>
            {
                Nav.Navigate(typeof(CrashesPage));
                pages.Get<CrashesPage>().SelectPeriod(from, to);
            };
            // A link on an Overview card ("CPU: turn on") opens its page.
            State.OpenPageRequested += Open;
            Loaded += OnLoaded;
            Closing += (s, e) => State.Shutdown();
        }

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            // ISITCOOKED_PAGE opens a page directly: a 1.x number or a name such as "hardware/gpu" (screenshots and tests).
            Open(PageIds.Parse(Environment.GetEnvironmentVariable("ISITCOOKED_PAGE")));
            State.Rescan();
            State.ReloadGpuChecks();
            State.Sensors.Start();
            if (Updater.AutoCheck)
            {
                var delay = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };   // let the first scan get going first
                delay.Tick += (s2, e2) => { delay.Stop(); State.Updates.Check(false); };
                delay.Start();
            }
        }

        /// <summary>Opens a page (and tab) by its id, such as "overview" or "tests/memory".</summary>
        public void Open(string id)
        {
            switch (PageIds.Section(id))
            {
                case PageIds.Crashes: Nav.Navigate(typeof(CrashesPage)); break;
                case PageIds.Hardware: Nav.Navigate(typeof(HardwarePage)); pages.Get<HardwarePage>().SelectTab(PageIds.Tab(id)); break;
                case PageIds.Drivers: Nav.Navigate(typeof(DriversPage)); break;
                case PageIds.Tests: Nav.Navigate(typeof(TestsPage)); pages.Get<TestsPage>().SelectTab(PageIds.Tab(id)); break;
                case PageIds.Games: Nav.Navigate(typeof(GamesPage)); pages.Get<GamesPage>().SelectTab(PageIds.Tab(id)); break;
                case PageIds.Settings: Nav.Navigate(typeof(SettingsPage)); break;
                case PageIds.About: Nav.Navigate(typeof(AboutPage)); break;
                default: Nav.Navigate(typeof(OverviewPage)); break;
            }
        }

        void UpdateLink_Click(object sender, RoutedEventArgs e)
        {
            Nav.Navigate(typeof(OverviewPage));
            if (State.Updates.IsAvailable) State.Updates.BannerVisible = true;
        }

        void RestartAsAdmin_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo(Updater.ExePath) { Verb = "runas", UseShellExecute = true });
                Close();
            }
            catch (Exception) { }   // the user said no to the Windows prompt
        }

        /// <summary>One instance of each page for the app's lifetime, so a page keeps its state when you come back to it.</summary>
        sealed class PageProvider : INavigationViewPageProvider
        {
            readonly Dictionary<Type, object> made = new Dictionary<Type, object>();

            public object GetPage(Type pageType)
            {
                object page;
                if (!made.TryGetValue(pageType, out page)) { page = Activator.CreateInstance(pageType); made[pageType] = page; }
                return page;
            }

            public T Get<T>() where T : class { return (T)GetPage(typeof(T)); }
        }
    }
}
