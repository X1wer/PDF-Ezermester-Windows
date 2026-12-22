// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Windows.Media;
using PdfEzermester.Core.Util;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace PdfEzermester.Core.Pdf;

/// <summary>
/// Something put onto an existing page. Positions are fractions of the page as the user sees it (0..1 from the left
/// and from the top); text sizes are points of the page.
/// </summary>
public abstract record Overlay(int Page);

/// <summary>Text whose first line's top-left corner is at <paramref name="X"/>, <paramref name="Y"/>; lines separated by \n.</summary>
public sealed record TextOverlay(int Page, double X, double Y, string Text, double Size, uint Color, bool Bold = false) : Overlay(Page);

/// <summary>A picture (a photo or a signature) in the box X, Y, W, H; it must be upright already.</summary>
public sealed record ImageOverlay(int Page, double X, double Y, double W, double H, string File) : Overlay(Page);

/// <summary>A filled rectangle: covers what is under it (for example with white or black).</summary>
public sealed record BoxOverlay(int Page, double X, double Y, double W, double H, uint Color) : Overlay(Page);

public enum NumberPosition { BottomCenter, BottomRight, BottomLeft, TopCenter, TopRight }

public enum NumberFormat { Plain, OfTotal }

public sealed record PageNumbering(
    NumberPosition Position = NumberPosition.BottomCenter,
    NumberFormat Format = NumberFormat.Plain,
    int FirstNumber = 1,
    // 0-based index of the first page that gets a number (the pages before it, like a cover, stay empty).
    int FromPage = 0,
    double Size = 14);

public sealed record Watermark(
    string Text,
    double Opacity = 0.3,
    uint Color = 0x808080,
    bool Diagonal = true,
    // Font size relative to the automatic size that fills most of the page.
    double Scale = 1);

/// <summary>Text, pictures, boxes, page numbers and watermarks drawn onto existing pages (PDFsharp).</summary>
public static class Stamper
{
    public const double LineHeight = 1.2;

    /// <summary>Arial is on every Windows and has every letter of Hungarian and the other European languages.</summary>
    public const string FontFamily = "Arial";

    private static readonly XPdfFontOptions FontOptions = new(PdfFontEncoding.Unicode);

    public static DisplayedPage Displayed(PdfPage page)
    {
        var media = Box(page, "/MediaBox") ?? new PageBox(0, 0, page.Width.Point, page.Height.Point);
        var crop = Box(page, "/CropBox") is { } c
            ? new PageBox(Math.Max(c.Llx, media.Llx), Math.Max(c.Lly, media.Lly), Math.Min(c.Urx, media.Urx), Math.Min(c.Ury, media.Ury))
            : media;
        if (crop.Width <= 0 || crop.Height <= 0)
        {
            crop = media;
        }
        return new DisplayedPage(crop, PdfTools.Normalize(page.Rotate));
    }

    private static PageBox? Box(PdfPage page, string key)
    {
        if (!page.Elements.ContainsKey(key))
        {
            return null;
        }
        var r = page.Elements.GetRectangle(key);
        if (r.IsZero)
        {
            return null;
        }
        return new PageBox(Math.Min(r.X1, r.X2), Math.Min(r.Y1, r.Y2), Math.Max(r.X1, r.X2), Math.Max(r.Y1, r.Y2));
    }

    /// <summary>
    /// Opens the page for drawing in "screen space": origin in the top-left corner of the page as the reader sees it,
    /// y down, points. PDFsharp itself draws in the unrotated page with the origin at the top of the media box's
    /// height, ignoring /Rotate and the crop box; the transform set here undoes that.
    /// </summary>
    public static XGraphics Open(PdfPage page, out DisplayedPage shown)
    {
        shown = Displayed(page);
        var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
        var flipShown = new Affine(1, 0, 0, -1, 0, shown.Height);
        var pdfsharp = new Affine(1, 0, 0, -1, 0, page.Height.Point);
        var m = pdfsharp.Times(shown.DisplayToUser()).Times(flipShown);
        gfx.MultiplyTransform(new XMatrix(m.A, m.B, m.C, m.D, m.E, m.F));
        return gfx;
    }

