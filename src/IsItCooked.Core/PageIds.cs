// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;

namespace IsItCooked
{
    /// <summary>
    /// Names of the app's pages and tabs, for ISITCOOKED_PAGE (screenshots and tests). The numbers from 1.x still work and
    /// open the same screen: 0 Overview, 1 Crashes, 2-7 the hardware tabs, 8-10 the stability tests, 11 About.
    /// </summary>
    public static class PageIds
    {
        public const string Overview = "overview", Crashes = "crashes", Hardware = "hardware", Tests = "tests", Settings = "settings", About = "about",
            Drivers = "drivers", Games = "games";

        static readonly string[] Numbered =
        {
            "overview", "crashes", "hardware/cpu", "hardware/gpu", "hardware/memory", "hardware/storage", "hardware/power", "hardware/fans",
            "tests/cpu", "tests/memory", "tests/drive", "about"
        };

        /// <summary>The Games page's tabs, for the game it shows (Counter-Strike 2).</summary>
        public static readonly string[] GameTabs = { "crashes", "checklist", "autoexec" };

        /// <summary>The GPU check, a tab of the stability tests added in 2.1 (the numbered tests are above).</summary>
        public const string GpuCheck = Tests + "/gpu";

        /// <summary>Every id. Pages added after 1.x go at the end: the numbers above never change.</summary>
        public static readonly string[] All = Numbered.Concat(new[] { Settings, Drivers }).Concat(GameTabs.Select(t => Games + "/" + t))
            .Concat(new[] { GpuCheck }).ToArray();

        /// <summary>A page id from a number or a name such as "hardware/gpu". Unknown or empty opens the Overview.</summary>
        public static string Parse(string value)
        {
            string v = (value ?? "").Trim().ToLowerInvariant().Replace('\\', '/').Trim('/');
            int n;
            if (int.TryParse(v, out n)) return n >= 0 && n < Numbered.Length ? Numbered[n] : Overview;
            if (All.Contains(v)) return v;
            if (v == Hardware) return "hardware/cpu";
            if (v == Tests) return "tests/cpu";
            if (v == Games) return Games + "/" + GameTabs[0];
            return Overview;
        }

        /// <summary>"hardware" for "hardware/gpu".</summary>
        public static string Section(string id) { int i = id.IndexOf('/'); return i < 0 ? id : id.Substring(0, i); }

        /// <summary>"gpu" for "hardware/gpu", or null.</summary>
        public static string Tab(string id) { int i = id.IndexOf('/'); return i < 0 ? null : id.Substring(i + 1); }
    }
}
