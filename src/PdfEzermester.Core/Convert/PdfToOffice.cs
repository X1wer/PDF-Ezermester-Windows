// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfEzermester.Core.Office.Writing;
using PdfEzermester.Core.Pdf;
using PdfEzermester.Core.Text;

namespace PdfEzermester.Core.Convert;

/// <summary>
/// PDF to Word, Excel and PowerPoint. The text comes from where the PDF draws each character (it is not
/// recognized from pictures): Word gets paragraphs and headings, Excel rows and columns, PowerPoint one picture per
/// page with the page's text in the notes. Scanned pages (almost no text) go into Word as pictures.
/// </summary>
public static class PdfToOffice
{
    /// <summary>Pages with fewer readable characters than this are taken to be scanned pictures.</summary>
    private const int MinText = 8;

    private const int JpegQuality = 85;

    public static void ToWord(string inputPdf, string output, Progress progress, CancellationToken ct = default)
    {
        var blocks = new List<DBlock>();
        double pageW, pageH;
        using (var doc = PdfiumDocument.Open(inputPdf))
        {
            var n = doc.PageCount;
            (pageW, pageH) = doc.PageSize(0);
            // The body text size of the whole document decides what counts as a heading.
            var allLines = new List<IReadOnlyList<Line>>(n);
            for (var i = 0; i < n; i++)
            {
                ct.ThrowIfCancellationRequested();
                allLines.Add(TextLayout.Lines(doc.Glyphs(i)));
                progress((i + 1.0) / n * 0.5);
            }
            var body = TextLayout.Median(allLines.SelectMany(lines => lines).SelectMany(l => l.Words.Select(w => w.Size)));
            for (var i = 0; i < n; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (i > 0)
                {
                    blocks.Add(DBlock.PageBreak);
                }
                var lines = allLines[i];
                var chars = lines.Sum(l => l.Words.Sum(w => w.Text.Length));
                if (chars < MinText)
                {
                    // A scanned page: keep it as a picture, so nothing is lost.
                    var image = doc.Render(i, 150, 2200);
                    var (w, h) = doc.PageSize(i);
                    blocks.Add(new DBlock.Picture(Jpeg(image), true, (float)w, (float)h));
                }
                else
                {
                    foreach (var p in TextLayout.Paragraphs(lines, body))
                    {
                        float? size = p.Heading == 0 && body > 0 && Math.Abs(p.Size - body) > 1.5f ? p.Size : null;
                        blocks.Add(new DBlock.Para(p.Runs.Select(r => new DRun(r.Text, r.Bold, r.Italic, size)).ToList(), p.Heading));
                    }
                }
                progress(0.5 + (i + 1.0) / n * 0.45);
            }
        }
        ct.ThrowIfCancellationRequested();
        WriteFile(output, s => DocxWriter.Write(s, blocks, Path.GetFileNameWithoutExtension(inputPdf), (float)pageW, (float)pageH));
        progress(1);
    }

    /// <param name="pageSheetName">A composite format such as "Oldal {0}" / "Page {0}" for one sheet per page.</param>
    public static void ToExcel(string inputPdf, string output, bool oneSheet, string pageSheetName, Progress progress, CancellationToken ct = default)
    {
        var sheets = new List<XSheet>();
        var combined = new List<IReadOnlyList<XCell>>();
        var combinedText = new List<IReadOnlyList<string>>();
        using (var doc = PdfiumDocument.Open(inputPdf))
        {
            var n = doc.PageCount;
            for (var i = 0; i < n; i++)
            {
                ct.ThrowIfCancellationRequested();
                var table = TextLayout.Table(TextLayout.Lines(doc.Glyphs(i)));
                var rows = table.Select(row => (IReadOnlyList<XCell>)row.Select(Cell).ToList()).ToList();
                if (oneSheet)
                {
                    if (combined.Count > 0 && rows.Count > 0)
                    {
                        combined.Add([]);
                        combinedText.Add([]);
                    }
                    combined.AddRange(rows);
                    combinedText.AddRange(table);
                }
                else
                {
                    sheets.Add(new XSheet(string.Format(CultureInfo.InvariantCulture, pageSheetName, i + 1), rows, Widths(table)));
                }
                progress((i + 1.0) / n * 0.9);
            }
        }
        if (oneSheet)
        {
            var name = Path.GetFileNameWithoutExtension(inputPdf);
            if (TextLayout.IsBlank(name))
            {
                name = string.Format(CultureInfo.InvariantCulture, pageSheetName, 1);
            }
            sheets.Add(new XSheet(name, combined, Widths(combinedText)));
        }
        ct.ThrowIfCancellationRequested();
        WriteFile(output, s => XlsxWriter.Write(s, sheets, Path.GetFileNameWithoutExtension(inputPdf)));
        progress(1);
    }