    public static XFont Font(double size, bool bold = false) =>
        new(FontFamily, size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular, FontOptions);

    public static XColor Color(uint rgb, double opacity = 1) =>
        XColor.FromArgb((int)Math.Round(Math.Clamp(opacity, 0, 1) * 255), (int)((rgb >> 16) & 0xFF), (int)((rgb >> 8) & 0xFF), (int)(rgb & 0xFF));

    public static void ApplyOverlays(string input, IReadOnlyList<Overlay> overlays, string output, Progress progress, CancellationToken ct = default)
    {
        using var doc = PdfTools.OpenForChange(input);
        var images = new Dictionary<string, XImage>(StringComparer.OrdinalIgnoreCase);
        var byPage = overlays.GroupBy(o => o.Page).ToList();
        for (var i = 0; i < byPage.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var page = doc.Pages[byPage[i].Key];
            using (var gfx = Open(page, out var shown))
            {
                foreach (var item in byPage[i])
                {
                    switch (item)
                    {
                        case BoxOverlay box:
                            gfx.DrawRectangle(new XSolidBrush(Color(box.Color)), box.X * shown.Width, box.Y * shown.Height, box.W * shown.Width, box.H * shown.Height);
                            break;
                        case ImageOverlay img:
                            if (!images.TryGetValue(img.File, out var image))
                            {
                                image = Images.ForPdf(img.File).Image;
                                images[img.File] = image;
                            }
                            gfx.DrawImage(image, img.X * shown.Width, img.Y * shown.Height, img.W * shown.Width, img.H * shown.Height);
                            break;
                        case TextOverlay text:
                            DrawTextBlock(gfx, text.Text, text.X * shown.Width, text.Y * shown.Height, text.Size, text.Color, text.Bold);
                            break;
                    }
                }
            }
            progress((i + 1.0) / byPage.Count);
        }
        PdfTools.Save(doc, output);
    }

