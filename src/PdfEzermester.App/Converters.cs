// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PdfEzermester.App;

/// <summary>
/// True when the value's text equals the parameter (radio buttons ↔ enum, text, bool or number values; numbers are
/// written with a decimal point in XAML).
/// </summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(System.Convert.ToString(value, CultureInfo.InvariantCulture), parameter?.ToString(), StringComparison.Ordinal);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not true || parameter?.ToString() is not { } p)
        {
            return Binding.DoNothing;
        }
        var t = Nullable.GetUnderlyingType(targetType) ?? targetType;
        return t.IsEnum ? Enum.Parse(t, p) : System.Convert.ChangeType(p, t, CultureInfo.InvariantCulture);
    }
}

/// <summary>Visible when the value is not null, not empty, not zero and not false (with "Invert": the opposite).</summary>
public sealed class VisibleWhenConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var on = value switch
        {
            null => false,
            bool b => b,
            string s => s.Length > 0,
            int i => i > 0,
            System.Collections.ICollection c => c.Count > 0,
            _ => true,
        };
        return on ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Multiplies a number by the parameter (sizes that follow the icon size setting).</summary>
public sealed class ScaleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double d && double.TryParse(parameter?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var k) ? d * k : value!;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A 0xRRGGBB number as a brush.</summary>
public sealed class RgbBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var rgb = value is uint u ? u : 0;
        var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>The colour of a format label.</summary>
public sealed class BadgeBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ViewModels.Badge b ? Application.Current.Resources["PeBadge" + b + "Brush"] : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>The letters of a format label ("PDF", "DOC", "KÉP"…).</summary>
public sealed class BadgeTextConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ViewModels.Badge b ? Localization.Loc.Get("Badge_" + b) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>The symbol of a page tool, drawn as lines in a 40 × 40 box.</summary>
public sealed class ToolGlyphConverter : IValueConverter
{
    private static readonly Dictionary<ViewModels.ToolKind, System.Windows.Media.Geometry> Glyphs = new()
    {
        // Two pages become one.
        [ViewModels.ToolKind.Merge] = Parse("M3,5 H13 V17 H3 Z M3,23 H13 V35 H3 Z M14,11 L20,20 L14,29 M20,20 H24 M26,9 H37 V31 H26 Z"),
        // One page becomes two.
        [ViewModels.ToolKind.Split] = Parse("M3,9 H14 V31 H3 Z M15,20 H19 M25,11 L19,20 L25,29 M26,5 H37 V17 H26 Z M26,23 H37 V35 H26 Z"),
        // Four pages, one turned.
        [ViewModels.ToolKind.Organize] = Parse("M4,4 H16 V18 H4 Z M22,6 H36 V18 H22 Z M4,22 H16 V36 H4 Z M24,22 H36 V36 H24 Z"),
        // A page and a pen.
        [ViewModels.ToolKind.Edit] = Parse("M5,4 H23 L29,10 V36 H5 Z M14,31 L33,12 L37,16 L18,35 L13,36 Z"),
        // A page with a number mark at the bottom.
        [ViewModels.ToolKind.Numbers] = Parse("M8,3 H32 V37 H8 Z M14,9 H26 M14,14 H26 M14,19 H22 M18,25 L17,34 M23,25 L22,34 M15,28 H26 M14,31 H25"),
        // A page with a diagonal stripe of text.
        [ViewModels.ToolKind.Watermark] = Parse("M8,3 H32 V37 H8 Z M12,30 L28,10 M15,33 L31,13"),
    };

    private static System.Windows.Media.Geometry Parse(string data)
    {
        var g = System.Windows.Media.Geometry.Parse(data);
        g.Freeze();
        return g;
    }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ViewModels.ToolKind k && Glyphs.TryGetValue(k, out var g) ? g : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
