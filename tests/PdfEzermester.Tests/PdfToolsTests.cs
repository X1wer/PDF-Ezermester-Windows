// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using PdfEzermester.Core.Pdf;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace PdfEzermester.Tests;

public class PdfToolsTests
{
    /// <summary>A PDF with numbered pages ("Page 1"…) of the given rotations; optionally with a shifted media and crop box.</summary>
    internal static string MakePdf(string path, int pages, int[]? rotations = null, bool cropped = false, string? userPassword = null)
    {
        using var doc = new PdfDocument();
        for (var i = 0; i < pages; i++)
        {
            var page = doc.AddPage();
            page.Width = XUnit.FromPoint(600);
            page.Height = XUnit.FromPoint(800);
            using (var g = XGraphics.FromPdfPage(page))
            {
                g.DrawString($"Page {i + 1}", new XFont("Arial", 30), XBrushes.Black, 200, 400);
            }
            if (cropped)
            {
                page.Elements.SetValue("/MediaBox", new PdfRectangle(new XRect(50, 100, 600, 800)));
                page.Elements.SetValue("/CropBox", new PdfRectangle(new XRect(100, 150, 400, 500)));
            }
            page.Rotate = rotations is null ? 0 : rotations[i % rotations.Length];
        }
        if (userPassword is not null)
        {
            doc.SecuritySettings.UserPassword = userPassword;
            doc.SecuritySettings.OwnerPassword = userPassword + "-owner";
        }
        doc.Save(path);
        return path;
    }

    internal static string Text(string pdf, int page)
    {
        using var doc = PdfiumDocument.Open(pdf);
        return string.Concat(doc.Glyphs(page).Select(g => g.Text));
    }

    [Fact]
    public void MergesInOrder()
    {
        using var tmp = new TempDir();
        var a = MakePdf(tmp.File("a.pdf"), 2);
        var b = MakePdf(tmp.File("b.pdf"), 3, [90]);
        var output = tmp.File("out.pdf");
        PdfTools.Merge([a, b], output, ProgressExtensions.None);
        using var doc = PdfiumDocument.Open(output);
        Assert.Equal(5, doc.PageCount);
        Assert.Contains("Page 2", Text(output, 1));
        Assert.Contains("Page 1", Text(output, 2));
        Assert.Equal((800, 600), doc.PageSize(3)); // the turned pages of b stay turned
    }

    [Fact]
    public void SplitsIntoParts()
    {
        using var tmp = new TempDir();
        var input = MakePdf(tmp.File("in.pdf"), 5);
        var parts = Core.Util.PageRanges.Parse("1-2, 5, 3", 5);
        PdfTools.Split(input, parts.Select(p => (IReadOnlyList<int>)p).ToList(), i => tmp.File($"part{i}.pdf"), ProgressExtensions.None);
        Assert.Equal(2, PdfTools.PageCount(tmp.File("part0.pdf")));
        Assert.Contains("Page 5", Text(tmp.File("part1.pdf"), 0));
        Assert.Contains("Page 3", Text(tmp.File("part2.pdf"), 0));
    }

    [Fact]
    public void OrganizesTurnsAndDropsPages()
    {
        using var tmp = new TempDir();
        var input = MakePdf(tmp.File("in.pdf"), 4, [0, 90]);
        var output = tmp.File("out.pdf");
        PdfTools.Organize(input, [new PagePlan(3, 0), new PagePlan(0, 90), new PagePlan(0, 0), new PagePlan(1, 270)], output);
        using var doc = PdfiumDocument.Open(output);
        Assert.Equal(4, doc.PageCount);
        Assert.Contains("Page 4", Text(output, 0));
        Assert.Equal((800, 600), doc.PageSize(0)); // page 4 had 90
        Assert.Equal((800, 600), doc.PageSize(1)); // page 1 turned by 90
        Assert.Equal((600, 800), doc.PageSize(2)); // page 1 again, unturned
        Assert.Equal((600, 800), doc.PageSize(3)); // page 2: 90 + 270
        Assert.Contains("Page 1", Text(output, 2));
    }

