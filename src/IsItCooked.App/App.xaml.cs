// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Windows;
using System.Windows.Threading;

namespace IsItCooked
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += OnError;
            Components.Accessibility.Install();
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }

        /// <summary>A bug shouldn't take the whole app down mid-test: say what happened and carry on.</summary>
        static void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            try
            {
                MessageBox.Show(Current.MainWindow, "Something went wrong:\n\n" + e.Exception.Message +
                    "\n\nThe app keeps running. If it happens again, please report it (About & support > Report a problem).",
                    AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception) { }
        }
    }
}
