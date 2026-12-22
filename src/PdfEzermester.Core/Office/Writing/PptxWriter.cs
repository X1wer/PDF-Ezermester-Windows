// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using static PdfEzermester.Core.Office.Writing.OoxmlText;

namespace PdfEzermester.Core.Office.Writing;

/// <summary>One slide: a full-slide JPEG picture and optional notes.</summary>
public sealed record PSlide(byte[] Jpeg, string? Notes);

/// <summary>Writes a .pptx whose slides are pictures (with notes pages), with a blank layout and a full theme.</summary>
public static class PptxWriter
{
    /// <summary>
    /// EMU: 914400 per inch, 12700 per point. PowerPoint allows 1 to 56 inches for each side. The slides are taken
    /// one by one from <paramref name="slides"/>, so only one picture is in memory at a time.
    /// </summary>
    public static void Write(Stream output, long widthEmu, long heightEmu, IEnumerable<PSlide> slides, int slideCount, string title = "")
    {
        if (slideCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(slideCount));
        }
        var cx = Math.Clamp(widthEmu, 914400L, 51206400L);
        var cy = Math.Clamp(heightEmu, 914400L, 51206400L);
        var ns = $"xmlns:a=\"{A}\" xmlns:r=\"{R}\" xmlns:p=\"{P}\"";
        const string groupHead = "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>" +
            "<p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>";
        using var pkg = new PackageWriter(output);

        const string pml = "application/vnd.openxmlformats-officedocument.presentationml";
        var types = new StringBuilder(XmlHead);
        types.Append("<Types xmlns=\"").Append(ContentTypesNs).Append("\">");
        types.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
        types.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
        types.Append("<Default Extension=\"jpeg\" ContentType=\"image/jpeg\"/>");
        types.Append($"<Override PartName=\"/ppt/presentation.xml\" ContentType=\"{pml}.presentation.main+xml\"/>");
        types.Append($"<Override PartName=\"/ppt/slideMasters/slideMaster1.xml\" ContentType=\"{pml}.slideMaster+xml\"/>");
        types.Append($"<Override PartName=\"/ppt/slideLayouts/slideLayout1.xml\" ContentType=\"{pml}.slideLayout+xml\"/>");
        types.Append($"<Override PartName=\"/ppt/notesMasters/notesMaster1.xml\" ContentType=\"{pml}.notesMaster+xml\"/>");
        types.Append("<Override PartName=\"/ppt/theme/theme1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.theme+xml\"/>");
        types.Append("<Override PartName=\"/ppt/theme/theme2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.theme+xml\"/>");
        types.Append($"<Override PartName=\"/ppt/presProps.xml\" ContentType=\"{pml}.presProps+xml\"/>");
        types.Append($"<Override PartName=\"/ppt/viewProps.xml\" ContentType=\"{pml}.viewProps+xml\"/>");
        types.Append($"<Override PartName=\"/ppt/tableStyles.xml\" ContentType=\"{pml}.tableStyles+xml\"/>");
        for (var i = 1; i <= slideCount; i++)
        {
            types.Append($"<Override PartName=\"/ppt/slides/slide{i}.xml\" ContentType=\"{pml}.slide+xml\"/>");
            types.Append($"<Override PartName=\"/ppt/notesSlides/notesSlide{i}.xml\" ContentType=\"{pml}.notesSlide+xml\"/>");
        }
        types.Append("<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>");
        types.Append("<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>");
        types.Append("</Types>");
        pkg.Text("[Content_Types].xml", types.ToString());
        pkg.Text("_rels/.rels", Rels([
            ("rId1", R + "/officeDocument", "ppt/presentation.xml"),
            ("rId2", CoreType, "docProps/core.xml"),
            ("rId3", AppType, "docProps/app.xml"),
        ]));
        pkg.Text("docProps/core.xml", CoreProps(title));
        pkg.Text("docProps/app.xml", AppProps());

