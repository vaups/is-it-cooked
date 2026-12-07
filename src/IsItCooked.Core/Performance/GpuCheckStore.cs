// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;

namespace IsItCooked
{
    /// <summary>
    /// The saved GPU checks: one plain-text CSV file per check in %LOCALAPPDATA%\IsItCooked\GpuChecks, named after its start
    /// (yyyyMMdd-HHmmss.csv). Keeps the newest <see cref="Keep"/> unpinned checks; pinned ones stay until deleted by hand.
    /// Files from other people are only read: over <see cref="MaxFileBytes"/> they're refused, bad lines are skipped, and
    /// nothing in them is run or opened. Methods that take a folder use <see cref="Folder"/> when it's null.
    /// </summary>
    public static class GpuCheckStore
    {
        /// <summary>Puts the app's data somewhere else, so tests and manual testing never touch the real folder.</summary>
        public const string DataDirVariable = "ISITCOOKED_DATA_DIR";
        /// <summary>How many unpinned checks are kept.</summary>
        public const int Keep = 50;
        /// <summary>Bigger files are refused. An hour-long check is about 250 KB.</summary>
        public const long MaxFileBytes = 5L * 1024 * 1024;

        /// <summary>%LOCALAPPDATA%\IsItCooked, or the folder in ISITCOOKED_DATA_DIR. The uninstaller removes it.</summary>
        public static string DataDir
        {
            get
            {
                string over = Environment.GetEnvironmentVariable(DataDirVariable);
                if (!string.IsNullOrWhiteSpace(over)) return over.Trim();
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IsItCooked");
            }
        }

        /// <summary>Where the checks are: DataDir\GpuChecks.</summary>
        public static string Folder { get { return Path.Combine(DataDir, "GpuChecks"); } }

        // ---- the file format, without the disk ----

        /// <summary>Writes the header lines, then the column names and one line per sample.</summary>
        public static void Write(TextWriter w, GpuCheckFile check)
        {
            // Placeholder until 2.1B.
        }

        /// <summary>A check from its text, or null when it isn't a check file. Bad lines are skipped.</summary>
        public static GpuCheckFile Read(TextReader r)
        {
            return null;   // placeholder until 2.1B
        }

        // ---- the folder ----

        /// <summary>Every saved check's header, newest first. Samples aren't read.</summary>
        public static List<GpuCheckInfo> List(string folder = null)
        {
            return new List<GpuCheckInfo>();   // placeholder until 2.1B
        }

        /// <summary>A saved check with its samples, or null (missing, too big, not a check file).</summary>
        public static GpuCheckFile Load(string path)
        {
            return null;   // placeholder until 2.1B
        }

        /// <summary>Saves a new check, then keeps the newest <see cref="Keep"/> unpinned ones. Returns its path, or null when it couldn't be written.</summary>
        public static string Save(GpuCheckFile check, string folder = null)
        {
            return null;   // placeholder until 2.1B
        }

        /// <summary>Pins or unpins a saved check. False when it couldn't be changed.</summary>
        public static bool SetPinned(string path, bool pinned)
        {
            return false;   // placeholder until 2.1B
        }

        /// <summary>Adds, changes or (with an empty note) removes a saved check's note. False when it couldn't be changed.</summary>
        public static bool SetNote(string path, string note)
        {
            return false;   // placeholder until 2.1B
        }

        /// <summary>Deletes one check. False when it couldn't be deleted.</summary>
        public static bool Delete(string path)
        {
            return false;   // placeholder until 2.1B
        }

        /// <summary>Deletes every check, pinned ones too (Clear all). Returns how many it deleted.</summary>
        public static int ClearAll(string folder = null)
        {
            return 0;   // placeholder until 2.1B
        }

        /// <summary>Deletes the oldest unpinned checks beyond <see cref="Keep"/>. Returns how many it deleted.</summary>
        public static int Prune(string folder = null)
        {
            return 0;   // placeholder until 2.1B
        }

        /// <summary>
        /// Copies a check to Documents (or <paramref name="toFolder"/>) as IsItCooked-gpu-check-&lt;date&gt;.csv, ready to send.
        /// Returns the copy's path, or null.
        /// </summary>
        public static string Export(string path, string toFolder = null)
        {
            return null;   // placeholder until 2.1B
        }

        /// <summary>
        /// A check file someone sent (Open file…): read-only (<see cref="GpuCheckInfo.ReadOnly"/>) and never added to the list.
        /// Null when it's too big, unreadable or not a check file.
        /// </summary>
        public static GpuCheckFile Open(string path)
        {
            return null;   // placeholder until 2.1B
        }
    }
}
