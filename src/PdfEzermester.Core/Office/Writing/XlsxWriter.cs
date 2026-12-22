// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static PdfEzermester.Core.Office.Writing.OoxmlText;

namespace PdfEzermester.Core.Office.Writing;

/// <summary>A cell of a new spreadsheet.</summary>
public abstract record XCell
{
    private XCell()
    {
    }

    public sealed record Text(string Value) : XCell;

    /// <summary>A number shown with an Excel number format (null: General).</summary>
    public sealed record Number(double Value, string? Format = null) : XCell;

    public sealed record EmptyCell : XCell;

    public static readonly XCell Empty = new EmptyCell();
}

/// <summary>One sheet: rows of cells, optional column widths in Excel's character units.</summary>
public sealed record XSheet(string Name, IReadOnlyList<IReadOnlyList<XCell>> Rows, IReadOnlyList<double>? ColumnWidths = null);

/// <summary>Writes a simple .xlsx: inline strings, numbers with their formats, column widths.</summary>
public static partial class XlsxWriter
{
    public static void Write(Stream output, IReadOnlyList<XSheet> sheets, string title = "")
    {
        if (sheets.Count == 0)
        {
            throw new ArgumentException("no sheets", nameof(sheets));
        }
        var names = UniqueSheetNames(sheets.Select(s => s.Name).ToList());
        using var pkg = new PackageWriter(output);
        var types = new StringBuilder(XmlHead);
        types.Append("<Types xmlns=\"").Append(ContentTypesNs).Append("\">");
        types.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
        types.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
        types.Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
        types.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
        for (var i = 0; i < sheets.Count; i++)
        {
            types.Append("<Override PartName=\"/xl/worksheets/sheet").Append(i + 1)
                .Append(".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
        }
        types.Append("<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>");
        types.Append("<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>");
        types.Append("</Types>");
        pkg.Text("[Content_Types].xml", types.ToString());
        pkg.Text("_rels/.rels", Rels([
            ("rId1", R + "/officeDocument", "xl/workbook.xml"),
            ("rId2", CoreType, "docProps/core.xml"),
            ("rId3", AppType, "docProps/app.xml"),
        ]));
        pkg.Text("docProps/core.xml", CoreProps(title));
        pkg.Text("docProps/app.xml", AppProps());

        var workbook = new StringBuilder(XmlHead);
        workbook.Append("<workbook xmlns=\"").Append(S).Append("\" xmlns:r=\"").Append(R).Append("\"><sheets>");
        for (var i = 0; i < names.Count; i++)
        {
            workbook.Append("<sheet name=\"").Append(Escape(names[i])).Append("\" sheetId=\"").Append(i + 1)
                .Append("\" r:id=\"rId").Append(i + 1).Append("\"/>");
        }
        workbook.Append("</sheets></workbook>");
        pkg.Text("xl/workbook.xml", workbook.ToString());
        var wbRels = Enumerable.Range(0, sheets.Count).Select(i => ($"rId{i + 1}", R + "/worksheet", $"worksheets/sheet{i + 1}.xml")).ToList();
        wbRels.Add(($"rId{sheets.Count + 1}", R + "/styles", "styles.xml"));
        pkg.Text("xl/_rels/workbook.xml.rels", Rels(wbRels));

        // Every number format used gets a cell style: style 0 is General, then 1, 2, … in order of use.
        var formats = sheets.SelectMany(s => s.Rows.SelectMany(r => r)).OfType<XCell.Number>()
            .Select(n => n.Format).OfType<string>().Distinct().ToList();
        var styleOf = formats.Select((f, i) => (f, i)).ToDictionary(x => x.f, x => x.i + 1);
        pkg.Text("xl/styles.xml", Styles(formats));
        for (var i = 0; i < sheets.Count; i++)
        {
            var sheet = sheets[i];
            pkg.Stream($"xl/worksheets/sheet{i + 1}.xml", w => WriteSheet(w, sheet, styleOf));
        }
    }

    private static void WriteSheet(TextWriter w, XSheet sheet, Dictionary<string, int> styleOf)
    {
        w.Write(XmlHead);
        w.Write("<worksheet xmlns=\"" + S + "\" xmlns:r=\"" + R + "\">");
        if (sheet.ColumnWidths is { Count: > 0 } widths)
        {
            w.Write("<cols>");
            for (var i = 0; i < widths.Count; i++)
            {
                w.Write($"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{Fmt(Math.Clamp(widths[i], 1.0, 120.0))}\" customWidth=\"1\"/>");
            }
            w.Write("</cols>");
        }
        w.Write("<sheetData>");
        for (var r = 0; r < sheet.Rows.Count; r++)
        {
            var row = sheet.Rows[r];
            if (row.All(c => c is XCell.EmptyCell))
            {
                continue;
            }
            w.Write($"<row r=\"{r + 1}\">");
            for (var c = 0; c < row.Count; c++)
            {
                var reference = ColumnName(c) + (r + 1).ToString(CultureInfo.InvariantCulture);
                switch (row[c])
                {
                    case XCell.Text text:
                        var t = text.Value.Length > 32767 ? text.Value[..32767] : text.Value;
                        w.Write($"<c r=\"{reference}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">");
                        w.Write(Escape(t));
                        w.Write("</t></is></c>");
                        break;
                    case XCell.Number number:
                        var style = number.Format is { } f && styleOf.TryGetValue(f, out var s) ? $" s=\"{s}\"" : "";
                        w.Write($"<c r=\"{reference}\"{style}><v>{Fmt(number.Value)}</v></c>");
                        break;
                }
            }
            w.Write("</row>");
        }
        w.Write("</sheetData></worksheet>");
    }

    /// <summary>Whole numbers without a decimal point, the others in the shortest form that reads back the same.</summary>
    private static string Fmt(double d)
    {
        if (d == Math.Floor(d) && Math.Abs(d) < 1e15)
        {
            return ((long)d).ToString(CultureInfo.InvariantCulture);
        }
        return d.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>A, B, …, Z, AA, AB, … for 0-based column indexes.</summary>
    public static string ColumnName(int index)
    {
        var n = index + 1;
        var sb = new StringBuilder();
        while (n > 0)
        {
            var rem = (n - 1) % 26;
            sb.Insert(0, (char)('A' + rem));
            n = (n - 1) / 26;
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"[:\\/?*\[\]]")]
    private static partial Regex ForbiddenInSheetName();

    /// <summary>Sheet names: at most 31 characters, none of : \ / ? * [ ], unique regardless of case.</summary>
    public static IReadOnlyList<string> UniqueSheetNames(IReadOnlyList<string> names)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>(names.Count);
        for (var i = 0; i < names.Count; i++)
        {
            var cleaned = ForbiddenInSheetName().Replace(names[i], " ").Trim().Trim('\'');
            if (TextIsBlank(cleaned))
            {
                cleaned = $"Sheet{i + 1}";
            }
            var baseName = Take(cleaned, 31);
            var name = baseName;
            var k = 2;
            while (!used.Add(name.ToLowerInvariant()))
            {
                var suffix = $" ({k})";
                name = Take(baseName, 31 - suffix.Length) + suffix;
                k++;
            }
            result.Add(name);
        }
        return result;
    }

    private static bool TextIsBlank(string s) => s.All(char.IsWhiteSpace);

    /// <summary>The first <paramref name="n"/> characters, without cutting a surrogate pair in two.</summary>
    private static string Take(string s, int n)
    {
        if (s.Length <= n)
        {
            return s;
        }
        if (n > 0 && char.IsHighSurrogate(s[n - 1]))
        {
            n--;
        }
        return s[..n];
    }

    private static string Styles(IReadOnlyList<string> formats)
    {
        var sb = new StringBuilder(XmlHead);
        sb.Append("<styleSheet xmlns=\"").Append(S).Append("\">");
        if (formats.Count > 0)
        {
            sb.Append("<numFmts count=\"").Append(formats.Count).Append("\">");
            for (var i = 0; i < formats.Count; i++)
            {
                sb.Append("<numFmt numFmtId=\"").Append(164 + i).Append("\" formatCode=\"").Append(Escape(formats[i])).Append("\"/>");
            }
            sb.Append("</numFmts>");
        }
        sb.Append("<fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font></fonts>");
        sb.Append("<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>");
        sb.Append("<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>");
        sb.Append("<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>");
        sb.Append("<cellXfs count=\"").Append(formats.Count + 1).Append("\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>");
        for (var i = 0; i < formats.Count; i++)
        {
            sb.Append("<xf numFmtId=\"").Append(164 + i).Append("\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>");
        }
        sb.Append("</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");
        return sb.ToString();
    }
}
