// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Security;
using PdfEzermester.Core.Pdf;
using PdfEzermester.Core.Render;

namespace PdfEzermester.Tests.OfficeConvert;

/// <summary>
/// Windows takes a place for a font name ("C:\folder\#Name", "\\server\share\#Name") and loads the font from there. A
/// document must not be able to do that: its fonts come from the installed ones only. The documents here point to a font
/// in a local folder; never use a network address in these tests, a broken filter would really go there.
/// </summary>
public class FontNameTests
{
    private const string Text = "Betűpróba";

    private static readonly Progress None = _ => { };

    /// <summary>The ways a font name can point into a folder.</summary>
    public static TheoryData<string> Places => new() { "path", "uri", "list" };

    /// <summary>A folder with a font in it. Its path is short: the names must be refused for their signs, not for their length.</summary>
    private sealed class FontFolder : IDisposable
    {
        public FontFolder()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pe" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(Path);
            File.Copy(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"), System.IO.Path.Combine(Path, "arial.ttf"));
        }

        public string Path { get; }

        /// <summary>{0}: C:\folder, {1}: file:///C:/folder, {2}: C:/folder, {3}: C:\folder\#Arial with its signs written as %3A, %5C and %23.</summary>
        public string Name(string pattern)
        {
            var name = string.Format(CultureInfo.InvariantCulture, pattern, Path, new Uri(Path).AbsoluteUri, Path.Replace('\\', '/'), Uri.EscapeDataString(Path + "\\#Arial"));
            Assert.InRange(name.Length, 1, 100);
            return name;
        }

