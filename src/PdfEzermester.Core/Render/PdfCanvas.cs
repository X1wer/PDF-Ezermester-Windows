// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using OColors = PdfEzermester.Core.Office.Colors;

namespace PdfEzermester.Core.Render;

/// <summary>
/// Drawing on one PDF page in points, origin at the top left, y down (as Office lays out documents). A thin layer over
/// PDFsharp's XGraphics with the few operations the converters need. Colours are 0xAARRGGBB integers.
/// </summary>
internal sealed class PdfCanvas
{
    private readonly Stack<XGraphicsState> _states = new();

    public PdfCanvas(XGraphics graphics)
    {
        G = graphics;
    }

    public XGraphics G { get; }

    public static XColor Color(int argb) => XColor.FromArgb(OColors.A(argb), OColors.R(argb), OColors.G(argb), OColors.B(argb));

    public void Save() => _states.Push(G.Save());

    public void Restore()
    {
        if (_states.Count > 0)
        {
            G.Restore(_states.Pop());
        }
    }

    public void Translate(double dx, double dy) => G.TranslateTransform(dx, dy);

    public void Scale(double sx, double sy) => G.ScaleTransform(sx, sy);

    public void ScaleAt(double sx, double sy, double cx, double cy) => G.ScaleAtTransform(sx, sy, new XPoint(cx, cy));

    /// <summary>Turns clockwise (degrees) around a point.</summary>
    public void Rotate(double degrees, double cx, double cy) => G.RotateAtTransform(degrees, new XPoint(cx, cy));

    public void ClipRect(XRect rect) => G.IntersectClip(rect);

    public void ClipPath(XGraphicsPath path) => G.IntersectClip(path);

    public void FillRect(XRect rect, int argb)
    {
        if (OColors.A(argb) == 0 || rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }
        G.DrawRectangle(new XSolidBrush(Color(argb)), rect);
    }

    public void FillPath(XGraphicsPath path, int argb)
    {
        if (OColors.A(argb) == 0)
        {
            return;
        }
        G.DrawPath(new XSolidBrush(Color(argb)), path);
    }

    public void FillPath(XGraphicsPath path, XBrush brush) => G.DrawPath(brush, path);

    /// <summary>A pen; <paramref name="dash"/> gives dash and gap lengths in points.</summary>
    public static XPen Pen(int argb, double width, double[]? dash = null, bool roundJoin = false)
    {
        var w = Math.Max(0.1, width);
        var pen = new XPen(Color(argb), w);
        if (dash is { Length: > 0 })
        {
            pen.DashStyle = XDashStyle.Custom;
            pen.DashPattern = dash.Select(d => Math.Max(0.01, d / w)).ToArray();
        }
        if (roundJoin)
        {
            pen.LineJoin = XLineJoin.Round;
        }
        return pen;
    }

    public void Line(double x0, double y0, double x1, double y1, int argb, double width, double[]? dash = null)
    {
        if (OColors.A(argb) == 0)
        {
            return;
        }
        G.DrawLine(Pen(argb, width, dash), x0, y0, x1, y1);
    }

    public void StrokePath(XGraphicsPath path, XPen pen) => G.DrawPath(pen, path);

    public void DrawString(string text, XFont font, int argb, double x, double baseline)
    {
        if (text.Length == 0 || OColors.A(argb) == 0)
        {
            return;
        }
        G.DrawString(text, font, new XSolidBrush(Color(argb)), x, baseline, XStringFormats.BaseLineLeft);
    }

    /// <summary>
    /// Draws an image into <paramref name="dest"/>; <paramref name="crop"/> cuts fractions off the left, top, right and
    /// bottom of the source image first (as Office's picture cropping).
    /// </summary>
    public void DrawImage(XImage image, XRect dest, float[]? crop = null)
    {
        if (dest.Width <= 0 || dest.Height <= 0)
        {
            return;
        }
        if (crop is { Length: 4 } && crop.Any(c => Math.Abs(c) > 0.0001f))
        {
            var visibleW = 1.0 - crop[0] - crop[2];
            var visibleH = 1.0 - crop[1] - crop[3];
            if (visibleW <= 0.001 || visibleH <= 0.001)
            {
                return;
            }
            var fullW = dest.Width / visibleW;
            var fullH = dest.Height / visibleH;
            Save();
            ClipRect(dest);
            G.DrawImage(image, dest.X - crop[0] * fullW, dest.Y - crop[1] * fullH, fullW, fullH);
            Restore();
            return;
        }
        G.DrawImage(image, dest);
    }
}

