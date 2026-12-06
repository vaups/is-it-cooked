// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace IsItCooked.Components
{
    public partial class MetricTile : UserControl
    {
        public static readonly DependencyProperty LabelProperty = Register(nameof(Label), "");
        public static readonly DependencyProperty ValueProperty = Register(nameof(Value), "-");
        public static readonly DependencyProperty SubProperty = Register(nameof(Sub), "");
        public static readonly DependencyProperty ToneProperty =
            DependencyProperty.Register(nameof(Tone), typeof(Tone), typeof(MetricTile), new PropertyMetadata(Tone.Muted));

        static DependencyProperty Register(string name, string empty)
        {
            return DependencyProperty.Register(name, typeof(string), typeof(MetricTile), new PropertyMetadata(empty, (d, e) => ((MetricTile)d).Announce()));
        }

        public MetricTile() { InitializeComponent(); }

        public string Label { get { return (string)GetValue(LabelProperty); } set { SetValue(LabelProperty, value); } }
        public string Value { get { return (string)GetValue(ValueProperty); } set { SetValue(ValueProperty, value); } }
        public string Sub { get { return (string)GetValue(SubProperty); } set { SetValue(SubProperty, value); } }
        public Tone Tone { get { return (Tone)GetValue(ToneProperty); } set { SetValue(ToneProperty, value); } }

        public void Show(TileState state)
        {
            if (state == null) return;
            Label = state.Label;
            Value = state.Value;
            Sub = state.Sub;
            Tone = state.Tone;
        }

        void Announce()
        {
            AutomationProperties.SetName(this, Label + ": " + Value + (string.IsNullOrEmpty(Sub) ? "" : " (" + Sub + ")"));
        }
    }
}
