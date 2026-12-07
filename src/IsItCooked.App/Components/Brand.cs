// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace IsItCooked.Components
{
    /// <summary>
    /// The app's colours. The brushes are never frozen: switching theme changes their colour in place, so everything
    /// painted with them updates at once. XAML uses them through {x:Static c:Brand.Warn}, {Binding Source={x:Static c:Brand.Warn}}
    /// inside templates and styles, or the ToneBrush converter, not through resources: WPF freezes brushes kept in
    /// application resources and brushes set directly in a template or style. Green, amber and red are darker in the light theme so they stay readable.
    /// </summary>
    public static class Brand
    {
        public static readonly Color AccentColor = Color.FromRgb(76, 141, 255);

        public static readonly SolidColorBrush Text = new SolidColorBrush(Color.FromRgb(232, 233, 236));
        public static readonly SolidColorBrush Muted = new SolidColorBrush(Color.FromRgb(150, 154, 162));
        public static readonly SolidColorBrush Good = new SolidColorBrush(Color.FromRgb(59, 179, 103));
        public static readonly SolidColorBrush Info = new SolidColorBrush(Color.FromRgb(88, 150, 240));
        public static readonly SolidColorBrush Warn = new SolidColorBrush(Color.FromRgb(240, 178, 50));
        public static readonly SolidColorBrush Bad = new SolidColorBrush(Color.FromRgb(237, 66, 69));
        public static readonly SolidColorBrush Accent = new SolidColorBrush(AccentColor);
        /// <summary>Ko-fi's own red, for the Support button.</summary>
        public static readonly SolidColorBrush KoFi = new SolidColorBrush(Color.FromRgb(255, 94, 91));

        public static Brush For(Tone tone)
        {
            switch (tone)
            {
                case Tone.Muted: return Muted;
                case Tone.Good: return Good;
                case Tone.Info: return Info;
                case Tone.Warn: return Warn;
                case Tone.Bad: return Bad;
                case Tone.Accent: return Accent;
                default: return Text;
            }
        }

        public static void Apply(bool dark, Color text, Color muted)
        {
            Set(Text, text);
            Set(Muted, muted);
            Set(Good, dark ? Color.FromRgb(59, 179, 103) : Color.FromRgb(16, 124, 65));
            Set(Info, dark ? Color.FromRgb(88, 150, 240) : Color.FromRgb(0, 95, 184));
            Set(Warn, dark ? Color.FromRgb(240, 178, 50) : Color.FromRgb(157, 93, 0));
            Set(Bad, dark ? Color.FromRgb(237, 66, 69) : Color.FromRgb(196, 43, 28));
            Set(Accent, dark ? AccentColor : Color.FromRgb(31, 99, 214));
        }

        /// <summary>A brush that got frozen anyway keeps its colour: a wrong shade beats an error on every theme change.</summary>
        static void Set(SolidColorBrush brush, Color color)
        {
            if (!brush.IsFrozen) brush.Color = color;
        }
    }

    /// <summary>Tone to brush, for bindings: Foreground="{Binding Tone, Converter={StaticResource ToneBrush}}".</summary>
    public sealed class ToneBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is Tone ? Brand.For((Tone)value) : Brand.Text;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { throw new NotSupportedException(); }
    }

    /// <summary>
    /// Tone to icon (tick, warning, error), so a status never rests on colour alone:
    /// Symbol="{Binding Tone, Converter={StaticResource ToneSymbol}}".
    /// </summary>
    public sealed class ToneSymbolConverter : IValueConverter
    {
        public static Wpf.Ui.Controls.SymbolRegular For(Tone tone)
        {
            switch (tone)
            {
                case Tone.Good: return Wpf.Ui.Controls.SymbolRegular.CheckmarkCircle24;
                case Tone.Warn: return Wpf.Ui.Controls.SymbolRegular.Warning24;
                case Tone.Bad: return Wpf.Ui.Controls.SymbolRegular.ErrorCircle24;
                case Tone.Info: return Wpf.Ui.Controls.SymbolRegular.Info24;
                default: return Wpf.Ui.Controls.SymbolRegular.Circle24;
            }
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return For(value is Tone ? (Tone)value : Tone.Muted);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { throw new NotSupportedException(); }
    }

    /// <summary>Upper-case text, for card titles.</summary>
    public sealed class UpperConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value == null ? "" : value.ToString().ToUpper(CultureInfo.CurrentCulture);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { throw new NotSupportedException(); }
    }
}