    /// <summary>Multi-line text whose first line's top is at <paramref name="top"/>.</summary>
    public static void DrawTextBlock(XGraphics gfx, string text, double left, double top, double size, uint color, bool bold)
    {
        var font = Font(size, bold);
        var brush = new XSolidBrush(Color(color));
        var ascent = Ascent(font);
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var safe = Printable(lines[i], bold);
            if (safe.Length == 0)
            {
                continue;
            }
            gfx.DrawString(safe, font, brush, left, top + ascent + i * size * LineHeight, XStringFormats.BaseLineLeft);
        }
    }

    /// <summary>The height of the tallest letters above the baseline, in points.</summary>
    public static double Ascent(XFont font) =>
        font.Metrics.UnitsPerEm > 0 ? font.Metrics.Ascent * font.Size / font.Metrics.UnitsPerEm : font.Size * 0.8;

    /// <summary>Width of <paramref name="text"/> in points.</summary>
    public static double Width(string text, XFont font)
    {
        using var measure = XGraphics.CreateMeasureContext(new XSize(1000, 1000), XGraphicsUnit.Point, XPageDirection.Downwards);
        return measure.MeasureString(text, font).Width;
    }

    public static void AddPageNumbers(string input, PageNumbering numbering, string output, Progress progress, CancellationToken ct = default)
    {
        using var doc = PdfTools.OpenForChange(input);
        var font = Font(numbering.Size);
        var ascent = Ascent(font);
        var total = doc.PageCount;
        var numbered = Math.Max(0, total - numbering.FromPage);
        for (var i = numbering.FromPage; i < total; i++)
        {
            ct.ThrowIfCancellationRequested();
            var n = numbering.FirstNumber + (i - numbering.FromPage);
            var label = numbering.Format == NumberFormat.OfTotal
                ? $"{n} / {numbering.FirstNumber + numbered - 1}"
                : n.ToString(CultureInfo.InvariantCulture);
            using (var gfx = Open(doc.Pages[i], out var shown))
            {
                var w = gfx.MeasureString(label, font).Width;
                var edge = Math.Clamp(Math.Min(shown.Width, shown.Height) * 0.045, 14, 40);
                var x = numbering.Position switch
                {
                    NumberPosition.BottomCenter or NumberPosition.TopCenter => (shown.Width - w) / 2,
                    NumberPosition.BottomRight or NumberPosition.TopRight => shown.Width - edge - w,
                    _ => edge,
                };
                var baseline = numbering.Position is NumberPosition.TopCenter or NumberPosition.TopRight
                    ? edge + ascent
                    : shown.Height - edge;
                gfx.DrawString(label, font, XBrushes.Black, x, baseline, XStringFormats.BaseLineLeft);
            }
            progress((i + 1.0 - numbering.FromPage) / Math.Max(1, numbered));
        }
        PdfTools.Save(doc, output);
    }

    public static void AddWatermark(string input, Watermark mark, string output, Progress progress, CancellationToken ct = default)
    {
        var text = mark.Text.Trim();
        ArgumentException.ThrowIfNullOrEmpty(text);
        var safe = Printable(text, bold: true);
        if (safe.Length == 0)
        {
            safe = "?";
        }
        var unitWidth = Width(safe, Font(100, bold: true)) / 100;
        using var doc = PdfTools.OpenForChange(input);
        var total = doc.PageCount;
        for (var i = 0; i < total; i++)
        {
            ct.ThrowIfCancellationRequested();
            using (var gfx = Open(doc.Pages[i], out var shown))
            {
                var angle = mark.Diagonal ? Math.Atan2(shown.Height, shown.Width) * 180 / Math.PI : 0;
                var length = mark.Diagonal ? Math.Sqrt(shown.Width * shown.Width + shown.Height * shown.Height) : shown.Width;
                // Fill about 70% of the line, but never taller than a fifth of the page.
                var size = Math.Min(length * 0.7 / unitWidth, Math.Min(shown.Width, shown.Height) / 5) * mark.Scale;
                var font = Font(size, bold: true);
                var w = unitWidth * size;
                // From the lower left to the upper right corner: on the screen (y down) that is a negative angle.
                gfx.RotateAtTransform(-angle, new XPoint(shown.Width / 2, shown.Height / 2));
                gfx.DrawString(safe, font, new XSolidBrush(Color(mark.Color, mark.Opacity)),
                    shown.Width / 2 - w / 2, shown.Height / 2 + size * 0.35, XStringFormats.BaseLineLeft);
            }
            progress((i + 1.0) / total);
        }
        PdfTools.Save(doc, output);
    }

    /// <summary>Leaves out control characters and shows as "?" what Arial cannot draw (for example emoji); a tab becomes four spaces.</summary>
    public static string Printable(string text, bool bold = false)
    {
        var map = Glyphs(bold);
        var sb = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == '\t')
            {
                sb.Append("    ");
                continue;
            }
            if (Rune.IsControl(rune))
            {
                continue;
            }
            sb.Append(map is null || map.ContainsKey(rune.Value) ? rune.ToString() : "?");
        }
        return sb.ToString();
    }

    private static readonly Lock GlyphLock = new();
    private static IDictionary<int, ushort>? _regular;
    private static IDictionary<int, ushort>? _bold;

    private static IDictionary<int, ushort>? Glyphs(bool bold)
    {
        lock (GlyphLock)
        {
            ref var slot = ref bold ? ref _bold : ref _regular;
            if (slot is null)
            {
                var typeface = new Typeface(new System.Windows.Media.FontFamily(FontFamily), System.Windows.FontStyles.Normal,
                    bold ? System.Windows.FontWeights.Bold : System.Windows.FontWeights.Normal, System.Windows.FontStretches.Normal);
                if (typeface.TryGetGlyphTypeface(out var glyphs))
                {
                    slot = glyphs.CharacterToGlyphMap;
                }
            }
            return slot;
        }
    }
}
