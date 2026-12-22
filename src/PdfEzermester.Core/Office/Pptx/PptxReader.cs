// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;

namespace PdfEzermester.Core.Office.Pptx;

/// <summary>Reads a .pptx file: slide size, and each slide with its layout and master.</summary>
public sealed class PptxReader
{
    private const float Emu = 12700f;
    private const int MaxDepth = 64;

    private static readonly HashSet<string> SupportedShapes = ["p14", "p15", "v", "a14x"];
    private static readonly Regex LevelName = new(@"^lvl(\d)pPr$", RegexOptions.Compiled);

    private readonly OoxmlPackage _pkg;
    private readonly string _presPath;
    private string _part;
    private readonly Dictionary<string, int> _diagramIndex = [];
    private int _depth;

    public PptxReader(OoxmlPackage pkg)
    {
        _pkg = pkg;
        _presPath = pkg.MainPart() ?? "ppt/presentation.xml";
        _part = _presPath;
    }

    public Presentation Read(CancellationToken ct = default)
    {
        var cx = 9144000f;
        var cy = 6858000f;
        var slideIds = new List<string>();
        Levels? defaultText = null;
        var found = _pkg.Xml(_presPath, x =>
        {
            while (x.Next() != MiniXml.XmlEvent.Eof)
            {
                if (x.Event != MiniXml.XmlEvent.Start)
                {
                    continue;
                }
                switch (x.Name)
                {
                    case "sldSz":
                        cx = x.FloatAttr("cx") ?? cx;
                        cy = x.FloatAttr("cy") ?? cy;
                        break;
                    case "sldId":
                        if (x.RelAttr("id") is string id)
                        {
                            slideIds.Add(id);
                        }
                        break;
                    case "defaultTextStyle":
                        defaultText = ReadLevels(x);
                        break;
                    case "notesSz":
                    case "extLst":
                        x.Skip();
                        break;
                }
            }
        });
        if (!found)
        {
            throw new OfficeException("no presentation part");
        }
        var masters = new Dictionary<string, SlidePart?>();
        var layouts = new Dictionary<string, SlidePart?>();
        ThemeInfo? theme = null;
        var slides = new List<SlideSet>();
        foreach (var id in slideIds)
        {
            ct.ThrowIfCancellationRequested();
            var slidePath = _pkg.Rel(_presPath, id)?.Target;
            if (slidePath is null || ReadPart(slidePath) is not SlidePart slide)
            {
                continue;
            }
            var layoutPath = _pkg.RelOfKind(slidePath, "slideLayout")?.Target;
            SlidePart? layout = null;
            if (layoutPath is not null)
            {
                if (!layouts.TryGetValue(layoutPath, out layout))
                {
                    layout = ReadPart(layoutPath);
                    layouts[layoutPath] = layout;
                }
            }
            var masterPath = layoutPath is not null ? _pkg.RelOfKind(layoutPath, "slideMaster")?.Target : null;
            SlidePart? master = null;
            if (masterPath is not null)
            {
                if (!masters.TryGetValue(masterPath, out master))
                {
                    master = ReadPart(masterPath);
                    masters[masterPath] = master;
                }
                theme ??= ThemeInfo.Read(_pkg, _pkg.RelOfKind(masterPath, "theme")?.Target);
            }
            slides.Add(new SlideSet(slide, layout, master));
        }
        return new Presentation(Math.Clamp(cx / Emu, 36f, 14400f), Math.Clamp(cy / Emu, 36f, 14400f), slides, theme ?? ThemeInfo.Default, defaultText);
    }

