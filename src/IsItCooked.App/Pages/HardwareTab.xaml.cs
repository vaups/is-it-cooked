// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using IsItCooked.Components;
using IsItCooked.Services;

namespace IsItCooked.Pages
{
    public partial class HardwareTab : UserControl
    {
        readonly string category;
        readonly MetricTile[] tiles;
        readonly ObservableCollection<SensorRow> rows = new ObservableCollection<SensorRow>();
        readonly Dictionary<string, SensorRow> byKey = new Dictionary<string, SensorRow>();
        readonly ObservableCollection<CoreRowView> cores = new ObservableCollection<CoreRowView>();
        string graphKey;   // the sensor the user picked; null = this tab's default
        SensorService Sensors { get { return AppState.Current.Sensors; } }

        public HardwareTab(string category)
        {
            InitializeComponent();
            this.category = category;
            tiles = HardwareSnapshot.TileLabels[category].Select(label => new MetricTile { Label = label }).ToArray();
            foreach (var t in tiles) Tiles.Children.Add(t);
            SensorTable.ItemsSource = rows;
            CoreTable.ItemsSource = cores;
            CoresSection.Visibility = category == HardwareSnapshot.Cpu ? Visibility.Visible : Visibility.Collapsed;
            Sensors.PropertyChanged += OnSensorsChanged;
            ShowRecording();
            if (category == HardwareSnapshot.Gpu)
            {
                AppState.Current.ResultsChanged += ShowFindings;
                ShowFindings();
            }
        }

        /// <summary>The GPU problems and warnings from the last scan; nothing when there are none.</summary>
        void ShowFindings()
        {
            var found = HealthSummary.ToFix(AppState.Current.Findings).Where(f => f.Area == "GPU").ToList();
            FindingsList.Findings = found;
            FoundPanel.Visibility = found.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        public string Category { get { return category; } }

        void OnSensorsChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SensorService.Recording)) ShowRecording();
        }

        void ShowRecording()
        {
            RecordButton.Content = Sensors.Recording ? "● Stop recording" : "Record";
        }

        /// <summary>Called once a second with the latest readings while this tab is showing.</summary>
        public void Show(HardwareSnapshot s)
        {
            List<TileState> states;
            if (s.Tiles.TryGetValue(category, out states))
                for (int i = 0; i < tiles.Length && i < states.Count; i++) tiles[i].Show(states[i]);

            bool needDriver = Sensors.Ready && !Sensors.CpuSensorsOk &&
                (category == HardwareSnapshot.Cpu || category == HardwareSnapshot.Power || category == HardwareSnapshot.Fans);
            DriverButton.Visibility = needDriver ? Visibility.Visible : Visibility.Collapsed;
            Missing.Text = needDriver ? Sensors.Missing : "";
            Missing.Visibility = Missing.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            var list = s.RowsFor(category);
            if (!list.Select(r => r.Key).SequenceEqual(rows.Select(r => r.Key)))
            {
                rows.Clear(); byKey.Clear();
                foreach (var r in list) { var row = new SensorRow(r); rows.Add(row); byKey[r.Key] = row; }
            }
            foreach (var r in list) byKey[r.Key].Update(r);
            NoSensors.Text = list.Count == 0 ? "None" : "";
            NoSensors.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (category == HardwareSnapshot.Cpu)
            {
                while (cores.Count > s.Cores.Count) cores.RemoveAt(cores.Count - 1);
                while (cores.Count < s.Cores.Count) cores.Add(new CoreRowView());
                for (int i = 0; i < s.Cores.Count; i++) cores[i].Update(s.Cores[i]);
            }

            ShowGraph(s);
        }

        void ShowGraph(HardwareSnapshot s)
        {
            Reading r = null;
            if (graphKey != null) r = s.Readings.FirstOrDefault(x => x.Key == graphKey);
            if (r == null) s.DefaultGraph.TryGetValue(category, out r);
            if (r == null) { GraphTitle.Text = "Graph"; Graph.Show(null, null); return; }
            GraphTitle.Text = r.Name + "  ·  " + r.Device;
            Graph.Show(r, Sensors.History.Get(r.Key));
        }

        void SensorTable_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var row = SensorTable.SelectedItem as SensorRow;
            if (row == null) return;
            graphKey = row.Key;
            if (Sensors.Latest != null) ShowGraph(Sensors.Latest);
        }

        void Reset_Click(object sender, RoutedEventArgs e) { Sensors.ResetMinMax(); }

        void Record_Click(object sender, RoutedEventArgs e) { AppState.Current.Status = Sensors.ToggleRecording(); }

        async void Driver_Click(object sender, RoutedEventArgs e) { await SensorDriver.OfferAsync(); }
    }
}
