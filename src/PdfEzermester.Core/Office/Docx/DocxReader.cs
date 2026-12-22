// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfEzermester.Core.Office.Docx;

/// <summary>Reads a .docx file into blocks of paragraphs and tables.</summary>
public sealed class DocxReader
{
    /// <summary>Markup compatibility branches understood: drawings with shapes and groups.</summary>
    private static readonly HashSet<string> Supported = ["wps", "wpg", "wp14", "w14", "w15", "wpc"];

    private static readonly Dictionary<string, int> HighlightColors = new Dictionary<string, int>
    {
        ["yellow"] = 0xFFFF00, ["green"] = 0x00FF00, ["cyan"] = 0x00FFFF, ["magenta"] = 0xFF00FF, ["blue"] = 0x0000FF,
        ["red"] = 0xFF0000, ["darkBlue"] = 0x000080, ["darkCyan"] = 0x008080, ["darkGreen"] = 0x008000,
        ["darkMagenta"] = 0x800080, ["darkRed"] = 0x800000, ["darkYellow"] = 0x808000, ["darkGray"] = 0x808080,
        ["lightGray"] = 0xC0C0C0, ["black"] = 0x000000, ["white"] = 0xFFFFFF,
    }.ToDictionary(kv => kv.Key, kv => Colors.Opaque(kv.Value));

    /// <summary>Symbol and Wingdings characters used as bullets and marks.</summary>
    private static readonly Dictionary<int, string> Symbols = new()
    {
        [0xB7] = "•", [0xA7] = "▪", [0x6E] = "■", [0x6C] = "●", [0x71] = "❑", [0x76] = "❖", [0xD8] = "➢", [0xFC] = "✓",
        [0xFB] = "✗", [0xA8] = "□", [0x6F] = "□", [0x77] = "◆", [0x75] = "◆", [0xE0] = "→", [0xE8] = "➔", [0x9F] = "•",
        [0x2D] = "–", [0x6D] = "❍", [0xF0] = "⇨", [0x4A] = "☺",
    };

    private readonly OoxmlPackage _pkg;
    private readonly string _docPath;
    private readonly ThemeInfo _theme;

    /// <summary>The part whose relationships resolve pictures (the document, a header or a footer).</summary>
    private string _part;

    // Complex field state: PAGE and NUMPAGES are filled in when drawing.
    private int _fieldDepth;
    private readonly StringBuilder _fieldInstr = new();
    private bool _skipFieldResult;
    private bool _inInstr;

    /// <summary>Text boxes found inside a paragraph: their contents follow the paragraph.</summary>
    private readonly List<Block> _pendingBlocks = [];

    public DocxReader(OoxmlPackage pkg)
    {
        _pkg = pkg;
        _docPath = pkg.MainPart() ?? "word/document.xml";
        _theme = ThemeInfo.Read(pkg, pkg.RelOfKind(_docPath, "theme")?.Target);
        _part = _docPath;
    }

    public DocxDocument Read(CancellationToken ct = default)
    {
        var stylesPath = _pkg.RelOfKind(_docPath, "styles")?.Target;
        var styles = stylesPath is not null ? ReadStyles(stylesPath) : DefaultStyles();
        var numberingPath = _pkg.RelOfKind(_docPath, "numbering")?.Target;
        var numbering = numberingPath is not null ? ReadNumbering(numberingPath) : Numbering.Empty;
        var defaultTab = 36f;
        if (_pkg.RelOfKind(_docPath, "settings")?.Target is string settings)
        {
            _pkg.Xml(settings, x =>
            {
                while (x.Next() != MiniXml.XmlEvent.Eof)
                {
                    if (x.Event == MiniXml.XmlEvent.Start && x.Name == "defaultTabStop" && x.FloatAttr("val") is float v)
                    {
                        defaultTab = Math.Clamp(v / 20f, 6f, 144f);
                    }
                }
            });
        }
        var final = new Section();
        var blocks = _pkg.Xml(_docPath, x =>
        {
            var output = new List<Block>();
            while (x.Next() != MiniXml.XmlEvent.Eof)
            {
                if (x.Event == MiniXml.XmlEvent.Start && x.Name == "body")
                {
                    x.Children(c =>
                    {
                        ct.ThrowIfCancellationRequested();
                        if (c.Name == "sectPr")
                        {
                            final = ReadSection(c);
                        }
                        else
                        {
                            ReadBlock(c, output);
                        }
                    });
                }
            }
            return output;
        }) ?? throw new OfficeException("no document part");
        return new DocxDocument(blocks, final, styles, numbering, defaultTab);
    }

