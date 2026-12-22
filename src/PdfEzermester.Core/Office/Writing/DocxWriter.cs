// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using static PdfEzermester.Core.Office.Writing.OoxmlText;

namespace PdfEzermester.Core.Office.Writing;

/// <summary>A piece of text in one style; <paramref name="Size"/> in points (null: the default size).</summary>
public sealed record DRun(string Text, bool Bold = false, bool Italic = false, float? Size = null);

/// <summary>A block of a new Word document.</summary>
public abstract record DBlock
{
    private DBlock()
    {
    }

    /// <summary><paramref name="Heading"/>: 0 = normal text, 1–3 = heading levels.</summary>
    public sealed record Para(IReadOnlyList<DRun> Runs, int Heading = 0, bool Center = false) : DBlock;

    /// <summary>A picture (JPEG or PNG bytes) of the given size in points; it is made smaller to fit the page.</summary>
    public sealed record Picture(byte[] Bytes, bool Jpeg, float WidthPt, float HeightPt) : DBlock;

    public sealed record PageBreakBlock : DBlock;

    public static readonly DBlock PageBreak = new PageBreakBlock();
}

/// <summary>Writes a simple .docx: paragraphs with headings, bold, italic, sizes, pictures and page breaks.</summary>
public static class DocxWriter
{
    /// <summary>Page size and margins in points (A4 with 2 cm margins by default).</summary>
    public static void Write(Stream output, IReadOnlyList<DBlock> blocks, string title = "", float pageWidth = 595.3f,
        float pageHeight = 841.9f, float margin = 56.7f)
    {
        var pictures = blocks.OfType<DBlock.Picture>().ToList();
        using var pkg = new PackageWriter(output);
        var types = new StringBuilder(XmlHead);
        types.Append("<Types xmlns=\"").Append(ContentTypesNs).Append("\">");
        types.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
        types.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
        types.Append("<Default Extension=\"jpeg\" ContentType=\"image/jpeg\"/>");
        types.Append("<Default Extension=\"png\" ContentType=\"image/png\"/>");
        types.Append("<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>");
        types.Append("<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/>");
        types.Append("<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>");
        types.Append("<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>");
        types.Append("</Types>");
        pkg.Text("[Content_Types].xml", types.ToString());
        pkg.Text("_rels/.rels", Rels([
            ("rId1", R + "/officeDocument", "word/document.xml"),
            ("rId2", CoreType, "docProps/core.xml"),
            ("rId3", AppType, "docProps/app.xml"),
        ]));
        pkg.Text("docProps/core.xml", CoreProps(title));
        pkg.Text("docProps/app.xml", AppProps());
        var rels = new List<(string, string, string)> { ("rId1", R + "/styles", "styles.xml") };
        for (var i = 0; i < pictures.Count; i++)
        {
            var ext = pictures[i].Jpeg ? "jpeg" : "png";
            rels.Add(($"rIdImg{i + 1}", R + "/image", $"media/image{i + 1}.{ext}"));
            pkg.Bytes($"word/media/image{i + 1}.{ext}", pictures[i].Bytes);
        }
        pkg.Text("word/_rels/document.xml.rels", Rels(rels));
        pkg.Text("word/styles.xml", StylesXml);
        pkg.Stream("word/document.xml", w =>
        {
            w.Write(XmlHead);
            w.Write($"<w:document xmlns:w=\"{W}\" xmlns:r=\"{R}\" xmlns:wp=\"{WP}\" xmlns:a=\"{A}\" xmlns:pic=\"{Pic}\"><w:body>");
            var picIndex = 0;
            foreach (var b in blocks)
            {
                switch (b)
                {
                    case DBlock.Para p:
                        w.Write("<w:p>");
                        if (p.Heading > 0 || p.Center)
                        {
                            w.Write("<w:pPr>");
                            if (p.Heading > 0)
                            {
                                w.Write($"<w:pStyle w:val=\"Heading{Math.Clamp(p.Heading, 1, 3)}\"/>");
                            }
                            if (p.Center)
                            {
                                w.Write("<w:jc w:val=\"center\"/>");
                            }
                            w.Write("</w:pPr>");
                        }
                        foreach (var r in p.Runs)
                        {
                            WriteRun(w, r);
                        }
                        w.Write("</w:p>");
                        break;
                    case DBlock.PageBreakBlock:
                        w.Write("<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>");
                        break;
                    case DBlock.Picture pic:
                        picIndex++;
                        var maxW = pageWidth - 2 * margin;
                        var maxH = pageHeight - 2 * margin - 20f;
                        var s = Math.Min(1f, Math.Min(maxW / pic.WidthPt, maxH / pic.HeightPt));
                        var cx = (long)(pic.WidthPt * s * 12700);
                        var cy = (long)(pic.HeightPt * s * 12700);
                        w.Write("<w:p><w:pPr><w:jc w:val=\"center\"/></w:pPr><w:r><w:drawing>");
                        w.Write($"<wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\"><wp:extent cx=\"{cx}\" cy=\"{cy}\"/>");
                        w.Write($"<wp:docPr id=\"{picIndex}\" name=\"Picture {picIndex}\"/>");
                        w.Write($"<a:graphic><a:graphicData uri=\"{Pic}\"><pic:pic>");
                        w.Write($"<pic:nvPicPr><pic:cNvPr id=\"{picIndex}\" name=\"Picture {picIndex}\"/><pic:cNvPicPr/></pic:nvPicPr>");
                        w.Write($"<pic:blipFill><a:blip r:embed=\"rIdImg{picIndex}\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>");
                        w.Write($"<pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{cx}\" cy=\"{cy}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr>");
                        w.Write("</pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>");
                        break;
                }
            }
            static int Tw(float pt) => (int)(pt * 20);
            w.Write($"<w:sectPr><w:pgSz w:w=\"{Tw(pageWidth)}\" w:h=\"{Tw(pageHeight)}\"");
            // A landscape page has to say so, or Word turns it back to portrait when the page setup is opened.
            w.Write(pageWidth > pageHeight ? " w:orient=\"landscape\"/>" : "/>");
            w.Write($"<w:pgMar w:top=\"{Tw(margin)}\" w:right=\"{Tw(margin)}\" w:bottom=\"{Tw(margin)}\" w:left=\"{Tw(margin)}\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr>");
            w.Write("</w:body></w:document>");
        });
    }

