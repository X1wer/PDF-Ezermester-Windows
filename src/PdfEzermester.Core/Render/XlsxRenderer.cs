// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using PdfEzermester.Core.Office;
using PdfEzermester.Core.Office.Xlsx;
using PdfEzermester.Core.Pdf;
using PdfSharp.Drawing;
using XFont = PdfEzermester.Core.Office.Xlsx.XFont;
using OColors = PdfEzermester.Core.Office.Colors;

namespace PdfEzermester.Core.Render;

/// <summary>Excel to PDF: every visible sheet, in order, cut into A4 pages.</summary>
internal static class XlsxRenderer
{
    private const double PageW = 595.3;
    private const double PageH = 841.9;

    /// <summary>At most this many cells are drawn per sheet; the rest of a huge sheet is left out.</summary>
    private const long MaxCells = 2_000_000;

    public static void Render(string input, string output, ExcelOptions options, Progress progress, CancellationToken ct, FontSet? fonts = null)
    {
        fonts ??= new FontSet();
        using var pkg = OoxmlPackage.OpenChecked(input);
        var reader = new XlsxReader(pkg);
        var wb = reader.Workbook();
        var fmt = new NumberFormatter(options.Culture, wb.Date1904);
        var cellText = new CellText(wb, fmt, options.Culture, options.TrueText, options.FalseText);
        var visible = wb.Sheets.Where(s => !s.Hidden).ToList();
        if (visible.Count == 0)
        {
            throw new OfficeException(OfficeProblem.Empty, "no visible sheet");
        }
        using var pdf = new PdfOutput(Path.GetFileNameWithoutExtension(input));
        for (var i = 0; i < visible.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var sheetRef = visible[i];
            var sheet = reader.Sheet(sheetRef, wb.PrintAreas.TryGetValue(sheetRef.Path, out var pa) ? pa : null, ct);
            new SheetPainter(sheet, wb, cellText, options, fonts, ct).Paint(pdf);
            progress((i + 1.0) / visible.Count * 0.95);
        }
        pdf.Save(output);
        progress(1);
    }

    private sealed class SheetPainter(XSheetData sheet, Workbook wb, CellText cellText, ExcelOptions options, FontSet fonts, CancellationToken ct)
    {
        private readonly XStyles _styles = wb.Styles;
        private readonly XFont? _defaultFont = wb.Styles.Fonts.Count > 0 ? wb.Styles.Fonts[0] : null;
        private Dictionary<long, ShownCell> _shown = [];
        private List<CellRange> _merges = [];

        /// <summary>Width of a column in points (hidden: 0).</summary>
        private double ColWidth(int c)
        {
            XCol? col = null;
            for (var i = sheet.Cols.Count - 1; i >= 0; i--)
            {
                if (c >= sheet.Cols[i].Min && c <= sheet.Cols[i].Max)
                {
                    col = sheet.Cols[i];
                    break;
                }
            }
            if (col?.Hidden == true)
            {
                return 0;
            }
            var chars = Math.Clamp(col?.Width ?? sheet.DefaultColWidth ?? (sheet.BaseColWidth + 0.71), 0, 255);
            // Excel's width unit is the width of a digit of the default font (7 pixels for Calibri 11).
            var mdw = 7.0 * ((_defaultFont?.Size ?? 11f) / 11.0);
            var px = Math.Floor((256 * chars + Math.Floor(128 / mdw)) / 256 * mdw);
            return px * 0.75;
        }

        private double RowHeight(int r)
        {
            sheet.Rows.TryGetValue(r, out var row);
            if (row?.Hidden == true)
            {
                return 0;
            }
            return row?.Height ?? sheet.DefaultRowHeight;
        }

        private static long Key(int r, int c) => ((long)r << 20) | (uint)c;

        private Face FaceOf(XFont font) => fonts.Get(font.Name, font.Bold, font.Italic);

