// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfEzermester.Core.Text;
using static PdfEzermester.Core.Pdf.PdfiumNative;

namespace PdfEzermester.Core.Pdf;

/// <summary>PDFium's global state: started once, and one call at a time (the library is not thread-safe).</summary>
public static class Pdfium
{
    public static readonly Lock Lock = new();

    private static bool _started;

    internal static void EnsureStarted()
    {
        lock (Lock)
        {
            if (!_started)
            {
                FPDF_InitLibrary();
                _started = true;
            }
        }
    }
}

/// <summary>
/// A PDF opened with PDFium (the PDF engine of the Chrome browser): page sizes, page images, the characters of a
/// page, and an unprotected copy. PDFium also reads many damaged files that other libraries refuse.
/// </summary>
public sealed unsafe class PdfiumDocument : IDisposable
{
    private readonly FileStream _stream;
    private GCHandle _streamHandle;
    private FpdfFileAccess* _access;
    private IntPtr _doc;
    private readonly Dictionary<int, (double W, double H)> _sizes = [];

    private PdfiumDocument(FileStream stream, GCHandle handle, FpdfFileAccess* access, IntPtr doc)
    {
        _stream = stream;
        _streamHandle = handle;
        _access = access;
        _doc = doc;
        lock (Pdfium.Lock)
        {
            PageCount = FPDF_GetPageCount(doc);
            IsEncrypted = FPDF_GetSecurityHandlerRevision(doc) >= 0;
        }
    }

    public int PageCount { get; }

    /// <summary>The file is encrypted (it needed a password, or it only restricts printing or editing).</summary>
    public bool IsEncrypted { get; }

