// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using PdfEzermester.Core.Office;
using PdfEzermester.Core.Pdf;
using PdfEzermester.Core.Render;

namespace PdfEzermester.Tests.OfficeConvert;

/// <summary>
/// Runs every Office conversion on the sample files (made with Microsoft Office, or in Word's own structure), checks
/// page counts and text, and keeps pictures of the results for a visual check (set PDFEZ_CHECK_DIR).
/// </summary>
public class OfficeToPdfTests
{
    private static readonly ExcelOptions Hungarian = new(true, true, CultureInfo.GetCultureInfo("hu-HU"), "IGAZ", "HAMIS");

    private static readonly Progress None = _ => { };

    /// <summary>All text of a PDF without white space (words of justified lines are drawn apart).</summary>
    private static string Text(string pdf)
    {
        using var doc = PdfiumDocument.Open(pdf);
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < doc.PageCount; i++)
        {
            foreach (var g in doc.Glyphs(i))
            {
                sb.Append(g.Text);
            }
        }
        return Squeeze(sb.ToString());
    }

    private static string Squeeze(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    private static int Pages(string pdf)
    {
        using var doc = PdfiumDocument.Open(pdf);
        return doc.PageCount;
    }

    private static void Snapshot(string pdf, string name, int pages = 2)
    {
        using var doc = PdfiumDocument.Open(pdf);
        for (var i = 0; i < Math.Min(pages, doc.PageCount); i++)
        {
            Samples.Keep(doc.Render(i, 110), $"{name}-{i + 1}.png");
        }
    }

    [Fact]
    public void WordToPdf()
    {
        using var tmp = new TempDir();
        var output = tmp.File("word.pdf");
        var steps = new List<double>();
        OfficeToPdf.WordToPdf(Samples.Get("minta.docx"), output, steps.Add);
        var t = Text(output);
        Assert.Contains(Squeeze("Árvíztűrő tükörfúrógép – mintadokumentum"), t);
        Assert.Contains("Szilva", t);
        Assert.Contains("1/", t); // the page number field of the footer: "1 / 2"
        Assert.True(Pages(output) >= 2);
        Assert.Equal(1.0, steps[^1]);
        Assert.True(steps.Zip(steps.Skip(1)).All(p => p.First <= p.Second + 1e-9), "progress only grows");
        Snapshot(output, "word", 3);
    }

    [Fact]
    public void ExcelToPdf()
    {
        using var tmp = new TempDir();
        var output = tmp.File("excel.pdf");
        OfficeToPdf.ExcelToPdf(Samples.Get("minta.xlsx"), output, Hungarian, None);
        var t = Text(output);
        Assert.Contains(Squeeze("Havi kiadások 2026"), t);
        Assert.Contains("Élelmiszer", t);
        Assert.Contains(Squeeze("243 441 Ft"), t); // a formula's stored result, with its format
        Snapshot(output, "excel", 3);
    }

    [Fact]
    public void PowerPointToPdf()
    {
        using var tmp = new TempDir();
        var output = tmp.File("ppt.pdf");
        OfficeToPdf.PowerPointToPdf(Samples.Get("minta.pptx"), output, None);
        Assert.Equal(4, Pages(output));
        using (var doc = PdfiumDocument.Open(output))
        {
            // 16:9 slides: 960 × 540 points.
            var (w, h) = doc.PageSize(0);
            Assert.Equal(960, w, 1);
            Assert.Equal(540, h, 1);
        }
        var t = Text(output);
        Assert.Contains(Squeeze("PDF Ezermester"), t);
        Assert.Contains(Squeeze("Mit tud az alkalmazás?"), t);
        Assert.Contains(Squeeze("Lekerekített téglalap"), t);
        Assert.Contains("Február", t);
        Snapshot(output, "ppt", 4);
    }

    [Fact]
    public void EmptyWordDocumentMakesOneBlankPage()
    {
        using var tmp = new TempDir();
        var input = tmp.File("empty.docx");
        OoxmlBuilder.Docx(input, "");
        var output = tmp.File("empty.pdf");
        OfficeToPdf.WordToPdf(input, output, None);
        Assert.Equal(1, Pages(output));
    }

    [Fact]
    public void MissingFontsEmojiAndLongWordsDoNotBreakTheConversion()
    {
        using var tmp = new TempDir();
        var input = tmp.File("fonts.docx");
        var longWord = new string('W', 400);
        OoxmlBuilder.Docx(input,
            OoxmlBuilder.Para("Aptos betű: őű ŐŰ", "<w:rFonts w:ascii=\"Aptos\"/>") +
            OoxmlBuilder.Para("Nincs ilyen betű 😀 ✓ ➢ αβγ 漢字", "<w:rFonts w:ascii=\"Nincs Ilyen Betutipus\"/><w:b/>") +
            OoxmlBuilder.Para(longWord) +
            OoxmlBuilder.Para("felső index", "<w:vertAlign w:val=\"superscript\"/><w:u w:val=\"single\"/><w:strike/>") +
            // Cambria lives in a font collection (.ttc), which is copied out for embedding.
            OoxmlBuilder.Para("Cambria gyűjteményből", "<w:rFonts w:ascii=\"Cambria\"/><w:sz w:val=\"36\"/>") +
            OoxmlBuilder.Para("Arial Narrow félkövér", "<w:rFonts w:ascii=\"Arial Narrow\"/><w:b/><w:sz w:val=\"36\"/>"));
        var output = tmp.File("fonts.pdf");
        OfficeToPdf.WordToPdf(input, output, None);
        var t = Text(output);
        Assert.Contains(Squeeze("Aptos betű: őű ŐŰ"), t);
        Assert.Contains("Nincsilyenbetű", t);
        Assert.Contains("αβγ", t);
        Assert.Contains("漢字", t);
        Assert.Contains(new string('W', 400), t); // the long word is cut into lines, nothing lost
        Assert.Contains("Cambriagyűjteményből", t);
        Assert.Contains("ArialNarrowfélkövér", t);
        Snapshot(output, "fonts", 1);
    }

    [Fact]
    public void PicturesAreEmbedded()
    {
        using var tmp = new TempDir();
        var input = tmp.File("pic.docx");
        OoxmlBuilder.Docx(input, OoxmlBuilder.Para("Kép alatta:") + OoxmlBuilder.InlinePicture(200, 100), File.ReadAllBytes(Samples.Get("kep.png")));
        var output = tmp.File("pic.pdf");
        OfficeToPdf.WordToPdf(input, output, None);
        using var doc = PdfiumDocument.Open(output);
        Assert.True(doc.ImageCoverage(0) > 0.02);
        Snapshot(output, "picture", 1);
    }

    [Fact]
    public void WideSheetsMergedCellsAndHiddenSheets()
    {
        using var tmp = new TempDir();
        var input = tmp.File("wide.xlsx");
        var wideRow = Enumerable.Range(0, 40).Select(i => "Oszlop " + i).ToArray();
        OoxmlBuilder.Xlsx(input,
            ("Rejtett", true, [["titok"]], [], null),
            ("Széles", false, [["Összevont fejléc"], wideRow, Enumerable.Range(0, 40).Select(i => (i * 1000.5).ToString(CultureInfo.InvariantCulture)).ToArray()], ["A1:E1"], 14));
        var output = tmp.File("wide.pdf");
        OfficeToPdf.ExcelToPdf(input, output, Hungarian with { FitWidth = false }, None);
        var t = Text(output);
        Assert.DoesNotContain("titok", t);
        Assert.Contains(Squeeze("Összevont fejléc"), t);
        Assert.Contains("Oszlop39", t);
        Assert.True(Pages(output) >= 2, "40 wide columns do not fit one page without shrinking");

        var fitted = tmp.File("fitted.pdf");
        OfficeToPdf.ExcelToPdf(input, fitted, Hungarian, None);
        using (var doc = PdfiumDocument.Open(fitted))
        {
            var (w, h) = doc.PageSize(0);
            Assert.True(w > h, "a wide sheet is printed on a landscape page");
        }
        Snapshot(fitted, "wide", 1);
    }

    [Fact]
    public void OnlyHiddenSheetsOrSlidesIsEmpty()
    {
        using var tmp = new TempDir();
        var xlsx = tmp.File("hidden.xlsx");
        OoxmlBuilder.Xlsx(xlsx, ("A", true, [["x"]], [], null));
        var e1 = Assert.Throws<OfficeException>(() => OfficeToPdf.ExcelToPdf(xlsx, tmp.File("x.pdf"), Hungarian, None));
        Assert.Equal(OfficeProblem.Empty, e1.Problem);
        var pptx = tmp.File("hidden.pptx");
        OoxmlBuilder.Pptx(pptx, ("rejtett", true));
        var e2 = Assert.Throws<OfficeException>(() => OfficeToPdf.PowerPointToPdf(pptx, tmp.File("p.pdf"), None));
        Assert.Equal(OfficeProblem.Empty, e2.Problem);
        Assert.False(File.Exists(tmp.File("x.pdf")));
        Assert.False(File.Exists(tmp.File("p.pdf")));
    }

    [Fact]
    public void HiddenSlidesAreLeftOut()
    {
        using var tmp = new TempDir();
        var pptx = tmp.File("slides.pptx");
        OoxmlBuilder.Pptx(pptx, ("Első dia", false), ("Rejtett dia", true), ("Harmadik dia", false));
        var output = tmp.File("slides.pdf");
        OfficeToPdf.PowerPointToPdf(pptx, output, None);
        Assert.Equal(2, Pages(output));
        var t = Text(output);
        Assert.Contains("Elsődia", t);
        Assert.Contains("Harmadikdia", t);
        Assert.DoesNotContain("Rejtett", t);
    }

    [Fact]
    public void WrongFilesGiveTheRightProblem()
    {
        using var tmp = new TempDir();
        var output = tmp.File("out.pdf");
        Assert.Equal(OfficeProblem.NotOffice, Assert.Throws<OfficeException>(() => OfficeToPdf.WordToPdf(Samples.Get("kep.png"), output, None)).Problem);
        Assert.Equal(OfficeProblem.NotOffice, Assert.Throws<OfficeException>(() => OfficeToPdf.WordToPdf(Samples.Get("minta-ppt.pdf"), output, None)).Problem);
        var ole = tmp.File("old.ppt");
        File.WriteAllBytes(ole, [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]);
        Assert.Equal(OfficeProblem.OldFormat, Assert.Throws<OfficeException>(() => OfficeToPdf.PowerPointToPdf(ole, output, None)).Problem);
        // A Word file given to the Excel converter: no workbook in it.
        Assert.Throws<OfficeException>(() => OfficeToPdf.ExcelToPdf(Samples.Get("minta.docx"), output, Hungarian, None));
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void DeepNestingIsRefusedWithoutCrashing()
    {
        using var tmp = new TempDir();
        var input = tmp.File("deep.docx");
        OoxmlBuilder.Docx(input, string.Concat(Enumerable.Repeat("<w:sdt><w:sdtContent>", 2000)) + OoxmlBuilder.Para("mély") + string.Concat(Enumerable.Repeat("</w:sdtContent></w:sdt>", 2000)));
        var e = Assert.Throws<OfficeException>(() => OfficeToPdf.WordToPdf(input, tmp.File("deep.pdf"), None));
        Assert.Equal(OfficeProblem.Damaged, e.Problem);
    }

    [Fact]
    public void AGiganticPictureIsLeftOut()
    {
        // A tiny PNG file that claims to be 100 000 × 100 000 pixels.
        using var tmp = new TempDir();
        var input = tmp.File("bomb.docx");
        OoxmlBuilder.Docx(input, OoxmlBuilder.Para("Előtte") + OoxmlBuilder.InlinePicture(100, 100) + OoxmlBuilder.Para("Utána"), HugePng());
        var output = tmp.File("bomb.pdf");
        OfficeToPdf.WordToPdf(input, output, None);
        var t = Text(output);
        Assert.Contains("Előtte", t);
        Assert.Contains("Utána", t);
    }

    private static byte[] HugePng()
    {
        static void Chunk(List<byte> o, string type, byte[] data)
        {
            var len = BitConverter.GetBytes(data.Length);
            Array.Reverse(len);
            o.AddRange(len);
            var body = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            o.AddRange(body);
            var crc = BitConverter.GetBytes(Crc32(body));
            Array.Reverse(crc);
            o.AddRange(crc);
        }
        var output = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        Chunk(output, "IHDR", [0, 1, 0x86, 0xA0, 0, 1, 0x86, 0xA0, 8, 2, 0, 0, 0]);
        Chunk(output, "IDAT", [0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01]);
        Chunk(output, "IEND", []);
        return [.. output];
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }
        return ~crc;
    }

    [Fact]
    public void CancellingStopsAndLeavesNoFile()
    {
        using var tmp = new TempDir();
        var output = tmp.File("c.pdf");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => OfficeToPdf.WordToPdf(Samples.Get("minta.docx"), output, None, cts.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => OfficeToPdf.ExcelToPdf(Samples.Get("minta.xlsx"), output, Hungarian, None, cts.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => OfficeToPdf.PowerPointToPdf(Samples.Get("minta.pptx"), output, None, cts.Token));
        Assert.False(File.Exists(output));
    }
}
