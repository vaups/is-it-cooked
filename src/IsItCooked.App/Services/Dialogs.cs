// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace IsItCooked.Services
{
    /// <summary>Questions and notices in the app's own style.</summary>
    public static class Dialogs
    {
        static Wpf.Ui.Controls.MessageBox Box(string title, string text)
        {
            var box = new Wpf.Ui.Controls.MessageBox
            {
                Title = title,
                Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 },
                Owner = Application.Current == null ? null : Application.Current.MainWindow,
                ShowInTaskbar = false,
            };
            // Screen readers announce the dialog by its title ("Save autoexec.cfg?"), not by the whole message.
            AutomationProperties.SetName(box, title);
            return box;
        }

        /// <summary>
        /// True when the user picks <paramref name="yes"/>. With <paramref name="safe"/>, <paramref name="no"/> has the focus and
        /// Enter: for deleting, so a stray key press never confirms.
        /// </summary>
        public static async Task<bool> Confirm(string title, string text, string yes, string no, bool safe = false)
        {
            var box = Box(title, text);
            box.PrimaryButtonText = yes;
            box.CloseButtonText = no;
            if (safe) box.Loaded += (s, e) => MakeDefault(box, no, yes);
            var result = await box.ShowDialogAsync(true, CancellationToken.None);
            return result == Wpf.Ui.Controls.MessageBoxResult.Primary;
        }

        /// <summary>Gives the button labelled <paramref name="label"/> the focus and Enter, and takes Enter from <paramref name="other"/>.</summary>
        static void MakeDefault(DependencyObject root, string label, string other)
        {
            Button chosen = null;
            foreach (var b in Buttons(root))
            {
                string content = b.Content as string;
                if (content == other) b.IsDefault = false;
                else if (content == label) chosen = b;
            }
            if (chosen == null) return;
            chosen.IsDefault = true;
            chosen.Focus();
        }

        static IEnumerable<Button> Buttons(DependencyObject parent)
        {
            int n = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < n; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                var b = child as Button;
                if (b != null) yield return b;
                foreach (var inner in Buttons(child)) yield return inner;
            }
        }

        public static async Task Inform(string title, string text)
        {
            var box = Box(title, text);
            box.CloseButtonText = "OK";
            await box.ShowDialogAsync(true, CancellationToken.None);
        }
    }

    public static class ClipboardText
    {
        /// <summary>Puts text on the clipboard; false if it couldn't. Another app can hold the clipboard for a moment, so it tries a few times.</summary>
        public static bool Copy(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < 5; i++)
            {
                try { Clipboard.SetDataObject(text, true); return true; }
                catch (Exception) { Thread.Sleep(40); }
            }
            return false;
        }
    }

    public static class Links
    {
        /// <summary>Opens a web page in the user's normal browser. Going through Explorer means the browser doesn't
        /// inherit administrator rights when the app itself runs as admin.</summary>
        public static void Open(string url)
        {
            try { Process.Start("explorer.exe", "\"" + url + "\""); }
            catch { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }
        }
    }
}
