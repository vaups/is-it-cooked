// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using IsItCooked.Services;
using Wpf.Ui.Controls;

namespace IsItCooked.Pages
{
    /// <summary>
    /// Games > Checklist. Reads the PC on a background thread (registry, power plan, process names) when the game is found
    /// and every few seconds while showing; adds the temperatures seen while playing and the last memory test. Read only.
    /// </summary>
    public partial class GameChecklistTab : UserControl, IGameTab
    {
        static readonly TimeSpan Every = TimeSpan.FromSeconds(5);
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = Every };
        readonly ObservableCollection<RowView> rows = new ObservableCollection<RowView>();
        bool reading;
        AppState State { get { return AppState.Current; } }

        public GameChecklistTab()
        {
            InitializeComponent();
            RowsList.ItemsSource = rows;
            timer.Tick += (s, e) => Refresh();
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible) { Refresh(); timer.Start(); }
                else timer.Stop();
            };
        }

        public void Show(GameInstall game) { Refresh(); }

        void Refresh()
        {
            if (reading) return;
            reading = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                ChecklistInputs x = null;
                try { x = GameChecklist.Read(); } catch { }
                AppState.Ui(() => { reading = false; Show(x); });
            });
        }

        void Show(ChecklistInputs x)
        {
            if (x == null)
            {
                if (rows.Count == 0) Loading.Text = "Couldn't read";
                return;
            }
            x.Temps = State.Sensors.GameTemps.Peak;
            var m = State.Tests.Memory;
            x.Memory = m == null ? MemoryTestState.NotRun : GameChecklist.MemoryState(true, m.Running, m.Errors, m.Pass);
            x.MemoryErrors = m == null ? 0 : m.Errors;

            var list = GameChecklist.Evaluate(x);
            // Update the rows in place, so a focused button keeps its focus every refresh.
            if (!list.Select(r => r.Id).SequenceEqual(rows.Select(r => r.Id)))
            {
                rows.Clear();
                foreach (var r in list) rows.Add(new RowView(r.Id));
            }
            for (int i = 0; i < list.Count; i++) rows[i].Update(list[i]);
            Loading.Visibility = Visibility.Collapsed;
        }

        /// <summary>Only on a click: Windows Settings opens on its page, or the app moves to the memory test.</summary>
        void Action_Click(object sender, RoutedEventArgs e)
        {
            var row = (sender as FrameworkElement)?.DataContext as RowView;
            var action = row == null ? null : row.Action;
            if (action == null || string.IsNullOrEmpty(action.Target)) return;
            if (action.Kind == ActionKind.OpenUrl && LinkTable.CanOpen(action.Target)) Links.Open(action.Target);
            else if (action.Kind == ActionKind.OpenPage) State.OpenPage(action.Target);
        }

        /// <summary>A row as the list shows it. Changes in place on each refresh.</summary>
        public sealed class RowView : ObservableObject
        {
            public RowView(string id) { Id = id; }

            public string Id { get; }
            public string NameId { get { return "Name_" + Id; } }
            public string StatusId { get { return "Status_" + Id; } }
            public string ValueId { get { return "Value_" + Id; } }
            public string ActionId { get { return "Action_" + Id; } }

            string name, status, shown, tip;
            Tone tone;
            FindingAction action;

            public string Name { get { return name; } private set { SetProperty(ref name, value); } }
            public string Status { get { return status; } private set { SetProperty(ref status, value); } }
            public string Value { get { return shown; } private set { SetProperty(ref shown, value); } }
            /// <summary>Details on hover; null for none (an empty string would show an empty tooltip).</summary>
            public string Tip { get { return tip; } private set { SetProperty(ref tip, value); } }
            public Tone Tone { get { return tone; } private set { SetProperty(ref tone, value); } }

            public FindingAction Action
            {
                get { return action; }
                private set
                {
                    if (!SetProperty(ref action, value)) return;
                    OnPropertyChanged(nameof(HasAction)); OnPropertyChanged(nameof(ActionLabel)); OnPropertyChanged(nameof(ActionSymbol));
                    OnPropertyChanged(nameof(ActionTip)); OnPropertyChanged(nameof(ActionHelp)); OnPropertyChanged(nameof(ActionName));
                }
            }

            public bool HasAction { get { return action != null; } }
            public string ActionLabel { get { return action == null ? null : action.Label; } }
            public SymbolRegular ActionSymbol
            {
                get { return action != null && action.Kind == ActionKind.OpenPage ? SymbolRegular.ArrowRight24 : SymbolRegular.Settings24; }
            }
            /// <summary>The Settings page a click opens, so people can see it before they click.</summary>
            public string ActionTip { get { return action == null || action.Kind == ActionKind.OpenPage ? null : action.Target; } }
            public string ActionHelp
            {
                get { return action == null ? null : action.Kind == ActionKind.OpenPage ? "Opens this page of the app" : "Opens " + action.Target; }
            }
            /// <summary>What a screen reader says: "Game Mode settings", not three times "Settings".</summary>
            public string ActionName
            {
                get { return action == null ? null : action.Kind == ActionKind.OpenPage ? action.Label + " " + Name.ToLowerInvariant() : Name + " " + action.Label.ToLowerInvariant(); }
            }

            public void Update(CheckRow r)
            {
                Name = r.Name;
                Status = r.Status;
                Value = r.Value ?? "";
                Tip = string.IsNullOrEmpty(r.Tip) ? null : r.Tip;
                Tone = r.Tone;
                if (!Same(action, r.Action)) Action = r.Action;
            }

            static bool Same(FindingAction a, FindingAction b)
            {
                if (a == null || b == null) return a == b;
                return a.Kind == b.Kind && a.Label == b.Label && a.Target == b.Target;
            }
        }
    }
}
