// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace PdfEzermester.Core.Office.Xlsx;

public sealed record XFont(float Size = 11f, bool Bold = false, bool Italic = false, bool Underline = false, bool Strike = false, int? Color = null, string Name = "Calibri");

public sealed record XBorderSide(string? Style, int? Color)
{
    public bool Visible => Style is not null and not "none";
}

public sealed record XBorder(XBorderSide? Left, XBorderSide? Right, XBorderSide? Top, XBorderSide? Bottom);

public sealed record Xf(
    int NumFmtId = 0,
    int FontId = 0,
    int FillId = 0,
    int BorderId = 0,
    string? HAlign = null,
    string? VAlign = null,
    bool Wrap = false,
    int Indent = 0,
    int Rotation = 0,
    bool Shrink = false);

public sealed class XStyles(IReadOnlyDictionary<int, string> numFmts, IReadOnlyList<XFont> fonts, IReadOnlyList<int?> fills, IReadOnlyList<XBorder> borders, IReadOnlyList<Xf> xfs)
{
    public static readonly XStyles Empty = new(new Dictionary<int, string>(), [new XFont()], [null, null], [], [new Xf()]);

    public IReadOnlyDictionary<int, string> NumFmts { get; } = numFmts;

    public IReadOnlyList<XFont> Fonts { get; } = fonts;

    public IReadOnlyList<int?> Fills { get; } = fills;

    public IReadOnlyList<XBorder> Borders { get; } = borders;

    public IReadOnlyList<Xf> Xfs { get; } = xfs;

    public Xf XfAt(int i) => i >= 0 && i < Xfs.Count ? Xfs[i] : Xfs.Count > 0 ? Xfs[0] : new Xf();

    public XFont Font(Xf xf) => xf.FontId >= 0 && xf.FontId < Fonts.Count ? Fonts[xf.FontId] : Fonts.Count > 0 ? Fonts[0] : new XFont();

    public int? Fill(Xf xf) => xf.FillId >= 0 && xf.FillId < Fills.Count ? Fills[xf.FillId] : null;

    public XBorder? Border(Xf xf) => xf.BorderId >= 0 && xf.BorderId < Borders.Count ? Borders[xf.BorderId] : null;
}

/// <summary>A cell: type as in the file (s, str, inlineStr, b, e, n, d), raw value, style index.</summary>
public sealed record XCellData(string Type, string? Value, int Style);

public sealed class XRow
{
    public SortedDictionary<int, XCellData> Cells { get; } = [];

    public float? Height { get; set; }

    public bool Hidden { get; set; }

    public int? Style { get; set; }
}

public sealed record XCol(int Min, int Max, double? Width, bool Hidden, int? Style);

public sealed record CellRange(int R0, int C0, int R1, int C1)
{
    public bool Contains(int r, int c) => r >= R0 && r <= R1 && c >= C0 && c <= C1;
}

public sealed class XSheetData
{
    public required string Name { get; init; }

    public required SortedDictionary<int, XRow> Rows { get; init; }

    public required IReadOnlyList<XCol> Cols { get; init; }

    public double? DefaultColWidth { get; init; }

    public int BaseColWidth { get; init; }

    public float DefaultRowHeight { get; init; }

    public required IReadOnlyList<CellRange> Merges { get; init; }

    public bool PrintGridlines { get; init; }

    public bool? Landscape { get; init; }

    public bool FitToWidth { get; init; }

    public int? Scale { get; init; }

    /// <summary>Page margins in inches: left, right, top, bottom.</summary>
    public float[]? Margins { get; init; }

    public CellRange? PrintArea { get; set; }
}

public sealed record SheetRef(string Name, string Path, bool Hidden);

public sealed class Workbook(IReadOnlyList<SheetRef> sheets, XStyles styles, IReadOnlyList<string> strings, bool date1904, IReadOnlyDictionary<string, CellRange> printAreas)
{
    public IReadOnlyList<SheetRef> Sheets { get; } = sheets;

