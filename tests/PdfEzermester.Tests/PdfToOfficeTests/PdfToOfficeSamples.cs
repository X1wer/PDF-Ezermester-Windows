// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace PdfEzermester.Tests.PdfToOfficeTests;

/// <summary>Test PDFs made in code: real text at known places, a table, and a page that is only a picture.</summary>
internal static class PdfToOfficeSamples
{
    public static byte[] TinyJpeg()
    {
        var pixels = Enumerable.Repeat((byte)0xC0, 8 * 8 * 4).ToArray();
        var image = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgr32, null, pixels, 32);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Page 1: a heading and a paragraph whose word is broken with a hyphen; page 2: a table of items, dates and
    /// amounts; page 3: only a picture (it stands for a scanned page).
    /// </summary>
    public static string MakeThreePagePdf(string path)
    {
        var options = new XPdfFontOptions(PdfFontEncoding.Unicode);
        var body = new XFont("Arial", 11, XFontStyleEx.Regular, options);
        var bold = new XFont("Arial", 24, XFontStyleEx.Bold, options);
        using var doc = new PdfDocument();

        var page1 = NewPage(doc);
        using (var g = XGraphics.FromPdfPage(page1))
        {
            g.DrawString("Havi összesítő", bold, XBrushes.Black, new XPoint(56, 80));
            g.DrawString("Az első sor egy hosszabb mondat eleje, amely itt tükör-", body, XBrushes.Black, new XPoint(56, 120));
            g.DrawString("fúrógép szóval folytatódik és ponttal ér véget.", body, XBrushes.Black, new XPoint(56, 134));
        }

        var page2 = NewPage(doc);
        using (var g = XGraphics.FromPdfPage(page2))
        {
            string[][] rows =
            [
                ["Tétel", "Dátum", "Összeg"],
                ["Lakbér", "2026.01.31", "120 000 Ft"],
                ["Kamat", "2026.02.01", "12,5%"],
                ["Villany", "2026.02.15", "14 500 Ft"],
            ];
            for (var r = 0; r < rows.Length; r++)
            {
                var y = 100 + r * 16;
                g.DrawString(rows[r][0], body, XBrushes.Black, new XPoint(56, y));
                g.DrawString(rows[r][1], body, XBrushes.Black, new XPoint(200, y));
                g.DrawString(rows[r][2], body, XBrushes.Black, new XPoint(400, y));
            }
        }

        var page3 = NewPage(doc);
        using (var g = XGraphics.FromPdfPage(page3))
        {
            using var picture = XImage.FromFile(Samples.Get("kep.png"));
            g.DrawImage(picture, 0, 0, page3.Width.Point, page3.Height.Point);
        }

        doc.Save(path);
        return path;
    }

    private static PdfPage NewPage(PdfDocument doc)
    {
        var page = doc.AddPage();
        page.Width = XUnit.FromPoint(595);
        page.Height = XUnit.FromPoint(842);
        return page;
    }
}
