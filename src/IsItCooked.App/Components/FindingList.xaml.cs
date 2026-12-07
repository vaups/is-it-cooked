// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using IsItCooked.Services;
using Wpf.Ui.Controls;

namespace IsItCooked.Components
{
    /// <summary>
    /// A list of findings that open on click, with their steps and buttons. Set <see cref="Findings"/>; the host decides
    /// which findings to show (the Overview shows problems and warnings only).
    /// </summary>
    public partial class FindingList : UserControl
    {
        public static readonly DependencyProperty FindingsProperty = DependencyProperty.Register(nameof(Findings),
            typeof(IEnumerable<Finding>), typeof(FindingList), new PropertyMetadata(null, (d, e) => ((FindingList)d).Show()));

        public FindingList() { InitializeComponent(); }

        public IEnumerable<Finding> Findings
        {
            get { return (IEnumerable<Finding>)GetValue(FindingsProperty); }
            set { SetValue(FindingsProperty, value); }
        }

        void Show()
        {
            var findings = Findings;
            Rows.ItemsSource = findings == null ? null : findings.Where(f => f != null).Select(f => new Item(f)).ToList();
        }

        /// <summary>Only ever on a click: the browser opens, the clipboard changes or the app moves to another page.</summary>
        void Action_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as FrameworkElement;
            var action = button == null ? null : button.DataContext as ActionItem;
            if (action == null || string.IsNullOrEmpty(action.Target)) return;
            switch (action.Kind)
            {
                case ActionKind.OpenUrl:
                    // Only official https pages, Steam's file check and Windows Settings pages; anything else is a bug.
                    if (LinkTable.CanOpen(action.Target)) Links.Open(action.Target);
                    break;
                case ActionKind.CopyText:
                    button.MinWidth = button.ActualWidth;   // "Copied" is shorter: keep the buttons after it where they are
                    action.ShowCopied(ClipboardText.Copy(action.Target));
                    var peer = UIElementAutomationPeer.FromElement(button) ?? UIElementAutomationPeer.CreatePeerForElement(button);
                    if (peer != null) peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                    break;
                case ActionKind.OpenPage:
                    AppState.Current.OpenPage(action.Target);
                    break;
            }
        }

        /// <summary>A finding as the list shows it (bindings need properties).</summary>
        public sealed class Item
        {
            public Item(Finding f)
            {
                Title = f.Title ?? "";
                Detail = f.Detail ?? "";
                Tone = Levels.ToTone(f.Level);
                SpokenTitle = Levels.Word(f.Level) + ": " + Title;
                Steps = (f.Steps ?? new List<string>()).Where(s => !string.IsNullOrEmpty(s)).Select((s, i) => new Step(i + 1, s)).ToList();
                Actions = (f.Actions ?? new List<FindingAction>()).Where(a => a != null && !string.IsNullOrEmpty(a.Label)).Select(a => new ActionItem(a)).ToList();
            }

            public string Title { get; }
            /// <summary>What a screen reader says for the line: the status in a word, then the title, so it never rests on colour.</summary>
            public string SpokenTitle { get; }
            public string Detail { get; }
            public bool HasDetail { get { return Detail.Length > 0; } }
            public Tone Tone { get; }
            public List<Step> Steps { get; }
            public bool HasSteps { get { return Steps.Count > 0; } }
            public List<ActionItem> Actions { get; }
            public bool HasActions { get { return Actions.Count > 0; } }
        }

        public sealed class Step
        {
            public Step(int number, string text) { Number = number + "."; Text = text; }
            public string Number { get; }
            public string Text { get; }
        }

        /// <summary>A button. Copy buttons say "Copied" for two seconds after a click.</summary>
        public sealed class ActionItem : ObservableObject
        {
            readonly string label;
            readonly SymbolRegular symbol;
            DispatcherTimer timer;

            public ActionItem(FindingAction a)
            {
                Kind = a.Kind;
                Target = a.Target;
                label = currentLabel = a.Label;
                symbol = currentSymbol = a.Kind == ActionKind.OpenUrl ? SymbolRegular.Open24 : a.Kind == ActionKind.CopyText ? SymbolRegular.Copy24 : SymbolRegular.ArrowRight24;
                // The address or command, so people can see what a click does before they click.
                ToolTip = a.Kind == ActionKind.OpenPage ? null : a.Target;
                HelpText = a.Kind == ActionKind.OpenUrl ? "Opens " + a.Target + (a.Target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? " in the browser" : "")
                         : a.Kind == ActionKind.CopyText ? "Copies " + a.Target : "Opens this page of the app";
            }

            public ActionKind Kind { get; }
            public string Target { get; }
            public string ToolTip { get; }
            public string HelpText { get; }

            string currentLabel;
            public string Label { get { return currentLabel; } private set { SetProperty(ref currentLabel, value); } }

            SymbolRegular currentSymbol;
            public SymbolRegular Symbol { get { return currentSymbol; } private set { SetProperty(ref currentSymbol, value); } }

            public void ShowCopied(bool ok)
            {
                Label = ok ? "Copied" : "Not copied";
                Symbol = ok ? SymbolRegular.Checkmark24 : SymbolRegular.ErrorCircle24;
                if (timer == null)
                {
                    timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    timer.Tick += (s, e) => { timer.Stop(); Label = label; Symbol = symbol; };
                }
                timer.Stop();
                timer.Start();
            }
        }
    }
}
