// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Windows.Controls;

namespace IsItCooked.Pages
{
    public partial class TestsPage : Page
    {
        public TestsPage() { InitializeComponent(); }

        /// <summary>"cpu", "memory", "drive" or "gpu" (from ISITCOOKED_PAGE, or a GPU check marker).</summary>
        public void SelectTab(string name)
        {
            int i = Array.IndexOf(new[] { "cpu", "memory", "drive", "gpu" }, (name ?? "").ToLowerInvariant());
            if (i >= 0) Tabs.SelectedIndex = i;
        }
    }

    /// <summary>What the three test tabs share: the Result tile and the live log.</summary>
    static class TestView
    {
        public static TileState Result(bool hasRun, bool running, long errors)
        {
            var t = new TileState { Label = "Result" };
            if (!hasRun) { t.Value = "Not run"; t.Sub = ""; t.Tone = Tone.Muted; }
            else if (running)
            {
                t.Value = errors == 0 ? "Running..." : "Unstable";
                t.Sub = errors == 0 ? "" : Dates.Count(errors, "error");
                t.Tone = errors == 0 ? Tone.Accent : Tone.Bad;
            }
            else
            {
                t.Value = errors == 0 ? "PASS" : "FAIL";
                t.Sub = errors == 0 ? "" : Dates.Count(errors, "error");
                t.Tone = errors == 0 ? Tone.Good : Tone.Bad;
            }
            return t;
        }

        public static TileState Text(string label, string value, string sub)
        {
            return new TileState { Label = label, Value = value, Sub = sub ?? "", Tone = Tone.Normal };
        }

        public static string Elapsed(DateTime started) { return (DateTime.Now - started).ToString(@"hh\:mm\:ss"); }

        /// <summary>Shows a test's log in a text box and keeps it scrolled to the newest line.</summary>
        public static void Attach(Services.TestLog log, TextBox box)
        {
            box.Text = log.Text;
            box.ScrollToEnd();
            log.LineAdded += line => { box.AppendText(line + Environment.NewLine); box.ScrollToEnd(); };
        }

        public static int Number(Wpf.Ui.Controls.NumberBox box, int fallback)
        {
            double v = box.Value ?? fallback;
            v = Math.Max(box.Minimum, Math.Min(box.Maximum, v));
            return (int)Math.Round(v);
        }
    }
}