        // Presentation: master rId1, slides rId2.., then notes master, theme and the properties.
        var presRels = new List<(string, string, string)> { ("rId1", R + "/slideMaster", "slideMasters/slideMaster1.xml") };
        for (var i = 1; i <= slideCount; i++)
        {
            presRels.Add(($"rId{i + 1}", R + "/slide", $"slides/slide{i}.xml"));
        }
        var nm = $"rId{slideCount + 2}";
        presRels.Add((nm, R + "/notesMaster", "notesMasters/notesMaster1.xml"));
        presRels.Add(($"rId{slideCount + 3}", R + "/theme", "theme/theme1.xml"));
        presRels.Add(($"rId{slideCount + 4}", R + "/presProps", "presProps.xml"));
        presRels.Add(($"rId{slideCount + 5}", R + "/viewProps", "viewProps.xml"));
        presRels.Add(($"rId{slideCount + 6}", R + "/tableStyles", "tableStyles.xml"));
        pkg.Text("ppt/_rels/presentation.xml.rels", Rels(presRels));
        var pres = new StringBuilder(XmlHead);
        pres.Append($"<p:presentation {ns} saveSubsetFonts=\"1\">");
        pres.Append("<p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rId1\"/></p:sldMasterIdLst>");
        pres.Append($"<p:notesMasterIdLst><p:notesMasterId r:id=\"{nm}\"/></p:notesMasterIdLst>");
        pres.Append("<p:sldIdLst>");
        for (var i = 1; i <= slideCount; i++)
        {
            pres.Append($"<p:sldId id=\"{255 + i}\" r:id=\"rId{i + 1}\"/>");
        }
        pres.Append("</p:sldIdLst>");
        pres.Append($"<p:sldSz cx=\"{cx}\" cy=\"{cy}\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/>");
        pres.Append("</p:presentation>");
        pkg.Text("ppt/presentation.xml", pres.ToString());
        pkg.Text("ppt/presProps.xml", $"{XmlHead}<p:presentationPr {ns}/>");
        pkg.Text("ppt/viewProps.xml", $"{XmlHead}<p:viewPr {ns}><p:normalViewPr><p:restoredLeft sz=\"15620\"/><p:restoredTop sz=\"94660\"/></p:normalViewPr><p:gridSpacing cx=\"76200\" cy=\"76200\"/></p:viewPr>");
        pkg.Text("ppt/tableStyles.xml", $"{XmlHead}<a:tblStyleLst xmlns:a=\"{A}\" def=\"{{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}}\"/>");
        pkg.Text("ppt/theme/theme1.xml", Theme.Xml("Office"));
        pkg.Text("ppt/theme/theme2.xml", Theme.Xml("Notes"));

