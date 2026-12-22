// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using PdfSharp.Drawing;

namespace PdfEzermester.Core.Pdf;

public enum PageSizeChoice
{
    A4,
    Letter,

    /// <summary>The page takes the shape of the picture.</summary>
    FitImage,
}

public enum OrientationChoice { Auto, Portrait, Landscape }

public enum MarginChoice { None, Small, Large }

/// <summary>A picture for the PDF and how much the user turned it (clockwise, degrees).</summary>
public sealed record ImageItem(string File, int ExtraRotation = 0);

/// <summary>Puts pictures onto PDF pages, one picture per page. JPEG photos are embedded as they are: no quality loss.</summary>
public static class ImagesToPdf
{
    public const double A4Width = 595.2756;
    public const double A4Height = 841.8898;

    public static double Points(MarginChoice m) => m switch
    {
        MarginChoice.Small => 20,
        MarginChoice.Large => 42,
        _ => 0,
    };

    public static void Convert(IReadOnlyList<ImageItem> items, PageSizeChoice size, OrientationChoice orientation, MarginChoice margin,
        string output, Progress progress, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfZero(items.Count);
        using var doc = PdfTools.NewDocument();
        for (var i = 0; i < items.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            AddPage(doc, items[i], size, orientation, margin);
            progress((i + 1.0) / items.Count * 0.95);
        }
        PdfTools.Save(doc, output);
        progress(1);
    }

    private static void AddPage(PdfSharp.Pdf.PdfDocument doc, ImageItem item, PageSizeChoice size, OrientationChoice orientation, MarginChoice margin)
    {
        var (image, camera) = Images.ForPdf(item.File);
        var rotation = PdfTools.Normalize(camera + item.ExtraRotation);
        var turned = rotation is 90 or 270;
        double iw = turned ? image.PixelHeight : image.PixelWidth;
        double ih = turned ? image.PixelWidth : image.PixelHeight;
        var m = Points(margin);

        double pw, ph;
        if (size == PageSizeChoice.FitImage)
        {
            // The longer side as long as an A4 page: big enough to print, small enough to view.
            var s = A4Height / Math.Max(iw, ih);
            pw = iw * s + 2 * m;
            ph = ih * s + 2 * m;
        }
        else
        {
            var (w, h) = size == PageSizeChoice.Letter ? (612.0, 792.0) : (A4Width, A4Height);
            var landscape = orientation switch
            {
                OrientationChoice.Portrait => false,
                OrientationChoice.Landscape => true,
                _ => iw > ih,
            };
            (pw, ph) = landscape ? (h, w) : (w, h);
        }
        var page = doc.AddPage();
        page.Width = XUnit.FromPoint(pw);
        page.Height = XUnit.FromPoint(ph);

        var availW = pw - 2 * m;
        var availH = ph - 2 * m;
        var scale = Math.Min(availW / iw, availH / ih);
        var bw = iw * scale;
        var bh = ih * scale;
        var x = m + (availW - bw) / 2;
        var y = m + (availH - bh) / 2;
        using var gfx = XGraphics.FromPdfPage(page);
        // Turn around the centre of the box; the picture is drawn in its own (unturned) size.
        gfx.RotateAtTransform(rotation, new XPoint(x + bw / 2, y + bh / 2));
        var (dw, dh) = turned ? (bh, bw) : (bw, bh);
        gfx.DrawImage(image, x + (bw - dw) / 2, y + (bh - dh) / 2, dw, dh);
    }
}

public enum ImageFormatChoice { Jpeg, Png }

/// <summary>Pages as pictures (one file per page).</summary>
public static class PdfToImages
{
    public static string Extension(ImageFormatChoice f) => f == ImageFormatChoice.Png ? ".png" : ".jpg";

    public static void Convert(string input, IReadOnlyList<int> pages, double dpi, ImageFormatChoice format, Func<int, string> outputFor,
        Progress progress, CancellationToken ct = default)
    {
        using var doc = PdfiumDocument.Open(input);
        for (var i = 0; i < pages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var image = doc.Render(pages[i], dpi);
            var bytes = format == ImageFormatChoice.Png ? Images.EncodePng(image) : Images.EncodeJpeg(image, 90);
            File.WriteAllBytes(outputFor(pages[i]), bytes);
            progress((i + 1.0) / pages.Count);
        }
    }
}