    private static DocStyles DefaultStyles() => new(new RunProps(Size: 11f, Font: "Calibri"), new ParaProps(), new Dictionary<string, StyleDef>(), null, null);

    // ------------------------------------------------------------------------------------------ Blocks

    private void ReadBlock(MiniXml x, List<Block> output)
    {
        switch (x.Name)
        {
            case "p":
                var (para, section) = ReadParagraph(x);
                output.Add(para);
                if (_pendingBlocks.Count > 0)
                {
                    output.AddRange(_pendingBlocks);
                    _pendingBlocks.Clear();
                }
                if (section is not null)
                {
                    output.Add(new SectionBreak(section));
                }
                break;
            case "tbl":
                output.Add(ReadTable(x));
                break;
            case "sdt":
                x.Children(c =>
                {
                    if (c.Name == "sdtContent")
                    {
                        c.Children(b => ReadBlock(b, output));
                    }
                });
                break;
            case "customXml":
            case "ins":
            case "smartTag":
                x.Children(b => ReadBlock(b, output));
                break;
            case "AlternateContent":
                x.AlternateContent(Supported, b => ReadBlock(b, output));
                break;
            default:
                x.Skip();
                break;
        }
    }

    private List<Block> ReadBlocks(MiniXml x)
    {
        var output = new List<Block>();
        x.Children(c => ReadBlock(c, output));
        return output;
    }

    private (Para Para, Section? Section) ReadParagraph(MiniXml x)
    {
        var props = new ParaProps();
        RunProps? mark = null;
        Section? section = null;
        var inlines = new List<Inline>();
        x.Children(c =>
        {
            if (c.Name == "pPr")
            {
                c.Children(pc =>
                {
                    switch (pc.Name)
                    {
                        case "sectPr":
                            section = ReadSection(pc);
                            break;
                        case "rPr":
                            mark = ReadRunProps(pc);
                            break;
                        default:
                            props = props.Merge(ParaProp(pc));
                            break;
                    }
                });
            }
            else
            {
                ReadInline(c, inlines);
            }
        });
        return (new Para(props, mark, inlines), section);
    }

    /// <summary>Runs and the elements that contain runs.</summary>
    private void ReadInline(MiniXml x, List<Inline> output)
    {
        switch (x.Name)
        {
            case "r":
                ReadRun(x, output);
                break;
            case "hyperlink":
            case "smartTag":
            case "ins":
            case "customXml":
            case "dir":
            case "bdo":
                x.Children(c => ReadInline(c, output));
                break;
            case "sdt":
                x.Children(c =>
                {
                    if (c.Name == "sdtContent")
                    {
                        c.Children(r => ReadInline(r, output));
                    }
                });
                break;
            case "fldSimple":
                var code = FieldCode(x.AttrAny("instr") ?? "");
                if (code is not null)
                {
                    output.Add(new Inline.Field(code, new RunProps()));
                    x.Skip();
                }
                else
                {
                    x.Children(c => ReadInline(c, output));
                }
                break;
            case "AlternateContent":
                x.AlternateContent(Supported, c => ReadInline(c, output));
                break;
            default:
                x.Skip(); // del, moveFrom, oMath (equations), bookmarks, comments
                break;
        }
    }

    private static string? FieldCode(string instr)
    {
        var trimmed = instr.Trim();
        var space = trimmed.IndexOf(' ');
        var word = (space < 0 ? trimmed : trimmed[..space]).ToUpperInvariant();
        return word switch
        {
            "PAGE" => "PAGE",
            "NUMPAGES" or "SECTIONPAGES" => "NUMPAGES",
            _ => null,
        };
    }