    public XStyles Styles { get; } = styles;

    public IReadOnlyList<string> Strings { get; } = strings;

    public bool Date1904 { get; } = date1904;

    public IReadOnlyDictionary<string, CellRange> PrintAreas { get; } = printAreas;
}

/// <summary>Reads the parts of an .xlsx file. Formulas are not calculated: Excel stores their last results.</summary>
public sealed class XlsxReader
{
    private const int MaxRows = 1_048_576;
    private const int MaxCols = 16_384;

    private readonly OoxmlPackage _pkg;
    private readonly string _workbookPath;
    private readonly ThemeInfo _theme;
    private int[] _indexed = Colors.Indexed;

    public XlsxReader(OoxmlPackage pkg)
    {
        _pkg = pkg;
        _workbookPath = pkg.MainPart() ?? "xl/workbook.xml";
        _theme = ThemeInfo.Read(pkg, pkg.RelOfKind(_workbookPath, "theme")?.Target);
    }

    public Workbook Workbook()
    {
        var sheets = new List<SheetRef>();
        var date1904 = false;
        var names = new List<(string Name, int? Local, string Value)>();
        var found = _pkg.Xml(_workbookPath, x =>
        {
            while (x.Next() != MiniXml.XmlEvent.Eof)
            {
                if (x.Event != MiniXml.XmlEvent.Start)
                {
                    continue;
                }
                switch (x.Name)
                {
                    case "workbookPr":
                        date1904 = x.BoolAttr("date1904", false);
                        break;
                    case "sheet":
                        var rel = _pkg.Rel(_workbookPath, x.RelAttr("id"));
                        var state = x.AttrAny("state");
                        if (rel is not null && rel.Kind == "worksheet")
                        {
                            sheets.Add(new SheetRef(x.AttrAny("name") ?? "Sheet" + (sheets.Count + 1), rel.Target, state is "hidden" or "veryHidden"));
                        }
                        break;
                    case "definedName":
                        var name = x.AttrAny("name") ?? "";
                        var local = x.IntAttr("localSheetId");
                        names.Add((name, local, x.ReadText()));
                        break;
                }
            }
        });
        if (!found)
        {
            throw new OfficeException("no workbook");
        }
        var stylesPath = _pkg.RelOfKind(_workbookPath, "styles")?.Target;
        var styles = stylesPath is not null ? ReadStyles(stylesPath) : XStyles.Empty;
        var stringsPath = _pkg.RelOfKind(_workbookPath, "sharedStrings")?.Target;
        var strings = stringsPath is not null ? ReadStrings(stringsPath) : [];
        var printAreas = new Dictionary<string, CellRange>();
        foreach (var (name, local, value) in names)
        {
            if (!name.Equals("_xlnm.Print_Area", StringComparison.OrdinalIgnoreCase) || local is not int li || li < 0 || li >= sheets.Count)
            {
                continue;
            }
            // "'Sheet 1'!$A$1:$F$40" (several areas: the first one).
            var bang = value.LastIndexOf('!');
            var refText = bang >= 0 ? value[(bang + 1)..] : value;
            var comma = refText.IndexOf(',');
            if (comma >= 0)
            {
                refText = refText[..comma];
            }
            if (ParseRange(refText.Replace("$", "")) is CellRange area)
            {
                printAreas[sheets[li].Path] = area;
            }
        }
        return new Workbook(sheets, styles, strings, date1904, printAreas);
    }

    private List<string> ReadStrings(string path) => _pkg.Xml(path, x =>
    {
        var output = new List<string>();
        while (x.Next() != MiniXml.XmlEvent.Eof)
        {
            if (x.Event == MiniXml.XmlEvent.Start && x.Name == "si")
            {
                output.Add(RichText(x));
            }
        }
        return output;
    }) ?? [];

