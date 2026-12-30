// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using PdfEzermester.Core.Office;
using PdfEzermester.Core.Office.Docx;
using PdfEzermester.Core.Pdf;
using PdfSharp.Drawing;
using OColors = PdfEzermester.Core.Office.Colors;

namespace PdfEzermester.Core.Render;

/// <summary>Word to PDF: lays the paragraphs and tables out on pages.</summary>
internal sealed class DocxRenderer
{
    public static void Render(string input, string output, Progress progress, CancellationToken ct, FontSet? fonts = null)
    {
        fonts ??= new FontSet();
        using var pkg = OoxmlPackage.OpenChecked(input);
        var doc = new DocxReader(pkg).Read(ct);
        progress(0.15);
        using var pictures = new PictureCache(part => pkg.Bytes(part));
        var engine = new Engine(doc, pictures, fonts, ct);
        var pages = engine.Layout(f => progress(0.15 + f * 0.45));
        using var pdf = new PdfOutput(Path.GetFileNameWithoutExtension(input));
        for (var i = 0; i < pages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var page = pages[i];
            var pageNo = i + 1;
            pdf.Page(page.Section.PageW, page.Section.PageH, canvas => engine.DrawPage(canvas, page, pageNo, pages.Count));
            progress(0.6 + (i + 1.0) / pages.Count * 0.35);
        }
        pdf.Save(output);
        progress(1);
    }

    /// <summary>Something drawn on a page at a fixed place.</summary>
    private delegate void Drawn(PdfCanvas canvas, int pageNo, int total);

    private sealed class Page(Section section, bool firstOfSection)
    {
        public Section Section { get; } = section;

        public bool FirstOfSection { get; } = firstOfSection;

        public List<Drawn> Behind { get; } = [];

        public List<Drawn> Items { get; } = [];
    }

    /// <summary>A paragraph ready to be placed: its text layout and the space around it.</summary>
    private sealed class ParaBox
    {
        public required TextLayout Layout { get; init; }

        public double X { get; init; }

        public double Width { get; init; }

        public double Before { get; init; }

        public double After { get; init; }

        public int? Shading { get; init; }

        public Borders? Borders { get; init; }

        /// <summary>Draws the numbering label: canvas, the layout's left edge, the first line's baseline.</summary>
        public Action<PdfCanvas, double, double>? Label { get; init; }

        public required List<Inline.Picture> Anchors { get; init; }

        public string? StyleId { get; init; }

        public bool Contextual { get; init; }

        public bool PageBreakBefore { get; init; }

        public bool KeepNext { get; init; }

        public int LineCount => Layout.LineCount;

        public double LineTop(int i) => Layout.LineTop(i);

        public double LineBottom(int i) => Layout.LineBottom(i);
    }

    private sealed class Engine(DocxDocument doc, PictureCache pictures, FontSet fonts, CancellationToken ct)
    {
        private readonly DocStyles _styles = doc.Styles;
        private readonly Dictionary<int, int[]> _counters = [];
        private readonly List<Page> _pages = [];
        private Page _page = null!;
        private double _y;
        private string? _lastStyle;
        private double _lastAfter;

        /// <summary>Paragraph boxes are made relative to their container; the body's container starts at the margin.</summary>
        private double? _containerLeft;

        private Section Sec => _page.Section;

        private double ContentLeft => Sec.Left;

        private double ContentWidth => Math.Max(72, Sec.PageW - Sec.Left - Sec.Right);

        private double ContentTop => Sec.Top;

        private double ContentBottom => Math.Max(Sec.PageH - Sec.Bottom, Sec.Top + 36);

        public List<Page> Layout(Action<double> progress)
        {
            // The section of each block is given at its end.
            var segments = new List<(List<Block> Blocks, Section Section)>();
            var current = new List<Block>();
            foreach (var b in doc.Blocks)
            {
                if (b is SectionBreak sb)
                {
                    segments.Add((current, sb.Section));
                    current = [];
                }
                else
                {
                    current.Add(b);
                }
            }
            segments.Add((current, doc.FinalSection));
            for (var si = 0; si < segments.Count; si++)
            {
                var (blocks, section) = segments[si];
                if (si == 0 || section.Type != "continuous")
                {
                    NewPage(section, first: true);
                }
                for (var i = 0; i < blocks.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    PlaceBlock(blocks[i]);
                    if (i % 20 == 0)
                    {
                        progress((si + (double)i / Math.Max(1, blocks.Count)) / segments.Count);
                    }
                }
            }
            if (_pages.Count == 0)
            {
                NewPage(doc.FinalSection, true);
            }
            return _pages;
        }

