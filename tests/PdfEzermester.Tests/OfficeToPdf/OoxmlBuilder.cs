// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text;

namespace PdfEzermester.Tests.OfficeConvert;

/// <summary>Small Word, Excel and PowerPoint files written in code, for the edge cases of the converters.</summary>
internal static class OoxmlBuilder
{
    private const string Head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
    private const string RelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string DocRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static void Write(string path, IReadOnlyDictionary<string, object> parts)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in parts)
        {
            var e = zip.CreateEntry(name);
            using var s = e.Open();
            var bytes = content as byte[] ?? Encoding.UTF8.GetBytes((string)content);
            s.Write(bytes);
        }
    }

    /// <summary>Rewrites one part of a finished file (null: the part does not exist yet).</summary>
    public static void Edit(string path, string part, Func<string?, string> change)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        var old = zip.GetEntry(part);
        string? text = null;
        if (old is not null)
        {
            using (var reader = new StreamReader(old.Open(), Encoding.UTF8))
            {
                text = reader.ReadToEnd();
            }
            old.Delete();
        }
        using var writer = new StreamWriter(zip.CreateEntry(part).Open(), new UTF8Encoding(false));
        writer.Write(change(text));
    }

    private static string Rels(params (string Id, string Type, string Target)[] rels)
    {
        var sb = new StringBuilder(Head).Append($"<Relationships xmlns=\"{RelNs}\">");
        foreach (var (id, type, target) in rels)
        {
            sb.Append($"<Relationship Id=\"{id}\" Type=\"{DocRel}/{type}\" Target=\"{target}\"/>");
        }
        return sb.Append("</Relationships>").ToString();
    }

    private static string Types(string main) =>
        Head + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/>" +
        $"<Override PartName=\"/{main}\" ContentType=\"application/xml\"/></Types>";

    /// <summary>A .docx whose body is <paramref name="bodyXml"/> (w: prefix), with an optional picture as rId9.</summary>
    public static void Docx(string path, string bodyXml, byte[]? picture = null)
    {
        var parts = new Dictionary<string, object>
        {
            ["[Content_Types].xml"] = Types("word/document.xml"),
            ["_rels/.rels"] = Rels(("rId1", "officeDocument", "word/document.xml")),
            ["word/document.xml"] = Head + "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" " +
                $"xmlns:r=\"{DocRel}\" xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" " +
                "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">" +
                $"<w:body>{bodyXml}</w:body></w:document>",
        };
        if (picture is not null)
        {
            parts["word/_rels/document.xml.rels"] = Rels(("rId9", "image", "media/image1.png"));
            parts["word/media/image1.png"] = picture;
        }
        Write(path, parts);
    }

    public static string Para(string text, string runProps = "") =>
        $"<w:p><w:r>{(runProps.Length > 0 ? "<w:rPr>" + runProps + "</w:rPr>" : "")}<w:t xml:space=\"preserve\">{System.Security.SecurityElement.Escape(text)}</w:t></w:r></w:p>";

    public static string InlinePicture(double widthPt, double heightPt) =>
        "<w:p><w:r><w:drawing><wp:inline>" +
        $"<wp:extent cx=\"{(long)(widthPt * 12700)}\" cy=\"{(long)(heightPt * 12700)}\"/>" +
        "<a:graphic><a:graphicData><pic:pic><pic:blipFill><a:blip r:embed=\"rId9\"/></pic:blipFill></pic:pic></a:graphicData></a:graphic>" +
        "</wp:inline></w:drawing></w:r></w:p>";

    /// <summary>An .xlsx with the given sheets: name, hidden, rows of cells (inline strings or numbers), merges, column widths.</summary>
    public static void Xlsx(string path, params (string Name, bool Hidden, string[][] Rows, string[] Merges, double? ColWidth)[] sheets)
    {
        var wb = new StringBuilder(Head).Append($"<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"{DocRel}\"><sheets>");
        var rels = new List<(string, string, string)>();
        var parts = new Dictionary<string, object>
        {
            ["[Content_Types].xml"] = Types("xl/workbook.xml"),
            ["_rels/.rels"] = Rels(("rId1", "officeDocument", "xl/workbook.xml")),
        };
        for (var i = 0; i < sheets.Length; i++)
        {
            var (name, hidden, rows, merges, colWidth) = sheets[i];
            wb.Append($"<sheet name=\"{name}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"{(hidden ? " state=\"hidden\"" : "")}/>");
            rels.Add(($"rId{i + 1}", "worksheet", $"worksheets/sheet{i + 1}.xml"));
            var sheet = new StringBuilder(Head).Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            if (colWidth is double cw)
            {
                sheet.Append($"<cols><col min=\"1\" max=\"200\" width=\"{cw.ToString(System.Globalization.CultureInfo.InvariantCulture)}\" customWidth=\"1\"/></cols>");
            }
            sheet.Append("<sheetData>");
            for (var r = 0; r < rows.Length; r++)
            {
                sheet.Append($"<row r=\"{r + 1}\">");
                for (var c = 0; c < rows[r].Length; c++)
                {
                    var v = rows[r][c];
                    if (v.Length == 0)
                    {
                        continue;
                    }
                    var cellRef = ColName(c) + (r + 1);
                    if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
                    {
                        sheet.Append($"<c r=\"{cellRef}\"><v>{v}</v></c>");
                    }
                    else
                    {
                        sheet.Append($"<c r=\"{cellRef}\" t=\"inlineStr\"><is><t>{System.Security.SecurityElement.Escape(v)}</t></is></c>");
                    }
                }
                sheet.Append("</row>");
            }
            sheet.Append("</sheetData>");
            if (merges.Length > 0)
            {
                sheet.Append($"<mergeCells count=\"{merges.Length}\">");
                foreach (var m in merges)
                {
                    sheet.Append($"<mergeCell ref=\"{m}\"/>");
                }
                sheet.Append("</mergeCells>");
            }
            sheet.Append("</worksheet>");
            parts[$"xl/worksheets/sheet{i + 1}.xml"] = sheet.ToString();
        }
        wb.Append("</sheets></workbook>");
        parts["xl/workbook.xml"] = wb.ToString();
        parts["xl/_rels/workbook.xml.rels"] = Rels([.. rels]);
        Write(path, parts);
    }

    public static string ColName(int c)
    {
        var s = "";
        c++;
        while (c > 0)
        {
            var m = (c - 1) % 26;
            s = (char)('A' + m) + s;
            c = (c - 1) / 26;
        }
        return s;
    }

    /// <summary>A .pptx of text-box slides (no layout or master): each slide's text, and whether it is hidden.</summary>
    public static void Pptx(string path, params (string Text, bool Hidden)[] slides)
    {
        var pres = new StringBuilder(Head).Append($"<p:presentation xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:r=\"{DocRel}\"><p:sldIdLst>");
        var rels = new List<(string, string, string)>();
        var parts = new Dictionary<string, object>
        {
            ["[Content_Types].xml"] = Types("ppt/presentation.xml"),
            ["_rels/.rels"] = Rels(("rId1", "officeDocument", "ppt/presentation.xml")),
        };
        for (var i = 0; i < slides.Length; i++)
        {
            pres.Append($"<p:sldId id=\"{256 + i}\" r:id=\"rId{i + 1}\"/>");
            rels.Add(($"rId{i + 1}", "slide", $"slides/slide{i + 1}.xml"));
            parts[$"ppt/slides/slide{i + 1}.xml"] = Head +
                $"<p:sld xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"{(slides[i].Hidden ? " show=\"0\"" : "")}>" +
                "<p:cSld><p:spTree><p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"T\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>" +
                "<p:spPr><a:xfrm><a:off x=\"914400\" y=\"914400\"/><a:ext cx=\"7315200\" cy=\"1828800\"/></a:xfrm><a:prstGeom prst=\"roundRect\"/>" +
                "<a:solidFill><a:srgbClr val=\"DDEEFF\"/></a:solidFill></p:spPr>" +
                $"<p:txBody><a:bodyPr/><a:p><a:r><a:rPr sz=\"2800\"/><a:t>{System.Security.SecurityElement.Escape(slides[i].Text)}</a:t></a:r></a:p></p:txBody></p:sp>" +
                "</p:spTree></p:cSld></p:sld>";
        }
        pres.Append("</p:sldIdLst><p:sldSz cx=\"12192000\" cy=\"6858000\"/></p:presentation>");
        parts["ppt/presentation.xml"] = pres.ToString();
        parts["ppt/_rels/presentation.xml.rels"] = Rels([.. rels]);
        Write(path, parts);
    }
}
