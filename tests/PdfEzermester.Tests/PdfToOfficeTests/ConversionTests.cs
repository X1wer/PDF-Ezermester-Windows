// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using PdfEzermester.Core.Convert;
using PdfEzermester.Core.Pdf;

namespace PdfEzermester.Tests.PdfToOfficeTests;

public class ConversionTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";

    private static string WordText(OoxmlCheck pkg) =>
        string.Join("\n", pkg.Xml("word/document.xml").Descendants(W + "p").Select(p => string.Concat(p.Descendants(W + "t").Select(t => t.Value))));

    /// <summary>Every cell of every sheet: (sheet, reference, type, value, number format or null).</summary>
    private static List<(int Sheet, string Ref, string Type, string Value, string? Format)> Cells(OoxmlCheck pkg)
    {
        var formats = pkg.Xml("xl/styles.xml").Descendants(S + "numFmt").Select(e => (string)e.Attribute("formatCode")!).ToList();
        var result = new List<(int, string, string, string, string?)>();
        for (var i = 1; pkg.Has($"xl/worksheets/sheet{i}.xml"); i++)
        {
            foreach (var c in pkg.Xml($"xl/worksheets/sheet{i}.xml").Descendants(S + "c"))
            {
                var type = (string?)c.Attribute("t") ?? "n";
                var value = type == "inlineStr" ? c.Element(S + "is")!.Value : c.Element(S + "v")!.Value;
                var style = (int?)c.Attribute("s");
                result.Add((i, (string)c.Attribute("r")!, type, value, style is { } s ? formats[s - 1] : null));
            }
        }
        return result;
    }

    [Fact]
    public void OfficeSamplePdfToWordExcelAndPowerPoint()
    {
        using var tmp = new TempDir();
        var src = Samples.Get("minta-excel.pdf");
        var docx = tmp.File("out.docx");
        var steps = new List<double>();
        PdfToOffice.ToWord(src, docx, steps.Add);
        Assert.Equal(1.0, steps[^1]);
        Assert.True(steps.Zip(steps.Skip(1)).All(p => p.Second >= p.First), "progress goes forward");
        var text = WordText(new OoxmlCheck(docx));
        Assert.Contains("Havi kiadások 2026", text);

        var xlsx = tmp.File("out.xlsx");
        PdfToOffice.ToExcel(src, xlsx, oneSheet: false, "{0}. oldal", ProgressExtensions.None);
        var pkg = new OoxmlCheck(xlsx);
        Assert.Equal("1. oldal", (string)pkg.Xml("xl/workbook.xml").Descendants(S + "sheet").First().Attribute("name")!);
        var cells = Cells(pkg);
        var dump = string.Join("|", cells.Select(c => $"{c.Type}:{c.Value}"));
        Assert.True(cells.Any(c => c.Type == "inlineStr" && c.Value == "Élelmiszer"), dump);
        // Amounts became numbers.
        Assert.True(cells.Any(c => c.Type == "n" && double.TryParse(c.Value, System.Globalization.CultureInfo.InvariantCulture, out var v) && v == 120000.0), dump);

        var pptx = tmp.File("out.pptx");
        PdfToOffice.ToPowerPoint(Samples.Get("minta-ppt.pdf"), pptx, notes: true, ProgressExtensions.None);
        var ppt = new OoxmlCheck(pptx);
        Assert.True(ppt.Has("ppt/slides/slide4.xml"));
        Assert.False(ppt.Has("ppt/slides/slide5.xml"));
        Assert.Contains(ppt.Parts, p => p.StartsWith("ppt/notesSlides/notesSlide1.xml"));
        Assert.Contains("PDF Ezermester", string.Concat(Enumerable.Range(1, 4).Select(i => string.Concat(ppt.Xml($"ppt/notesSlides/notesSlide{i}.xml").Descendants(A + "t").Select(t => t.Value)))));
    }

    [Fact]
    public void WordGetsHeadingsJoinedWordsAndScannedPagesAsPictures()
    {
        using var tmp = new TempDir();
        var src = PdfToOfficeSamples.MakeThreePagePdf(tmp.File("minta-teszt.pdf"));
        var docx = tmp.File("out.docx");
        PdfToOffice.ToWord(src, docx, ProgressExtensions.None);
        var pkg = new OoxmlCheck(docx);
        var doc = pkg.Xml("word/document.xml");
        var paras = doc.Descendants(W + "p").ToList();
        var heading = paras.First(p => p.Descendants(W + "pStyle").Any());
        Assert.Equal("Heading1", (string?)heading.Descendants(W + "pStyle").Single().Attribute(W + "val"));
        Assert.Equal("Havi összesítő", string.Concat(heading.Descendants(W + "t").Select(t => t.Value)));
        var text = WordText(pkg);
        Assert.Contains("amely itt tükörfúrógép szóval folytatódik", text);
        Assert.Equal(2, doc.Descendants(W + "br").Count(b => (string?)b.Attribute(W + "type") == "page"));
        Assert.Single(doc.Descendants(W + "drawing"));
        var jpeg = pkg.Bytes("word/media/image1.jpeg");
        Assert.True(jpeg is [0xFF, 0xD8, ..], "a JPEG picture");
        Assert.Contains("minta-teszt", pkg.Xml("docProps/core.xml").Root!.Value);
    }

    [Fact]
    public void ExcelGetsRealNumbersPercentagesAndDates()
    {
        using var tmp = new TempDir();
        var src = PdfToOfficeSamples.MakeThreePagePdf(tmp.File("minta-teszt.pdf"));
        var xlsx = tmp.File("out.xlsx");
        PdfToOffice.ToExcel(src, xlsx, oneSheet: false, "Oldal {0}", ProgressExtensions.None);
        var pkg = new OoxmlCheck(xlsx);
        Assert.Equal(["Oldal 1", "Oldal 2", "Oldal 3"], pkg.Xml("xl/workbook.xml").Descendants(S + "sheet").Select(e => (string)e.Attribute("name")!));
        var cells = Cells(pkg).Where(c => c.Sheet == 2).ToList();
        var dump = string.Join("|", cells.Select(c => $"{c.Ref}={c.Type}:{c.Value}:{c.Format}"));
        Assert.Contains(cells, c => c is { Type: "inlineStr", Value: "Lakbér" });
        Assert.True(cells.Any(c => c is { Type: "n", Value: "120000", Format: "#,##0\\ \"Ft\"" }), dump);
        Assert.True(cells.Any(c => c is { Type: "n", Value: "14500" }), dump);
        Assert.True(cells.Any(c => c is { Type: "n", Value: "0.125", Format: "0.0%" }), dump);
        Assert.True(cells.Any(c => c is { Type: "n", Value: "46053", Format: "yyyy.mm.dd" }), dump);
        // The amounts are in one column, next to the dates.
        var amount = cells.Single(c => c.Value == "120000");
        var date = cells.Single(c => c.Value == "46053");
        Assert.Equal(date.Ref[1..], amount.Ref[1..]);
        Assert.True(string.CompareOrdinal(amount.Ref, date.Ref) > 0, dump);

        var one = tmp.File("one.xlsx");
        PdfToOffice.ToExcel(src, one, oneSheet: true, "Oldal {0}", ProgressExtensions.None);
        var onePkg = new OoxmlCheck(one);
        Assert.Equal(["minta-teszt"], onePkg.Xml("xl/workbook.xml").Descendants(S + "sheet").Select(e => (string)e.Attribute("name")!));
        var oneCells = Cells(onePkg);
        Assert.Contains(oneCells, c => c is { Type: "inlineStr", Value: "Havi összesítő" });
        Assert.Contains(oneCells, c => c is { Type: "n", Value: "120000" });
    }

    [Fact]
    public void PowerPointGetsOnePicturePerPageAndTheTextInTheNotes()
    {
        using var tmp = new TempDir();
        var src = PdfToOfficeSamples.MakeThreePagePdf(tmp.File("minta-teszt.pdf"));
        var pptx = tmp.File("out.pptx");
        PdfToOffice.ToPowerPoint(src, pptx, notes: true, ProgressExtensions.None);
        var pkg = new OoxmlCheck(pptx);
        var size = pkg.Xml("ppt/presentation.xml").Descendants(P + "sldSz").Single();
        Assert.Equal((595L * 12700).ToString(), (string?)size.Attribute("cx"));
        Assert.Equal((842L * 12700).ToString(), (string?)size.Attribute("cy"));
        Assert.True(pkg.Has("ppt/slides/slide3.xml"));
        Assert.False(pkg.Has("ppt/slides/slide4.xml"));
        string Notes(int i) => string.Join("\n", pkg.Xml($"ppt/notesSlides/notesSlide{i}.xml").Descendants(A + "t").Select(t => t.Value));
        Assert.Contains("Havi összesítő", Notes(1));
        Assert.Equal("", Notes(3));
        Assert.True(pkg.Bytes("ppt/media/image1.jpeg").Length > 1000);

        var without = tmp.File("without.pptx");
        PdfToOffice.ToPowerPoint(src, without, notes: false, ProgressExtensions.None);
        Assert.Empty(new OoxmlCheck(without).Xml("ppt/notesSlides/notesSlide1.xml").Descendants(A + "t"));
    }

    [Fact]
    public void CancellingLeavesNoFile()
    {
        using var tmp = new TempDir();
        var src = Samples.Get("minta-ppt.pdf");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        foreach (var (name, run) in new (string, Action<string>)[]
        {
            ("w.docx", o => PdfToOffice.ToWord(src, o, ProgressExtensions.None, cts.Token)),
            ("x.xlsx", o => PdfToOffice.ToExcel(src, o, false, "{0}", ProgressExtensions.None, cts.Token)),
            ("p.pptx", o => PdfToOffice.ToPowerPoint(src, o, true, ProgressExtensions.None, cts.Token)),
        })
        {
            var output = tmp.File(name);
            Assert.ThrowsAny<OperationCanceledException>(() => run(output));
            Assert.False(File.Exists(output), name);
        }

        // Cancelled while the slides are written: the half-written file is removed.
        using var late = new CancellationTokenSource();
        var pptx = tmp.File("late.pptx");
        Assert.ThrowsAny<OperationCanceledException>(() => PdfToOffice.ToPowerPoint(src, pptx, false, f =>
        {
            if (f > 0.4)
            {
                late.Cancel();
            }
        }, late.Token));
        Assert.False(File.Exists(pptx));
    }

    [Fact]
    public void PagesOfAnotherShapeAreCenteredOnWhite()
    {
        var pixels = Enumerable.Repeat((byte)0, 100 * 200 * 4).ToArray();
        var page = BitmapSource.Create(100, 200, 96, 96, PixelFormats.Bgr32, null, pixels, 400);
        var fitted = PdfToOffice.Fitted(page, 1.0);
        Assert.Equal(200, fitted.PixelWidth);
        Assert.Equal(200, fitted.PixelHeight);
        Assert.True(Samples.Brightness(fitted, 0, 0, 0.2, 1) > 250, "white margin on the left");
        Assert.True(Samples.Brightness(fitted, 0.3, 0, 0.7, 1) < 5, "the page in the middle");
        Assert.Same(page, PdfToOffice.Fitted(page, 2.0));
    }

    [Fact]
    public void GlyphsOfAGeneratedPdfAreWhereTheyWereDrawn()
    {
        using var tmp = new TempDir();
        var src = PdfToOfficeSamples.MakeThreePagePdf(tmp.File("g.pdf"));
        using var doc = PdfiumDocument.Open(src);
        var glyphs = doc.Glyphs(0);
        var h = glyphs.First(g => g.Text == "H");
        Assert.InRange(h.X, 55, 58);
        Assert.InRange(h.Y, 79, 81);
        Assert.True(h.Bold);
        Assert.InRange(h.Size, 23, 25);
        var a = glyphs.First(g => g.Text == "A");
        Assert.False(a.Bold);
        Assert.InRange(a.Y, 119, 121);
        Assert.Empty(doc.Glyphs(2));
        Assert.True(doc.ImageCoverage(2) > 0.9);
    }
}