        private void NewPage(Section? section = null, bool first = false)
        {
            if (_pages.Count >= 20_000)
            {
                throw new OfficeException(OfficeProblem.TooLarge, "too many pages");
            }
            _page = new Page(section ?? Sec, first);
            _pages.Add(_page);
            _y = _page.Section.Top;
            _lastAfter = 0;
            _lastStyle = null;
        }

        private void PlaceBlock(Block b)
        {
            switch (b)
            {
                case Para p:
                    PlaceParagraph(p);
                    break;
                case Table t:
                    PlaceTable(t, ContentLeft, ContentWidth);
                    break;
            }
        }

        // -------------------------------------------------------------------------------------- Paragraphs

        private void PlaceParagraph(Para p)
        {
            // A page break inside the paragraph: the parts before and after it go on different pages.
            var parts = SplitAtPageBreaks(p);
            for (var i = 0; i < parts.Count; i++)
            {
                if (i > 0)
                {
                    NewPage();
                }
                if (ParagraphBox(parts[i], ContentWidth, null) is ParaBox box)
                {
                    PlaceBox(box);
                }
            }
        }

        private static List<Para> SplitAtPageBreaks(Para p)
        {
            if (!p.Inlines.Any(i => i is Inline.Break { Kind: "page" }))
            {
                return [p];
            }
            var output = new List<Para>();
            var cur = new List<Inline>();
            foreach (var i in p.Inlines)
            {
                if (i is Inline.Break { Kind: "page" })
                {
                    output.Add(p with { Inlines = cur });
                    cur = [];
                }
                else
                {
                    cur.Add(i);
                }
            }
            output.Add(p with { Inlines = cur, Props = p.Props with { PageBreakBefore = false } });
            // A page break at the very end makes no empty paragraph of its own.
            return output.Where((para, idx) => idx == 0 || para.Inlines.Count > 0 || idx == output.Count - 1).ToList();
        }

        private void PlaceBox(ParaBox box)
        {
            if (box.PageBreakBefore && _y > ContentTop + 1)
            {
                NewPage();
            }
            // "No space between paragraphs of the same style": neither the space after the previous one nor the space
            // before this one. Otherwise Word adds both.
            var contextual = box.Contextual && box.StyleId == _lastStyle;
            var before = box.Before;
            if (contextual)
            {
                _y -= _lastAfter;
                before = 0;
            }
            if (_y <= ContentTop + 0.5)
            {
                before = 0;
            }
            _y += before;
            var top0 = _y;
            foreach (var a in box.Anchors)
            {
                PlaceAnchor(a, top0);
            }
            var line = 0;
            var total = box.LineCount;
            while (line < total)
            {
                var avail = ContentBottom - _y;
                var last = line;
                while (last < total && box.LineBottom(last) - box.LineTop(line) <= avail)
                {
                    last++;
                }
                if (last == line)
                {
                    if (_y > ContentTop + 1)
                    {
                        NewPage();
                        continue;
                    }
                    last = line + 1; // a line taller than the page: draw it anyway
                }
                var from = line;
                var to = last;
                var yy = _y;
                var h = box.LineBottom(to - 1) - box.LineTop(from);
                if (box.Shading is int color)
                {
                    var rect = new XRect(box.X, yy, box.Width, h);
                    _page.Items.Add((c, _, _) => c.FillRect(rect, color));
                }
                _page.Items.Add((c, _, _) =>
                {
                    c.Save();
                    c.ClipRect(new XRect(box.X - 2000, yy - 1, box.Width + 4000, h + 2));
                    box.Layout.Draw(c, box.X, yy - box.LineTop(from), from, to);
                    if (from == 0)
                    {
                        box.Label?.Invoke(c, box.X, yy - box.LineTop(0) + box.Layout.LineBaseline(0));
                    }
                    c.Restore();
                });
                if (box.Borders is Borders b)
                {
                    var x0 = box.X;
                    var x1 = box.X + box.Width;
                    if (from == 0 && b.Top is BorderLine top)
                    {
                        _page.Items.Add((c, _, _) => DrawLine(c, top, x0, yy - 1, x1, yy - 1));
                    }
                    if (to == total && b.Bottom is BorderLine bottom)
                    {
                        _page.Items.Add((c, _, _) => DrawLine(c, bottom, x0, yy + h + 1, x1, yy + h + 1));
                    }
                }
                _y += h;
                line = to;
                if (line < total)
                {
                    NewPage();
                }
            }
            _y += box.After;
            _lastAfter = box.After;
            _lastStyle = box.StyleId;
        }