    private SlidePart? ReadPart(string path)
    {
        var saved = _part;
        _part = path;
        try
        {
            return _pkg.Xml(path, x =>
            {
                Background? bg = null;
                IReadOnlyList<ShapeItem> shapes = [];
                Dictionary<string, string>? clrMap = null;
                var showMaster = true;
                var txStyles = new Dictionary<string, Levels>();
                var hidden = false;
                while (x.Next() != MiniXml.XmlEvent.Eof)
                {
                    if (x.Event != MiniXml.XmlEvent.Start)
                    {
                        continue;
                    }
                    switch (x.Name)
                    {
                        case "sld":
                        case "sldLayout":
                        case "sldMaster":
                            showMaster = x.BoolAttr("showMasterSp", true);
                            hidden = x.AttrAny("show") == "0";
                            break;
                        case "bg":
                            bg = ReadBackground(x);
                            break;
                        case "spTree":
                            shapes = ReadShapes(x);
                            break;
                        case "clrMap":
                        case "overrideClrMapping":
                            clrMap = [];
                            for (var i = 0; i < x.AttributeCount; i++)
                            {
                                clrMap[x.AttributeName(i)] = x.AttributeValue(i);
                            }
                            break;
                        case "titleStyle":
                            txStyles["title"] = ReadLevels(x);
                            break;
                        case "bodyStyle":
                            txStyles["body"] = ReadLevels(x);
                            break;
                        case "otherStyle":
                            txStyles["other"] = ReadLevels(x);
                            break;
                        case "transition":
                        case "timing":
                        case "extLst":
                            x.Skip();
                            break;
                    }
                }
                return new SlidePart(path, bg, shapes, clrMap, showMaster, txStyles, hidden);
            });
        }
        finally
        {
            _part = saved;
        }
    }

    private Background ReadBackground(MiniXml x)
    {
        FillSpec? fill = null;
        ColorSpec? refColor = null;
        x.Children(c =>
        {
            if (c.Name == "bgPr")
            {
                c.Children(f =>
                {
                    if (ReadFill(f) is FillSpec fs)
                    {
                        fill = fs;
                    }
                });
            }
            else if (c.Name == "bgRef")
            {
                refColor = ReadColorIn(c);
            }
        });
        return new Background(fill, refColor);
    }

    // ------------------------------------------------------------------------------------------ Shapes

    private List<ShapeItem> ReadShapes(MiniXml x)
    {
        var output = new List<ShapeItem>();
        x.Children(c =>
        {
            if (ReadShape(c) is ShapeItem s)
            {
                output.Add(s);
            }
        });
        return output;
    }

    private ShapeItem? ReadShape(MiniXml x)
    {
        switch (x.Name)
        {
            case "sp":
            case "cxnSp":
                return ReadSp(x, x.Name == "cxnSp");
            case "pic":
                return ReadPic(x);
            case "grpSp":
                if (_depth >= MaxDepth)
                {
                    x.Skip();
                    return null;
                }
                _depth++;
                try
                {
                    return ReadGroup(x);
                }
                finally
                {
                    _depth--;
                }
            case "graphicFrame":
                return ReadFrame(x);
            case "AlternateContent":
                ShapeItem? found = null;
                x.AlternateContent(SupportedShapes, c =>
                {
                    if (found is null)
                    {
                        found = ReadShape(c);
                    }
                    else
                    {
                        c.Skip();
                    }
                });
                return found;
            default:
                x.Skip();
                return null;
        }
    }

