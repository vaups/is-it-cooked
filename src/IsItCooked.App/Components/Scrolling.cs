// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace IsItCooked.Components
{
    /// <summary>
    /// Scrolling="PassWheelToPage" on a table or text box inside a scrolling page: once it can't scroll any further,
    /// the mouse wheel scrolls the page instead of getting stuck.
    /// </summary>
    public static class Scrolling
    {
        public static readonly DependencyProperty PassWheelToPageProperty = DependencyProperty.RegisterAttached(
            "PassWheelToPage", typeof(bool), typeof(Scrolling), new PropertyMetadata(false, Changed));

        public static bool GetPassWheelToPage(DependencyObject d) { return (bool)d.GetValue(PassWheelToPageProperty); }
        public static void SetPassWheelToPage(DependencyObject d, bool value) { d.SetValue(PassWheelToPageProperty, value); }

        static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var el = d as UIElement;
            if (el == null) return;
            el.PreviewMouseWheel -= OnWheel;
            if ((bool)e.NewValue) el.PreviewMouseWheel += OnWheel;
        }

        static void OnWheel(object sender, MouseWheelEventArgs e)
        {
            var el = (UIElement)sender;
            var inner = Find<ScrollViewer>(el);
            if (inner != null && inner.ScrollableHeight > 0)
            {
                bool canScroll = e.Delta > 0 ? inner.VerticalOffset > 0 : inner.VerticalOffset < inner.ScrollableHeight;
                if (canScroll) return;
            }
            var parent = VisualTreeHelper.GetParent(el) as UIElement;
            if (parent == null) return;
            e.Handled = true;
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = el });
        }

        static T Find<T>(DependencyObject d) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                var t = c as T ?? Find<T>(c);
                if (t != null) return t;
            }
            return null;
        }
    }
}