    /// <summary>The text of an si or is element: plain t, or the runs (r/t), without phonetic hints (rPh).</summary>
    private static string RichText(MiniXml x)
    {
        var sb = new StringBuilder();
        x.Children(c =>
        {
            if (c.Name == "t")
            {
                sb.Append(c.ReadText());
            }
            else if (c.Name == "r")
            {
                c.Children(rc =>
                {
                    if (rc.Name == "t")
                    {
                        sb.Append(rc.ReadText());
                    }
                });
            }
        });
        return sb.ToString();
    }

    private XStyles ReadStyles(string path) => _pkg.Xml(path, x =>
    {
        var numFmts = new Dictionary<int, string>();
        var fonts = new List<XFont>();
        var fills = new List<int?>();
        var borders = new List<XBorder>();
        var xfs = new List<Xf>();
        while (x.Next() != MiniXml.XmlEvent.Eof)
        {
            if (x.Event != MiniXml.XmlEvent.Start)
            {
                continue;
            }
            switch (x.Name)
            {
                case "numFmt":
                    if (x.IntAttr("numFmtId") is int id && x.AttrAny("formatCode") is string code)
                    {
                        numFmts[id] = code;
                    }
                    break;
                case "fonts":
                    x.Children(f =>
                    {
                        if (f.Name == "font")
                        {
                            fonts.Add(ReadFont(f));
                        }
                    });
                    break;
                case "fills":
                    x.Children(f =>
                    {
                        if (f.Name == "fill")
                        {
                            fills.Add(ReadFill(f));
                        }
                    });
                    break;
                case "borders":
                    x.Children(b =>
                    {
                        if (b.Name == "border")
                        {
                            borders.Add(ReadBorder(b));
                        }
                    });
                    break;
                case "cellXfs":
                    x.Children(xf =>
                    {
                        if (xf.Name == "xf")
                        {
                            xfs.Add(ReadXf(xf));
                        }
                    });
                    break;
                case "indexedColors":
                    var list = new List<int>();
                    x.Children(c =>
                    {
                        if (c.Name == "rgbColor")
                        {
                            list.Add(Colors.Hex(c.AttrAny("rgb")) ?? Colors.Black);
                        }
                    });
                    if (list.Count > 0)
                    {
                        _indexed = [.. list];
                    }
                    break;
                case "cellStyleXfs":
                case "dxfs":
                case "tableStyles":
                case "extLst":
                    x.Skip();
                    break;
            }
        }
        return new XStyles(numFmts, fonts.Count > 0 ? fonts : [new XFont()], fills, borders, xfs.Count > 0 ? xfs : [new Xf()]);
    }) ?? XStyles.Empty;

    private XFont ReadFont(MiniXml x)
    {
        var f = new XFont();
        x.Children(c =>
        {
            switch (c.Name)
            {
                case "sz":
                    if (c.FloatAttr("val") is float sz && sz > 0)
                    {
                        f = f with { Size = Math.Min(sz, 409f) };
                    }
                    break;
                case "b":
                    f = f with { Bold = c.BoolAttr("val", true) };
                    break;
                case "i":
                    f = f with { Italic = c.BoolAttr("val", true) };
                    break;
                case "u":
                    f = f with { Underline = c.AttrAny("val") != "none" };
                    break;
                case "strike":
                    f = f with { Strike = c.BoolAttr("val", true) };
                    break;
                case "color":
                    f = f with { Color = Color(c) };
                    break;
                case "name":
                    if (c.AttrAny("val") is string n)
                    {
                        f = f with { Name = n };
                    }
                    break;
            }
        });
        return f;
    }

