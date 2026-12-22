// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using PdfEzermester.Core.Office.Writing;

namespace PdfEzermester.Tests.PdfToOfficeTests;

public class WriterTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";

    [Fact]
    public void XlsxHasUniqueSheetsTextAndFormattedNumbers()
    {
        using var tmp = new TempDir();
        var f = tmp.File("t.xlsx");
        using (var s = File.Create(f))
        {
            XlsxWriter.Write(s,
            [
                new XSheet("Első", [[new XCell.Text("Név"), new XCell.Text("Összeg")], [new XCell.Text("Alma <&>"), new XCell.Number(1200.0, "#,##0\\ \"Ft\"")]], [10.0, 12.5]),
                new XSheet("első", [[new XCell.Number(0.25, "0%"), XCell.Empty, new XCell.Number(1.5)]]),
                new XSheet("a/b:c", [[XCell.Empty]]),
            ], "Cím");
        }
        var pkg = new OoxmlCheck(f);
        var names = pkg.Xml("xl/workbook.xml").Descendants(S + "sheet").Select(e => (string)e.Attribute("name")!).ToList();
        Assert.Equal(["Első", "első (2)", "a b c"], names);
        var sheet1 = pkg.Xml("xl/worksheets/sheet1.xml");
        var cells = sheet1.Descendants(S + "c").ToList();
        Assert.Equal("Alma <&>", cells.Single(c => (string?)c.Attribute("r") == "A2").Value);
        var amount = cells.Single(c => (string?)c.Attribute("r") == "B2");
        Assert.Equal("1200", amount.Element(S + "v")!.Value);
        Assert.Equal("1", (string?)amount.Attribute("s"));
        var formats = pkg.Xml("xl/styles.xml").Descendants(S + "numFmt").Select(e => (string)e.Attribute("formatCode")!).ToList();
        Assert.Equal(["#,##0\\ \"Ft\"", "0%"], formats);
        var sheet2 = pkg.Xml("xl/worksheets/sheet2.xml").Descendants(S + "c").ToList();
        Assert.Equal(["A1", "C1"], sheet2.Select(c => (string)c.Attribute("r")!));
        Assert.Equal("1.5", sheet2[1].Element(S + "v")!.Value);
        Assert.Null(sheet2[1].Attribute("s"));
        // An all-empty row is left out.
        Assert.Empty(pkg.Xml("xl/worksheets/sheet3.xml").Descendants(S + "row"));
    }

    [Fact]
    public void SheetNamesAreShortenedAndMadeUnique()
    {
        var names = XlsxWriter.UniqueSheetNames([new string('x', 40), new string('x', 40), " ", "'Q'"]);
        Assert.Equal(31, names[0].Length);
        Assert.Equal(new string('x', 27) + " (2)", names[1]);
        Assert.Equal("Sheet3", names[2]);
        Assert.Equal("Q", names[3]);
        Assert.Equal("AA", XlsxWriter.ColumnName(26));
        Assert.Equal("Z", XlsxWriter.ColumnName(25));
    }

    [Fact]
    public void DocxHasHeadingsBreaksTabsAndPictures()
    {
        using var tmp = new TempDir();
        var f = tmp.File("t.docx");
        var jpeg = PdfToOfficeSamples.TinyJpeg();
        using (var s = File.Create(f))
        {
            DocxWriter.Write(s,
            [
                new DBlock.Para([new DRun("Cím", Bold: true)], Heading: 1),
                DBlock.PageBreak,
                new DBlock.Para([new DRun("első\tsor\nmásodik"), new DRun(" nagy", Size: 15f)]),
                new DBlock.Picture(jpeg, true, 2000, 1000),
            ], "Próba", 842f, 595f);
        }
        var pkg = new OoxmlCheck(f);
        var doc = pkg.Xml("word/document.xml");
        var paras = doc.Descendants(W + "p").ToList();
        Assert.Equal("Heading1", (string?)paras[0].Descendants(W + "pStyle").Single().Attribute(W + "val"));
        Assert.Equal("page", (string?)paras[1].Descendants(W + "br").Single().Attribute(W + "type"));
        Assert.Single(paras[2].Descendants(W + "tab"));
        Assert.Equal("elsősormásodik nagy", string.Concat(paras[2].Descendants(W + "t").Select(t => t.Value)));
        Assert.Equal("30", (string?)paras[2].Descendants(W + "sz").Single().Attribute(W + "val"));
        Assert.True(pkg.Has("word/media/image1.jpeg"));
        // The picture is made smaller to fit between the margins of the landscape page.
        var extent = doc.Descendants(XName.Get("extent", "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing")).Single();
        Assert.True(long.Parse((string)extent.Attribute("cx")!) <= (long)((842 - 2 * 56.7) * 12700) + 1);
        var pgSz = doc.Descendants(W + "pgSz").Single();
        Assert.Equal("landscape", (string?)pgSz.Attribute(W + "orient"));
        Assert.Contains("Próba", pkg.Xml("docProps/core.xml").Root!.Value);
    }

    [Fact]
    public void PptxHasEverySlideAndNotes()
    {
        using var tmp = new TempDir();
        var f = tmp.File("t.pptx");
        var jpeg = PdfToOfficeSamples.TinyJpeg();
        using (var s = File.Create(f))
        {
            PptxWriter.Write(s, 12192000, 6858000, [new PSlide(jpeg, "egy\nkettő"), new PSlide(jpeg, null)], 2);
        }
        var pkg = new OoxmlCheck(f);
        var size = pkg.Xml("ppt/presentation.xml").Descendants(P + "sldSz").Single();
        Assert.Equal("12192000", (string?)size.Attribute("cx"));
        Assert.Equal(2, pkg.Xml("ppt/presentation.xml").Descendants(P + "sldId").Count());
        Assert.True(pkg.Has("ppt/slides/slide2.xml"));
        Assert.True(pkg.Has("ppt/notesSlides/notesSlide2.xml"));
        Assert.Equal(["egy", "kettő"], pkg.Xml("ppt/notesSlides/notesSlide1.xml").Descendants(A + "t").Select(t => t.Value));
    }

    [Fact]
    public void PptxRefusesAWrongSlideCount()
    {
        using var tmp = new TempDir();
        using var s = File.Create(tmp.File("t.pptx"));
        Assert.Throws<InvalidOperationException>(() => PptxWriter.Write(s, 12192000, 6858000, [new PSlide([1, 2], null)], 2));
    }

    [Fact]
    public void EscapeDropsWhatXmlCannotHold()
    {
        var text = "a&b<c>\"d\"" + (char)1 + "e" + (char)0xFFFE + (char)0xD800 + "f" + char.ConvertFromUtf32(0x1F600) + "\t";
        Assert.Equal("a&amp;b&lt;c&gt;&quot;d&quot;ef" + char.ConvertFromUtf32(0x1F600) + "\t", OoxmlText.Escape(text));
    }
}