        private void PlaceAnchor(Inline.Picture pic, double paraTop)
        {
            var a = pic.Anchor;
            if (a is null)
            {
                return;
            }
            var w = Math.Min(pic.Width, Sec.PageW);
            var h = pic.Height * (w / pic.Width);
            var (refX, refW) = a.HRelative switch
            {
                "page" => (0.0, (double)Sec.PageW),
                "rightMargin" => ((double)Sec.PageW - Sec.Right, (double)Sec.Right),
                _ => ((double)Sec.Left, ContentWidth),
            };
            var x = a.HAlign switch
            {
                "center" => refX + (refW - w) / 2,
                "right" or "outside" => refX + refW - w,
                "left" or "inside" => refX,
                _ => refX + a.X,
            };
            var (refY, refH) = a.VRelative switch
            {
                "page" => (0.0, (double)Sec.PageH),
                "margin" or "topMargin" => ((double)Sec.Top, ContentBottom - ContentTop),
                "bottomMargin" => (ContentBottom, (double)Sec.Bottom),
                _ => (paraTop, ContentBottom - paraTop),
            };
            var yy = a.VAlign switch
            {
                "center" => refY + (refH - h) / 2,
                "bottom" or "outside" => refY + refH - h,
                "top" or "inside" => refY,
                _ => refY + a.Y,
            };
            var rect = new XRect(x, yy, w, h);
            (a.Behind ? _page.Behind : _page.Items).Add((c, _, _) => pictures.Draw(c, pic.Part, rect));
        }