        public void Paint(PdfOutput pages)
        {
            var maxRow = -1;
            var maxCol = -1;
            long count = 0;
            foreach (var (r, row) in sheet.Rows)
            {
                foreach (var (c, cell) in row.Cells)
                {
                    if (++count > MaxCells)
                    {
                        break;
                    }
                    var s = cellText.Show(cell);
                    var xf = _styles.XfAt(cell.Style);
                    var border = _styles.Border(xf);
                    var styled = _styles.Fill(xf) is not null || (border is not null && new[] { border.Left, border.Right, border.Top, border.Bottom }.Any(b => b?.Visible == true));
                    if (s.Text.Length > 0 || styled)
                    {
                        _shown[Key(r, c)] = s;
                        maxRow = Math.Max(maxRow, r);
                        maxCol = Math.Max(maxCol, c);
                    }
                }
            }
            foreach (var m in sheet.Merges)
            {
                if (_shown.ContainsKey(Key(m.R0, m.C0)))
                {
                    maxRow = Math.Max(maxRow, m.R1);
                    maxCol = Math.Max(maxCol, m.C1);
                }
            }
            if (maxRow < 0)
            {
                return; // an empty sheet makes no page
            }
            // Text that runs over the last used column is printed too (as Excel does): widen the area.
            foreach (var (r, row) in sheet.Rows)
            {
                if (row.Cells.Count == 0)
                {
                    continue;
                }
                var last = row.Cells.Last();
                if (!_shown.TryGetValue(Key(r, last.Key), out var s))
                {
                    continue;
                }
                var xf = _styles.XfAt(last.Value.Style);
                if (s.Numeric || xf.Wrap || s.Text.Length == 0)
                {
                    continue;
                }
                var font = _styles.Font(xf);
                var need = FaceOf(font).Width(s.Text, font.Size) - ColWidth(last.Key);
                var c = last.Key;
                while (need > 0 && c < last.Key + 12)
                {
                    c++;
                    need -= ColWidth(c);
                }
                maxCol = Math.Max(maxCol, c);
            }
            var area = new CellRange(0, 0, maxRow, maxCol);
            if (sheet.PrintArea is CellRange printArea)
            {
                area = new CellRange(printArea.R0, printArea.C0, Math.Min(printArea.R1, Math.Max(maxRow, printArea.R0)), Math.Min(printArea.C1, Math.Max(maxCol, printArea.C0)));
            }
            if ((long)(area.R1 - area.R0 + 1) * (area.C1 - area.C0 + 1) > MaxCells * 4)
            {
                throw new OfficeException(OfficeProblem.TooLarge, "sheet too large");
            }
            var colW = Enumerable.Range(area.C0, area.C1 - area.C0 + 1).Select(ColWidth).ToList();
            var rowH = Enumerable.Range(area.R0, area.R1 - area.R0 + 1).Select(RowHeight).ToList();
            var totalW = Math.Max(1, colW.Sum());

            var m0 = sheet.Margins;
            var ml = (m0?[0] ?? 0.7f) * 72.0;
            var mr = (m0?[1] ?? 0.7f) * 72.0;
            var mt = (m0?[2] ?? 0.75f) * 72.0;
            var mb = (m0?[3] ?? 0.75f) * 72.0;
            double PrintableW(bool land) => (land ? PageH : PageW) - ml - mr;
            var fit = options.FitWidth || sheet.FitToWidth;
            double ScaleFor(bool land) => fit ? Math.Max(0.3, Math.Min(1, PrintableW(land) / totalW)) : (sheet.Scale ?? 100) / 100.0;
            // Landscape when it shows the sheet clearly larger, or when the sheet does not fit across a portrait page even
            // at the smallest scale.
            var landscape = sheet.Landscape ?? (ScaleFor(true) > ScaleFor(false) * 1.15 || totalW * ScaleFor(false) > PrintableW(false) * 1.1);
            var scale = ScaleFor(landscape);
            var pw = landscape ? PageH : PageW;
            var ph = landscape ? PageW : PageH;
            var availW = Math.Max(10, (pw - ml - mr) / scale);
            var availH = Math.Max(10, (ph - mt - mb) / scale);

            // Merged areas relative to the printed area.
            _merges = sheet.Merges.Select(m => new CellRange(m.R0 - area.R0, m.C0 - area.C0, m.R1 - area.R0, m.C1 - area.C0)).ToList();

            // Column groups that fit across a page, then row groups that fit down.
            var colGroups = Groups(colW, availW);
            var rowGroups = Groups(rowH, availH);
            foreach (var cg in colGroups)
            {
                foreach (var rg in rowGroups)
                {
                    ct.ThrowIfCancellationRequested();
                    pages.Page(pw, ph, canvas =>
                    {
                        canvas.Save();
                        canvas.Translate(ml, mt);
                        canvas.Scale(scale, scale);
                        PaintBlock(canvas, area, cg, rg, colW, rowH);
                        canvas.Restore();
                    });
                }
            }
        }