    private ShapeItem.Sp ReadSp(MiniXml x, bool connector)
    {
        var name = "";
        Placeholder? ph = null;
        Xfrm? xfrm = null;
        string? geom = null;
        IReadOnlyDictionary<string, float> adj = new Dictionary<string, float>();
        List<GeomPath>? custom = null;
        FillSpec? fill = null;
        LineSpec? line = null;
        StyleRefs? style = null;
        TextBody? text = null;
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "nvSpPr":
                case "nvCxnSpPr":
                    c.Children(n =>
                    {
                        if (n.Name == "cNvPr")
                        {
                            name = n.AttrAny("name") ?? "";
                            n.Skip();
                        }
                        else if (n.Name == "nvPr")
                        {
                            n.Children(p =>
                            {
                                if (p.Name == "ph")
                                {
                                    ph = new Placeholder(p.AttrAny("type") ?? "obj", p.IntAttr("idx"));
                                }
                            });
                        }
                    });
                    break;
                case "spPr":
                    c.Children(s =>
                    {
                        switch (s.Name)
                        {
                            case "xfrm":
                                xfrm = ReadXfrm(s);
                                break;
                            case "prstGeom":
                                geom = s.AttrAny("prst");
                                adj = ReadAdjust(s);
                                break;
                            case "custGeom":
                                custom = ReadCustom(s);
                                break;
                            case "ln":
                                line = ReadLine(s);
                                break;
                            default:
                                if (ReadFill(s) is FillSpec f)
                                {
                                    fill = f;
                                }
                                break;
                        }
                    });
                    break;
                case "style":
                    style = ReadStyle(c);
                    break;
                case "txBody":
                    text = ReadTextBody(c);
                    break;
            }
        });
        return new ShapeItem.Sp(name, ph, xfrm, geom, adj, custom, fill, line, style, text, connector);
    }

    private ShapeItem.Pic ReadPic(MiniXml x)
    {
        Xfrm? xfrm = null;
        Placeholder? ph = null;
        string? part = null;
        float[]? crop = null;
        LineSpec? line = null;
        string? geom = null;
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "nvPicPr":
                    c.Children(n =>
                    {
                        if (n.Name == "nvPr")
                        {
                            n.Children(p =>
                            {
                                if (p.Name == "ph")
                                {
                                    ph = new Placeholder(p.AttrAny("type") ?? "pic", p.IntAttr("idx"));
                                }
                            });
                        }
                    });
                    break;
                case "blipFill":
                    c.Children(b =>
                    {
                        if (b.Name == "blip")
                        {
                            part = _pkg.Rel(_part, b.RelAttr("embed"))?.Target;
                            b.Skip();
                        }
                        else if (b.Name == "srcRect")
                        {
                            crop = ReadCrop(b);
                        }
                    });
                    break;
                case "spPr":
                    c.Children(s =>
                    {
                        switch (s.Name)
                        {
                            case "xfrm":
                                xfrm = ReadXfrm(s);
                                break;
                            case "ln":
                                line = ReadLine(s);
                                break;
                            case "prstGeom":
                                geom = s.AttrAny("prst");
                                break;
                        }
                    });
                    break;
            }
        });
        return new ShapeItem.Pic(xfrm, ph, part, crop, line, geom);
    }

    private static float[] ReadCrop(MiniXml b) =>
        [(b.FloatAttr("l") ?? 0f) / 100000f, (b.FloatAttr("t") ?? 0f) / 100000f, (b.FloatAttr("r") ?? 0f) / 100000f, (b.FloatAttr("b") ?? 0f) / 100000f];

    private ShapeItem.Group ReadGroup(MiniXml x)
    {
        Xfrm? xfrm = null;
        (float, float) chOff = (0f, 0f);
        (float, float) chExt = (0f, 0f);
        var children = new List<ShapeItem>();
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "grpSpPr":
                    c.Children(s =>
                    {
                        if (s.Name != "xfrm")
                        {
                            return;
                        }
                        (float, float) off = (0f, 0f);
                        (float, float) ext = (0f, 0f);
                        var rot = (s.FloatAttr("rot") ?? 0f) / 60000f;
                        var fh = s.BoolAttr("flipH", false);
                        var fv = s.BoolAttr("flipV", false);
                        s.Children(e =>
                        {
                            switch (e.Name)
                            {
                                case "off":
                                    off = ((e.FloatAttr("x") ?? 0f) / Emu, (e.FloatAttr("y") ?? 0f) / Emu);
                                    break;
                                case "ext":
                                    ext = ((e.FloatAttr("cx") ?? 0f) / Emu, (e.FloatAttr("cy") ?? 0f) / Emu);
                                    break;
                                case "chOff":
                                    chOff = ((e.FloatAttr("x") ?? 0f) / Emu, (e.FloatAttr("y") ?? 0f) / Emu);
                                    break;
                                case "chExt":
                                    chExt = ((e.FloatAttr("cx") ?? 0f) / Emu, (e.FloatAttr("cy") ?? 0f) / Emu);
                                    break;
                            }
                        });
                        xfrm = new Xfrm(off.Item1, off.Item2, ext.Item1, ext.Item2, rot, fh, fv);
                    });
                    break;
                case "nvGrpSpPr":
                    break;
                default:
                    if (ReadShape(c) is ShapeItem s)
                    {
                        children.Add(s);
                    }
                    break;
            }
        });
        return new ShapeItem.Group(xfrm, chOff, chExt, children);
    }

    private ShapeItem? ReadFrame(MiniXml x)
    {
        Xfrm? xfrm = null;
        ShapeItem? result = null;
        x.Children(c =>
        {
            if (c.Name == "xfrm")
            {
                xfrm = ReadXfrm(c);
            }
            else if (c.Name == "graphic")
            {
                c.Children(g =>
                {
                    if (g.Name != "graphicData")
                    {
                        return;
                    }
                    var uri = g.AttrAny("uri") ?? "";
                    if (uri.EndsWith("/table", StringComparison.Ordinal))
                    {
                        g.Children(t =>
                        {
                            if (t.Name == "tbl")
                            {
                                result = new ShapeItem.Tbl(null, ReadTable(t));
                            }
                        });
                    }
                    else if (uri.EndsWith("/diagram", StringComparison.Ordinal))
                    {
                        g.Skip();
                        if (DiagramShapes() is { } shapes)
                        {
                            result = new ShapeItem.Diagram(null, shapes);
                        }
                    }
                    else
                    {
                        g.Skip(); // charts, OLE objects: not drawn
                    }
                });
            }
        });
        return result switch
        {
            ShapeItem.Tbl t => t with { Xfrm = xfrm },
            ShapeItem.Diagram d => d with { Xfrm = xfrm },
            _ => null,
        };
    }

    /// <summary>The stored drawing of a SmartArt diagram (relationship "diagramDrawing"), the next one of this slide.</summary>
    private List<ShapeItem>? DiagramShapes()
    {
        var drawings = _pkg.Rels(_part).Where(r => r.Kind == "diagramDrawing" && !r.External).ToList();
        var i = _diagramIndex.TryGetValue(_part, out var n) ? n : 0;
        _diagramIndex[_part] = i + 1;
        if (i >= drawings.Count)
        {
            return null;
        }
        var target = drawings[i].Target;
        var saved = _part;
        _part = target;
        try
        {
            List<ShapeItem>? shapes = null;
            _pkg.Xml(target, x =>
            {
                while (x.Next() != MiniXml.XmlEvent.Eof)
                {
                    if (x.Event == MiniXml.XmlEvent.Start && x.Name == "spTree")
                    {
                        shapes = ReadShapes(x);
                    }
                }
            });
            return shapes;
        }
        finally
        {
            _part = saved;
        }
    }

    private TableSpec ReadTable(MiniXml x)
    {
        var grid = new List<float>();
        var rows = new List<(float, IReadOnlyList<TableCellSpec>)>();
        var firstRow = false;
        var bandRow = false;
        var firstCol = false;
        string? styleId = null;
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "tblPr":
                    firstRow = c.BoolAttr("firstRow", false);
                    bandRow = c.BoolAttr("bandRow", false);
                    firstCol = c.BoolAttr("firstCol", false);
                    c.Children(p =>
                    {
                        if (p.Name == "tableStyleId")
                        {
                            styleId = p.ReadText().Trim();
                        }
                    });
                    break;
                case "tblGrid":
                    c.Children(g =>
                    {
                        if (g.Name == "gridCol")
                        {
                            grid.Add(Math.Max(0f, (g.FloatAttr("w") ?? 0f) / Emu));
                        }
                    });
                    break;
                case "tr":
                    var h = (c.FloatAttr("h") ?? 0f) / Emu;
                    var cells = new List<TableCellSpec>();
                    c.Children(tc =>
                    {
                        if (tc.Name != "tc")
                        {
                            return;
                        }
                        var span = Math.Clamp(tc.IntAttr("gridSpan") ?? 1, 1, 1000);
                        var rowSpan = tc.IntAttr("rowSpan") ?? 1;
                        var hMerge = tc.BoolAttr("hMerge", false);
                        var vMerge = tc.BoolAttr("vMerge", false);
                        TextBody? text = null;
                        FillSpec? fill = null;
                        float[] margins = [7.2f, 3.6f, 7.2f, 3.6f];
                        string? anchor = null;
                        var borders = new Dictionary<string, LineSpec>();
                        tc.Children(e =>
                        {
                            if (e.Name == "txBody")
                            {
                                text = ReadTextBody(e);
                            }
                            else if (e.Name == "tcPr")
                            {
                                margins =
                                [
                                    (e.FloatAttr("marL") ?? 91440f) / Emu, (e.FloatAttr("marT") ?? 45720f) / Emu,
                                    (e.FloatAttr("marR") ?? 91440f) / Emu, (e.FloatAttr("marB") ?? 45720f) / Emu,
                                ];
                                anchor = e.AttrAny("anchor");
                                e.Children(p =>
                                {
                                    if (p.Name is "lnL" or "lnR" or "lnT" or "lnB")
                                    {
                                        borders[p.Name] = ReadLine(p);
                                    }
                                    else if (ReadFill(p) is FillSpec f)
                                    {
                                        fill = f;
                                    }
                                });
                            }
                        });
                        cells.Add(new TableCellSpec(text, fill, span, rowSpan, hMerge, vMerge, margins, anchor, borders));
                    });
                    rows.Add((Math.Max(0f, h), cells));
                    break;
            }
        });
        return new TableSpec(grid, rows, firstRow, bandRow, firstCol, styleId);
    }

    private static Xfrm ReadXfrm(MiniXml x)
    {
        var rot = (x.FloatAttr("rot") ?? 0f) / 60000f;
        var fh = x.BoolAttr("flipH", false);
        var fv = x.BoolAttr("flipV", false);
        float ox = 0, oy = 0, w = 0, h = 0;
        x.Children(c =>
        {
            if (c.Name == "off")
            {
                ox = (c.FloatAttr("x") ?? 0f) / Emu;
                oy = (c.FloatAttr("y") ?? 0f) / Emu;
            }
            else if (c.Name == "ext")
            {
                w = (c.FloatAttr("cx") ?? 0f) / Emu;
                h = (c.FloatAttr("cy") ?? 0f) / Emu;
            }
        });
        return new Xfrm(ox, oy, w, h, rot, fh, fv);
    }

    private static Dictionary<string, float> ReadAdjust(MiniXml x)
    {
        var m = new Dictionary<string, float>();
        x.Children(c =>
        {
            if (c.Name != "avLst")
            {
                return;
            }
            c.Children(g =>
            {
                var name = g.AttrAny("name");
                var fmla = g.AttrAny("fmla") ?? "";
                if (name is not null && fmla.StartsWith("val ", StringComparison.Ordinal) && MiniXmlExtensions.ParseDouble(fmla[4..]) is double v)
                {
                    m[name] = (float)v;
                }
            });
        });
        return m;
    }

    private static List<GeomPath> ReadCustom(MiniXml x)
    {
        var output = new List<GeomPath>();
        x.Children(c =>
        {
            if (c.Name != "pathLst")
            {
                return;
            }
            c.Children(p =>
            {
                if (p.Name != "path")
                {
                    return;
                }
                var w = p.FloatAttr("w") ?? 0f;
                var h = p.FloatAttr("h") ?? 0f;
                var fill = p.AttrAny("fill") != "none";
                var stroke = p.BoolAttr("stroke", true);
                var cmds = new List<(char, float[])>();
                p.Children(cmd =>
                {
                    switch (cmd.Name)
                    {
                        case "close":
                            cmds.Add(('Z', []));
                            cmd.Skip();
                            break;
                        case "arcTo":
                            cmds.Add(('A', [cmd.FloatAttr("wR") ?? 0f, cmd.FloatAttr("hR") ?? 0f, (cmd.FloatAttr("stAng") ?? 0f) / 60000f, (cmd.FloatAttr("swAng") ?? 0f) / 60000f]));
                            cmd.Skip();
                            break;
                        default:
                            var pts = new List<float>();
                            cmd.Children(pt =>
                            {
                                if (pt.Name == "pt")
                                {
                                    pts.Add(pt.FloatAttr("x") ?? 0f);
                                    pts.Add(pt.FloatAttr("y") ?? 0f);
                                }
                            });
                            char? code = cmd.Name switch
                            {
                                "moveTo" => 'M',
                                "lnTo" => 'L',
                                "cubicBezTo" => 'C',
                                "quadBezTo" => 'Q',
                                _ => null,
                            };
                            if (code is char cc)
                            {
                                cmds.Add((cc, pts.ToArray()));
                            }
                            break;
                    }
                });
                output.Add(new GeomPath(w, h, cmds, fill, stroke));
            });
        });
        return output;
    }

    private StyleRefs ReadStyle(MiniXml x)
    {
        int fillIdx = 0, lineIdx = 0;
        ColorSpec? fill = null, line = null, font = null;
        string? fontRef = null;
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "lnRef":
                    lineIdx = c.IntAttr("idx") ?? 0;
                    line = ReadColorIn(c);
                    break;
                case "fillRef":
                    fillIdx = c.IntAttr("idx") ?? 0;
                    fill = ReadColorIn(c);
                    break;
                case "fontRef":
                    fontRef = c.AttrAny("idx");
                    font = ReadColorIn(c);
                    break;
            }
        });
        return new StyleRefs(fillIdx, fill, lineIdx, line, font, fontRef);
    }

    // ------------------------------------------------------------------------------------------ Fills, lines, colours

    /// <summary>A fill element (solidFill, gradFill, blipFill, noFill, pattFill); null for anything else.</summary>
    private FillSpec? ReadFill(MiniXml x)
    {
        switch (x.Name)
        {
            case "noFill":
                x.Skip();
                return FillSpec.None.Instance;
            case "solidFill":
                return ReadColorIn(x) is ColorSpec c ? new FillSpec.Solid(c) : FillSpec.None.Instance;
            case "gradFill":
            {
                var stops = new List<(float, ColorSpec)>();
                var angle = 90f;
                x.Children(c =>
                {
                    if (c.Name == "gsLst")
                    {
                        c.Children(gs =>
                        {
                            var pos = (gs.FloatAttr("pos") ?? 0f) / 100000f;
                            if (ReadColorIn(gs) is ColorSpec col)
                            {
                                stops.Add((pos, col));
                            }
                        });
                    }
                    else if (c.Name == "lin")
                    {
                        angle = (c.FloatAttr("ang") ?? 0f) / 60000f;
                        c.Skip();
                    }
                });
                return stops.Count == 0 ? FillSpec.None.Instance : new FillSpec.Gradient(stops.OrderBy(s => s.Item1).ToList(), angle);
            }
            case "blipFill":
            {
                string? target = null;
                float[]? crop = null;
                x.Children(c =>
                {
                    if (c.Name == "blip")
                    {
                        target = _pkg.Rel(_part, c.RelAttr("embed"))?.Target;
                        c.Skip();
                    }
                    else if (c.Name == "srcRect")
                    {
                        crop = ReadCrop(c);
                    }
                });
                return target is not null ? new FillSpec.Picture(target, crop) : FillSpec.None.Instance;
            }
            case "pattFill":
            {
                ColorSpec? fg = null;
                x.Children(c =>
                {
                    if (c.Name == "fgClr")
                    {
                        fg = ReadColorIn(c);
                    }
                });
                return fg is not null ? new FillSpec.Solid(fg) : FillSpec.None.Instance;
            }
            default:
                return null;
        }
    }

    private LineSpec ReadLine(MiniXml x)
    {
        var w = x.LongAttr("w") is long lw ? Math.Clamp(lw / Emu, 0f, 200f) : (float?)null;
        FillSpec? fill = null;
        string? dash = null;
        x.Children(c =>
        {
            if (c.Name == "prstDash")
            {
                dash = c.AttrAny("val");
                c.Skip();
            }
            else if (ReadFill(c) is FillSpec f)
            {
                fill = f;
            }
        });
        return new LineSpec(w, fill, dash);
    }

    /// <summary>The colour element inside <paramref name="x"/> (srgbClr, schemeClr, sysClr, prstClr, scrgbClr, hslClr).</summary>
    private static ColorSpec? ReadColorIn(MiniXml x)
    {
        ColorSpec? result = null;
        x.Children(c =>
        {
            var col = ReadColor(c);
            result ??= col;
        });
        return result;
    }

    private static ColorSpec? ReadColor(MiniXml c)
    {
        int? rgb = null;
        string? scheme = null;
        switch (c.Name)
        {
            case "srgbClr":
                rgb = Colors.Hex(c.AttrAny("val"));
                break;
            case "sysClr":
                rgb = Colors.Hex(c.AttrAny("lastClr")) ?? (c.AttrAny("val") == "window" ? Colors.White : Colors.Black);
                break;
            case "schemeClr":
                scheme = c.AttrAny("val");
                break;
            case "prstClr":
                rgb = c.AttrAny("val") is string pv && Colors.Preset.TryGetValue(pv, out var pc) ? pc : Colors.Black;
                break;
            case "scrgbClr":
                rgb = Colors.Rgb(
                    (int)((c.FloatAttr("r") ?? 0f) / 100000f * 255), (int)((c.FloatAttr("g") ?? 0f) / 100000f * 255), (int)((c.FloatAttr("b") ?? 0f) / 100000f * 255));
                break;
            case "hslClr":
                rgb = Colors.FromHsl((c.FloatAttr("hue") ?? 0f) / 60000f, (c.FloatAttr("sat") ?? 0f) / 100000f, (c.FloatAttr("lum") ?? 0f) / 100000f);
                break;
            default:
                c.Skip();
                return null;
        }
        var mods = new List<(string, float)>();
        c.Children(m =>
        {
            if (m.FloatAttr("val") is float v)
            {
                mods.Add((m.Name, v / 100000f));
            }
        });
        return new ColorSpec(rgb, scheme, mods);
    }

    // ------------------------------------------------------------------------------------------ Text

    private TextBody ReadTextBody(MiniXml x)
    {
        var body = new BodySpec();
        Levels? lst = null;
        var paras = new List<ParaSpec>();
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "bodyPr":
                    body = ReadBodyPr(c);
                    break;
                case "lstStyle":
                    lst = ReadLevels(c);
                    break;
                case "p":
                    paras.Add(ReadPara(c));
                    break;
            }
        });
        return new TextBody(body, lst, paras);
    }

    private static BodySpec ReadBodyPr(MiniXml x)
    {
        var b = new BodySpec(
            LIns: x.FloatAttr("lIns") / Emu, TIns: x.FloatAttr("tIns") / Emu,
            RIns: x.FloatAttr("rIns") / Emu, BIns: x.FloatAttr("bIns") / Emu,
            Anchor: x.AttrAny("anchor"),
            Wrap: x.AttrAny("wrap") is string wr ? wr != "none" : null,
            Vertical: x.AttrAny("vert") is string vt ? vt != "horz" : null);
        x.Children(c =>
        {
            if (c.Name == "normAutofit")
            {
                b = b with
                {
                    FontScale = Math.Clamp((c.FloatAttr("fontScale") ?? 100000f) / 100000f, 0.05f, 4f),
                    LineReduction = Math.Clamp((c.FloatAttr("lnSpcReduction") ?? 0f) / 100000f, 0f, 0.9f),
                };
            }
            else if (c.Name is "noAutofit" or "spAutoFit")
            {
                b = b with { FontScale = 1f };
            }
        });
        return b;
    }

    private Levels ReadLevels(MiniXml x)
    {
        var levels = new PProps?[9];
        x.Children(c =>
        {
            var m = LevelName.Match(c.Name);
            if (m.Success)
            {
                var i = m.Groups[1].Value[0] - '1';
                if (i is >= 0 and < 9)
                {
                    levels[i] = ReadPPr(c);
                }
            }
            else if (c.Name == "defPPr")
            {
                levels[0] = (levels[0] ?? new PProps()).Merge(ReadPPr(c));
            }
        });
        return new Levels(levels);
    }

    private PProps ReadPPr(MiniXml x)
    {
        var p = new PProps(Align: x.AttrAny("algn"), MarL: x.FloatAttr("marL") / Emu, Indent: x.FloatAttr("indent") / Emu);
        Bullet? bullet = null;
        ColorSpec? buColor = null;
        float? buSize = null;
        string? buFont = null;
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "lnSpc":
                    c.Children(s =>
                    {
                        if (s.Name == "spcPct")
                        {
                            p = p with { LineSpacingPct = (s.FloatAttr("val") ?? 100000f) / 100000f, LineSpacingPts = null };
                        }
                        else if (s.Name == "spcPts")
                        {
                            p = p with { LineSpacingPts = (s.FloatAttr("val") ?? 0f) / 100f, LineSpacingPct = null };
                        }
                    });
                    break;
                case "spcBef":
                    c.Children(s =>
                    {
                        if (s.Name == "spcPct")
                        {
                            p = p with { SpaceBeforePct = (s.FloatAttr("val") ?? 0f) / 100000f, SpaceBeforePts = null };
                        }
                        else if (s.Name == "spcPts")
                        {
                            p = p with { SpaceBeforePts = (s.FloatAttr("val") ?? 0f) / 100f, SpaceBeforePct = null };
                        }
                    });
                    break;
                case "spcAft":
                    c.Children(s =>
                    {
                        if (s.Name == "spcPct")
                        {
                            p = p with { SpaceAfterPct = (s.FloatAttr("val") ?? 0f) / 100000f, SpaceAfterPts = null };
                        }
                        else if (s.Name == "spcPts")
                        {
                            p = p with { SpaceAfterPts = (s.FloatAttr("val") ?? 0f) / 100f, SpaceAfterPct = null };
                        }
                    });
                    break;
                case "buNone":
                    bullet = new Bullet("none");
                    c.Skip();
                    break;
                case "buChar":
                    bullet = new Bullet("char", Char: c.AttrAny("char") ?? "•");
                    c.Skip();
                    break;
                case "buAutoNum":
                    bullet = new Bullet("auto", AutoType: c.AttrAny("type"), StartAt: c.IntAttr("startAt") ?? 1);
                    c.Skip();
                    break;
                case "buClr":
                    buColor = ReadColorIn(c);
                    break;
                case "buSzPct":
                    buSize = Math.Clamp((c.FloatAttr("val") ?? 100000f) / 100000f, 0.25f, 4f);
                    c.Skip();
                    break;
                case "buFont":
                    buFont = c.AttrAny("typeface");
                    c.Skip();
                    break;
                case "defRPr":
                    p = p with { DefRun = ReadRPr(c) };
                    break;
            }
        });
        if (bullet is not null)
        {
            p = p with { Bullet = bullet with { Color = buColor, SizePct = buSize, Font = buFont } };
        }
        else if (buColor is not null || buSize is not null || buFont is not null)
        {
            p = p with { Bullet = new Bullet("partial", Color: buColor, SizePct: buSize, Font: buFont) };
        }
        return p;
    }

    private RProps ReadRPr(MiniXml x)
    {
        var r = new RProps(
            Size: x.FloatAttr("sz") is float sz ? Math.Clamp(sz / 100f, 0.5f, 4000f) : null,
            Bold: x.AttrAny("b") is string b ? b is "1" or "true" : null,
            Italic: x.AttrAny("i") is string i ? i is "1" or "true" : null,
            Underline: x.AttrAny("u") is string u ? u != "none" : null,
            Strike: x.AttrAny("strike") is string s ? s != "noStrike" : null,
            Baseline: x.FloatAttr("baseline") / 100000f,
            Caps: x.AttrAny("cap") is string cap ? cap == "all" : null);
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "solidFill":
                    if (ReadColorIn(c) is ColorSpec col)
                    {
                        r = r with { Color = col };
                    }
                    break;
                case "latin":
                    r = r with { Font = c.AttrAny("typeface") };
                    c.Skip();
                    break;
                case "gradFill":
                    // Text with a gradient: its first colour.
                    if (ReadFill(c) is FillSpec.Gradient g)
                    {
                        r = r with { Color = g.Stops[0].Color };
                    }
                    break;
            }
        });
        return r;
    }

    private ParaSpec ReadPara(MiniXml x)
    {
        var props = new PProps();
        var level = 0;
        var items = new List<TextItem>();
        RProps? end = null;
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "pPr":
                    level = Math.Clamp(c.IntAttr("lvl") ?? 0, 0, 8);
                    props = ReadPPr(c);
                    break;
                case "r":
                case "fld":
                    var rp = new RProps();
                    var text = "";
                    c.Children(rc =>
                    {
                        if (rc.Name == "rPr")
                        {
                            rp = ReadRPr(rc);
                        }
                        else if (rc.Name == "t")
                        {
                            text = rc.ReadText();
                        }
                    });
                    items.Add(new TextItem.Run(text, rp));
                    break;
                case "br":
                    var brp = new RProps();
                    c.Children(rc =>
                    {
                        if (rc.Name == "rPr")
                        {
                            brp = ReadRPr(rc);
                        }
                    });
                    items.Add(new TextItem.Break(brp));
                    break;
                case "endParaRPr":
                    end = ReadRPr(c);
                    break;
            }
        });
        return new ParaSpec(level, props, items, end);
    }
}