        /// <summary>Builds the layout of a paragraph <paramref name="width"/> wide; <paramref name="fields"/> gives PAGE and NUMPAGES (null: placeholders).</summary>
        private ParaBox? ParagraphBox(Para p, double width, Func<string, string>? fields)
        {
            var chain = _styles.Chain(p.Props.StyleId ?? _styles.DefaultParagraphId);
            var pp = _styles.DefaultPara;
            var baseRun = _styles.DefaultRun;
            foreach (var s in chain)
            {
                pp = pp.Merge(s.Para);
                baseRun = baseRun.Merge(s.Run);
            }
            pp = pp.Merge(p.Props);
            // Numbering: the level gives indents unless the paragraph sets its own.
            var numId = pp.NumId is int n && n > 0 ? n : (int?)null;
            var level = numId is int nid ? doc.Numbering.Level(nid, pp.Ilvl ?? 0) : null;
            double indLeft = pp.IndLeft ?? 0f;
            double indFirst = pp.IndFirst ?? 0f;
            if (level is not null)
            {
                if (p.Props.IndLeft is null && chain.All(s => s.Para?.IndLeft is null))
                {
                    indLeft = level.IndLeft ?? indLeft;
                }
                if (p.Props.IndFirst is null && chain.All(s => s.Para?.IndFirst is null))
                {
                    indFirst = level.IndFirst ?? indFirst;
                }
            }
            double indRight = pp.IndRight ?? 0f;
            var textWidth = Math.Max(24, width - indLeft - indRight);
            var pageContentHeight = Math.Max(36, Sec.PageH - Sec.Top - Sec.Bottom - 20);

            var text = new RichText();
            var anchors = new List<Inline.Picture>();
            var markRun = baseRun.Merge(p.MarkProps);
            foreach (var inline in p.Inlines)
            {
                switch (inline)
                {
                    case Inline.Text t:
                    {
                        var rp = Effective(baseRun, t.Props);
                        if (rp.Hidden == true)
                        {
                            continue;
                        }
                        Append(text, rp.Caps == true ? t.Value.ToUpper(CultureInfo.CurrentCulture) : t.Value, rp);
                        break;
                    }
                    case Inline.Tab tab:
                        Append(text, "\t", Effective(baseRun, tab.Props));
                        break;
                    case Inline.Break br:
                        Append(text, "\n", Effective(baseRun, br.Props));
                        break;
                    case Inline.Field f:
                        Append(text, fields?.Invoke(f.Code) ?? "1", Effective(baseRun, f.Props));
                        break;
                    case Inline.Picture pic:
                        if (pic.Anchor is not null)
                        {
                            anchors.Add(pic);
                        }
                        else
                        {
                            var s = Math.Min(1.0, Math.Min(textWidth / pic.Width, pageContentHeight / pic.Height));
                            var part = pic.Part;
                            text.AddBox(pic.Width * s, pic.Height * s, (c, rect) => pictures.Draw(c, part, rect));
                        }
                        break;
                }
            }
            var markSize = (double)(markRun.Size ?? 11f);
            var markStyle = new TextStyle(fonts.Get(markRun.Font, markRun.Bold == true, markRun.Italic == true), markSize, markRun.Color ?? OColors.Black);

            // The numbering label, drawn in the hanging indent before the first line.
            Action<PdfCanvas, double, double>? label = null;
            var firstStart = indFirst;
            if (level is not null && numId is int lnum)
            {
                var labelText = LabelText(lnum, pp.Ilvl ?? 0, level);
                if (labelText.Length > 0)
                {
                    var lrp = markRun.Merge(level.Props);
                    var symbolFont = level.Font?.ToLowerInvariant() is string lf && (lf.Contains("symbol") || lf.Contains("wingdings"));
                    var face = fonts.Get(symbolFont ? null : lrp.Font, lrp.Bold == true, lrp.Italic == true);
                    var lsize = (double)(lrp.Size ?? (float)markSize);
                    var lcolor = lrp.Color ?? OColors.Black;
                    var labelX = indFirst; // relative to indLeft (negative for a hanging indent)
                    var lw = LabelWidth(labelText, face, lsize);
                    // The text starts at the indent, or after the label when the label is wider.
                    firstStart = Math.Max(0, labelX + lw + lsize * 0.4);
                    if (labelX + lw + 2 <= 0)
                    {
                        firstStart = 0;
                    }
                    label = (c, x, baseline) => DrawLabel(c, labelText, face, lsize, lcolor, x + labelX, baseline);
                }
            }
            // The layout starts at the leftmost line: a hanging first line starts left of the other lines.
            var first = Math.Max(level is not null ? firstStart : indFirst, -indLeft);
            var origin = Math.Min(0, first);

            var align = pp.Align switch
            {
                "center" => TextAlign.Center,
                "right" or "end" => TextAlign.Right,
                "both" or "distribute" => TextAlign.Justify,
                _ => TextAlign.Left,
            };
            double mult = 1, add = 0;
            var natural = (markStyle.Face.Ascent + markStyle.Face.Descent) * markSize;
            switch (pp.LineRule)
            {
                case "exact":
                    add = (pp.Line ?? natural) - natural;
                    break;
                case "atLeast":
                    add = Math.Max(0, (pp.Line ?? natural) - natural);
                    break;
                default:
                    mult = Math.Clamp(pp.Line ?? 1f, 0.6, 4);
                    break;
            }
            var format = new ParagraphFormat
            {
                Width = textWidth - origin,
                FirstIndent = first - origin,
                RestIndent = -origin,
                Align = align,
                LineMultiplier = mult,
                LineAdd = add,
                TabInterval = doc.DefaultTab,
                EmptyStyle = markStyle,
                ExtraAbove = true,
            };
            var layout = new TextLayout(text, format, fonts);
            return new ParaBox
            {
                Layout = layout,
                X = ContentLeftFor() + indLeft + origin,
                Width = textWidth - origin,
                Before = pp.SpaceBefore ?? 0f,
                After = pp.SpaceAfter ?? 0f,
                Shading = pp.Shading,
                Borders = pp.Borders,
                Label = label,
                Anchors = anchors,
                StyleId = p.Props.StyleId ?? _styles.DefaultParagraphId,
                Contextual = pp.ContextualSpacing == true,
                PageBreakBefore = pp.PageBreakBefore == true,
                KeepNext = pp.KeepNext == true,
            };
        }

        private double LabelWidth(string text, Face face, double size)
        {
            double w = 0;
            foreach (var rune in text.EnumerateRunes())
            {
                w += fonts.For(rune.Value, face).Advance(rune.Value) * size;
            }
            return w;
        }

        private void DrawLabel(PdfCanvas c, string text, Face face, double size, int color, double x, double baseline)
        {
            var rt = new RichText().Add(text, new TextStyle(face, size, color));
            var layout = new TextLayout(rt, new ParagraphFormat { Width = 10_000, NoWrap = true, EmptyStyle = new TextStyle(face, size, color) }, fonts);
            layout.Draw(c, x, baseline - layout.LineBaseline(0));
        }