    private int? ReadFill(MiniXml x)
    {
        int? result = null;
        x.Children(c =>
        {
            if (c.Name == "patternFill")
            {
                var type = c.AttrAny("patternType");
                int? fg = null;
                int? bg = null;
                c.Children(p =>
                {
                    if (p.Name == "fgColor")
                    {
                        fg = Color(p);
                    }
                    else if (p.Name == "bgColor")
                    {
                        bg = Color(p);
                    }
                });
                result = type switch
                {
                    null or "none" => null,
                    "solid" => fg ?? bg,
                    // Patterns are shown as a mix of the two colours.
                    _ => fg is int f ? (bg is int b ? Mix(f, b) : f) : null,
                };
            }
            else if (c.Name == "gradientFill")
            {
                int? first = null;
                c.Children(s =>
                {
                    if (s.Name == "stop" && first is null)
                    {
                        s.Children(col =>
                        {
                            if (col.Name == "color")
                            {
                                first = Color(col);
                            }
                        });
                    }
                });
                result = first;
            }
        });
        return result;
    }

    private static int Mix(int a, int b) => Colors.Rgb((Colors.R(a) + Colors.R(b)) / 2, (Colors.G(a) + Colors.G(b)) / 2, (Colors.B(a) + Colors.B(b)) / 2);

    private XBorder ReadBorder(MiniXml x)
    {
        XBorderSide? l = null, r = null, t = null, b = null;
        x.Children(c =>
        {
            var style = c.AttrAny("style");
            int? col = null;
            c.Children(cc =>
            {
                if (cc.Name == "color")
                {
                    col = Color(cc);
                }
            });
            var side = new XBorderSide(style, col);
            switch (c.Name)
            {
                case "left":
                case "start":
                    l = side;
                    break;
                case "right":
                case "end":
                    r = side;
                    break;
                case "top":
                    t = side;
                    break;
                case "bottom":
                    b = side;
                    break;
            }
        });
        return new XBorder(l, r, t, b);
    }

    private static Xf ReadXf(MiniXml x)
    {
        var xf = new Xf(x.IntAttr("numFmtId") ?? 0, x.IntAttr("fontId") ?? 0, x.IntAttr("fillId") ?? 0, x.IntAttr("borderId") ?? 0);
        x.Children(c =>
        {
            if (c.Name == "alignment")
            {
                xf = xf with
                {
                    HAlign = c.AttrAny("horizontal"),
                    VAlign = c.AttrAny("vertical"),
                    Wrap = c.BoolAttr("wrapText", false),
                    Indent = Math.Clamp(c.IntAttr("indent") ?? 0, 0, 250),
                    Rotation = c.IntAttr("textRotation") ?? 0,
                    Shrink = c.BoolAttr("shrinkToFit", false),
                };
            }
        });
        return xf;
    }

    /// <summary>A colour element (rgb, theme with tint, indexed, auto).</summary>
    private int? Color(MiniXml x)
    {
        if (x.BoolAttr("auto", false))
        {
            return null;
        }
        int? b = Colors.Hex(x.AttrAny("rgb"));
        if (b is null && x.IntAttr("theme") is int th)
        {
            b = _theme.Colors.Excel(th);
        }
        if (b is null && x.IntAttr("indexed") is int i)
        {
            b = i switch
            {
                64 => null, // system foreground: automatic
                65 => Colors.White,
                _ when i >= 0 && i < _indexed.Length => _indexed[i],
                _ => null,
            };
        }
        if (b is not int c)
        {
            return null;
        }
        var tint = MiniXmlExtensions.ParseDouble(x.AttrAny("tint")) ?? 0.0;
        return Colors.Tint(c, tint);
    }

