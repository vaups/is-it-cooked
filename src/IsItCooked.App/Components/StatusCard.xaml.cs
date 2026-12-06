// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace IsItCooked.Components
{
    public partial class StatusCard : UserControl
    {
        public static readonly DependencyProperty TitleProperty = Register(nameof(Title), "");
        public static readonly DependencyProperty HeadlineProperty = Register(nameof(Headline), "");
        public static readonly DependencyProperty DetailProperty = Register(nameof(Detail), "");
        public static readonly DependencyProperty ToneProperty =
            DependencyProperty.Register(nameof(Tone), typeof(Tone), typeof(StatusCard), new PropertyMetadata(Tone.Muted));

        static DependencyProperty Register(string name, string empty)
        {
            return DependencyProperty.Register(name, typeof(string), typeof(StatusCard), new PropertyMetadata(empty, (d, e) => ((StatusCard)d).Announce()));
        }

        public StatusCard() { InitializeComponent(); }

        public string Title { get { return (string)GetValue(TitleProperty); } set { SetValue(TitleProperty, value); } }
        public string Headline { get { return (string)GetValue(HeadlineProperty); } set { SetValue(HeadlineProperty, value); } }
        public string Detail { get { return (string)GetValue(DetailProperty); } set { SetValue(DetailProperty, value); } }
        public Tone Tone { get { return (Tone)GetValue(ToneProperty); } set { SetValue(ToneProperty, value); } }

        public void Show(CardState state)
        {
            if (state == null) return;
            Title = state.Title;
            Headline = state.Headline;
            Detail = state.Detail;
            Tone = state.Tone;
        }

        /// <summary>Screen readers read the whole card as one sentence.</summary>
        void Announce()
        {
            AutomationProperties.SetName(this, Title + ": " + Headline + (string.IsNullOrEmpty(Detail) ? "" : ". " + Detail));
        }
    }
}