        private double ContentLeftFor() => _containerLeft ?? ContentLeft;

        private RunProps Effective(RunProps baseRun, RunProps direct)
        {
            var r = baseRun;
            if (direct.Style is not null)
            {
                foreach (var s in _styles.Chain(direct.Style))
                {
                    r = r.Merge(s.Run);
                }
            }
            return r.Merge(direct);
        }

        private void Append(RichText text, string s, RunProps rp)
        {
            if (s.Length == 0)
            {
                return;
            }
            var face = fonts.Get(rp.Font, rp.Bold == true, rp.Italic == true);
            double size = rp.Size ?? 11f;
            double shift = 0;
            if (rp.VertAlign == "superscript")
            {
                size *= 0.65;
                shift = -0.45 * size;
            }
            else if (rp.VertAlign == "subscript")
            {
                size *= 0.65;
                shift = 0.2 * size;
            }
            text.Add(s, new TextStyle(face, size, rp.Color ?? OColors.Black, rp.Underline == true, rp.Strike == true, rp.Highlight, shift));
        }

        private string LabelText(int numId, int ilvl, NumLevel level)
        {
            var abs = doc.Numbering.Nums.TryGetValue(numId, out var n) ? n.Abstract : numId;
            if (!_counters.TryGetValue(abs, out var c))
            {
                c = Enumerable.Repeat(int.MinValue, 9).ToArray();
                _counters[abs] = c;
            }
            var lvl = Math.Clamp(ilvl, 0, 8);
            var start = doc.Numbering.StartOverride(numId, lvl) ?? level.Start;
            c[lvl] = c[lvl] == int.MinValue ? start : c[lvl] + 1;
            for (var deeper = lvl + 1; deeper < 9; deeper++)
            {
                c[deeper] = int.MinValue;
            }
            if (level.Format == "none")
            {
                return "";
            }
            if (level.Format == "bullet")
            {
                var bullet = string.Concat(level.Text.Select(ch => ch is >= (char)0xF000 and <= (char)0xF0FF || level.Font is not null ? DocxReader.SymbolText(ch, level.Font) : ch.ToString()));
                return bullet.Length == 0 ? "•" : bullet;
            }
            var text = level.Text;
            for (var k = 0; k <= lvl; k++)
            {
                var lv = doc.Numbering.Level(numId, k);
                if (lv is null)
                {
                    continue;
                }
                var v = c[k] == int.MinValue ? doc.Numbering.StartOverride(numId, k) ?? lv.Start : c[k];
                text = text.Replace("%" + (k + 1), FormatNumber(v, k == lvl ? level.Format : lv.Format));
            }
            return text;
        }

        private static string FormatNumber(int n, string format) => format switch
        {
            "lowerLetter" => Numbers.Letters(n).ToLowerInvariant(),
            "upperLetter" => Numbers.Letters(n),
            "lowerRoman" => Numbers.Roman(n).ToLowerInvariant(),
            "upperRoman" => Numbers.Roman(n),
            "decimalZero" => n.ToString("00", CultureInfo.InvariantCulture),
            _ => n.ToString(CultureInfo.InvariantCulture),
        };

        // -------------------------------------------------------------------------------------- Stacks

        /// <summary>Blocks laid out one under the other in a box (table cells, headers): no page breaks.</summary>
        private sealed class Stack
        {
            public readonly List<(double Dy, Action<PdfCanvas, double, double> Draw)> Items = [];

            public double Height;