    /// <summary>Opens a PDF; throws <see cref="PasswordNeededException"/> or <see cref="NotAPdfException"/>.</summary>
    public static PdfiumDocument Open(string path, string? password = null)
    {
        Pdfium.EnsureStarted();
        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new NotAPdfException(e);
        }
        if (stream.Length > uint.MaxValue)
        {
            stream.Dispose();
            throw new TooLargeException();
        }
        var handle = GCHandle.Alloc(stream);
        var access = (FpdfFileAccess*)NativeMemory.AllocZeroed((nuint)sizeof(FpdfFileAccess));
        access->FileLen = (uint)stream.Length;
        access->GetBlock = &GetBlock;
        access->Param = GCHandle.ToIntPtr(handle);
        IntPtr doc;
        uint error;
        lock (Pdfium.Lock)
        {
            doc = FPDF_LoadCustomDocument(access, string.IsNullOrEmpty(password) ? null : password);
            error = doc == IntPtr.Zero ? FPDF_GetLastError() : FPDF_ERR_SUCCESS;
        }
        if (doc == IntPtr.Zero)
        {
            NativeMemory.Free(access);
            handle.Free();
            stream.Dispose();
            throw error == FPDF_ERR_PASSWORD ? new PasswordNeededException(!string.IsNullOrEmpty(password)) : new NotAPdfException();
        }
        var result = new PdfiumDocument(stream, handle, access, doc);
        if (result.PageCount <= 0)
        {
            result.Dispose();
            throw new NotAPdfException();
        }
        return result;
    }

    [UnmanagedCallersOnly]
    private static int GetBlock(IntPtr param, uint position, byte* buffer, uint size)
    {
        try
        {
            var stream = (FileStream)GCHandle.FromIntPtr(param).Target!;
            stream.Position = position;
            var span = new Span<byte>(buffer, checked((int)size));
            stream.ReadExactly(span);
            return 1;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static int WriteBlock(FpdfFileWrite* self, byte* data, uint size)
    {
        try
        {
            var stream = (Stream)GCHandle.FromIntPtr(self->Handle).Target!;
            stream.Write(new ReadOnlySpan<byte>(data, checked((int)size)));
            return 1;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Width and height of the page in points, as shown (rotation applied).</summary>
    public (double Width, double Height) PageSize(int index)
    {
        lock (Pdfium.Lock)
        {
            if (_sizes.TryGetValue(index, out var s))
            {
                return s;
            }
            var page = LoadPage(index);
            try
            {
                s = (FPDF_GetPageWidthF(page), FPDF_GetPageHeightF(page));
                _sizes[index] = s;
                return s;
            }
            finally
            {
                FPDF_ClosePage(page);
            }
        }
    }

    /// <summary>
    /// The page as an image at <paramref name="dpi"/> dots per inch, but with its longer side at most
    /// <paramref name="maxSide"/> pixels, on white. The result is frozen (usable from any thread).
    /// </summary>
    public BitmapSource Render(int index, double dpi, int maxSide = 6000)
    {
        var (pw, ph) = PageSize(index);
        var scale = dpi / 72.0;
        var longest = Math.Max(pw, ph) * scale;
        if (longest > maxSide)
        {
            scale *= maxSide / longest;
        }
        var w = Math.Max(1, (int)Math.Round(pw * scale));
        var h = Math.Max(1, (int)Math.Round(ph * scale));
        return RenderPixels(index, w, h);
    }

    /// <summary>The page <paramref name="widthPx"/> pixels wide (previews).</summary>
    public BitmapSource RenderWidth(int index, int widthPx)
    {
        var (pw, ph) = PageSize(index);
        var w = Math.Clamp(widthPx, 1, 4096);
        var h = Math.Clamp((int)Math.Round(ph * w / Math.Max(pw, 1)), 1, 8192);
        return RenderPixels(index, w, h);
    }

    private BitmapSource RenderPixels(int index, int w, int h)
    {
        if ((long)w * h > 80_000_000)
        {
            throw new TooLargeException();
        }
        byte[] pixels;
        int stride;
        lock (Pdfium.Lock)
        {
            var page = LoadPage(index);
            var bitmap = FPDFBitmap_Create(w, h, 0);
            if (bitmap == IntPtr.Zero)
            {
                FPDF_ClosePage(page);
                throw new TooLargeException();
            }
            try
            {
                FPDFBitmap_FillRect(bitmap, 0, 0, w, h, 0xFFFFFFFF);
                FPDF_RenderPageBitmap(bitmap, page, 0, 0, w, h, 0, FPDF_ANNOT);
                stride = FPDFBitmap_GetStride(bitmap);
                pixels = new byte[stride * h];
                Marshal.Copy(FPDFBitmap_GetBuffer(bitmap), pixels, 0, pixels.Length);
            }
            finally
            {
                FPDFBitmap_Destroy(bitmap);
                FPDF_ClosePage(page);
            }
        }
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        image.Freeze();
        return image;
    }

    /// <summary>
    /// Saves the whole document into <paramref name="path"/>; with <paramref name="removeSecurity"/> without its
    /// password and restrictions (the user has opened it, so they may work with it).
    /// </summary>
    public void SaveCopy(string path, bool removeSecurity = true)
    {
        using var output = new FileStream(path, FileMode.Create, System.IO.FileAccess.Write, FileShare.None, 1 << 16);
        var handle = GCHandle.Alloc(output);
        var write = (FpdfFileWrite*)NativeMemory.AllocZeroed((nuint)sizeof(FpdfFileWrite));
        try
        {
            write->Version = 1;
            write->WriteBlock = &WriteBlock;
            write->Handle = GCHandle.ToIntPtr(handle);
            bool ok;
            lock (Pdfium.Lock)
            {
                ok = FPDF_SaveAsCopy(_doc, write, removeSecurity ? FPDF_REMOVE_SECURITY : FPDF_NO_INCREMENTAL);
            }
            if (!ok)
            {
                throw new IOException("PDFium could not save the document");
            }
        }
        finally
        {
            NativeMemory.Free(write);
            handle.Free();
        }
    }

    /// <summary>The characters of a page, positioned as the page is shown (origin top left, y down, points).</summary>
    public IReadOnlyList<Glyph> Glyphs(int index)
    {
        var result = new List<Glyph>();
        lock (Pdfium.Lock)
        {
            var page = LoadPage(index);
            var text = FPDFText_LoadPage(page);
            try
            {
                if (text == IntPtr.Zero)
                {
                    return result;
                }
                var map = DisplayMap(page);
                var fonts = new Dictionary<string, (bool Bold, bool Italic)>();
                var count = FPDFText_CountChars(text);
                for (var i = 0; i < count; i++)
                {
                    if (FPDFText_IsGenerated(text, i) == 1)
                    {
                        continue;
                    }
                    var code = FPDFText_GetUnicode(text, i);
                    // PDFium reports a hyphen at the end of a line (FPDFText_IsHyphen) as U+0002: keep it as "-".
                    if (code == 0x02)
                    {
                        code = '-';
                    }
                    string s;
                    if (code is >= 0xD800 and <= 0xDBFF && i + 1 < count && FPDFText_GetUnicode(text, i + 1) is var low and >= 0xDC00 and <= 0xDFFF)
                    {
                        s = new string([(char)code, (char)low]);
                    }
                    else if (code is 0 or 0xFFFE or 0xFFFF || code < 0x20 || code is >= 0xD800 and <= 0xDFFF || code > 0x10FFFF)
                    {
                        continue;
                    }
                    else
                    {
                        s = char.ConvertFromUtf32((int)code);
                    }
                    if (!FPDFText_GetLooseCharBox(text, i, out var box) || !FPDFText_GetCharOrigin(text, i, out var ox, out var oy))
                    {
                        continue;
                    }
                    var (x0, y0) = map(box.Left, box.Top);
                    var (x1, y1) = map(box.Right, box.Bottom);
                    var (_, baseline) = map(ox, oy);
                    var left = Math.Min(x0, x1);
                    var width = Math.Abs(x1 - x0);
                    var size = FPDFText_GetFontSize(text, i);
                    if (size < 0.5)
                    {
                        size = Math.Abs(y1 - y0);
                    }
                    var (bold, italic) = FontStyle(text, i, fonts);
                    result.Add(new Glyph((float)left, (float)baseline, (float)width, (float)size, s, bold, italic));
                    if (s.Length == 2)
                    {
                        i++;
                    }
                }
            }
            finally
            {
                if (text != IntPtr.Zero)
                {
                    FPDFText_ClosePage(text);
                }
                FPDF_ClosePage(page);
            }
        }
        return result;
    }

    /// <summary>How much of the page (0..1) is covered by pictures: a scanned page is one big picture.</summary>
    public double ImageCoverage(int index)
    {
        lock (Pdfium.Lock)
        {
            var page = LoadPage(index);
            try
            {
                var map = DisplayMap(page);
                double area = 0;
                var pw = FPDF_GetPageWidthF(page);
                var ph = FPDF_GetPageHeightF(page);
                var n = FPDFPage_CountObjects(page);
                for (var i = 0; i < n; i++)
                {
                    var obj = FPDFPage_GetObject(page, i);
                    if (FPDFPageObj_GetType(obj) != FPDF_PAGEOBJ_IMAGE || !FPDFPageObj_GetBounds(obj, out var l, out var b, out var r, out var t))
                    {
                        continue;
                    }
                    var (ax, ay) = map(l, b);
                    var (bx, by) = map(r, t);
                    var w = Math.Clamp(Math.Max(ax, bx), 0, pw) - Math.Clamp(Math.Min(ax, bx), 0, pw);
                    var h = Math.Clamp(Math.Max(ay, by), 0, ph) - Math.Clamp(Math.Min(ay, by), 0, ph);
                    area += Math.Max(0, w) * Math.Max(0, h);
                }
                return pw * ph <= 0 ? 0 : Math.Min(1, area / (pw * ph));
            }
            finally
            {
                FPDF_ClosePage(page);
            }
        }
    }

    /// <summary>Maps the page's user space to display space (points, origin top left), derived from PDFium's matrix.</summary>
    private static Func<double, double, (double X, double Y)> DisplayMap(IntPtr page)
    {
        const double scale = 64;
        var sx = (int)Math.Round(FPDF_GetPageWidthF(page) * scale);
        var sy = (int)Math.Round(FPDF_GetPageHeightF(page) * scale);
        FPDF_PageToDevice(page, 0, 0, sx, sy, 0, 0, 0, out var ox, out var oy);
        FPDF_PageToDevice(page, 0, 0, sx, sy, 0, 1000, 0, out var ax, out var ay);
        FPDF_PageToDevice(page, 0, 0, sx, sy, 0, 0, 1000, out var bx, out var by);
        double a = (ax - ox) / 1000.0, b = (ay - oy) / 1000.0, c = (bx - ox) / 1000.0, d = (by - oy) / 1000.0;
        return (x, y) => ((ox + a * x + c * y) / scale, (oy + b * x + d * y) / scale);
    }

    private static (bool Bold, bool Italic) FontStyle(IntPtr text, int index, Dictionary<string, (bool, bool)> cache)
    {
        var length = FPDFText_GetFontInfo(text, index, null, 0, out var flags);
        var name = "";
        if (length > 0 && length < 1024)
        {
            var buffer = stackalloc byte[(int)length];
            FPDFText_GetFontInfo(text, index, buffer, length, out flags);
            name = Encoding.UTF8.GetString(buffer, (int)length - 1);
        }
        var weight = FPDFText_GetFontWeight(text, index);
        var key = name + "|" + flags + "|" + weight;
        if (cache.TryGetValue(key, out var style))
        {
            return style;
        }
        var lower = name.ToLowerInvariant();
        var bold = weight >= 600 || (flags & (1 << 18)) != 0 || lower.Contains("bold") || lower.Contains("black") || lower.Contains("heavy");
        var italic = (flags & 64) != 0 || lower.Contains("italic") || lower.Contains("oblique");
        cache[key] = (bold, italic);
        return (bold, italic);
    }

    private IntPtr LoadPage(int index)
    {
        ObjectDisposedException.ThrowIf(_doc == IntPtr.Zero, this);
        if (index < 0 || index >= PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        var page = FPDF_LoadPage(_doc, index);
        return page == IntPtr.Zero ? throw new NotAPdfException() : page;
    }

    public void Dispose()
    {
        lock (Pdfium.Lock)
        {
            if (_doc != IntPtr.Zero)
            {
                FPDF_CloseDocument(_doc);
                _doc = IntPtr.Zero;
            }
        }
        if (_access != null)
        {
            NativeMemory.Free(_access);
            _access = null;
        }
        if (_streamHandle.IsAllocated)
        {
            _streamHandle.Free();
        }
        _stream.Dispose();
    }
}
