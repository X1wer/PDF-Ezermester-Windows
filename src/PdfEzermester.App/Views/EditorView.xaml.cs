// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using PdfEzermester.App.ViewModels.ToolPages;

namespace PdfEzermester.App.Views;

/// <summary>
/// The page of the edit tool with the things put on it. Positions are kept as page fractions in the view model; here
/// they become pixels of the page picture, and mouse drags become new fractions.
/// </summary>
public partial class EditorView : UserControl
{
    public static readonly uint Black = 0x000000;
    public static readonly uint Blue = 0x1E3A8A;
    public static readonly uint Red = 0xB71C1C;

    private const double HandleSize = 18;

    private readonly Dictionary<EditItem, Grid> _elements = [];
    private EditTool? _tool;
    private EditItem? _dragItem;
    private Point _dragStart;
    private (double X, double Y, double W, double H) _startBox;
    private bool _resizing;

    public EditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as EditTool);
        Unloaded += (_, _) => Attach(null);
        PreviewKeyDown += OnKey;
    }

    private void Attach(EditTool? tool)
    {
        if (_tool is not null)
        {
            _tool.PageItems.CollectionChanged -= OnItemsChanged;
            _tool.PropertyChanged -= OnToolChanged;
        }
        _tool = tool;
        if (tool is not null)
        {
            tool.PageItems.CollectionChanged += OnItemsChanged;
            tool.PropertyChanged += OnToolChanged;
        }
        Rebuild();
    }

    private void OnToolChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EditTool.PageAspect) or nameof(EditTool.HasDoc))
        {
            FitPage();
        }
    }

    private void OnPageSpaceChanged(object sender, SizeChangedEventArgs e) => FitPage();

    /// <summary>The page as large as the space allows, with its own shape.</summary>
    private void FitPage()
    {
        if (_tool is null)
        {
            return;
        }
        var w = PageSpace.ActualWidth;
        var h = PageSpace.ActualHeight;
        if (w <= 0 || h <= 0)
        {
            return;
        }
        var aspect = _tool.PageAspect;
        var fw = w;
        var fh = fw * aspect;
        if (fh > h)
        {
            fh = h;
            fw = fh / aspect;
        }
        PageFrame.Width = Math.Max(1, fw);
        PageFrame.Height = Math.Max(1, fh);
        Layer.Width = PageFrame.Width;
        Layer.Height = PageFrame.Height;
        foreach (var (item, element) in _elements)
        {
            Place(item, element);
        }
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void Rebuild()
    {
        foreach (var item in _elements.Keys)
        {
            item.PropertyChanged -= OnItemChanged;
        }
        _elements.Clear();
        Layer.Children.Clear();
        if (_tool is null)
        {
            return;
        }
        foreach (var item in _tool.PageItems)
        {
            var element = Create(item);
            _elements[item] = element;
            Layer.Children.Add(element);
            item.PropertyChanged += OnItemChanged;
            Place(item, element);
        }
        FitPage();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is EditItem item && _elements.TryGetValue(item, out var element))
        {
            Place(item, element);
        }
    }

    private Grid Create(EditItem item)
    {
        var grid = new Grid { Cursor = Cursors.SizeAll, Background = Brushes.Transparent };
        FrameworkElement content = item switch
        {
            TextItem => new TextBlock { FontFamily = new FontFamily(Core.Pdf.Stamper.FontFamily), LineStackingStrategy = LineStackingStrategy.BlockLineHeight },
            PictureItem p => new Image { Source = p.Image, Stretch = Stretch.Fill },
            _ => new Rectangle(),
        };
        content.Tag = "content";
        grid.Children.Add(content);
        var outline = new Rectangle
        {
            Stroke = (Brush)FindResource("PeSelectionBrush"),
            StrokeThickness = 3,
            StrokeDashArray = [3, 2],
            Margin = new Thickness(-4),
            IsHitTestVisible = false,
            Tag = "outline",
        };
        grid.Children.Add(outline);
        if (item.IsResizable)
        {
            var handle = new Ellipse
            {
                Width = HandleSize,
                Height = HandleSize,
                Fill = (Brush)FindResource("PeSelectionBrush"),
                Stroke = Brushes.White,
                StrokeThickness = 2,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -HandleSize / 2 - 2, -HandleSize / 2 - 2),
                Cursor = Cursors.SizeNWSE,
                Tag = "handle",
            };
            handle.MouseLeftButtonDown += (s, e) => StartDrag(item, e, resize: true);
            grid.Children.Add(handle);
        }
        grid.MouseLeftButtonDown += (s, e) => StartDrag(item, e, resize: false);
        grid.MouseMove += OnDragMove;
        grid.MouseLeftButtonUp += OnDragEnd;
        grid.LostMouseCapture += (_, _) => _dragItem = null;
        return grid;
    }

    private void Place(EditItem item, Grid element)
    {
        var fw = Layer.Width is > 0 and var lw ? lw : PageFrame.ActualWidth;
        var fh = Layer.Height is > 0 and var lh ? lh : PageFrame.ActualHeight;
        if (double.IsNaN(fw) || double.IsNaN(fh) || fw <= 0 || fh <= 0 || _tool is null)
        {
            return;
        }
        Canvas.SetLeft(element, item.X * fw);
        Canvas.SetTop(element, item.Y * fh);
        element.Width = Math.Max(4, item.W * fw);
        element.Height = Math.Max(4, item.H * fh);
        foreach (FrameworkElement child in element.Children)
        {
            switch (child.Tag)
            {
                case "outline":
                    child.Visibility = item.IsSelected ? Visibility.Visible : Visibility.Collapsed;
                    break;
                case "handle":
                    child.Visibility = item.IsSelected ? Visibility.Visible : Visibility.Collapsed;
                    break;
                case "content" when child is TextBlock text && item is TextItem t:
                    var scale = fw / t.PageWidth;
                    text.Text = t.Text;
                    text.FontSize = Math.Max(1, t.Size * scale);
                    text.LineHeight = Math.Max(1, t.Size * Core.Pdf.Stamper.LineHeight * scale);
                    text.FontWeight = t.Bold ? FontWeights.Bold : FontWeights.Normal;
                    text.Foreground = Brush(t.Color);
                    break;
                case "content" when child is Rectangle rect && item is CoverItem c:
                    rect.Fill = Brush(c.Color);
                    rect.Stroke = c.Color == 0xFFFFFF ? Brushes.LightGray : null;
                    rect.StrokeThickness = 1;
                    break;
            }
        }
        if (item.IsSelected)
        {
            Panel.SetZIndex(element, 10);
        }
        else
        {
            Panel.SetZIndex(element, 0);
        }
    }

    private static SolidColorBrush Brush(uint rgb)
    {
        var b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        b.Freeze();
        return b;
    }

    private void StartDrag(EditItem item, MouseButtonEventArgs e, bool resize)
    {
        if (_tool is null || e.Handled)
        {
            return;
        }
        e.Handled = true;
        _tool.Selected = item;
        foreach (var (i, el) in _elements)
        {
            Place(i, el);
        }
        _dragItem = item;
        _resizing = resize;
        _dragStart = e.GetPosition(Layer);
        _startBox = (item.X, item.Y, item.W, item.H);
        _elements[item].CaptureMouse();
        Focus();
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (_dragItem is not { } item || e.LeftButton != MouseButtonState.Pressed || Layer.Width <= 0)
        {
            return;
        }
        var p = e.GetPosition(Layer);
        var dx = (p.X - _dragStart.X) / Layer.Width;
        var dy = (p.Y - _dragStart.Y) / Layer.Height;
        if (_resizing)
        {
            item.Resize(_startBox.W + dx, _startBox.H + dy);
        }
        else
        {
            item.X = _startBox.X + dx;
            item.Y = _startBox.Y + dy;
        }
        item.KeepInside();
    }

    private void OnDragEnd(object sender, MouseButtonEventArgs e)
    {
        if (_dragItem is { } item && _elements.TryGetValue(item, out var el))
        {
            el.ReleaseMouseCapture();
        }
        _dragItem = null;
    }

    private void OnEmptyClick(object sender, MouseButtonEventArgs e)
    {
        if (_tool is not null && ReferenceEquals(e.OriginalSource, sender))
        {
            _tool.Selected = null;
            foreach (var (i, el) in _elements)
            {
                Place(i, el);
            }
            Focus();
        }
    }

    /// <summary>Arrows move the chosen thing (Shift: faster), Delete removes it, Page Up/Down turn the page.</summary>
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_tool is null || Keyboard.FocusedElement is TextBox)
        {
            return;
        }
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.05 : 0.01;
        switch (e.Key)
        {
            case Key.PageUp:
                _tool.PreviousCommand.Execute(null);
                e.Handled = true;
                return;
            case Key.PageDown:
                _tool.NextCommand.Execute(null);
                e.Handled = true;
                return;
        }
        if (_tool.Selected is not { } item || Keyboard.FocusedElement is ButtonBase)
        {
            return;
        }
        switch (e.Key)
        {
            case Key.Left:
                item.X -= step;
                break;
            case Key.Right:
                item.X += step;
                break;
            case Key.Up:
                item.Y -= step;
                break;
            case Key.Down:
                item.Y += step;
                break;
            case Key.Delete:
                _tool.RemoveCommand.Execute(null);
                e.Handled = true;
                return;
            default:
                return;
        }
        item.KeepInside();
        e.Handled = true;
    }
}