    private static void WriteRun(TextWriter w, DRun r)
    {
        if (r.Text.Length == 0)
        {
            return;
        }
        w.Write("<w:r>");
        if (r.Bold || r.Italic || r.Size is not null)
        {
            w.Write("<w:rPr>");
            if (r.Bold)
            {
                w.Write("<w:b/>");
            }
            if (r.Italic)
            {
                w.Write("<w:i/>");
            }
            if (r.Size is { } size)
            {
                var hp = Math.Clamp((int)(size * 2), 2, 3276).ToString(CultureInfo.InvariantCulture);
                w.Write($"<w:sz w:val=\"{hp}\"/><w:szCs w:val=\"{hp}\"/>");
            }
            w.Write("</w:rPr>");
        }
        // Tabs and line breaks inside a run are elements of their own.
        var parts = r.Text.Split('\t');
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0)
            {
                w.Write("<w:tab/>");
            }
            var lines = parts[i].Split('\n');
            for (var j = 0; j < lines.Length; j++)
            {
                if (j > 0)
                {
                    w.Write("<w:br/>");
                }
                if (lines[j].Length > 0)
                {
                    w.Write("<w:t xml:space=\"preserve\">" + Escape(lines[j]) + "</w:t>");
                }
            }
        }
        w.Write("</w:r>");
    }

    private static readonly string StylesXml = XmlHead + "<w:styles xmlns:w=\"" + W + "\">" +
        "<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:cs=\"Calibri\" w:eastAsia=\"Calibri\"/>" +
        "<w:sz w:val=\"22\"/><w:szCs w:val=\"22\"/><w:lang w:val=\"hu-HU\"/></w:rPr></w:rPrDefault>" +
        "<w:pPrDefault><w:pPr><w:spacing w:after=\"120\" w:line=\"264\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>" +
        "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:qFormat/></w:style>" +
        Heading(1, 32) + Heading(2, 26) + Heading(3, 24) +
        "</w:styles>";

    private static string Heading(int level, int halfPoints) =>
        $"<w:style w:type=\"paragraph\" w:styleId=\"Heading{level}\"><w:name w:val=\"heading {level}\"/><w:basedOn w:val=\"Normal\"/>" +
        $"<w:next w:val=\"Normal\"/><w:qFormat/><w:pPr><w:keepNext/><w:spacing w:before=\"240\" w:after=\"120\"/>" +
        $"<w:outlineLvl w:val=\"{level - 1}\"/></w:pPr><w:rPr><w:b/><w:sz w:val=\"{halfPoints}\"/><w:szCs w:val=\"{halfPoints}\"/></w:rPr></w:style>";
}
