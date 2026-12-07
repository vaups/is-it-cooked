// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using IsItCooked.Services;

namespace IsItCooked.Components
{
    /// <summary>
    /// Picks the time range for the whole app (<see cref="AppState.Range"/>). Every picker shows the same choice: change it
    /// in one and the others follow. "Since a date..." opens a calendar; the range changes once a date is picked.
    /// </summary>
    public partial class RangePicker : UserControl
    {
        AppState State { get { return AppState.Current; } }
        bool updating;

        public RangePicker()
        {
            InitializeComponent();
            State.ResultsChanged += Refresh;
            Refresh();
        }

        /// <summary>Show "12 older events hidden" next to the box (not in Settings).</summary>
        public bool ShowHiddenCount { get; set; } = true;

        /// <summary>Count app crashes in "older events hidden" (Crashes &amp; errors, when its box is ticked).</summary>
        public bool IncludeAppCrashes { get; set; }

        /// <summary>The word in front of the box ("Show").</summary>
        public string Caption { get { return CaptionText.Text; } set { CaptionText.Text = value; CaptionText.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible; } }

        /// <summary>One line in the box.</summary>
        public sealed class Item
        {
            public string Label { get; set; }
            public TimeRange Range { get; set; }
            public bool PickDate { get; set; }
            public override string ToString() { return Label; }
        }

        /// <summary>Rebuilds the list and selects the app's range. Called after every scan and range change.</summary>
        public void Refresh()
        {
            updating = true;
            try
            {
                var current = State.Range;
                var items = TimeRange.Presets.Select(r => new Item { Label = r.Label, Range = r }).ToList();
                items.AddRange(State.SinceOptions.Select(r => new Item { Label = r.Label, Range = r }));
                if (current.IsSince && !items.Any(i => i.Range.Id == current.Id)) items.Add(new Item { Label = current.Label, Range = current });
                items.Add(new Item { Label = "Since a date...", PickDate = true });
                Box.ItemsSource = items;
                Box.SelectedItem = items.FirstOrDefault(i => i.Range != null && i.Range.Id == current.Id);

                bool byDate = current.IsSince && current.ChangeKey == null;
                DateBox.Visibility = byDate ? Visibility.Visible : Visibility.Collapsed;
                DateBox.DisplayDateEnd = DateTime.Today;
                DateBox.SelectedDate = byDate ? current.Start : null;

                if (ShowHiddenCount && State.HasScanned)
                {
                    Hidden.Text = CrashList.HiddenNote(CrashList.CountBefore(State.Events, State.Dumps, State.Cutoff, IncludeAppCrashes));
                    Hidden.Visibility = Hidden.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                }
                else Hidden.Visibility = Visibility.Collapsed;
            }
            finally { updating = false; }
        }

        void Box_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (updating) return;
            var item = Box.SelectedItem as Item;
            if (item == null) return;
            if (item.PickDate)
            {
                updating = true;
                DateBox.Visibility = Visibility.Visible;
                DateBox.SelectedDate = null;
                DateBox.DisplayDate = State.Range.Start ?? DateTime.Today.AddDays(-30);
                updating = false;
                // Open the calendar right away; Esc closes it and the range stays as it was until a date is picked.
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { DateBox.Focus(); DateBox.IsDropDownOpen = true; }));
                return;
            }
            State.SetRange(item.Range);
        }

        /// <summary>The calendar closed: a date can still be typed in the box. Once the focus leaves it without a date, show the range in use again.</summary>
        void DateBox_CalendarClosed(object sender, RoutedEventArgs e) { RevertSoon(); }

        void DateBox_LostKeyboardFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e) { RevertSoon(); }

        void RevertSoon()
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (!DateBox.SelectedDate.HasValue && !DateBox.IsKeyboardFocusWithin && !DateBox.IsDropDownOpen) Refresh();
            }));
        }

        void DateBox_SelectedDateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (updating || !DateBox.SelectedDate.HasValue) return;
            var day = DateBox.SelectedDate.Value.Date;
            if (day > DateTime.Today) day = DateTime.Today;
            State.SetRange(TimeRange.OnDate(day));
        }
    }
}