    [Fact]
    public void PreparesProtectedPdf()
    {
        using var tmp = new TempDir();
        var input = MakePdf(tmp.File("secret.pdf"), 2, userPassword: "titok");
        var none = Assert.Throws<PasswordNeededException>(() => PdfTools.Prepare(input, null, () => tmp.File("x.pdf")));
        Assert.False(none.Wrong);
        var wrong = Assert.Throws<PasswordNeededException>(() => PdfTools.Prepare(input, "rossz", () => tmp.File("x.pdf")));
        Assert.True(wrong.Wrong);
        var prepared = PdfTools.Prepare(input, "titok", () => tmp.File("open.pdf"));
        Assert.Equal(tmp.File("open.pdf"), prepared.File);
        Assert.Equal(2, prepared.PageCount);
        using var doc = PdfiumDocument.Open(prepared.File);
        Assert.False(doc.IsEncrypted);
        // The unlocked copy works with the PDFsharp tools too.
        PdfTools.Organize(prepared.File, [new PagePlan(1, 0)], tmp.File("one.pdf"));
        Assert.Contains("Page 2", Text(tmp.File("one.pdf"), 0));
    }

    [Fact]
    public void PreparesPlainPdfWithoutCopy()
    {
        using var tmp = new TempDir();
        var input = MakePdf(tmp.File("plain.pdf"), 3);
        var prepared = PdfTools.Prepare(input, null, () => throw new InvalidOperationException("no copy needed"));
        Assert.Equal(input, prepared.File);
        Assert.Equal(3, prepared.PageCount);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(90, false)]
    [InlineData(180, false)]
    [InlineData(270, false)]
    [InlineData(0, true)]
    [InlineData(90, true)]
    [InlineData(180, true)]
    [InlineData(270, true)]
    public void OverlaysLandWhereTheReaderSeesThem(int rotation, bool cropped)
    {
        using var tmp = new TempDir();
        var input = MakePdf(tmp.File("in.pdf"), 1, [rotation], cropped);
        var output = tmp.File("out.pdf");
        Stamper.ApplyOverlays(input,
        [
            new BoxOverlay(0, 0.1, 0.2, 0.15, 0.1, 0x000000),
            new TextOverlay(0, 0.5, 0.7, "Árvíztűrő", 12, 0x000000),
        ], output, ProgressExtensions.None);
        using var doc = PdfiumDocument.Open(output);
        var image = doc.Render(0, 72);
        Samples.Keep(image, $"overlay-{rotation}-{cropped}.png");
        Assert.True(Samples.Brightness(image, 0.11, 0.21, 0.24, 0.29) < 30, "the box is where it was put");
        Assert.True(Samples.Brightness(image, 0.30, 0.21, 0.45, 0.29) > 200, "and not beside it");
        var (w, h) = doc.PageSize(0);
        var glyphs = doc.Glyphs(0).Where(g => "Árvíztűrő".Contains(g.Text)).ToList();
        Assert.Equal("Árvíztűrő", string.Concat(glyphs.Select(g => g.Text)));
        Assert.InRange(glyphs[0].X, 0.5 * w - 2, 0.5 * w + 3);
        Assert.InRange(glyphs[0].Y, 0.7 * h + 5, 0.7 * h + 14);
    }

    [Fact]
    public void NumbersPagesFromTheGivenPage()
    {
        using var tmp = new TempDir();
        var input = MakePdf(tmp.File("in.pdf"), 3, [0, 90, 0]);
        var output = tmp.File("out.pdf");
        Stamper.AddPageNumbers(input, new PageNumbering(NumberPosition.BottomRight, NumberFormat.OfTotal, FirstNumber: 1, FromPage: 1), output, ProgressExtensions.None);
        Assert.DoesNotContain("/", Text(output, 0));
        Assert.Contains("1 / 2", Text(output, 1));
        Assert.Contains("2 / 2", Text(output, 2));
        using var doc = PdfiumDocument.Open(output);
        var (w, h) = doc.PageSize(1);
        var slash = Assert.Single(doc.Glyphs(1), g => g.Text == "/");
        Assert.True(slash.X > w * 0.8 && slash.Y > h * 0.9, "bottom right as the reader sees the turned page");
    }

