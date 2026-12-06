// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace IsItCooked.Components
{
    /// <summary>
    /// Keyboard and screen-reader fixes for the whole app, set up once at startup:
    /// buttons inside WPF UI's own templates (window buttons, number box arrows, scroll bars) get names a screen reader can
    /// say, and each table is one Tab stop that lands on the selected row (or the first), so the arrow keys work straight away.
    /// </summary>
    public static class Accessibility
    {
        static readonly Dictionary<string, string> ButtonNames = new Dictionary<string, string>
        {
            { "TitleBarMinimizeButton", "Minimize" },
            { "TitleBarMaximizeButton", "Maximize" },
            { "TitleBarCloseButton", "Close" },
            { "TitleBarHelpButton", "Help" },
            { "TitleBarBackButton", "Back" },
            { "PART_InlineIncrementButton", "Increase" },
            { "PART_InlineDecrementButton", "Decrease" },
            { "PART_ClearButton", "Clear" },
            { "PART_ButtonScrollUp", "Scroll up" },
            { "PART_ButtonScrollDown", "Scroll down" },
            { "PART_ButtonScrollLeft", "Scroll left" },
            { "PART_ButtonScrollRight", "Scroll right" },
            { "PageUp", "Page up" },
            { "PageDown", "Page down" },
            { "PageLeft", "Page left" },
            { "PageRight", "Page right" },
        };

        public static void Install()
        {
            // SizeChanged, not Loaded: WPF raises Loaded only along paths that have their own Loaded handlers, so a class
            // handler misses most template parts. Every button gets a SizeChanged when it is first laid out.
            EventManager.RegisterClassHandler(typeof(ButtonBase), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(NameButton));
            EventManager.RegisterClassHandler(typeof(DataGrid), UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(EnterTable));
        }

        static void NameButton(object sender, SizeChangedEventArgs e)
        {
            var button = (ButtonBase)sender;
            if (!string.IsNullOrEmpty(AutomationProperties.GetName(button))) return;
            string id = AutomationProperties.GetAutomationId(button), name;
            if (string.IsNullOrEmpty(id)) id = button.Name;
            if (!string.IsNullOrEmpty(id) && ButtonNames.TryGetValue(id, out name)) AutomationProperties.SetName(button, name);
        }

        /// <summary>Tab reached the table itself: move focus to a cell of the selected row, selecting the first row if none is.</summary>
        static void EnterTable(object sender, KeyboardFocusChangedEventArgs e)
        {
            var grid = (DataGrid)sender;
            if (!ReferenceEquals(e.NewFocus, grid) || grid.Items.Count == 0 || grid.Columns.Count == 0) return;
            if (grid.SelectedIndex < 0) grid.SelectedIndex = 0;
            object item = grid.SelectedItem;
            if (item == null) return;
            grid.ScrollIntoView(item);
            grid.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                var cell = grid.Columns[0].GetCellContent(item)?.Parent as DataGridCell;
                if (cell == null) return;
                grid.CurrentCell = new DataGridCellInfo(item, grid.Columns[0]);
                cell.Focus();
            }));
        }
    }
}
