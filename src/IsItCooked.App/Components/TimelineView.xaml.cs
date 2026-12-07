// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace IsItCooked.Components
{
    /// <summary>The crash timeline panel. The page builds the <see cref="Timeline"/> and handles <see cref="Activated"/>.</summary>
    public partial class TimelineView : UserControl
    {
        DateTime now = DateTime.Now;

        public TimelineView()
        {
            InitializeComponent();
            Plot.CurrentChanged += b => ShowReadout(b);
            Plot.Activated += b => Activated?.Invoke(b);
            ShowReadout(null);
        }

        /// <summary>A bar was clicked, or Enter pressed on it.</summary>
        public event Action<TimelineBucket> Activated;

        /// <summary>The hint on the right of the title ("Click a bar to see its events").</summary>
        public string HintText { get { return Hint.Text; } set { Hint.Text = value; } }

        bool compact;
        /// <summary>A shorter chart and a one-line readout, for pages where the list below needs the room (Crashes &amp; errors).</summary>
        public bool Compact
        {
            get { return compact; }
            set
            {
                compact = value;
                Plot.Height = value ? 64 : 104;
                Readout.TextWrapping = value ? TextWrapping.NoWrap : TextWrapping.Wrap;
                Readout.TextTrimming = value ? TextTrimming.CharacterEllipsis : TextTrimming.None;
                Outline.Padding = value ? new Thickness(16, 10, 16, 8) : new Thickness(16, 12, 16, 12);
            }
        }

        public void Show(Timeline timeline, DateTime at)
        {
            now = at;
            Title.Text = timeline == null ? "Crashes and errors" : "Crashes and errors per " + timeline.UnitName;
            bool other = false;
            if (timeline != null) foreach (var b in timeline.Buckets) if (b.Other > 0) { other = true; break; }
            OtherSwatch.Visibility = OtherText.Visibility = other ? Visibility.Visible : Visibility.Collapsed;
            Plot.Show(timeline, at);
            AutomationProperties.SetHelpText(Plot, timeline == null ? "" :
                timeline.Summary(at) + " Left and Right arrows pick a " + timeline.UnitName + ", Ctrl+arrows jump to the next one with events, Enter shows its events.");
        }

        void ShowReadout(TimelineBucket b)
        {
            var data = Plot.Data;
            string text = b != null ? b.Describe(now) : data != null ? data.Summary(now) + Changes(data) : "Scanning...";
            if (Readout.Text == text) return;
            Readout.Text = text;
            Readout.ToolTip = compact ? text : null;   // the one-line readout may be cut short
            // Screen readers announce the line as the keyboard moves over the columns.
            if (b != null && Plot.IsKeyboardFocused)
                (UIElementAutomationPeer.FromElement(Readout) ?? UIElementAutomationPeer.CreatePeerForElement(Readout))
                    ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        /// <summary>" Changes: NVIDIA driver 621.47 installed Dec 6, 02:27." for the big changes in the range (not the monthly updates).</summary>
        string Changes(Timeline t)
        {
            var parts = new List<string>();
            foreach (var c in t.Changes) if (c.Kind != ChangeKind.WindowsUpdate) parts.Add(c.Describe(now));
            if (parts.Count == 0) return "";
            if (parts.Count > 3) parts = parts.GetRange(parts.Count - 3, 3);
            return " Changes: " + string.Join("; ", parts) + ".";
        }
    }
}