    [Fact]
    public void WatermarksEveryPageInTheMiddle()
    {
        using var tmp = new TempDir();
        var input = MakePdf(tmp.File("in.pdf"), 2, [0, 270]);
        var output = tmp.File("out.pdf");
        Stamper.AddWatermark(input, new Watermark("MINTA", Opacity: 0.5, Color: 0xFF0000), output, ProgressExtensions.None);
        using var doc = PdfiumDocument.Open(output);
        for (var p = 0; p < 2; p++)
        {
            Assert.Contains("MINTA", string.Concat(doc.Glyphs(p).Select(g => g.Text)));
            var image = doc.Render(p, 50);
            Samples.Keep(image, $"watermark-{p}.png");
            Assert.True(Samples.Brightness(image, 0.45, 0.45, 0.55, 0.55) < 245, "something is drawn in the middle");
        }
    }

    [Fact]
    public void ImagesBecomePages()
    {
        using var tmp = new TempDir();
        var output = tmp.File("out.pdf");
        ImagesToPdf.Convert([new ImageItem(Samples.Get("kep.png")), new ImageItem(Samples.Get("kep.png"), 90)],
            PageSizeChoice.A4, OrientationChoice.Auto, MarginChoice.Small, output, ProgressExtensions.None);
        using var doc = PdfiumDocument.Open(output);
        Assert.Equal(2, doc.PageCount);
        Samples.Keep(doc.Render(0, 40), "images-0.png");
        Samples.Keep(doc.Render(1, 40), "images-1.png");
        var fit = tmp.File("fit.pdf");
        ImagesToPdf.Convert([new ImageItem(Samples.Get("kep.png"))], PageSizeChoice.FitImage, OrientationChoice.Auto, MarginChoice.None, fit, ProgressExtensions.None);
        using var f = PdfiumDocument.Open(fit);
        var (w, h) = f.PageSize(0);
        Assert.Equal(ImagesToPdf.A4Height, Math.Max(w, h), 1);
    }

    [Fact]
    public void JpegPhotosAreEmbeddedUnchanged()
    {
        using var tmp = new TempDir();
        var jpeg = tmp.File("photo.jpg");
        File.WriteAllBytes(jpeg, Images.EncodeJpeg(Images.Decode(Samples.Get("kep.png")), 77));
        var output = tmp.File("out.pdf");
        ImagesToPdf.Convert([new ImageItem(jpeg)], PageSizeChoice.A4, OrientationChoice.Portrait, MarginChoice.None, output, ProgressExtensions.None);
        var pdf = File.ReadAllBytes(output);
        var original = File.ReadAllBytes(jpeg);
        Assert.True(pdf.AsSpan().IndexOf(original.AsSpan(0, 200)) >= 0, "the JPEG bytes are in the PDF as they were");
    }

    [Fact]
    public void PagesBecomeImages()
    {
        using var tmp = new TempDir();
        var input = MakePdf(tmp.File("in.pdf"), 3);
        PdfToImages.Convert(input, [0, 2], 100, ImageFormatChoice.Png, p => tmp.File($"page{p + 1}.png"), ProgressExtensions.None);
        Assert.True(File.Exists(tmp.File("page1.png")));
        Assert.True(File.Exists(tmp.File("page3.png")));
        var img = Images.Decode(tmp.File("page3.png"));
        Assert.Equal((int)Math.Round(600 * 100 / 72.0), img.PixelWidth);
    }
}
