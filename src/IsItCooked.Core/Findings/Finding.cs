// SPDX-License-Identifier: GPL-3.0-or-later
namespace IsItCooked
{
    /// <summary>One line under "What we found" on the Overview page.</summary>
    public class Finding
    {
        public int Level;      // 0 OK, 1 info, 2 warning, 3 problem
        public string Area, Title, Detail;
        public Finding(int level, string area, string title, string detail) { Level = level; Area = area; Title = title; Detail = detail; }
        public string Icon { get { return Level == 0 ? "OK" : Level == 1 ? "info" : Level == 2 ? "WARN" : "PROBLEM"; } }
    }
}
