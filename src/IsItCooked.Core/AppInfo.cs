// SPDX-License-Identifier: GPL-3.0-or-later
namespace IsItCooked
{
    /// <summary>Name, version and links shown in the app (About page) and used by the "Report a problem" button.</summary>
    public static class AppInfo
    {
        public const string Name = "Is It Cooked?";
        public const string RepoUrl = "https://github.com/vaups/is-it-cooked";
        public const string DonateUrl = "https://ko-fi.com/vaups";

        public static string Version
        {
            get { var v = typeof(AppInfo).Assembly.GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }
    }
}