    private void ReadRun(MiniXml x, List<Inline> output)
    {
        var props = new RunProps();
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "rPr":
                    props = ReadRunProps(c);
                    return;
                case "fldChar":
                    switch (c.AttrAny("fldCharType"))
                    {
                        case "begin":
                            _fieldDepth++;
                            if (_fieldDepth == 1)
                            {
                                _fieldInstr.Clear();
                                _inInstr = true;
                            }
                            break;
                        case "separate":
                            if (_fieldDepth == 1)
                            {
                                _inInstr = false;
                                var code = FieldCode(_fieldInstr.ToString());
                                if (code is not null)
                                {
                                    output.Add(new Inline.Field(code, props));
                                    _skipFieldResult = true;
                                }
                            }
                            break;
                        case "end":
                            if (_fieldDepth == 1)
                            {
                                if (_inInstr && FieldCode(_fieldInstr.ToString()) is string code2)
                                {
                                    // A field without a stored result.
                                    output.Add(new Inline.Field(code2, props));
                                }
                                _inInstr = false;
                                _skipFieldResult = false;
                            }
                            _fieldDepth = Math.Max(0, _fieldDepth - 1);
                            break;
                    }
                    c.Skip();
                    return;
                case "instrText":
                    var t = c.ReadText();
                    if (_fieldDepth == 1 && _inInstr)
                    {
                        _fieldInstr.Append(t);
                    }
                    return;
            }
            if (_inInstr || _skipFieldResult)
            {
                c.Skip();
                return;
            }
            switch (c.Name)
            {
                case "t":
                    output.Add(new Inline.Text(c.ReadText(), props));
                    break;
                case "tab":
                case "ptab":
                    output.Add(new Inline.Tab(props));
                    break;
                case "br":
                    output.Add(new Inline.Break(c.AttrAny("type") ?? "textWrapping", props));
                    break;
                case "cr":
                    output.Add(new Inline.Break("textWrapping", props));
                    break;
                case "noBreakHyphen":
                    output.Add(new Inline.Text("‑", props));
                    break;
                case "sym":
                    output.Add(new Inline.Text(Symbol(c.AttrAny("char"), c.AttrAny("font")), props));
                    break;
                case "drawing":
                    ReadDrawing(c, output);
                    break;
                case "pict":
                    ReadVml(c, output);
                    break;
                case "AlternateContent":
                    c.AlternateContent(Supported, ac =>
                    {
                        switch (ac.Name)
                        {
                            case "drawing":
                                ReadDrawing(ac, output);
                                break;
                            case "pict":
                                ReadVml(ac, output);
                                break;
                            default:
                                ac.Skip();
                                break;
                        }
                    });
                    break;
                case "footnoteReference":
                case "endnoteReference":
                    output.Add(new Inline.Text((c.IntAttr("id") ?? 0).ToString(CultureInfo.InvariantCulture), props with { VertAlign = "superscript" }));
                    c.Skip();
                    break;
                default:
                    c.Skip();
                    break;
            }
        });
    }

    private void ReadDrawing(MiniXml x, List<Inline> output)
    {
        x.Children(d =>
        {
            if (d.Name != "inline" && d.Name != "anchor")
            {
                return;
            }
            var anchored = d.Name == "anchor";
            var behind = d.BoolAttr("behindDoc", false);
            float cx = 0, cy = 0, px = 0, py = 0;
            var hRel = "column";
            string? hAlign = null;
            var vRel = "paragraph";
            string? vAlign = null;
            string? blip = null;
            // Walk everything inside: positions, size, the picture and text boxes.
            var depth = d.Depth;
            while (true)
            {
                var e = d.Next();
                if (e == MiniXml.XmlEvent.Eof || (e == MiniXml.XmlEvent.End && d.Depth < depth))
                {
                    break;
                }
                if (e != MiniXml.XmlEvent.Start)
                {
                    continue;
                }
                switch (d.Name)
                {
                    case "extent":
                        cx = (d.FloatAttr("cx") ?? 0f) / 12700f;
                        cy = (d.FloatAttr("cy") ?? 0f) / 12700f;
                        break;
                    case "positionH":
                        hRel = d.AttrAny("relativeFrom") ?? "column";
                        d.Children(p =>
                        {
                            if (p.Name == "posOffset")
                            {
                                px = (float)(MiniXmlExtensions.ParseDouble(p.ReadText()) ?? 0) / 12700f;
                            }
                            else if (p.Name == "align")
                            {
                                hAlign = p.ReadText().Trim();
                            }
                        });
                        break;
                    case "positionV":
                        vRel = d.AttrAny("relativeFrom") ?? "paragraph";
                        d.Children(p =>
                        {
                            if (p.Name == "posOffset")
                            {
                                py = (float)(MiniXmlExtensions.ParseDouble(p.ReadText()) ?? 0) / 12700f;
                            }
                            else if (p.Name == "align")
                            {
                                vAlign = p.ReadText().Trim();
                            }
                        });
                        break;
                    case "blip":
                        blip ??= d.RelAttr("embed");
                        break;
                    case "txbxContent":
                        _pendingBlocks.AddRange(ReadBlocks(d));
                        break;
                }
            }
            var target = _pkg.Rel(_part, blip)?.Target;
            if (target is not null && cx > 0 && cy > 0)
            {
                output.Add(new Inline.Picture(target, cx, cy, anchored ? new Anchor(hRel, hAlign, px, vRel, vAlign, py, behind) : null));
            }
        });
    }

    /// <summary>Old style (VML) pictures and text boxes.</summary>
    private void ReadVml(MiniXml x, List<Inline> output)
    {
        float w = 0, h = 0;
        string? id = null;
        var depth = x.Depth;
        while (true)
        {
            var e = x.Next();
            if (e == MiniXml.XmlEvent.Eof || (e == MiniXml.XmlEvent.End && x.Depth < depth))
            {
                break;
            }
            if (e != MiniXml.XmlEvent.Start)
            {
                continue;
            }
            switch (x.Name)
            {
                case "shape":
                case "rect":
                    var style = x.AttrAny("style") ?? "";
                    if (CssLength(style, "width") is float cw)
                    {
                        w = cw;
                    }
                    if (CssLength(style, "height") is float ch)
                    {
                        h = ch;
                    }
                    break;
                case "imagedata":
                    id ??= x.RelAttr("id");
                    break;
                case "txbxContent":
                    _pendingBlocks.AddRange(ReadBlocks(x));
                    break;
            }
        }
        var target = _pkg.Rel(_part, id)?.Target;
        if (target is not null && w > 0 && h > 0)
        {
            output.Add(new Inline.Picture(target, w, h));
        }
    }

    private static float? CssLength(string style, string key)
    {
        var m = Regex.Match(style, @"(?:^|;)\s*" + key + @"\s*:\s*([0-9.]+)\s*(pt|in|cm|mm|px)?", RegexOptions.IgnoreCase);
        if (!m.Success || MiniXmlExtensions.ParseDouble(m.Groups[1].Value) is not double v)
        {
            return null;
        }
        var f = (float)v;
        return m.Groups[2].Value.ToLowerInvariant() switch
        {
            "in" => f * 72,
            "cm" => f * 72 / 2.54f,
            "mm" => f * 72 / 25.4f,
            "px" => f * 0.75f,
            _ => f,
        };
    }

    private static string Symbol(string? hex, string? font) =>
        SymbolText(int.TryParse(hex, NumberStyles.HexNumber, null, out var code) ? code : 0xB7, font);

    /// <summary>A character of the Symbol or Wingdings fonts (or a private-use code) as a common Unicode mark.</summary>
    public static string SymbolText(int code, string? font)
    {
        var c = code >= 0xF000 ? code - 0xF000 : code;
        var f = (font ?? "").ToLowerInvariant();
        var symbolFont = f.Contains("symbol") || f.Contains("wingdings");
        if (symbolFont || code is >= 0xF000 and <= 0xF0FF)
        {
            if (Symbols.TryGetValue(c, out var s))
            {
                return s;
            }
            return c is >= 0x20 and <= 0x7E && !symbolFont ? ((char)c).ToString() : "•";
        }
        return code is > 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF) ? char.ConvertFromUtf32(code) : "•";
    }

    // ------------------------------------------------------------------------------------------ Tables

    private Table ReadTable(MiniXml x)
    {
        var grid = new List<float>();
        var rows = new List<TableRow>();
        string? styleId = null;
        Borders? borders = null;
        float? width = null;
        float? widthPct = null;
        string? align = null;
        var indent = 0f;
        float[]? margins = null;
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "tblPr":
                    c.Children(p =>
                    {
                        switch (p.Name)
                        {
                            case "tblStyle":
                                styleId = p.AttrAny("val");
                                break;
                            case "tblW":
                                var raw = p.AttrAny("w");
                                var w = p.FloatAttr("w") ?? 0f;
                                switch (p.AttrAny("type"))
                                {
                                    case "pct":
                                        widthPct = raw?.EndsWith('%') == true
                                            ? (float?)(MiniXmlExtensions.ParseDouble(raw.TrimEnd('%')) / 100.0)
                                            : w / 5000f;
                                        break;
                                    case "dxa":
                                    case null:
                                        if (w > 0)
                                        {
                                            width = w / 20f;
                                        }
                                        break;
                                }
                                break;
                            case "jc":
                                align = p.AttrAny("val");
                                break;
                            case "tblInd":
                                indent = (p.FloatAttr("w") ?? 0f) / 20f;
                                break;
                            case "tblBorders":
                                borders = ReadBorders(p);
                                break;
                            case "tblCellMar":
                                margins = ReadMargins(p);
                                break;
                        }
                    });
                    break;
                case "tblGrid":
                    c.Children(g =>
                    {
                        if (g.Name == "gridCol")
                        {
                            grid.Add((g.FloatAttr("w") ?? 0f) / 20f);
                        }
                    });
                    break;
                case "tr":
                    rows.Add(ReadRow(c));
                    break;
                case "sdt":
                    c.Children(s =>
                    {
                        if (s.Name == "sdtContent")
                        {
                            s.Children(r =>
                            {
                                if (r.Name == "tr")
                                {
                                    rows.Add(ReadRow(r));
                                }
                            });
                        }
                    });
                    break;
            }
        });
        return new Table(grid, rows, styleId, borders, width, widthPct, align, indent, margins);
    }

    private TableRow ReadRow(MiniXml x)
    {
        var cells = new List<TableCell>();
        float? height = null;
        var exact = false;
        var header = false;
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "trPr":
                    c.Children(p =>
                    {
                        if (p.Name == "trHeight")
                        {
                            height = (p.FloatAttr("val") ?? 0f) / 20f;
                            exact = p.AttrAny("hRule") == "exact";
                        }
                        else if (p.Name == "tblHeader")
                        {
                            header = p.BoolAttr("val", true);
                        }
                    });
                    break;
                case "tc":
                    cells.Add(ReadCell(c));
                    break;
                case "sdt":
                    c.Children(s =>
                    {
                        if (s.Name == "sdtContent")
                        {
                            s.Children(tc =>
                            {
                                if (tc.Name == "tc")
                                {
                                    cells.Add(ReadCell(tc));
                                }
                            });
                        }
                    });
                    break;
            }
        });
        return new TableRow(cells, height, exact, header);
    }

    private TableCell ReadCell(MiniXml x)
    {
        var span = 1;
        string? vMerge = null;
        int? shading = null;
        Borders? borders = null;
        string? vAlign = null;
        float[]? margins = null;
        var blocks = new List<Block>();
        x.Children(c =>
        {
            if (c.Name == "tcPr")
            {
                c.Children(p =>
                {
                    switch (p.Name)
                    {
                        case "gridSpan":
                            span = Math.Max(1, p.IntAttr("val") ?? 1);
                            break;
                        case "vMerge":
                            vMerge = p.AttrAny("val") ?? "continue";
                            break;
                        case "shd":
                            shading = Fill(p.AttrAny("fill"));
                            break;
                        case "tcBorders":
                            borders = ReadBorders(p);
                            break;
                        case "vAlign":
                            vAlign = p.AttrAny("val");
                            break;
                        case "tcMar":
                            margins = ReadMargins(p);
                            break;
                    }
                });
            }
            else
            {
                ReadBlock(c, blocks);
            }
        });
        return new TableCell(blocks, Math.Min(span, 64), vMerge, shading, borders, vAlign, margins);
    }

    private static Borders ReadBorders(MiniXml x)
    {
        var b = new Borders();
        x.Children(c =>
        {
            var line = new BorderLine(Math.Clamp((c.FloatAttr("sz") ?? 4f) / 8f, 0.25f, 6f), Color(c.AttrAny("color")), c.AttrAny("val") ?? "single");
            b = c.Name switch
            {
                "top" => b with { Top = line },
                "left" or "start" => b with { Left = line },
                "bottom" => b with { Bottom = line },
                "right" or "end" => b with { Right = line },
                "insideH" => b with { InsideH = line },
                "insideV" => b with { InsideV = line },
                _ => b,
            };
        });
        return b;
    }

    /// <summary>top, left, bottom, right in points.</summary>
    private static float[] ReadMargins(MiniXml x)
    {
        var m = new[] { 0f, 5.4f, 0f, 5.4f };
        x.Children(c =>
        {
            var v = (c.FloatAttr("w") ?? 0f) / 20f;
            switch (c.Name)
            {
                case "top":
                    m[0] = v;
                    break;
                case "left":
                case "start":
                    m[1] = v;
                    break;
                case "bottom":
                    m[2] = v;
                    break;
                case "right":
                case "end":
                    m[3] = v;
                    break;
            }
        });
        return m;
    }

    // ------------------------------------------------------------------------------------------ Properties

    private RunProps ReadRunProps(MiniXml x)
    {
        var r = new RunProps();
        x.Children(c =>
        {
            r = c.Name switch
            {
                "b" => r with { Bold = c.BoolAttr("val", true) },
                "i" => r with { Italic = c.BoolAttr("val", true) },
                "u" => r with { Underline = (c.AttrAny("val") ?? "single") != "none" },
                "strike" or "dstrike" => r with { Strike = c.BoolAttr("val", true) },
                "sz" => c.FloatAttr("val") is float sz ? r with { Size = sz / 2f } : r,
                "color" => r with { Color = Color(c.AttrAny("val")) },
                "rFonts" => r with { Font = FontOf(c) ?? r.Font },
                "highlight" => r with { Highlight = c.AttrAny("val") is string hv && HighlightColors.TryGetValue(hv, out var hc) ? hc : null },
                "shd" => Fill(c.AttrAny("fill")) is int f ? r with { Highlight = f } : r,
                "vertAlign" => r with { VertAlign = c.AttrAny("val") },
                "caps" => r with { Caps = c.BoolAttr("val", true) },
                "vanish" => r with { Hidden = c.BoolAttr("val", true) },
                "rStyle" => r with { Style = c.AttrAny("val") },
                _ => r,
            };
        });
        return r;
    }

    private string? FontOf(MiniXml x)
    {
        if (x.AttrAny("ascii") is string a)
        {
            return a;
        }
        if (x.AttrAny("hAnsi") is string h)
        {
            return h;
        }
        var themeRef = x.AttrAny("asciiTheme") ?? x.AttrAny("hAnsiTheme");
        if (themeRef is null)
        {
            return null;
        }
        return themeRef.StartsWith("major", StringComparison.Ordinal) ? _theme.MajorFont : _theme.MinorFont;
    }

    /// <summary>One child element of pPr.</summary>
    private static ParaProps? ParaProp(MiniXml x)
    {
        switch (x.Name)
        {
            case "pStyle":
                return new ParaProps(StyleId: x.AttrAny("val"));
            case "jc":
                return new ParaProps(Align: x.AttrAny("val"));
            case "ind":
            {
                var left = (x.FloatAttr("left") ?? x.FloatAttr("start")) / 20f;
                var right = (x.FloatAttr("right") ?? x.FloatAttr("end")) / 20f;
                var first = x.FloatAttr("firstLine") / 20f;
                var hanging = x.FloatAttr("hanging") / 20f;
                x.Skip();
                return new ParaProps(IndLeft: left, IndRight: right, IndFirst: hanging is float hg ? -hg : first);
            }
            case "spacing":
            {
                var rule = x.AttrAny("lineRule") ?? "auto";
                var lineRaw = x.FloatAttr("line");
                float? line = lineRaw is float lr ? (rule == "auto" ? lr / 240f : lr / 20f) : null;
                var before = x.BoolAttr("beforeAutospacing", false) ? 14f : x.FloatAttr("before") / 20f;
                var after = x.BoolAttr("afterAutospacing", false) ? 14f : x.FloatAttr("after") / 20f;
                x.Skip();
                return new ParaProps(SpaceBefore: before, SpaceAfter: after, Line: line, LineRule: line is not null ? rule : null);
            }
            case "numPr":
            {
                int? numId = null;
                int? ilvl = null;
                x.Children(n =>
                {
                    if (n.Name == "numId")
                    {
                        numId = n.IntAttr("val");
                    }
                    else if (n.Name == "ilvl")
                    {
                        ilvl = n.IntAttr("val");
                    }
                });
                return new ParaProps(NumId: numId, Ilvl: ilvl);
            }
            case "pageBreakBefore":
            {
                var p = new ParaProps(PageBreakBefore: x.BoolAttr("val", true));
                x.Skip();
                return p;
            }
            case "keepNext":
            {
                var p = new ParaProps(KeepNext: x.BoolAttr("val", true));
                x.Skip();
                return p;
            }
            case "contextualSpacing":
            {
                var p = new ParaProps(ContextualSpacing: x.BoolAttr("val", true));
                x.Skip();
                return p;
            }
            case "shd":
            {
                var p = new ParaProps(Shading: Fill(x.AttrAny("fill")));
                x.Skip();
                return p;
            }
            case "pBdr":
                return new ParaProps(Borders: ReadBorders(x));
            default:
                return null;
        }
    }

    private static int? Color(string? v) => v is null or "auto" ? null : Colors.Hex(v);

    private static int? Fill(string? v) => v is null or "auto" ? null : Colors.Hex(v);

    private DocStyles ReadStyles(string path) => _pkg.Xml(path, x =>
    {
        var defRun = new RunProps(Size: 10f, Font: _theme.MinorFont ?? "Calibri");
        var defPara = new ParaProps();
        var styles = new Dictionary<string, StyleDef>();
        string? defaultPara = null;
        string? defaultTable = null;
        while (x.Next() != MiniXml.XmlEvent.Eof)
        {
            if (x.Event != MiniXml.XmlEvent.Start)
            {
                continue;
            }
            switch (x.Name)
            {
                case "rPrDefault":
                    x.Children(c =>
                    {
                        if (c.Name == "rPr")
                        {
                            defRun = defRun.Merge(ReadRunProps(c));
                        }
                    });
                    break;
                case "pPrDefault":
                    x.Children(c =>
                    {
                        if (c.Name == "pPr")
                        {
                            c.Children(pc => defPara = defPara.Merge(ParaProp(pc)));
                        }
                    });
                    break;
                case "style":
                {
                    var id = x.AttrAny("styleId");
                    if (id is null)
                    {
                        x.Skip();
                        continue;
                    }
                    var type = x.AttrAny("type") ?? "paragraph";
                    var isDefault = x.BoolAttr("default", false);
                    string? basedOn = null;
                    ParaProps? pp = null;
                    RunProps? rp = null;
                    Borders? tb = null;
                    float[]? tm = null;
                    x.Children(c =>
                    {
                        switch (c.Name)
                        {
                            case "basedOn":
                                basedOn = c.AttrAny("val");
                                break;
                            case "pPr":
                                var p = new ParaProps();
                                c.Children(pc => p = p.Merge(ParaProp(pc)));
                                pp = p;
                                break;
                            case "rPr":
                                rp = ReadRunProps(c);
                                break;
                            case "tblPr":
                                c.Children(t =>
                                {
                                    if (t.Name == "tblBorders")
                                    {
                                        tb = ReadBorders(t);
                                    }
                                    else if (t.Name == "tblCellMar")
                                    {
                                        tm = ReadMargins(t);
                                    }
                                });
                                break;
                        }
                    });
                    styles[id] = new StyleDef(id, type, basedOn, pp, rp, tb, tm);
                    if (isDefault && type == "paragraph")
                    {
                        defaultPara = id;
                    }
                    if (isDefault && type == "table")
                    {
                        defaultTable = id;
                    }
                    break;
                }
                case "latentStyles":
                    x.Skip();
                    break;
            }
        }
        return new DocStyles(defRun, defPara, styles, defaultPara, defaultTable);
    }) ?? DefaultStyles();

    private Numbering ReadNumbering(string path) => _pkg.Xml(path, x =>
    {
        var abstracts = new Dictionary<int, IReadOnlyDictionary<int, NumLevel>>();
        var nums = new Dictionary<int, (int, IReadOnlyDictionary<int, int>)>();
        while (x.Next() != MiniXml.XmlEvent.Eof)
        {
            if (x.Event != MiniXml.XmlEvent.Start)
            {
                continue;
            }
            switch (x.Name)
            {
                case "abstractNum":
                {
                    if (x.IntAttr("abstractNumId") is not int id)
                    {
                        continue;
                    }
                    var levels = new Dictionary<int, NumLevel>();
                    x.Children(l =>
                    {
                        if (l.Name != "lvl")
                        {
                            return;
                        }
                        var ilvl = l.IntAttr("ilvl") ?? 0;
                        var fmt = "decimal";
                        var text = "%" + (ilvl + 1) + ".";
                        var start = 1;
                        float? left = null;
                        float? first = null;
                        string? font = null;
                        RunProps? rp = null;
                        l.Children(c =>
                        {
                            switch (c.Name)
                            {
                                case "start":
                                    start = c.IntAttr("val") ?? 1;
                                    break;
                                case "numFmt":
                                    fmt = c.AttrAny("val") ?? "decimal";
                                    break;
                                case "lvlText":
                                    text = c.AttrAny("val") ?? "";
                                    break;
                                case "pPr":
                                    c.Children(pc =>
                                    {
                                        if (pc.Name == "ind")
                                        {
                                            left = (pc.FloatAttr("left") ?? pc.FloatAttr("start")) / 20f;
                                            first = pc.FloatAttr("hanging") is float hg ? -hg / 20f : pc.FloatAttr("firstLine") / 20f;
                                        }
                                    });
                                    break;
                                case "rPr":
                                    var r = ReadRunProps(c);
                                    rp = r;
                                    font = r.Font;
                                    break;
                            }
                        });
                        levels[ilvl] = new NumLevel(fmt, text, start, left, first, font, rp);
                    });
                    abstracts[id] = levels;
                    break;
                }
                case "num":
                {
                    if (x.IntAttr("numId") is not int id)
                    {
                        continue;
                    }
                    var abs = -1;
                    var overrides = new Dictionary<int, int>();
                    x.Children(c =>
                    {
                        if (c.Name == "abstractNumId")
                        {
                            abs = c.IntAttr("val") ?? -1;
                        }
                        else if (c.Name == "lvlOverride")
                        {
                            var lvl = c.IntAttr("ilvl") ?? 0;
                            c.Children(o =>
                            {
                                if (o.Name == "startOverride" && o.IntAttr("val") is int sv)
                                {
                                    overrides[lvl] = sv;
                                }
                            });
                        }
                    });
                    nums[id] = (abs, overrides);
                    break;
                }
            }
        }
        return new Numbering(nums, abstracts);
    }) ?? Numbering.Empty;

    private Section ReadSection(MiniXml x)
    {
        var s = new Section();
        var headerRefs = new Dictionary<string, string>();
        var footerRefs = new Dictionary<string, string>();
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "pgSz":
                    var w = (c.FloatAttr("w") ?? 11906f) / 20f;
                    var h = (c.FloatAttr("h") ?? 16838f) / 20f;
                    s = s with { PageW = Math.Clamp(w, 72f, 2000f), PageH = Math.Clamp(h, 72f, 2000f) };
                    break;
                case "pgMar":
                    s = s with
                    {
                        Top = Math.Abs(c.FloatAttr("top") ?? 1440f) / 20f,
                        Right = (c.FloatAttr("right") ?? 1440f) / 20f,
                        Bottom = Math.Abs(c.FloatAttr("bottom") ?? 1440f) / 20f,
                        Left = (c.FloatAttr("left") ?? 1440f) / 20f,
                        HeaderDist = (c.FloatAttr("header") ?? 708f) / 20f,
                        FooterDist = (c.FloatAttr("footer") ?? 708f) / 20f,
                    };
                    break;
                case "headerReference":
                    if (c.RelAttr("id") is string hid)
                    {
                        headerRefs[c.AttrAny("type") ?? "default"] = hid;
                    }
                    break;
                case "footerReference":
                    if (c.RelAttr("id") is string fid)
                    {
                        footerRefs[c.AttrAny("type") ?? "default"] = fid;
                    }
                    break;
                case "titlePg":
                    s = s with { TitlePage = c.BoolAttr("val", true) };
                    break;
                case "type":
                    s = s with { Type = c.AttrAny("val") ?? "nextPage" };
                    break;
            }
        });
        return s with { Headers = ReadParts(headerRefs), Footers = ReadParts(footerRefs) };
    }

    private Dictionary<string, IReadOnlyList<Block>> ReadParts(Dictionary<string, string> refs)
    {
        var output = new Dictionary<string, IReadOnlyList<Block>>();
        foreach (var (type, id) in refs)
        {
            var target = _pkg.Rel(_docPath, id)?.Target;
            if (target is null)
            {
                continue;
            }
            var saved = _part;
            _part = target;
            try
            {
                _pkg.Xml(target, x =>
                {
                    while (x.Next() != MiniXml.XmlEvent.Eof)
                    {
                        if (x.Event == MiniXml.XmlEvent.Start && x.Name is "hdr" or "ftr")
                        {
                            output[type] = ReadBlocks(x);
                        }
                    }
                });
            }
            finally
            {
                _part = saved;
            }
        }
        return output;
    }
}