        const string clrMap = "<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" " +
            "accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/>";
        pkg.Text("ppt/slideMasters/slideMaster1.xml",
            XmlHead + $"<p:sldMaster {ns}><p:cSld><p:bg><p:bgRef idx=\"1001\"><a:schemeClr val=\"bg1\"/></p:bgRef></p:bg>" +
            $"<p:spTree>{groupHead}</p:spTree></p:cSld>{clrMap}" +
            "<p:sldLayoutIdLst><p:sldLayoutId id=\"2147483649\" r:id=\"rId1\"/></p:sldLayoutIdLst>" +
            "<p:txStyles><p:titleStyle><a:lvl1pPr><a:defRPr sz=\"4400\"/></a:lvl1pPr></p:titleStyle>" +
            "<p:bodyStyle><a:lvl1pPr><a:defRPr sz=\"2800\"/></a:lvl1pPr></p:bodyStyle>" +
            "<p:otherStyle><a:lvl1pPr><a:defRPr sz=\"1800\"/></a:lvl1pPr></p:otherStyle></p:txStyles>" +
            "</p:sldMaster>");
        pkg.Text("ppt/slideMasters/_rels/slideMaster1.xml.rels", Rels([
            ("rId1", R + "/slideLayout", "../slideLayouts/slideLayout1.xml"),
            ("rId2", R + "/theme", "../theme/theme1.xml"),
        ]));
        pkg.Text("ppt/slideLayouts/slideLayout1.xml",
            $"{XmlHead}<p:sldLayout {ns} type=\"blank\" preserve=\"1\"><p:cSld name=\"Blank\"><p:spTree>{groupHead}</p:spTree></p:cSld>" +
            "<p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>");
        pkg.Text("ppt/slideLayouts/_rels/slideLayout1.xml.rels", Rels([
            ("rId1", R + "/slideMaster", "../slideMasters/slideMaster1.xml"),
        ]));
        // Notes master: slide picture above, notes text below (portrait notes page).
        pkg.Text("ppt/notesMasters/notesMaster1.xml",
            XmlHead + $"<p:notesMaster {ns}><p:cSld><p:bg><p:bgRef idx=\"1001\"><a:schemeClr val=\"bg1\"/></p:bgRef></p:bg><p:spTree>{groupHead}" +
            Placeholder(2, "Slide Image Placeholder 1", "sldImg", 2, 685800, 1143000, 5486400, 3086100, null) +
            Placeholder(3, "Notes Placeholder 2", "body", 3, 685800, 4400550, 5486400, 3600450, "") +
            $"</p:spTree></p:cSld>{clrMap}</p:notesMaster>");
        pkg.Text("ppt/notesMasters/_rels/notesMaster1.xml.rels", Rels([
            ("rId1", R + "/theme", "../theme/theme2.xml"),
        ]));

        var n = 0;
        foreach (var slide in slides)
        {
            n++;
            if (n > slideCount)
            {
                break;
            }
            pkg.Bytes($"ppt/media/image{n}.jpeg", slide.Jpeg);
            pkg.Text($"ppt/slides/slide{n}.xml",
                XmlHead + $"<p:sld {ns}><p:cSld><p:spTree>{groupHead}" +
                $"<p:pic><p:nvPicPr><p:cNvPr id=\"2\" name=\"Page {n}\"/><p:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></p:cNvPicPr><p:nvPr/></p:nvPicPr>" +
                "<p:blipFill><a:blip r:embed=\"rId2\"/><a:stretch><a:fillRect/></a:stretch></p:blipFill>" +
                $"<p:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{cx}\" cy=\"{cy}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr></p:pic>" +
                "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>");
            pkg.Text($"ppt/slides/_rels/slide{n}.xml.rels", Rels([
                ("rId1", R + "/slideLayout", "../slideLayouts/slideLayout1.xml"),
                ("rId2", R + "/image", $"../media/image{n}.jpeg"),
                ("rId3", R + "/notesSlide", $"../notesSlides/notesSlide{n}.xml"),
            ]));
            pkg.Text($"ppt/notesSlides/notesSlide{n}.xml",
                XmlHead + $"<p:notes {ns}><p:cSld><p:spTree>{groupHead}" +
                Placeholder(2, "Slide Image Placeholder 1", "sldImg", null, 685800, 1143000, 5486400, 3086100, null) +
                Placeholder(3, "Notes Placeholder 2", "body", 1, 685800, 4400550, 5486400, 3600450, slide.Notes ?? "") +
                "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:notes>");
            pkg.Text($"ppt/notesSlides/_rels/notesSlide{n}.xml.rels", Rels([
                ("rId1", R + "/notesMaster", "../notesMasters/notesMaster1.xml"),
                ("rId2", R + "/slide", $"../slides/slide{n}.xml"),
            ]));
        }
        if (n != slideCount)
        {
            throw new InvalidOperationException("slide count mismatch");
        }
    }

    private static string Placeholder(int id, string name, string type, int? idx, long x, long y, long w, long h, string? text)
    {
        var sb = new StringBuilder();
        sb.Append($"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{name}\"/><p:cNvSpPr>");
        sb.Append(type == "sldImg" ? "<a:spLocks noGrp=\"1\" noRot=\"1\" noChangeAspect=\"1\"/>" : "<a:spLocks noGrp=\"1\"/>");
        sb.Append($"</p:cNvSpPr><p:nvPr><p:ph type=\"{type}\"");
        if (idx is { } i)
        {
            sb.Append($" idx=\"{i}\"");
        }
        sb.Append("/></p:nvPr></p:nvSpPr>");
        sb.Append($"<p:spPr><a:xfrm><a:off x=\"{x}\" y=\"{y}\"/><a:ext cx=\"{w}\" cy=\"{h}\"/></a:xfrm></p:spPr>");
        if (text is not null)
        {
            sb.Append("<p:txBody><a:bodyPr/><a:lstStyle/>");
            foreach (var p in text.Split('\n'))
            {
                sb.Append(p.Length == 0
                    ? "<a:p><a:endParaRPr lang=\"hu-HU\"/></a:p>"
                    : $"<a:p><a:r><a:rPr lang=\"hu-HU\" dirty=\"0\"/><a:t>{Escape(p)}</a:t></a:r></a:p>");
            }
            sb.Append("</p:txBody>");
        }
        sb.Append("</p:sp>");
        return sb.ToString();
    }
}

