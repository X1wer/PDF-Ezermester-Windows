// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Media.Imaging;
using PdfEzermester.Core.Pdf;

namespace PdfEzermester.App.ViewModels;

/// <summary>
/// A PDF chosen for a tool: the user's file, its prepared (unlocked) copy, and its page pictures, drawn in the
/// background and kept in a small cache.
/// </summary>
public sealed class PdfDoc : IDisposable
{
    private readonly Lock _lock = new();
    private readonly Dictionary<(int, int), BitmapSource> _cache = [];
    private readonly LinkedList<(int, int)> _order = new();
    private PdfiumDocument? _pdfium;
    private bool _closed;

    public PdfDoc(string source, string file, int pageCount)
    {
        Source = source;
        File = file;
        PageCount = pageCount;
    }

    /// <summary>The user's file.</summary>
    public string Source { get; }

    public string Name => Path.GetFileName(Source);

    public string BaseName => Path.GetFileNameWithoutExtension(Source);

    /// <summary>The file the tools read: the user's file, or its unlocked copy.</summary>
    public string File { get; }

    public int PageCount { get; }

    private PdfiumDocument? Pdfium()
    {
        lock (_lock)
        {
            if (_closed)
            {
                return null;
            }
            return _pdfium ??= PdfiumDocument.Open(File);
        }
    }

    /// <summary>Width and height of the page in points, as shown.</summary>
    public (double Width, double Height) PageSize(int index)
    {
        try
        {
            return Pdfium()?.PageSize(index) ?? (595, 842);
        }
        catch (Exception e) when (e is IOException or ArgumentException or ObjectDisposedException)
        {
            return (595, 842);
        }
    }

    /// <summary>The page <paramref name="widthPx"/> pixels wide; null when it cannot be drawn.</summary>
    public Task<BitmapSource?> RenderAsync(int index, int widthPx) => Task.Run(() => Render(index, widthPx));

    public BitmapSource? Render(int index, int widthPx)
    {
        var key = (index, widthPx);
        lock (_lock)
        {
            if (_cache.TryGetValue(key, out var hit))
            {
                return hit;
            }
        }
        try
        {
            var image = Pdfium()?.RenderWidth(index, widthPx);
            if (image is null)
            {
                return null;
            }
            lock (_lock)
            {
                _cache[key] = image;
                _order.AddLast(key);
                // Keep about 60 pictures.
                while (_order.Count > 60)
                {
                    _cache.Remove(_order.First!.Value);
                    _order.RemoveFirst();
                }
            }
            return image;
        }
        catch (Exception e) when (e is IOException or ArgumentException or ObjectDisposedException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _closed = true;
            _cache.Clear();
            _order.Clear();
        }
        // Waits for a picture being drawn: PDFium works under its own lock.
        lock (Core.Pdf.Pdfium.Lock)
        {
            _pdfium?.Dispose();
            _pdfium = null;
        }
    }
}

/// <summary>A page picture that appears when it is drawn (lists of pages).</summary>
public sealed class PageThumb : ObservableObject
{
    private BitmapSource? _image;
    private bool _isSelected;
    private int _rotation;

    public PageThumb(PdfDoc doc, int index)
    {
        Doc = doc;
        Index = index;
        var (w, h) = doc.PageSize(index);
        Aspect = w > 0 ? h / w : 1.414;
    }

    public PdfDoc Doc { get; }

    /// <summary>0-based page index in the original document.</summary>
    public int Index { get; }

    public int Number => Index + 1;

    /// <summary>Height / width of the page as shown.</summary>
    public double Aspect { get; }

    public BitmapSource? Image
    {
        get => _image;
        private set => Set(ref _image, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    /// <summary>Extra turn chosen by the user (organize), clockwise degrees.</summary>
    public int Rotation
    {
        get => _rotation;
        set => Set(ref _rotation, value);
    }

    private string _label = "";

    public string Label
    {
        get => _label;
        set => Set(ref _label, value);
    }

    public async void Load(int widthPx)
    {
        if (Image is not null)
        {
            return;
        }
        Image = await Doc.RenderAsync(Index, widthPx);
    }
}
