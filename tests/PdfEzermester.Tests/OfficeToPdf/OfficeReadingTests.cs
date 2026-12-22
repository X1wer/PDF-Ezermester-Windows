// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using PdfEzermester.Core.Office;
using PdfEzermester.Core.Office.Docx;
using PdfEzermester.Core.Office.Pptx;
using PdfEzermester.Core.Office.Xlsx;

namespace PdfEzermester.Tests.OfficeConvert;

public class MiniXmlTests
{
    [Fact]
    public void NamespacesEntitiesAndChildren()
    {
        const string xml = """<?xml version="1.0"?><!-- c --><w:doc xmlns:w="urn:w" xmlns:r="urn:r" a="1 &amp; 2"><w:p r:id="x"><w:t>A&lt;B &#337;&#x171;</w:t><w:br/></w:p><![CDATA[<raw>]]></w:doc>""";
        var x = new MiniXml(new StringReader(xml));
        Assert.Equal(MiniXml.XmlEvent.Start, x.Next());
        Assert.Equal("doc", x.Name);
        Assert.Equal("urn:w", x.Namespace);
        Assert.Equal("1 & 2", x.Attr("a"));
        var names = new List<string>();
        var text = "";
        x.Children(c =>
        {
            names.Add(c.Name);
            Assert.Equal("x", c.Attr("id", "urn:r"));
            c.Children(cc =>
            {
                names.Add(cc.Name);
                if (cc.Name == "t")
                {
                    text = cc.ReadText();
                }
            });
        });
        Assert.Equal(["p", "t", "br"], names);
        Assert.Equal("A<B őű", text);
    }

    [Fact]
    public void DocumentTypeDeclarationsAreRefused()
    {
        var x = new MiniXml(new StringReader("<!DOCTYPE x [<!ENTITY a \"b\">]><x>&a;</x>"));
        Assert.Throws<OfficeException>(() =>
        {
            while (x.Next() != MiniXml.XmlEvent.Eof)
            {
            }
        });
    }

    [Fact]
    public void UnknownEntitiesAndBadReferencesAreRefused()
    {
        Assert.Throws<OfficeException>(() => new MiniXml(new StringReader("<x>&nbsp;</x>")).ReadAll());
        Assert.Throws<OfficeException>(() => new MiniXml(new StringReader("<x>&#xD800;</x>")).ReadAll());
        Assert.Throws<OfficeException>(() => new MiniXml(new StringReader("<a><b></a>")).ReadAll());
    }

    [Fact]
    public void SkipLeavesTheParserAfterTheElement()
    {
        var x = new MiniXml(new StringReader("<a><b><c/><d>t</d></b><e/></a>"));
        x.Next(); // a
        x.Next(); // b
        x.Skip();
        Assert.Equal(MiniXml.XmlEvent.End, x.Event);
        Assert.Equal("b", x.Name);
        x.Next();
        Assert.Equal("e", x.Name);
    }

    [Fact]
    public void RelationshipTargetsAreResolved()
    {
        Assert.Equal("word/media/image1.png", OoxmlPackage.Resolve("word", "media/image1.png"));
        Assert.Equal("ppt/slideLayouts/slideLayout1.xml", OoxmlPackage.Resolve("ppt/slides", "../slideLayouts/slideLayout1.xml"));
        Assert.Equal("xl/a b.xml", OoxmlPackage.Resolve("xl", "a%20b.xml"));
        Assert.Equal("customXml/item1.xml", OoxmlPackage.Resolve("word", "/customXml/item1.xml"));
        // Climbing above the package root stays inside it.
        Assert.Equal("x.xml", OoxmlPackage.Resolve("", "../../x.xml"));
    }
}

internal static class MiniXmlTestExtensions
{
    public static void ReadAll(this MiniXml x)
    {
        while (x.Next() != MiniXml.XmlEvent.Eof)
        {
        }
    }
}

public class NumberFormatterTests
{
    private static readonly NumberFormatter Hu = new(CultureInfo.GetCultureInfo("hu-HU"));
    private static readonly NumberFormatter En = new(CultureInfo.GetCultureInfo("en-US"));