            public Stack(Engine e, IReadOnlyList<Block> blocks, double width, Func<string, string>? fields, int depth)
            {
                var savedLeft = e._containerLeft;
                e._containerLeft = 0;
                double yy = 0;
                double after = 0;
                foreach (var b in blocks)
                {
                    if (b is Para p)
                    {
                        if (e.ParagraphBox(p, width, fields) is not ParaBox box)
                        {
                            continue;
                        }
                        if (yy != 0)
                        {
                            yy += Math.Max(0, box.Before - Math.Min(after, box.Before));
                        }
                        var top = yy;
                        if (box.Shading is int color)
                        {
                            var h = box.Layout.Height;
                            Items.Add((top, (c, x, y) => c.FillRect(new XRect(x + box.X, y, box.Width, h), color)));
                        }
                        Items.Add((top, (c, x, y) =>
                        {
                            box.Layout.Draw(c, x + box.X, y);
                            box.Label?.Invoke(c, x + box.X, y + box.Layout.LineBaseline(0));
                        }));
                        foreach (var a in box.Anchors)
                        {
                            // Floating pictures in headers and cells: at their offset from the paragraph.
                            var anchor = a.Anchor!;
                            var w = Math.Min(a.Width, width);
                            var h = a.Height * (w / a.Width);
                            var part = a.Part;
                            Items.Add((top, (c, x, y) =>
                            {
                                var ax = anchor.HRelative == "page" ? anchor.X - x : anchor.X;
                                var ay = anchor.VRelative == "page" ? anchor.Y - y : anchor.Y;
                                e.Pictures.Draw(c, part, new XRect(x + ax, y + ay, w, h));
                            }));
                        }
                        yy += box.Layout.Height + box.After;
                        after = box.After;
                    }
                    else if (b is Table t && depth < 8)
                    {
                        var tb = new TableBox(e, t, width, fields, depth + 1);
                        var top = yy;
                        Items.Add((top, (c, x, y) => tb.DrawAll(c, x, y)));
                        yy += tb.Height;
                        after = 0;
                    }
                }
                Height = Math.Max(0, yy - after);
                e._containerLeft = savedLeft;
            }

            public void Draw(PdfCanvas canvas, double x, double y)
            {
                foreach (var (dy, d) in Items)
                {
                    d(canvas, x, y + dy);
                }
            }
        }

        public PictureCache Pictures => pictures;

        public CancellationToken Ct => ct;

        // -------------------------------------------------------------------------------------- Tables

        private sealed class TableBox
        {
            private readonly Engine _e;
            private readonly Table _table;
            public readonly double[] ColX;
            public readonly List<double> RowHeights = [];
            private readonly List<List<Stack?>> _cellStacks = [];
            private readonly List<int[]> _cellCols = [];
            private readonly Borders _borders;
            private readonly float[] _margins;
            public readonly double Width;
            public readonly double Height;

            public TableBox(Engine e, Table table, double availWidth, Func<string, string>? fields, int depth)
            {
                _e = e;
                _table = table;
                var style = e._styles.Chain(table.StyleId ?? e._styles.DefaultTableId);
                var b = new Borders();
                float[] m = [0f, 5.4f, 0f, 5.4f];
                foreach (var s in style)
                {
                    b = b.Merge(s.TableBorders);
                    if (s.TableCellMargins is float[] tm)
                    {
                        m = tm;
                    }
                }
                _borders = b.Merge(table.Borders);
                _margins = table.CellMargins ?? m;
                var cols = Math.Max(table.Grid.Count, table.Rows.Count == 0 ? 1 : table.Rows.Max(r => r.Cells.Sum(c => c.Span)));
                cols = Math.Clamp(cols, 1, 200);
                List<double> grid = table.Grid.Count >= cols && table.Grid.Sum() > 0
                    ? table.Grid.Take(cols).Select(g => (double)Math.Max(0, g)).ToList()
                    : Enumerable.Repeat(availWidth / cols, cols).ToList();
                var target = (double?)table.Width ?? (table.WidthPct is float pct ? pct * availWidth : grid.Sum());
                var scale = Math.Min(availWidth, Math.Max(24, target)) / Math.Max(1, grid.Sum());
                if (scale < 0.999 || (table.WidthPct is not null && scale > 1))
                {
                    grid = grid.Select(g => g * scale).ToList();
                }
                ColX = new double[grid.Count + 1];
                for (var i = 0; i < grid.Count; i++)
                {
                    ColX[i + 1] = ColX[i] + grid[i];
                }
                Width = ColX[^1];
                foreach (var row in table.Rows)
                {
                    e.Ct.ThrowIfCancellationRequested();
                    var col = 0;
                    var stacks = new List<Stack?>();
                    var starts = new int[row.Cells.Count];
                    double h = 0;
                    for (var i = 0; i < row.Cells.Count; i++)
                    {
                        var cell = row.Cells[i];
                        starts[i] = col;
                        var end = Math.Min(col + cell.Span, grid.Count);
                        var cw = ColX[Math.Min(Math.Max(end, col + 1), grid.Count)] - ColX[Math.Min(col, grid.Count - 1)];
                        var cm = cell.Margins ?? _margins;
                        if (cell.VMerge == "continue")
                        {
                            stacks.Add(null);
                        }
                        else
                        {
                            var st = new Stack(e, cell.Blocks, Math.Max(8, cw - cm[1] - cm[3]), fields, depth);
                            stacks.Add(st);
                            h = Math.Max(h, st.Height + cm[0] + cm[2]);
                        }
                        col = end;
                    }
                    double rh = row.Exact && row.Height is float exact ? exact : row.Height is float min ? Math.Max(h, min) : h;
                    RowHeights.Add(Math.Max(rh, 4));
                    _cellStacks.Add(stacks);
                    _cellCols.Add(starts);
                }
                Height = RowHeights.Sum();
            }