    public XSheetData Sheet(SheetRef sheetRef, CellRange? printArea, CancellationToken ct = default)
    {
        var rows = new SortedDictionary<int, XRow>();
        var cols = new List<XCol>();
        var merges = new List<CellRange>();
        double? defaultColWidth = null;
        var baseColWidth = 8;
        var defaultRowHeight = 15f;
        var gridlines = false;
        bool? landscape = null;
        var fitToPage = false;
        var fitWidth = 1;
        int? scale = null;
        float[]? margins = null;
        var found = _pkg.Xml(sheetRef.Path, x =>
        {
            var rowIndex = -1;
            while (x.Next() != MiniXml.XmlEvent.Eof)
            {
                if (x.Event != MiniXml.XmlEvent.Start)
                {
                    continue;
                }
                switch (x.Name)
                {
                    case "sheetFormatPr":
                        defaultColWidth = MiniXmlExtensions.ParseDouble(x.AttrAny("defaultColWidth"));
                        baseColWidth = Math.Clamp(x.IntAttr("baseColWidth") ?? 8, 0, 255);
                        if (x.FloatAttr("defaultRowHeight") is float drh && drh >= 0)
                        {
                            defaultRowHeight = Math.Min(drh, 409f);
                        }
                        break;
                    case "pageSetUpPr":
                        fitToPage = x.BoolAttr("fitToPage", false);
                        break;
                    case "col":
                        var min = (x.IntAttr("min") ?? 1) - 1;
                        var max = (x.IntAttr("max") ?? (min + 1)) - 1;
                        if (min >= 0 && min < MaxCols)
                        {
                            cols.Add(new XCol(min, Math.Min(max, MaxCols - 1), MiniXmlExtensions.ParseDouble(x.AttrAny("width")), x.BoolAttr("hidden", false), x.IntAttr("style")));
                        }
                        break;
                    case "row":
                        ct.ThrowIfCancellationRequested();
                        rowIndex = (x.IntAttr("r") ?? (rowIndex + 2)) - 1;
                        if (rowIndex is < 0 or >= MaxRows)
                        {
                            x.Skip();
                            break;
                        }
                        if (!rows.TryGetValue(rowIndex, out var row))
                        {
                            row = new XRow();
                            rows[rowIndex] = row;
                        }
                        if (x.BoolAttr("customHeight", false) || x.AttrAny("ht") is not null)
                        {
                            row.Height = x.FloatAttr("ht") is float ht ? Math.Clamp(ht, 0f, 409f) : null;
                        }
                        row.Hidden = x.BoolAttr("hidden", false);
                        if (x.BoolAttr("customFormat", false))
                        {
                            row.Style = x.IntAttr("s");
                        }
                        var colIndex = -1;
                        x.Children(c =>
                        {
                            if (c.Name != "c")
                            {
                                return;
                            }
                            var r = c.AttrAny("r");
                            colIndex = r is not null && ParseCell(r) is { } rc ? rc.Col : colIndex + 1;
                            var type = c.AttrAny("t") ?? "n";
                            var style = c.IntAttr("s") ?? 0;
                            string? value = null;
                            c.Children(v =>
                            {
                                if (v.Name == "v")
                                {
                                    value = v.ReadText();
                                }
                                else if (v.Name == "is")
                                {
                                    value = RichText(v);
                                }
                            });
                            if (colIndex >= 0 && colIndex < MaxCols)
                            {
                                row.Cells[colIndex] = new XCellData(type, value, style);
                            }
                        });
                        break;
                    case "mergeCell":
                        if (x.AttrAny("ref") is string mref && ParseRange(mref) is CellRange m)
                        {
                            merges.Add(m);
                        }
                        break;
                    case "printOptions":
                        gridlines = x.BoolAttr("gridLines", false);
                        break;
                    case "pageMargins":
                        margins = [x.FloatAttr("left") ?? 0.7f, x.FloatAttr("right") ?? 0.7f, x.FloatAttr("top") ?? 0.75f, x.FloatAttr("bottom") ?? 0.75f];
                        for (var i = 0; i < margins.Length; i++)
                        {
                            margins[i] = Math.Clamp(margins[i], 0f, 4f);
                        }
                        break;
                    case "pageSetup":
                        landscape = x.AttrAny("orientation") switch
                        {
                            "landscape" => true,
                            "portrait" => false,
                            _ => null,
                        };
                        scale = x.IntAttr("scale") is int sc ? Math.Clamp(sc, 10, 400) : null;
                        fitWidth = x.IntAttr("fitToWidth") ?? 1;
                        break;
                    case "drawing":
                    case "legacyDrawing":
                    case "extLst":
                    case "conditionalFormatting":
                    case "dataValidations":
                        x.Skip();
                        break;
                }
            }
        });
        if (!found)
        {
            throw new OfficeException("missing sheet " + sheetRef.Path);
        }
        return new XSheetData
        {
            Name = sheetRef.Name,
            Rows = rows,
            Cols = cols,
            DefaultColWidth = defaultColWidth,
            BaseColWidth = baseColWidth,
            DefaultRowHeight = defaultRowHeight,
            Merges = merges,
            PrintGridlines = gridlines,
            Landscape = landscape,
            FitToWidth = fitToPage && fitWidth >= 1,
            Scale = scale,
            Margins = margins,
            PrintArea = printArea,
        };
    }