        private static List<(int First, int Last)> Groups(List<double> sizes, double avail)
        {
            var output = new List<(int, int)>();
            var start = 0;
            double acc = 0;
            for (var i = 0; i < sizes.Count; i++)
            {
                if (i > start && acc + sizes[i] > avail)
                {
                    output.Add((start, i - 1));
                    start = i;
                    acc = 0;
                }
                acc += sizes[i];
            }
            if (start < sizes.Count)
            {
                output.Add((start, sizes.Count - 1));
            }
            return output;
        }

        private XCellData? CellAt(int r, int c) => sheet.Rows.TryGetValue(r, out var row) && row.Cells.TryGetValue(c, out var cell) ? cell : null;

        private void PaintBlock(PdfCanvas canvas, CellRange area, (int First, int Last) cg, (int First, int Last) rg, List<double> colW, List<double> rowH)
        {
            var xs = new double[cg.Last - cg.First + 2];
            for (var c = cg.First; c <= cg.Last; c++)
            {
                xs[c - cg.First + 1] = xs[c - cg.First] + colW[c];
            }
            var ys = new double[rg.Last - rg.First + 2];
            for (var r = rg.First; r <= rg.Last; r++)
            {
                ys[r - rg.First + 1] = ys[r - rg.First] + rowH[r];
            }
            double X(int c) => xs[Math.Clamp(c - cg.First, 0, xs.Length - 1)];
            double Y(int r) => ys[Math.Clamp(r - rg.First, 0, ys.Length - 1)];
            double EdgeX(int c)
            {
                if (c <= cg.First)
                {
                    double s = 0;
                    for (var i = c; i < cg.First; i++)
                    {
                        s += i >= 0 && i < colW.Count ? colW[i] : 0;
                    }
                    return xs[0] - s;
                }
                if (c > cg.Last)
                {
                    double s = 0;
                    for (var i = cg.Last + 1; i < c; i++)
                    {
                        s += i >= 0 && i < colW.Count ? colW[i] : 0;
                    }
                    return xs[^1] + s;
                }
                return xs[c - cg.First];
            }
            double EdgeY(int r)
            {
                if (r <= rg.First)
                {
                    double s = 0;
                    for (var i = r; i < rg.First; i++)
                    {
                        s += i >= 0 && i < rowH.Count ? rowH[i] : 0;
                    }
                    return ys[0] - s;
                }
                if (r > rg.Last)
                {
                    double s = 0;
                    for (var i = rg.Last + 1; i < r; i++)
                    {
                        s += i >= 0 && i < rowH.Count ? rowH[i] : 0;
                    }
                    return ys[^1] + s;
                }
                return ys[r - rg.First];
            }

            // Merged areas that touch this block, in block coordinates.
            var merges = _merges.Where(m => !(m.R1 < rg.First || m.R0 > rg.Last || m.C1 < cg.First || m.C0 > cg.Last)).ToList();
            CellRange? MergeAt(int r, int c)
            {
                foreach (var m in merges)
                {
                    if (m.Contains(r, c))
                    {
                        return m;
                    }
                }
                return null;
            }
            XRect MergeRect(CellRange m) => new(new XPoint(EdgeX(m.C0), EdgeY(m.R0)), new XPoint(EdgeX(m.C1 + 1), EdgeY(m.R1 + 1)));
            XRect CellRect(int r, int c) => MergeAt(r, c) is CellRange mg ? MergeRect(mg) : new XRect(new XPoint(X(c), Y(r)), new XPoint(X(c + 1), Y(r + 1)));
            bool IsMergeAnchor(int r, int c, CellRange? mg) => mg is null || (r == Math.Max(mg.R0, rg.First) && c == Math.Max(mg.C0, cg.First));

            // 1. Fills.
            for (var r = rg.First; r <= rg.Last; r++)
            {
                for (var c = cg.First; c <= cg.Last; c++)
                {
                    var mg = MergeAt(r, c);
                    if (!IsMergeAnchor(r, c, mg))
                    {
                        continue;
                    }
                    var cell = CellAt(area.R0 + (mg?.R0 ?? r), area.C0 + (mg?.C0 ?? c));
                    if (cell is null || _styles.Fill(_styles.XfAt(cell.Style)) is not int color)
                    {
                        continue;
                    }
                    canvas.FillRect(CellRect(r, c), color);
                }
            }
            // 2. Grid lines (not inside merged areas).
            if (options.Gridlines || sheet.PrintGridlines)
            {
                var grid = unchecked((int)0xFFD0D0D0);
                var lastX = xs[^1];
                var lastY = ys[^1];
                for (var i = 0; i < ys.Length; i++)
                {
                    canvas.Line(0, ys[i], lastX, ys[i], grid, 0.5);
                }
                for (var i = 0; i < xs.Length; i++)
                {
                    canvas.Line(xs[i], 0, xs[i], lastY, grid, 0.5);
                }
                // Cover the lines inside merged areas again with the area's fill (or white).
                foreach (var mg in merges)
                {
                    var rect = MergeRect(mg);
                    var cell = CellAt(area.R0 + mg.R0, area.C0 + mg.C0);
                    var fill = (cell is not null ? _styles.Fill(_styles.XfAt(cell.Style)) : null) ?? OColors.White;
                    canvas.FillRect(new XRect(rect.Left + 0.3, rect.Top + 0.3, Math.Max(0, rect.Width - 0.6), Math.Max(0, rect.Height - 0.6)), fill);
                }
            }
            // 3. Text.
            for (var r = rg.First; r <= rg.Last; r++)
            {
                if (rowH[r] <= 0)
                {
                    continue;
                }
                for (var c = cg.First; c <= cg.Last; c++)
                {
                    var mg = MergeAt(r, c);
                    if (!IsMergeAnchor(r, c, mg))
                    {
                        continue;
                    }
                    var sr = area.R0 + (mg?.R0 ?? r);
                    var sc = area.C0 + (mg?.C0 ?? c);
                    if (!_shown.TryGetValue(Key(sr, sc), out var s) || s.Text.Length == 0)
                    {
                        continue;
                    }
                    var cell = CellAt(sr, sc);
                    if (cell is null)
                    {
                        continue;
                    }
                    var rect = CellRect(r, c);
                    // Overflow into empty neighbours for text that does not wrap.
                    var xf = _styles.XfAt(cell.Style);
                    var overflow = mg is null && !xf.Wrap;
                    var rr = r;
                    var cc = c;
                    DrawText(canvas, s, cell.Style, rect, overflow ? dir => Spill(rr, cc, dir, cg, xs, area) : null);
                }
            }
            // 4. Borders.
            for (var r = rg.First; r <= rg.Last; r++)
            {
                for (var c = cg.First; c <= cg.Last; c++)
                {
                    var cell = CellAt(area.R0 + r, area.C0 + c);
                    if (cell is null || _styles.Border(_styles.XfAt(cell.Style)) is not XBorder b)
                    {
                        continue;
                    }
                    var rect = new XRect(new XPoint(X(c), Y(r)), new XPoint(X(c + 1), Y(r + 1)));
                    if (b.Top is { } t)
                    {
                        DrawBorder(canvas, t, rect.Left, rect.Top, rect.Right, rect.Top);
                    }
                    if (b.Bottom is { } bo)
                    {
                        DrawBorder(canvas, bo, rect.Left, rect.Bottom, rect.Right, rect.Bottom);
                    }
                    if (b.Left is { } l)
                    {
                        DrawBorder(canvas, l, rect.Left, rect.Top, rect.Left, rect.Bottom);
                    }
                    if (b.Right is { } ri)
                    {
                        DrawBorder(canvas, ri, rect.Right, rect.Top, rect.Right, rect.Bottom);
                    }
                }
            }
        }

