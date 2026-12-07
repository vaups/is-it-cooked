// SPDX-License-Identifier: GPL-3.0-or-later
using System;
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
            Plot.CheckActivated += c => CheckActivated?.Invoke(c);
            ShowReadout(null);
        }

        /// <summary>A bar was clicked, or Enter pressed on it.</summary>
        public event Action<TimelineBucket> Activated;
        /// <summary>A GPU check's marker was clicked, or G pressed on its column.</summary>
        public event Action<GpuCheckMarker> CheckActivated;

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
            Title.Text = timeline == null ? "Crashes" : "Crashes per " + timeline.UnitName;
            bool other = false;
            if (timeline != null) foreach (var b in timeline.Buckets) if (b.Other > 0) { other = true; break; }
            OtherSwatch.Visibility = OtherText.Visibility = other ? Visibility.Visible : Visibility.Collapsed;
            Plot.Show(timeline, at);
            // Screen readers only: how to use the keys. Click a bar (or Enter) to see its events.
            AutomationProperties.SetHelpText(Plot, timeline == null ? "" :
                (timeline.Summary(at) + " Left and Right arrows pick a " + timeline.UnitName + ", Ctrl+arrows jump to the next one with crashes, Enter shows them." +
                 (timeline.Checks.Count > 0 ? " G opens its GPU check." : "")).TrimStart());
        }

        void ShowReadout(TimelineBucket b)
        {
            var data = Plot.Data;
            string text = b != null ? b.Describe(now) : data != null ? data.Summary(now) : "";
            if (Readout.Text == text) return;
            Readout.Text = text;
            Readout.ToolTip = compact ? text : null;   // the one-line readout may be cut short
            // Screen readers announce the line as the keyboard moves over the columns.
            if (b != null && Plot.IsKeyboardFocused)
                (UIElementAutomationPeer.FromElement(Readout) ?? UIElementAutomationPeer.CreatePeerForElement(Readout))
                    ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