/// <summary>A complete Office theme (colours, fonts, formatting styles), as PowerPoint requires one per master.</summary>
public static class Theme
{
    public static string Xml(string name) => XmlHead +
        $"<a:theme xmlns:a=\"{A}\" name=\"{Escape(name)}\"><a:themeElements>" +
        "<a:clrScheme name=\"Office\">" +
        "<a:dk1><a:sysClr val=\"windowText\" lastClr=\"000000\"/></a:dk1><a:lt1><a:sysClr val=\"window\" lastClr=\"FFFFFF\"/></a:lt1>" +
        "<a:dk2><a:srgbClr val=\"44546A\"/></a:dk2><a:lt2><a:srgbClr val=\"E7E6E6\"/></a:lt2>" +
        "<a:accent1><a:srgbClr val=\"4472C4\"/></a:accent1><a:accent2><a:srgbClr val=\"ED7D31\"/></a:accent2>" +
        "<a:accent3><a:srgbClr val=\"A5A5A5\"/></a:accent3><a:accent4><a:srgbClr val=\"FFC000\"/></a:accent4>" +
        "<a:accent5><a:srgbClr val=\"5B9BD5\"/></a:accent5><a:accent6><a:srgbClr val=\"70AD47\"/></a:accent6>" +
        "<a:hlink><a:srgbClr val=\"0563C1\"/></a:hlink><a:folHlink><a:srgbClr val=\"954F72\"/></a:folHlink></a:clrScheme>" +
        "<a:fontScheme name=\"Office\"><a:majorFont><a:latin typeface=\"Calibri Light\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:majorFont>" +
        "<a:minorFont><a:latin typeface=\"Calibri\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:minorFont></a:fontScheme>" +
        "<a:fmtScheme name=\"Office\"><a:fillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"><a:tint val=\"50000\"/></a:schemeClr></a:solidFill>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"><a:shade val=\"80000\"/></a:schemeClr></a:solidFill></a:fillStyleLst>" +
        "<a:lnStyleLst><a:ln w=\"6350\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln>" +
        "<a:ln w=\"12700\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln>" +
        "<a:ln w=\"19050\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln></a:lnStyleLst>" +
        "<a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle>" +
        "<a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst>" +
        "<a:bgFillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"><a:tint val=\"95000\"/></a:schemeClr></a:solidFill>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"><a:shade val=\"90000\"/></a:schemeClr></a:solidFill></a:bgFillStyleLst>" +
        "</a:fmtScheme></a:themeElements><a:objectDefaults/><a:extraClrSchemeLst/></a:theme>";
}