            public void DrawRow(PdfCanvas canvas, int r, double x, double y)
            {
                var row = _table.Rows[r];
                var h = RowHeights[r];
                for (var i = 0; i < row.Cells.Count; i++)
                {
                    var cell = row.Cells[i];
                    var c0 = Math.Min(_cellCols[r][i], ColX.Length - 2);
                    var c1 = Math.Min(c0 + cell.Span, ColX.Length - 1);
                    var rect = new XRect(x + ColX[c0], y, ColX[c1] - ColX[c0], h);
                    // Shading of a vertically merged cell comes from its first cell.
                    var shade = cell.Shading ?? (cell.VMerge == "continue" ? RestartCell(r, c0)?.Shading : null);
                    if (shade is int sc)
                    {
                        canvas.FillRect(rect, sc);
                    }
                    var cm = cell.Margins ?? _margins;
                    if (_cellStacks[r][i] is Stack st)
                    {
                        var top = cell.VAlign switch
                        {
                            "center" => rect.Top + (h - st.Height) / 2,
                            "bottom" => rect.Bottom - cm[2] - st.Height,
                            _ => rect.Top + cm[0],
                        };
                        st.Draw(canvas, rect.Left + cm[1], top);
                    }
                    // Borders: the cell's own, else the table's outer or inner lines.
                    var own = cell.Borders;
                    var lastRow = r == _table.Rows.Count - 1;
                    var continuesBelow = r + 1 < _table.Rows.Count && CellIndexAt(r + 1, c0) is int idx && _table.Rows[r + 1].Cells[idx].VMerge == "continue";
                    if (cell.VMerge != "continue" && (own?.Top ?? (r == 0 ? _borders.Top : _borders.InsideH)) is BorderLine t)
                    {
                        DrawLine(canvas, t, rect.Left, rect.Top, rect.Right, rect.Top);
                    }
                    if (!continuesBelow && (own?.Bottom ?? (lastRow ? _borders.Bottom : _borders.InsideH)) is BorderLine bl)
                    {
                        DrawLine(canvas, bl, rect.Left, rect.Bottom, rect.Right, rect.Bottom);
                    }
                    if ((own?.Left ?? (c0 == 0 ? _borders.Left : _borders.InsideV)) is BorderLine l)
                    {
                        DrawLine(canvas, l, rect.Left, rect.Top, rect.Left, rect.Bottom);
                    }
                    if ((own?.Right ?? (c1 >= ColX.Length - 1 ? _borders.Right : _borders.InsideV)) is BorderLine rr)
                    {
                        DrawLine(canvas, rr, rect.Right, rect.Top, rect.Right, rect.Bottom);
                    }
                }
            }

            private int? CellIndexAt(int r, int col)
            {
                if (r < 0 || r >= _cellCols.Count)
                {
                    return null;
                }
                var starts = _cellCols[r];
                for (var i = 0; i < starts.Length; i++)
                {
                    if (starts[i] == col)
                    {
                        return i;
                    }
                }
                return null;
            }

            private TableCell? RestartCell(int r, int col)
            {
                for (var rr = r - 1; rr >= 0; rr--)
                {
                    if (CellIndexAt(rr, col) is not int idx)
                    {
                        return null;
                    }
                    var cell = _table.Rows[rr].Cells[idx];
                    if (cell.VMerge != "continue")
                    {
                        return cell;
                    }
                }
                return null;
            }

            public void DrawAll(PdfCanvas canvas, double x, double y)
            {
                var yy = y;
                for (var r = 0; r < _table.Rows.Count; r++)
                {
                    DrawRow(canvas, r, x, yy);
                    yy += RowHeights[r];
                }
            }
        }