        public string NameOf(string kind) => Name(kind switch
        {
            "path" => "{0}\\#Arial",
            "uri" => "{1}/#Arial",
            _ => "Nincs Ilyen Betutipus, {0}\\#Arial",
        });

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Windows still holds a font that was loaded from here.
            }
        }
    }

    private static void AssertNoneFrom(FontFolder folder, FontSet fonts)
    {
        var sources = fonts.Loaded.Select(f => f.Source.LocalPath).ToList();
        Assert.NotEmpty(sources);
        Assert.DoesNotContain(sources, s => s.StartsWith(folder.Path, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>No font came from the folder, and the text is still there, in some installed font.</summary>
    private static void AssertInstalledOnly(FontFolder folder, FontSet fonts, string pdf)
    {
        AssertNoneFrom(folder, fonts);
        using var doc = PdfiumDocument.Open(pdf);
        Assert.Contains(Text, string.Concat(doc.Glyphs(0).Select(g => g.Text)));
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void WordDocumentCannotLoadAFontFromAFolder(string kind)
    {
        using var folder = new FontFolder();
        using var tmp = new TempDir();
        var name = SecurityElement.Escape(folder.NameOf(kind));
        var input = tmp.File("a.docx");
        OoxmlBuilder.Docx(input, OoxmlBuilder.Para(Text, $"<w:rFonts w:ascii=\"{name}\"/>") + OoxmlBuilder.Para(Text, $"<w:rFonts w:ascii=\"{name}\"/><w:b/><w:i/>"));
        var fonts = new FontSet();
        DocxRenderer.Render(input, tmp.File("a.pdf"), None, CancellationToken.None, fonts);
        AssertInstalledOnly(folder, fonts, tmp.File("a.pdf"));
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void ExcelWorkbookCannotLoadAFontFromAFolder(string kind)
    {
        using var folder = new FontFolder();
        using var tmp = new TempDir();
        var name = SecurityElement.Escape(folder.NameOf(kind));
        var input = tmp.File("a.xlsx");
        OoxmlBuilder.Xlsx(input, ("Lap", false, [[Text]], [], 30));
        OoxmlBuilder.Edit(input, "xl/styles.xml", _ =>
            "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            $"<fonts count=\"1\"><font><sz val=\"11\"/><name val=\"{name}\"/></font></fonts><cellXfs count=\"1\"><xf fontId=\"0\"/></cellXfs></styleSheet>");
        OoxmlBuilder.Edit(input, "xl/_rels/workbook.xml.rels", x => x!.Replace("</Relationships>",
            "<Relationship Id=\"rId99\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>"));
        var fonts = new FontSet();
        XlsxRenderer.Render(input, tmp.File("a.pdf"), new ExcelOptions(true, true, CultureInfo.GetCultureInfo("hu-HU"), "IGAZ", "HAMIS"), None, CancellationToken.None, fonts);
        AssertInstalledOnly(folder, fonts, tmp.File("a.pdf"));
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void PresentationCannotLoadAFontFromAFolder(string kind)
    {
        using var folder = new FontFolder();
        using var tmp = new TempDir();
        var name = SecurityElement.Escape(folder.NameOf(kind));
        // The font of the text, then the font of the bullet alone.
        foreach (var (run, bullet) in new[] { ($"<a:latin typeface=\"{name}\"/>", ""), ("", $"<a:pPr marL=\"400000\" indent=\"-400000\"><a:buFont typeface=\"{name}\"/><a:buChar char=\"•\"/></a:pPr>") })
        {
            var input = tmp.File(bullet.Length == 0 ? "a.pptx" : "b.pptx");
            OoxmlBuilder.Pptx(input, (Text, false));
            OoxmlBuilder.Edit(input, "ppt/slides/slide1.xml", x => x!.Replace("<a:p><a:r><a:rPr sz=\"2800\"/>", $"<a:p>{bullet}<a:r><a:rPr sz=\"2800\">{run}</a:rPr>"));
            var fonts = new FontSet();
            PptxRenderer.Render(input, input + ".pdf", None, CancellationToken.None, fonts);
            AssertInstalledOnly(folder, fonts, input + ".pdf");
        }
    }

    [Theory]
    [InlineData("{0}\\#Arial")]
    [InlineData("{0}\\arial.ttf#Arial")]
    [InlineData("  {0}\\#Arial  ")]
    [InlineData("{1}/#Arial")]
    [InlineData("{1}/arial.ttf#Arial")]
    [InlineData("{2}/#Arial")]
    [InlineData("{3}")]
    [InlineData("Nincs Ilyen Betutipus,{0}\\#Arial")]
    [InlineData("Nincs Ilyen Betutipus, {1}/#Arial, Arial")]
    [InlineData("#Arial")]
    [InlineData("./#Arial")]
    public void ANameThatIsAPlaceGetsAnInstalledFont(string pattern)
    {
        using var folder = new FontFolder();
        var name = folder.Name(pattern);
        var fonts = new FontSet();
        foreach (var (bold, italic) in new[] { (false, false), (true, false), (false, true), (true, true) })
        {
            var face = fonts.Get(name, bold, italic);
            Assert.NotEqual(name.Trim(), face.Family);
            Assert.DoesNotContain("#", face.Family);
        }
        AssertNoneFrom(folder, fonts);
    }

    /// <summary>Plain names, with spaces, of a collection (.ttc), and in a list ("this font, or else that") find their own font.</summary>
    [Theory]
    [InlineData("Arial", "arial.ttf")]
    [InlineData(" Arial ", "arial.ttf")]
    [InlineData("TIMES NEW ROMAN", "times.ttf")]
    [InlineData("Courier New", "cour.ttf")]
    [InlineData("Arial Black", "ariblk.ttf")]
    [InlineData("Segoe UI Semibold", "seguisb.ttf")]
    [InlineData("MS Gothic", "msgothic.ttc")]
    [InlineData("Courier New, Arial", "cour.ttf")]
    [InlineData("Nincs Ilyen Betutipus, Courier New", "cour.ttf")]
    public void AnOrdinaryNameStillFindsItsFont(string name, string file)
    {
        var face = new FontSet().Get(name, false, false);
        Assert.Equal(name.Trim(), face.Family);
        Assert.Equal(file, Path.GetFileName(face.Source.LocalPath), ignoreCase: true);
    }

    /// <summary>A name of at most 100 characters is looked up; a longer one gets a similar installed font at once.</summary>
    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void AnEndlessNameIsNotLookedUp(int length, bool lookedUp)
    {
        var name = "Courier New, ".PadRight(length, 'x');
        Assert.Equal(lookedUp, new FontSet().Get(name, false, false).Family == name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Nincs Ilyen Betutipus")]
    public void AMissingNameGetsAnInstalledFont(string? name)
    {
        var face = new FontSet().Get(name, false, false);
        Assert.True(File.Exists(face.Source.LocalPath));
        Assert.True(face.Has('ű'));
    }
}