        /// <summary>How far text may run into empty cells: to the right (dir 1) or left (dir -1), in points.</summary>
        private double Spill(int r, int c, int dir, (int First, int Last) cg, double[] xs, CellRange area)
        {
            var cc = c + dir;
            double extra = 0;
            while (cc >= cg.First && cc <= cg.Last)
            {
                if (_shown.TryGetValue(Key(area.R0 + r, area.C0 + cc), out var s) && s.Text.Length > 0)
                {
                    break;
                }
                if (_merges.Any(m => m.Contains(r, cc)))
                {
                    break;
                }
                extra += xs[cc - cg.First + 1] - xs[cc - cg.First];
                cc += dir;
            }
            return extra;
        }

        private void DrawText(PdfCanvas canvas, ShownCell s, int style, XRect rect, Func<int, double>? spill)
        {
            var xf = _styles.XfAt(style);
            var font = _styles.Font(xf);
            var face = FaceOf(font);
            double size = font.Size;
            var color = s.Color ?? font.Color ?? OColors.Black;
            var textStyle = new TextStyle(face, size, color, font.Underline, font.Strike);
            const double pad = 2;
            var indent = xf.Indent * 9.0;
            var h = xf.HAlign ?? (s.Numeric ? "right" : "general");
            var align = h switch
            {
                "center" or "centerContinuous" or "distributed" => TextAlign.Center,
                "right" => TextAlign.Right,
                "general" => s.Numeric ? TextAlign.Right : TextAlign.Left,
                _ => TextAlign.Left,
            };
            var cellW = rect.Width;
            var text = h == "fill" ? RepeatToFill(s.Text, face, size, cellW) : s.Text;
            if (xf.Wrap || text.Contains('\n'))
            {
                var width = Math.Max(1, cellW - 2 * pad - indent);
                var layout = new TextLayout(new RichText().Add(text, textStyle), new ParagraphFormat { Width = width, Align = align, EmptyStyle = textStyle }, fonts);
                var top = VerticalTop(xf.VAlign, rect, layout.Height, pad);
                canvas.Save();
                canvas.ClipRect(rect);
                layout.Draw(canvas, rect.Left + pad + (align == TextAlign.Left ? indent : 0), top);
                canvas.Restore();
                return;
            }
            var shownText = text;
            var textW = face.Width(shownText, size);
            var inner = cellW - 2 * pad - indent;
            var left = rect.Left;
            var right = rect.Right;
            if (textW > inner && spill is not null)
            {
                if (s.Numeric)
                {
                    // A number that does not fit: Excel shows ### instead of a wrong-looking part of it.
                    var hash = Math.Max(0.1, face.Width("#", size));
                    shownText = new string('#', Math.Max(1, (int)(inner / hash)));
                }
                else
                {
                    switch (align)
                    {
                        case TextAlign.Left:
                            right += spill(1);
                            break;
                        case TextAlign.Right:
                            left -= spill(-1);
                            break;
                        default:
                            var need = (textW - inner) / 2;
                            right += Math.Min(spill(1), need + pad);
                            left -= Math.Min(spill(-1), need + pad);
                            break;
                    }
                }
            }
            var one = new TextLayout(new RichText().Add(shownText, textStyle), new ParagraphFormat { Width = 100_000, NoWrap = true, EmptyStyle = textStyle }, fonts);
            var lineH = one.Height;
            var w = one.Lines[0].Width;
            var topY = VerticalTop(xf.VAlign, rect, lineH, pad);
            var x = align switch
            {
                TextAlign.Right => rect.Right - pad - w,
                TextAlign.Center => rect.Left + (rect.Width - w) / 2,
                _ => rect.Left + pad + indent,
            };
            canvas.Save();
            canvas.ClipRect(new XRect(new XPoint(left, rect.Top), new XPoint(right, rect.Bottom)));
            one.Draw(canvas, x, topY);
            canvas.Restore();
        }