    [Fact]
    public void Numbers()
    {
        Assert.Equal("1 234,57", Hu.Format(1234.567, "#,##0.00"));
        Assert.Equal("1,234.57", En.Format(1234.567, "#,##0.00"));
        Assert.Equal("243 441 Ft", Hu.Format(243440.5, "#,##0\\ \"Ft\""));
        Assert.Equal("49,3%", Hu.Format(0.4932, "0.0%"));
        Assert.Equal("-5", En.Format(-5.0, "0"));
        Assert.Equal("(5)", En.Format(-5.0, "#,##0 ;(#,##0)").Trim());
        Assert.Equal("1.50E+03", En.Format(1500.0, "0.00E+00"));
        Assert.Equal("0.5", En.Format(0.5, "General"));
        Assert.Equal("12345678901", En.Format(12345678901.0, null));
        Assert.Equal("3,333333333", Hu.Format(10.0 / 3, "General"));
        Assert.Equal("1,2", Hu.Format(1200, "#,##0.0,"));
        Assert.Equal("-", En.Format(0, "0;-0;\"-\""));
    }

    [Fact]
    public void ColoursFromTheFormat()
    {
        int? color = null;
        Assert.Equal("5", En.Format(-5, "0;[Red]0", c => color = c));
        Assert.Equal(0xFF0000, color);
    }

    [Fact]
    public void Dates()
    {
        // 46023 is 1 January 2026.
        var hu = CultureInfo.GetCultureInfo("hu-HU");
        var en = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal("2026.01.01", Hu.Format(46023.0, "yyyy.mm.dd"));
        Assert.Equal("2026. 01. 01.", Hu.Format(46023.0, NumberFormatter.Builtin(14, hu)));
        Assert.Equal("1/1/2026", En.Format(46023.0, NumberFormatter.Builtin(14, en)));
        Assert.Equal("January 1, 2026", En.Format(46023.0, "mmmm d, yyyy"));
        Assert.Equal("13:30", En.Format(46023.5625, "hh:mm"));
        Assert.Equal("1:30 PM", En.Format(46023.5625, "h:mm AM/PM"));
        Assert.Equal("36:00:00", En.Format(1.5, "[h]:mm:ss"));
        Assert.True(NumberFormatter.IsDateFormat("yyyy-mm-dd"));
        Assert.False(NumberFormatter.IsDateFormat("#,##0 \"days\""));
    }

    [Fact]
    public void ExcelsLeapYearBug()
    {
        // Serial 59 is 28 February 1900, 61 is 1 March 1900 (60 is Excel's non-existent 29 February).
        Assert.Equal("1900-02-28", En.Format(59.0, "yyyy-mm-dd"));
        Assert.Equal("1900-03-01", En.Format(61.0, "yyyy-mm-dd"));
    }

    [Fact]
    public void TextFormats()
    {
        Assert.Equal("Név: Anna", Hu.FormatText("Anna", "\"Név: \"@"));
        Assert.Equal("Anna", Hu.FormatText("Anna", "0.00"));
    }
}

/// <summary>The sample files: made with Microsoft Office (xlsx, pptx) or in Word's own structure (docx).</summary>
public class OfficeSampleReadingTests
{
    [Fact]
    public void WordSample()
    {
        using var pkg = new OoxmlPackage(Samples.Get("minta.docx"));
        var doc = new DocxReader(pkg).Read();
        var paras = doc.Blocks.OfType<Para>().ToList();
        Assert.Equal("Heading1", paras[0].Props.StyleId);
        Assert.Contains(doc.Blocks, b => b is Table);
        Assert.Contains(paras, p => p.Inlines.Any(i => i is Inline.Picture));
        Assert.Equal(3, paras.Count(p => p.Props.NumId == 2));
        Assert.Equal("Calibri Light", doc.Styles.Chain("Heading1").Select(s => s.Run?.Font).LastOrDefault(f => f is not null));
        var footer = Assert.Single(doc.FinalSection.Footers!["default"].OfType<Para>());
        Assert.Equal(["PAGE", "NUMPAGES"], footer.Inlines.OfType<Inline.Field>().Select(f => f.Code));
        var level = doc.Numbering.Level(1, 0)!;
        Assert.Equal("bullet", level.Format);
        Assert.Equal("•", DocxReader.SymbolText(level.Text[0], level.Font));
    }

