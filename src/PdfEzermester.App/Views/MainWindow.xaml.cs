// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PdfEzermester.App.ViewModels;

namespace PdfEzermester.App.Views;

public partial class MainWindow : Window
{
    private static readonly IntPtr HwndBottom = new(1);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    /// <summary>Puts the window behind all other windows without activating it (automated UI tests only).</summary>
    public static void SendToBottom(Window window) =>
        SetWindowPos(new WindowInteropHelper(window).Handle, HwndBottom, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // NOSIZE | NOMOVE | NOACTIVATE

    private readonly MainViewModel _vm;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        ApplyText();
        vm.Services.Settings.Changed += (_, _) => Dispatcher.BeginInvoke(ApplyText);
        vm.PropertyChanged += OnViewModelChanged;
        vm.FocusContent = () => Dispatcher.BeginInvoke(FocusFirst, DispatcherPriority.Input);
        PreviewDragOver += OnDragOver;
        Drop += OnDrop;
    }

    private void ApplyText() => Appearance.ApplyText(Root, this, _vm.Services.Settings.Current);

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.HasDialog) when _vm.HasDialog:
                DialogPassword.Clear();
                Dispatcher.BeginInvoke(() =>
                {
                    DialogChoices.UpdateLayout();
                }, DispatcherPriority.Loaded);
                Dispatcher.BeginInvoke(() =>
                {
                    if (_vm.Dialog is { } d)
                    {
                        if (d.IsPassword)
                        {
                            DialogPassword.Focus();
                        }
                        else if (d.HasInput)
                        {
                            DialogText.Focus();
                            DialogText.SelectAll();
                        }
                        else if (d.HasYes)
                        {
                            DialogYes.Focus();
                        }
                        else if (FindFirstFocusable(DialogChoices) is { } choice)
                        {
                            choice.Focus();
                        }
                        else
                        {
                            DialogNo.Focus();
                        }
                    }
                }, DispatcherPriority.Input);
                break;
            case nameof(MainViewModel.HasSignature) when _vm.HasSignature:
                SignatureInk.Strokes.Clear();
                SignatureInk.DefaultDrawingAttributes = new System.Windows.Ink.DrawingAttributes
                {
                    Color = Color.FromRgb(0x0D, 0x2A, 0x6B),
                    Width = 4,
                    Height = 4,
                    FitToCurve = true,
                };
                Dispatcher.BeginInvoke(() => SignatureInk.Focus(), DispatcherPriority.Input);
                break;
            case nameof(MainViewModel.IsBusy) when _vm.IsBusy:
                Dispatcher.BeginInvoke(() => BusyCancel.Focus(), DispatcherPriority.Input);
                break;
        }
    }

    /// <summary>The keyboard starts on the first button of a new page (Tab moves on from there).</summary>
    private void FocusFirst()
    {
        if (_vm.HasDialog || _vm.IsBusy || _vm.HasSignature)
        {
            return;
        }
        PageHost.UpdateLayout();
        var first = FindFirstFocusable(PageHost);
        if (first is not null)
        {
            first.Focus();
            Keyboard.Focus(first);
        }
    }

    private static UIElement? FindFirstFocusable(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { Focusable: true, IsVisible: true, IsEnabled: true } ui and (ButtonBase or TextBox or CheckBox or RadioButton))
            {
                return ui;
            }
            if (FindFirstFocusable(child) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_vm.Dialog is { IsPassword: true } d)
        {
            d.Input = DialogPassword.Password;
        }
    }

    private void OnSignatureClear(object sender, RoutedEventArgs e) => SignatureInk.Strokes.Clear();

    /// <summary>The drawn signature as a PNG with transparent background, cut to the strokes.</summary>
    internal void OnSignatureDone(object? sender, RoutedEventArgs? e)
    {
        if (_vm.Signature is not { } pad)
        {
            return;
        }
        if (SignatureInk.Strokes.Count == 0)
        {
            return;
        }
        var bounds = SignatureInk.Strokes.GetBounds();
        bounds.Inflate(6, 6);
        const double scale = 3;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.PushTransform(new TranslateTransform(-bounds.X, -bounds.Y));
            SignatureInk.Strokes.Draw(dc);
        }
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)(bounds.Width * scale)), Math.Max(1, (int)(bounds.Height * scale)), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        pad.Complete(ms.ToArray());
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && !_vm.IsBusy ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            try
            {
                await _vm.HandleIncomingAsync(files);
            }
            catch (Exception ex)
            {
                App.ReportUnexpected(ex);
            }
        }
    }
}