        private static string RepeatToFill(string t, Face face, double size, double w)
        {
            if (t.Length == 0)
            {
                return t;
            }
            var one = Math.Max(0.5, face.Width(t, size));
            return string.Concat(Enumerable.Repeat(t, Math.Clamp((int)(w / one), 1, 200)));
        }

        private static double VerticalTop(string? v, XRect rect, double contentH, double pad) => v switch
        {
            "top" => rect.Top + pad * 0.5,
            "center" or "distributed" or "justify" => rect.Top + (rect.Height - contentH) / 2,
            _ => rect.Bottom - contentH - pad * 0.5,
        };

        private static void DrawBorder(PdfCanvas canvas, XBorderSide side, double x0, double y0, double x1, double y1)
        {
            if (!side.Visible)
            {
                return;
            }
            var color = side.Color ?? OColors.Black;
            var width = side.Style switch
            {
                "medium" or "mediumDashed" or "mediumDashDot" or "mediumDashDotDot" or "slantDashDot" => 1.5,
                "thick" => 2.25,
                "hair" => 0.4,
                _ => 0.75,
            };
            double[]? dash = side.Style switch
            {
                "dashed" or "mediumDashed" => [3, 2],
                "dotted" or "hair" => [1, 1],
                "dashDot" or "mediumDashDot" or "slantDashDot" => [4, 1.5, 1, 1.5],
                "dashDotDot" or "mediumDashDotDot" => [4, 1.5, 1, 1.5, 1, 1.5],
                _ => null,
            };
            if (side.Style == "double")
            {
                if (Math.Abs(y0 - y1) < 0.001)
                {
                    canvas.Line(x0, y0 - 0.75, x1, y1 - 0.75, color, 0.5);
                    canvas.Line(x0, y0 + 0.75, x1, y1 + 0.75, color, 0.5);
                }
                else
                {
                    canvas.Line(x0 - 0.75, y0, x1 - 0.75, y1, color, 0.5);
                    canvas.Line(x0 + 0.75, y0, x1 + 0.75, y1, color, 0.5);
                }
                return;
            }
            canvas.Line(x0, y0, x1, y1, color, width, dash);
        }
    }
}