    [Fact]
    public void ExcelSample()
    {
        using var pkg = new OoxmlPackage(Samples.Get("minta.xlsx"));
        var r = new XlsxReader(pkg);
        var wb = r.Workbook();
        Assert.Equal(["Kiadások", "Széles tábla"], wb.Sheets.Select(s => s.Name));
        var sheet = r.Sheet(wb.Sheets[0], null);
        var hu = CultureInfo.GetCultureInfo("hu-HU");
        var text = new CellText(wb, new NumberFormatter(hu, wb.Date1904), hu, "IGAZ", "HAMIS");
        Assert.Equal("Havi kiadások 2026", text.Show(sheet.Rows[0].Cells[0]).Text);
        // The total is a formula: its stored result, with the "Ft" format.
        Assert.Equal("243 441 Ft", text.Show(sheet.Rows[11].Cells[2]).Text);
        Assert.Equal("49,3%", text.Show(sheet.Rows[3].Cells[3]).Text);
        Assert.Contains(sheet.Merges, m => m.R0 == 0 && m.C0 == 0 && m.C1 == 3);
    }

    [Fact]
    public void PowerPointSample()
    {
        using var pkg = new OoxmlPackage(Samples.Get("minta.pptx"));
        var pres = new PptxReader(pkg).Read();
        Assert.Equal(4, pres.Slides.Count);
        var set = pres.Slides[1];
        Assert.NotNull(set.Layout);
        Assert.NotNull(set.Master);
        var texts = set.Slide.Shapes.OfType<ShapeItem.Sp>().SelectMany(s => s.Text?.Paras ?? [])
            .Select(p => string.Concat(p.Items.OfType<TextItem.Run>().Select(r => r.Text))).ToList();
        Assert.Contains("Mit tud az alkalmazás?", texts);
        Assert.Contains("Képből PDF", texts);
        Assert.True(set.Master!.TxStyles.ContainsKey("title"));
        Assert.Contains(pres.Slides[3].Slide.Shapes, s => s is ShapeItem.Tbl);
    }
}

public class OfficePackageSafetyTests
{
    [Fact]
    public void NotAZipIsNotOffice()
    {
        using var tmp = new TempDir();
        var f = tmp.File("x.docx");
        File.WriteAllText(f, "hello");
        Assert.Equal(OfficeProblem.NotOffice, Assert.Throws<OfficeException>(() => OoxmlPackage.OpenChecked(f)).Problem);
        Assert.Throws<OfficeException>(() => new OoxmlPackage(f).Dispose());
    }

    [Fact]
    public void OleFilesAreProtectedOrOld()
    {
        using var tmp = new TempDir();
        byte[] ole = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0, 0, 0];
        File.WriteAllBytes(tmp.File("p.docx"), ole);
        File.WriteAllBytes(tmp.File("o.doc"), ole);
        File.WriteAllBytes(tmp.File("e.xlsx"), []);
        Assert.Equal(OfficeProblem.Encrypted, Assert.Throws<OfficeException>(() => OoxmlPackage.OpenChecked(tmp.File("p.docx"))).Problem);
        Assert.Equal(OfficeProblem.OldFormat, Assert.Throws<OfficeException>(() => OoxmlPackage.OpenChecked(tmp.File("o.doc"))).Problem);
        Assert.Equal(OfficeProblem.Empty, Assert.Throws<OfficeException>(() => OoxmlPackage.OpenChecked(tmp.File("e.xlsx"))).Problem);
    }

    [Fact]
    public void AZipWithoutContentTypesIsNotOffice()
    {
        using var tmp = new TempDir();
        var f = tmp.File("z.docx");
        OoxmlBuilder.Write(f, new Dictionary<string, object> { ["a.txt"] = "x" });
        Assert.Equal(OfficeProblem.NotOffice, Assert.Throws<OfficeException>(() => OoxmlPackage.OpenChecked(f)).Problem);
    }

    [Fact]
    public void AZipBombPartIsRefused()
    {
        // A part that inflates to more than the limit for XML parts.
        using var tmp = new TempDir();
        var f = tmp.File("bomb.xlsx");
        using (var zip = ZipFile.Open(f, ZipArchiveMode.Create))
        {
            using (var s = zip.CreateEntry("[Content_Types].xml").Open())
            {
                s.Write("<Types/>"u8);
            }
            using (var s = zip.CreateEntry("big.xml", CompressionLevel.SmallestSize).Open())
            {
                var zeros = new byte[1024 * 1024];
                for (var i = 0; i < 130; i++)
                {
                    s.Write(zeros);
                }
            }
        }
        using var pkg = new OoxmlPackage(f);
        var e = Assert.Throws<OfficeException>(() => pkg.Xml("big.xml", x => x.ReadAll()));
        Assert.Equal(OfficeProblem.TooLarge, e.Problem);
        Assert.Null(pkg.Bytes("big.xml"));
    }
}