        private void PlaceTable(Table t, double left, double width)
        {
            var box = new TableBox(this, t, width - t.Indent, null, 0);
            var x = t.Align switch
            {
                "center" => left + (width - box.Width) / 2,
                "right" or "end" => left + width - box.Width,
                _ => left + t.Indent,
            };
            var headerRows = new List<int>();
            for (var r = 0; r < t.Rows.Count && t.Rows[r].Header; r++)
            {
                headerRows.Add(r);
            }
            for (var r = 0; r < t.Rows.Count; r++)
            {
                var h = box.RowHeights[r];
                if (_y + h > ContentBottom && _y > ContentTop + 1)
                {
                    NewPage();
                    // Repeat the header rows at the top of the new page.
                    if (!headerRows.Contains(r))
                    {
                        foreach (var hr in headerRows)
                        {
                            var hy = _y;
                            var hrow = hr;
                            _page.Items.Add((c, _, _) => box.DrawRow(c, hrow, x, hy));
                            _y += box.RowHeights[hr];
                        }
                    }
                }
                var yy = _y;
                var row = r;
                _page.Items.Add((c, _, _) => box.DrawRow(c, row, x, yy));
                _y += h;
            }
            _lastAfter = 0;
            _lastStyle = null;
        }

        // -------------------------------------------------------------------------------------- Drawing

        public void DrawPage(PdfCanvas canvas, Page p, int pageNo, int total)
        {
            string Fields(string code) => code == "NUMPAGES" ? total.ToString(CultureInfo.InvariantCulture) : pageNo.ToString(CultureInfo.InvariantCulture);
            var s = p.Section;
            var key = s.TitlePage && p.FirstOfSection ? "first" : "default";
            IReadOnlyList<Block>? header = null;
            IReadOnlyList<Block>? footer = null;
            s.Headers?.TryGetValue(key, out header);
            s.Footers?.TryGetValue(key, out footer);
            foreach (var d in p.Behind)
            {
                d(canvas, pageNo, total);
            }
            var width = Math.Max(72, s.PageW - s.Left - s.Right);
            var saved = _page;
            _page = p;
            try
            {
                if (header is not null)
                {
                    new Stack(this, header, width, Fields, 0).Draw(canvas, s.Left, s.HeaderDist);
                }
                if (footer is not null)
                {
                    var st = new Stack(this, footer, width, Fields, 0);
                    st.Draw(canvas, s.Left, s.PageH - s.FooterDist - st.Height);
                }
            }
            finally
            {
                _page = saved;
            }
            foreach (var d in p.Items)
            {
                d(canvas, pageNo, total);
            }
        }

        private static void DrawLine(PdfCanvas canvas, BorderLine l, double x0, double y0, double x1, double y1)
        {
            if (!l.Visible)
            {
                return;
            }
            var color = l.Color ?? OColors.Black;
            var width = Math.Max(0.25, l.Width);
            double[]? dash = l.Style switch
            {
                "dotted" => [1, 1.5],
                "dashed" or "dashSmallGap" => [3, 2],
                "dotDash" or "dotDotDash" => [4, 1.5, 1, 1.5],
                _ => null,
            };
            if (l.Style == "double")
            {
                var w = Math.Max(0.25, l.Width / 3);
                var d = Math.Max(1, l.Width / 1.5);
                if (Math.Abs(y0 - y1) < 0.001)
                {
                    canvas.Line(x0, y0 - d / 2, x1, y1 - d / 2, color, w);
                    canvas.Line(x0, y0 + d / 2, x1, y1 + d / 2, color, w);
                }
                else
                {
                    canvas.Line(x0 - d / 2, y0, x1 - d / 2, y1, color, w);
                    canvas.Line(x0 + d / 2, y0, x1 + d / 2, y1, color, w);
                }
                return;
            }
            canvas.Line(x0, y0, x1, y1, color, width, dash);
        }
    }
}

/// <summary>Letters and Roman numerals for numbered lists.</summary>
internal static class Numbers
{
    public static string Letters(int n) => n <= 0 ? n.ToString(CultureInfo.InvariantCulture) : new string((char)('A' + (n - 1) % 26), Math.Min(50, (n - 1) / 26 + 1));

    public static string Roman(int n)
    {
        if (n is <= 0 or >= 4000)
        {
            return n.ToString(CultureInfo.InvariantCulture);
        }
        int[] vals = [1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1];
        string[] syms = ["M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I"];
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < vals.Length; i++)
        {
            while (n >= vals[i])
            {
                sb.Append(syms[i]);
                n -= vals[i];
            }
        }
        return sb.ToString();
    }
}
