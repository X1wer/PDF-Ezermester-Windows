// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;

namespace PdfEzermester.App.Views;

/// <summary>
/// Lays its items out in equal columns: as many as fit with at least <see cref="ItemMinWidth"/> each, but always at
/// least one, so nothing is cut off at the right edge when the text is very large. Rows are as tall as their tallest
/// item.
/// </summary>
public sealed class TilePanel : Panel
{
    public static readonly DependencyProperty ItemMinWidthProperty = DependencyProperty.Register(nameof(ItemMinWidth), typeof(double), typeof(TilePanel),
        new FrameworkPropertyMetadata(300.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(nameof(Spacing), typeof(double), typeof(TilePanel),
        new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(nameof(MaxColumns), typeof(int), typeof(TilePanel),
        new FrameworkPropertyMetadata(int.MaxValue, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double ItemMinWidth
    {
        get => (double)GetValue(ItemMinWidthProperty);
        set => SetValue(ItemMinWidthProperty, value);
    }

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public int MaxColumns
    {
        get => (int)GetValue(MaxColumnsProperty);
        set => SetValue(MaxColumnsProperty, value);
    }

    private (int Columns, double Width) Layout(double available)
    {
        if (double.IsInfinity(available) || available <= 0)
        {
            return (1, ItemMinWidth);
        }
        var columns = (int)Math.Floor((available + Spacing) / (ItemMinWidth + Spacing));
        columns = Math.Clamp(columns, 1, Math.Max(1, Math.Min(MaxColumns, InternalChildren.Count)));
        var width = (available - Spacing * (columns - 1)) / columns;
        return (columns, Math.Max(1, width));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (columns, width) = Layout(availableSize.Width);
        double total = 0;
        double row = 0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Measure(new Size(width, double.PositiveInfinity));
            row = Math.Max(row, child.DesiredSize.Height);
            if ((i + 1) % columns == 0 || i == InternalChildren.Count - 1)
            {
                total += row + (i == InternalChildren.Count - 1 ? 0 : Spacing);
                row = 0;
            }
        }
        var used = InternalChildren.Count == 0 ? 0 : columns * width + Spacing * (columns - 1);
        return new Size(double.IsInfinity(availableSize.Width) ? used : Math.Min(used, availableSize.Width), total);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (columns, width) = Layout(finalSize.Width);
        double y = 0;
        for (var start = 0; start < InternalChildren.Count; start += columns)
        {
            var end = Math.Min(start + columns, InternalChildren.Count);
            double row = 0;
            for (var i = start; i < end; i++)
            {
                row = Math.Max(row, InternalChildren[i].DesiredSize.Height);
            }
            for (var i = start; i < end; i++)
            {
                InternalChildren[i].Arrange(new Rect((i - start) * (width + Spacing), y, width, row));
            }
            y += row + Spacing;
        }
        return finalSize;
    }
}
