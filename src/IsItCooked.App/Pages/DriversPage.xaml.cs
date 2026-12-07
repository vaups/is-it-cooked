// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IsItCooked.Components;
using IsItCooked.Services;

namespace IsItCooked.Pages
{
    public partial class DriversPage : Page
    {
        AppState State { get { return AppState.Current; } }
        PcIdentity pc;
        bool reading;
        /// <summary>The scan the drivers were last read with: a Rescan reads them again (a new GPU driver, say).</summary>
        DateTime lastScan;

        public DriversPage()
        {
            InitializeComponent();
            lastScan = State.HasScanned ? State.ScannedAt : DateTime.MinValue;
            State.ResultsChanged += OnResults;
            Read();
        }

        /// <summary>After a scan or a change of the time range: a new scan reads the drivers again; a new range only
        /// changes whether the BIOS update is optional.</summary>
        void OnResults()
        {
            bool rescanned = lastScan != DateTime.MinValue && State.ScannedAt != lastScan;
            if (State.HasScanned) lastScan = State.ScannedAt;
            if (rescanned) Read();
            else Show();
        }

        void Read()
        {
            if (reading) return;
            reading = true;
            PcIdentity found = null;
            State.Background("Reading BIOS and drivers", () => found = PcIdentity.Read(), ok =>
            {
                reading = false;
                if (ok) pc = found;
                Show();
            });
        }

        void Show()
        {
            if (pc == null)
            {
                Loading.Text = reading ? "Reading..." : "Couldn't read";
                return;
            }
            var now = DateTime.Now;
            // Whether to update needs the scan's hardware errors; until it's done, say nothing rather than guess.
            var advice = State.HasScanned ? BiosAdvice.Decide(pc.BiosDate, now, State.Events, State.Dumps, State.Cutoff) : null;
            RowsList.ItemsSource = DriversView.Rows(pc, now).Select(r => new RowView(r, r.Label == "BIOS" ? advice : null)).ToList();
            Loading.Visibility = Visibility.Collapsed;

            var link = BoardSupport.Plan(pc);
            Toolbar.Visibility = link == null ? Visibility.Collapsed : Visibility.Visible;
            if (link != null)
            {
                string tip = "Opens " + BoardSupport.Site(link) + (BoardSupport.UsesSerial(link) ? " with this PC's service tag" : "");
                DownloadsButton.ToolTip = tip;
                System.Windows.Automation.AutomationProperties.SetHelpText(DownloadsButton, tip);
            }
            GuidePanel.Visibility = pc.IsVirtual ? Visibility.Collapsed : Visibility.Visible;
            Steps.ItemsSource = DriversView.GuideSteps(pc).Select((s, i) => new StepView(i + 1, s)).ToList();
        }

        /// <summary>Opens the maker's BIOS page in the browser. Only here, on the click, is the serial number read (for
        /// makers whose page needs it); it goes into that one address and is not kept, shown or logged.</summary>
        void Downloads_Click(object sender, RoutedEventArgs e)
        {
            if (pc == null) return;
            string url = BoardSupport.BiosPage(pc, ServiceTag.Read);
            if (url != null) Links.Open(url);
        }

        /// <summary>A row as the list shows it (bindings need properties).</summary>
        public sealed class RowView
        {
            public RowView(InfoRow row, BiosAdvice advice)
            {
                Label = row.Label; Value = row.Value;
                if (advice != null)
                {
                    Detail = advice.Text; Reason = advice.Reason; Tone = advice.Tone; IsStatus = true;
                }
                else
                {
                    Detail = row.Detail; Tone = Tone.Muted;
                }
            }

            public string Label { get; }
            public string Value { get; }
            public string Detail { get; }
            /// <summary>Why the update is optional or not, for the tooltip.</summary>
            public string Reason { get; }
            public Tone Tone { get; }
            public bool IsStatus { get; }
            public bool HasDetail { get { return !string.IsNullOrEmpty(Detail); } }
            public Brush DetailBrush { get { return IsStatus ? Brand.For(Tone) : Brand.Muted; } }
        }

        public sealed class StepView
        {
            public StepView(int number, string text) { Number = number + "."; Text = text; }
            public string Number { get; }
            public string Text { get; }
        }
    }
}