    private static XCell Cell(string text)
    {
        if (TextLayout.IsBlank(text))
        {
            return XCell.Empty;
        }
        return NumberText.Cell(text) is { } v ? new XCell.Number(v.Number, v.Format) : new XCell.Text(text);
    }

    /// <summary>Column widths (Excel character units) from the longest text in each column.</summary>
    private static List<double> Widths(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var cols = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        return Enumerable.Range(0, cols).Select(c =>
        {
            var longest = rows.Max(r => c < r.Count ? r[c].Length : 0);
            return Math.Clamp(longest * 1.1 + 2, 6.0, 60.0);
        }).ToList();
    }

    public static void ToPowerPoint(string inputPdf, string output, bool notes, Progress progress, CancellationToken ct = default)
    {
        using var doc = PdfiumDocument.Open(inputPdf);
        var n = doc.PageCount;
        var (w0, h0) = doc.PageSize(0);
        // The slide has the shape of the first page; other pages are fitted onto it.
        var slideW = (long)Math.Round(w0 * 12700);
        var slideH = (long)Math.Round(h0 * 12700);
        var texts = new string?[n];
        if (notes)
        {
            for (var i = 0; i < n; i++)
            {
                ct.ThrowIfCancellationRequested();
                var text = string.Join("\n", TextLayout.Lines(doc.Glyphs(i)).Select(l => l.Text));
                texts[i] = TextLayout.IsBlank(text) ? null : text;
            }
        }
        progress(0.15);
        var aspect = h0 / w0;

        IEnumerable<PSlide> Slides()
        {
            for (var i = 0; i < n; i++)
            {
                ct.ThrowIfCancellationRequested();
                var page = Fitted(doc.Render(i, 200, 2000), aspect);
                yield return new PSlide(Jpeg(page), texts[i]);
                progress(0.15 + (i + 1.0) / n * 0.85);
            }
        }

        WriteFile(output, s => PptxWriter.Write(s, slideW, slideH, Slides(), n, Path.GetFileNameWithoutExtension(inputPdf)));
    }

    /// <summary>Writes the result; a half-written file (error or cancellation) is removed.</summary>
    private static void WriteFile(string path, Action<Stream> write)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
            write(stream);
        }
        catch
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            throw;
        }
    }

    /// <summary>The page on a white picture of the slide's shape (unchanged when it already has that shape).</summary>
    internal static BitmapSource Fitted(BitmapSource page, double aspect)
    {
        var pageAspect = (double)page.PixelHeight / page.PixelWidth;
        if (Math.Abs(pageAspect - aspect) < 0.01)
        {
            return page;
        }
        int w, h;
        if (pageAspect > aspect)
        {
            h = page.PixelHeight;
            w = (int)Math.Round(h / aspect);
        }
        else
        {
            w = page.PixelWidth;
            h = (int)Math.Round(w * aspect);
        }
        var source = page.Format == PixelFormats.Bgr32 ? page : new FormatConvertedBitmap(page, PixelFormats.Bgr32, null, 0);
        int pw = source.PixelWidth, ph = source.PixelHeight;
        var stride = w * 4;
        var pixels = new byte[stride * h];
        Array.Fill(pixels, (byte)0xFF);
        var left = (w - pw) / 2;
        var top = (h - ph) / 2;
        // The page's rows go straight into the middle of the white picture.
        source.CopyPixels(new System.Windows.Int32Rect(0, 0, pw, ph), pixels, stride, (top * stride) + (left * 4));
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        result.Freeze();
        return result;
    }

    internal static byte[] Jpeg(BitmapSource image)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = JpegQuality };
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }
}