    /// <summary>"B3" → (row 2, column 1), 0-based.</summary>
    public static (int Row, int Col)? ParseCell(string cellRef)
    {
        var i = 0;
        var col = 0;
        while (i < cellRef.Length && char.IsAsciiLetter(cellRef[i]))
        {
            col = col * 26 + (char.ToUpperInvariant(cellRef[i]) - 'A' + 1);
            i++;
            if (col > MaxCols)
            {
                return null;
            }
        }
        if (!int.TryParse(cellRef.AsSpan(i), NumberStyles.None, CultureInfo.InvariantCulture, out var row) || col == 0 || row < 1 || row > MaxRows)
        {
            return null;
        }
        return (row - 1, col - 1);
    }

    public static CellRange? ParseRange(string rangeRef)
    {
        var parts = rangeRef.Split(':');
        if (ParseCell(parts[0].Trim()) is not { } a)
        {
            return null;
        }
        var b = a;
        if (parts.Length > 1)
        {
            if (ParseCell(parts[1].Trim()) is not { } bb)
            {
                return null;
            }
            b = bb;
        }
        return new CellRange(Math.Min(a.Row, b.Row), Math.Min(a.Col, b.Col), Math.Max(a.Row, b.Row), Math.Max(a.Col, b.Col));
    }
}

/// <summary>What a sheet cell shows, after formatting.</summary>
public sealed record ShownCell(string Text, bool Numeric, int? Color);

/// <summary>Turns raw cells into the text Excel would show.</summary>
public sealed class CellText(Workbook wb, NumberFormatter fmt, CultureInfo culture, string trueText, string falseText)
{
    public ShownCell Show(XCellData cell)
    {
        var xf = wb.Styles.XfAt(cell.Style);
        var code = wb.Styles.NumFmts.TryGetValue(xf.NumFmtId, out var c) ? c : NumberFormatter.Builtin(xf.NumFmtId, culture);
        var raw = cell.Value;
        switch (cell.Type)
        {
            case "s":
                var idx = int.TryParse(raw?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : -1;
                var s = idx >= 0 && idx < wb.Strings.Count ? wb.Strings[idx] : "";
                return new ShownCell(fmt.FormatText(s, code), false, null);
            case "inlineStr":
            case "str":
                return new ShownCell(fmt.FormatText(raw ?? "", code), false, null);
            case "b":
                return new ShownCell(raw?.Trim() == "1" || string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) ? trueText : falseText, false, null);
            case "e":
            case "d":
                return new ShownCell(raw ?? "", false, null);
            default:
                if (MiniXmlExtensions.ParseDouble(raw) is not double v)
                {
                    return new ShownCell(raw ?? "", false, null);
                }
                int? color = null;
                var text = fmt.Format(v, code, rgb => color = Colors.Opaque(rgb));
                return new ShownCell(text, true, color);
        }
    }
}
