// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Microsoft.Win32;

namespace IsItCooked
{
    public enum ThemeChoice { System, Light, Dark }

    /// <summary>
    /// The Settings page. Stored per user under HKCU\Software\IsItCooked, next to CheckForUpdates; the uninstaller removes
    /// the whole key. Nothing here ever changes Windows itself.
    /// </summary>
    public static class AppSettings
    {
        public const string RegistryPath = @"Software\IsItCooked";

        /// <summary>Light, dark, or the same as Windows (the default).</summary>
        public static ThemeChoice Theme
        {
            get { return ParseTheme(Read("Theme")); }
            set { Write("Theme", value.ToString()); }
        }

        /// <summary>
        /// The time range the Overview, Crashes &amp; errors and the report use: the last one picked on any of those pages or
        /// in Settings. A range that follows a change ("since the GPU driver install") is stored as that, not as a date.
        /// </summary>
        public static TimeRange Range
        {
            get { return TimeRange.Parse(Read("TimeRange")); }
            set { Write("TimeRange", (value ?? TimeRange.Default).Id); }
        }

        /// <summary>"Check for updates when the app starts". Same value as before 2.0.</summary>
        public static bool CheckForUpdates
        {
            get { return Updater.AutoCheck; }
            set { Updater.AutoCheck = value; }
        }

        /// <summary>Power watch (Hardware &gt; Power) is on: it starts again with the app, so the next power cut is seen too.</summary>
        public static bool PowerWatch
        {
            get { return Read("PowerWatch") == "1"; }
            set { Write("PowerWatch", value ? "1" : "0"); }
        }

        public static ThemeChoice ParseTheme(string value)
        {
            ThemeChoice t;
            return Enum.TryParse((value ?? "").Trim(), true, out t) && Enum.IsDefined(typeof(ThemeChoice), t) ? t : ThemeChoice.System;
        }

        static string Read(string name)
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(RegistryPath)) return k == null ? null : k.GetValue(name) as string; }
            catch { return null; }
        }

        static void Write(string name, string value)
        {
            try { using (var k = Registry.CurrentUser.CreateSubKey(RegistryPath)) k.SetValue(name, value, RegistryValueKind.String); }
            catch { }
        }
    }
}
