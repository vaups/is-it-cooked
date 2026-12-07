// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;

namespace IsItCooked.Components
{
    public partial class StatusCard : UserControl
    {
        public static readonly DependencyProperty TitleProperty =
            DependencyProperty.Register(nameof(Title), typeof(string), typeof(StatusCard), new PropertyMetadata(""));
        public static readonly DependencyProperty HeadlineProperty =
            DependencyProperty.Register(nameof(Headline), typeof(string), typeof(StatusCard), new PropertyMetadata(""));
        public static readonly DependencyProperty ToneProperty =
            DependencyProperty.Register(nameof(Tone), typeof(Tone), typeof(StatusCard), new PropertyMetadata(Tone.Muted));

        public StatusCard() { InitializeComponent(); }

        public string Title { get { return (string)GetValue(TitleProperty); } set { SetValue(TitleProperty, value); } }
        public string Headline { get { return (string)GetValue(HeadlineProperty); } set { SetValue(HeadlineProperty, value); } }
        public Tone Tone { get { return (Tone)GetValue(ToneProperty); } set { SetValue(ToneProperty, value); } }

        /// <summary>The second line was a link and got clicked: the page id it points to ("hardware/cpu").</summary>
        public event Action<string> LinkClicked;

        string shown;

        public void Show(CardState state)
        {
            if (state == null) return;
            Title = state.Title;
            Headline = state.Headline;
            Tone = state.Tone;

            // The sensors refresh this card every second: rebuild the second line only when it changes, so a focused link stays focused.
            string key = state.Detail + "|" + state.Link;
            if (key != shown)
            {
                shown = key;
                DetailText.Inlines.Clear();
                if (state.Link != null && state.Detail.Length > 0)
                {
                    var link = new Hyperlink(new Run(state.Detail)) { Foreground = Brand.Accent };
                    string target = state.Link;
                    link.Click += (s, e) => LinkClicked?.Invoke(target);
                    DetailText.Inlines.Add(link);
                }
                else DetailText.Inlines.Add(new Run(state.Detail));
                DetailText.Visibility = state.Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            // Screen readers read the whole card as one line, status word first: colour alone never carries it.
            AutomationProperties.SetName(this, state.Title + ": " + state.Status + ". " + state.Headline + (state.Detail.Length > 0 ? ". " + state.Detail : ""));
        }
    }
}
