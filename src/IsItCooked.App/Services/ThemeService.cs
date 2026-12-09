// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Media;
using IsItCooked.Components;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace IsItCooked.Services
{
    /// <summary>Light, dark, or the same as Windows (and following it when Windows switches). Keeps the brand blue as the accent.</summary>
    public static class ThemeService
    {
        static Window window;
        static bool hooked, watching;

        public static void Init(Window w)
        {
            window = w;
            if (!hooked)
            {
                hooked = true;
                ApplicationThemeManager.Changed += (theme, accent) => AfterChange(theme);
            }
            Apply(AppSettings.Theme);
        }

        public static void Apply(ThemeChoice choice)
        {
            if (choice == ThemeChoice.System)
            {
                ApplicationThemeManager.ApplySystemTheme(false);
                if (window != null && !watching) { SystemThemeWatcher.Watch(window, WindowBackdropType.Mica, false); watching = true; }
            }
            else
            {
                // Only stop watching what is being watched: WPF UI throws for a window that isn't loaded yet (a saved
                // Light or Dark choice is applied while the window is still being built).
                if (window != null && watching && window.IsLoaded) { SystemThemeWatcher.UnWatch(window); watching = false; }
                ApplicationThemeManager.Apply(choice == ThemeChoice.Light ? ApplicationTheme.Light : ApplicationTheme.Dark, WindowBackdropType.Mica, false);
            }
            AfterChange(ApplicationThemeManager.GetAppTheme());
        }

        static void AfterChange(ApplicationTheme theme)
        {
            bool dark = theme != ApplicationTheme.Light;
            ApplicationAccentColorManager.Apply(Brand.AccentColor, dark ? ApplicationTheme.Dark : ApplicationTheme.Light, false, false);
            var res = Application.Current.Resources;
            Color text = res["TextFillColorPrimary"] is Color ? (Color)res["TextFillColorPrimary"] : (dark ? Colors.White : Color.FromRgb(27, 27, 27));
            Color muted = res["TextFillColorSecondary"] is Color ? (Color)res["TextFillColorSecondary"] : (dark ? Color.FromRgb(200, 200, 200) : Color.FromRgb(96, 96, 96));
            Brand.Apply(dark, text, muted);

            // Selection is a full fill, a step stronger than the hover fill, never a bar on the side. WPF UI's menu draws a
            // bar next to the open page and fills it like a hovered one: the bar goes, the fill is this one.
            var selected = new SolidColorBrush(dark ? Color.FromArgb(0x1C, 255, 255, 255) : Color.FromArgb(0x12, 0, 0, 0));
            selected.Freeze();
            res["SelectedFillBrush"] = selected;
            res["NavigationViewItemBackgroundSelected"] = selected;
            res["NavigationViewSelectionIndicatorForeground"] = Brushes.Transparent;
        }
    }
}