/// <summary>
/// A new PDF document page by page, saved at the end. Text stays real, selectable text with the fonts embedded (only
/// the characters used); JPEG pictures are stored as they are.
/// </summary>
internal sealed class PdfOutput : IDisposable
{
    private readonly PdfDocument _doc = new();

    public PdfOutput(string? title = null)
    {
        _doc.Options.CompressContentStreams = true;
        _doc.Options.FlateEncodeMode = PdfFlateEncodeMode.BestCompression;
        _doc.Options.UseFlateDecoderForJpegImages = PdfUseFlateDecoderForJpegImages.Never;
        _doc.Info.Creator = "PDF Ezermester";
        if (!string.IsNullOrWhiteSpace(title))
        {
            _doc.Info.Title = title;
        }
    }

    public int PageCount => _doc.PageCount;

    /// <summary>A page of <paramref name="width"/> × <paramref name="height"/> points.</summary>
    public void Page(double width, double height, Action<PdfCanvas> draw)
    {
        var page = _doc.AddPage();
        page.Width = XUnit.FromPoint(Math.Clamp(width, 36, 14400));
        page.Height = XUnit.FromPoint(Math.Clamp(height, 36, 14400));
        using var gfx = XGraphics.FromPdfPage(page);
        draw(new PdfCanvas(gfx));
    }

    /// <summary>Saves the document (an empty one gets one blank A4 page).</summary>
    public void Save(string path)
    {
        if (_doc.PageCount == 0)
        {
            Page(595.3, 841.9, _ => { });
        }
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        _doc.Save(stream, closeStream: false);
    }

    public void Dispose() => _doc.Dispose();
}

/// <summary>
/// The pictures of a document, loaded when first drawn and kept for the document (PDFsharp stores each picture once).
/// Pictures Windows cannot decode (for example old EMF drawings) are left out.
/// </summary>
internal sealed class PictureCache(Func<string, byte[]?> load) : IDisposable
{
    private readonly Dictionary<string, XImage?> _images = [];
    private readonly List<MemoryStream> _streams = [];

    public XImage? Get(string part)
    {
        if (_images.TryGetValue(part, out var image))
        {
            return image;
        }
        image = null;
        var bytes = load(part);
        if (bytes is { Length: > 0 })
        {
            var stream = new MemoryStream(bytes, writable: false);
            try
            {
                if (!SensibleSize(stream))
                {
                    throw new NotSupportedException("picture too large");
                }
                stream.Position = 0;
                image = XImage.FromStream(stream);
                if (image.PixelWidth <= 0 || image.PixelHeight <= 0)
                {
                    image = null;
                }
                else
                {
                    _streams.Add(stream);
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException)
            {
                image = null;
            }
            if (image is null)
            {
                stream.Dispose();
            }
        }
        _images[part] = image;
        return image;
    }

    /// <summary>
    /// Reads only the picture's size: a small file may claim a gigantic picture that would not fit in memory when
    /// decoded. Pictures over 60 megapixels are left out.
    /// </summary>
    private static bool SensibleSize(Stream stream)
    {
        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(stream,
            System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation | System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile,
            System.Windows.Media.Imaging.BitmapCacheOption.None);
        if (decoder.Frames.Count == 0)
        {
            return false;
        }
        var frame = decoder.Frames[0];
        return frame.PixelWidth > 0 && frame.PixelHeight > 0 && (long)frame.PixelWidth * frame.PixelHeight <= 60_000_000;
    }

    public void Draw(PdfCanvas canvas, string part, XRect dest, float[]? crop = null)
    {
        if (Get(part) is XImage image)
        {
            canvas.DrawImage(image, dest, crop);
        }
    }

    public void Dispose()
    {
        foreach (var img in _images.Values)
        {
            img?.Dispose();
        }
        foreach (var s in _streams)
        {
            s.Dispose();
        }
    }
}
