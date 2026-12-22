// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using PdfSharp.Drawing;

namespace PdfEzermester.Core.Render;

/// <summary>How a piece of text looks. <see cref="Shift"/> moves the baseline down (negative: up), in points.</summary>
internal sealed record TextStyle(Face Face, double Size, int Color, bool Underline = false, bool Strike = false, int? Background = null, double Shift = 0);

internal enum TextAlign
{
    Left,
    Center,
    Right,
    Justify,
}

/// <summary>
/// The text of one paragraph as styled pieces, with inline boxes (pictures) and the paragraph's layout settings.
/// "\n" breaks the line, "\t" jumps to the next tab stop.
/// </summary>
internal sealed class RichText
{
    private readonly List<Piece> _pieces = [];

    internal abstract record Piece;

    internal sealed record TextPiece(string Text, TextStyle Style) : Piece;

    internal sealed record BoxPiece(double Width, double Height, Action<PdfCanvas, XRect> Draw) : Piece;

    public bool IsEmpty => _pieces.Count == 0;

    public int Length { get; private set; }

    public IReadOnlyList<Piece> Pieces => _pieces;

    public RichText Add(string text, TextStyle style)
    {
        if (text.Length > 0)
        {
            _pieces.Add(new TextPiece(text, style));
            Length += text.Length;
        }
        return this;
    }

    public RichText AddBox(double width, double height, Action<PdfCanvas, XRect> draw)
    {
        _pieces.Add(new BoxPiece(Math.Max(0.5, width), Math.Max(0.5, height), draw));
        Length++;
        return this;
    }

    public void Insert(int index, string text, TextStyle style)
    {
        if (text.Length > 0)
        {
            _pieces.Insert(index, new TextPiece(text, style));
            Length += text.Length;
        }
    }

    /// <summary>The style of the first text piece, if any.</summary>
    public TextStyle? FirstStyle => _pieces.OfType<TextPiece>().FirstOrDefault()?.Style;
}

/// <summary>Settings of a paragraph layout.</summary>
internal sealed class ParagraphFormat
{
    /// <summary>The width the lines are laid out in (from the layout's left edge).</summary>
    public double Width { get; init; } = 100;

    /// <summary>Where the first line starts (leading margin), and where the other lines start.</summary>
    public double FirstIndent { get; init; }

    public double RestIndent { get; init; }

    public TextAlign Align { get; init; } = TextAlign.Left;

    /// <summary>Line height = natural × <see cref="LineMultiplier"/> + <see cref="LineAdd"/>.</summary>
    public double LineMultiplier { get; init; } = 1;

    public double LineAdd { get; init; }

    /// <summary>Tab stops are every this many points from the line's leading margin, after any explicit stops.</summary>
    public double TabInterval { get; init; } = 36;

    /// <summary>Explicit tab stops, in points from the line's leading margin.</summary>
    public IReadOnlyList<double>? TabStops { get; init; }

    /// <summary>
    /// Extra line spacing goes above the text (Word, PowerPoint): the baseline sits a descent above the line's bottom.
    /// Otherwise it goes below (Android's way).
    /// </summary>
    public bool ExtraAbove { get; init; }

    /// <summary>Lines are not wrapped (only "\n" breaks them).</summary>
    public bool NoWrap { get; init; }

    /// <summary>The style that sets the height of an empty paragraph.</summary>
    public required TextStyle EmptyStyle { get; init; }
}

/// <summary>
/// Breaks a <see cref="RichText"/> into lines (at spaces and after hyphens; words longer than a line are cut) and
/// draws them: the replacement for Android's StaticLayout. Line positions are relative to the layout's top left.
/// </summary>
internal sealed class TextLayout
{
    internal enum FragKind
    {
        Word,
        Space,
        Tab,
        Box,
        Break,
    }

    internal sealed class Frag
    {
        public FragKind Kind;
        public string Text = "";
        public TextStyle? Style;
        public Face? Face;
        public RichText.BoxPiece? Box;
        public double Width;

        /// <summary>A line may end after this fragment.</summary>
        public bool BreakAfter;
    }

    internal sealed class Placed
    {
        public required Frag Frag;
        public double X;
        public double Width;
    }

    public sealed class Line
    {
        internal readonly List<Placed> Items = [];

        public double Top { get; internal set; }

        public double Bottom { get; internal set; }

        public double Baseline { get; internal set; }

        /// <summary>Width of the line's content (without trailing spaces).</summary>
        public double Width { get; internal set; }

        /// <summary>Where the line's content starts, after margin and alignment.</summary>
        public double Left { get; internal set; }

        internal bool HardEnd;
        internal double Ascent;
        internal double Descent;
    }

    private readonly List<Line> _lines = [];
    private readonly FontSet _fonts;
    private readonly ParagraphFormat _format;

    public TextLayout(RichText text, ParagraphFormat format, FontSet fonts)
    {
        _format = format;
        _fonts = fonts;
        var frags = Fragments(text);
        Break(frags);
        Measure();
    }

    public IReadOnlyList<Line> Lines => _lines;

    public int LineCount => _lines.Count;

    public double Height => _lines.Count == 0 ? 0 : _lines[^1].Bottom;

    public double LineTop(int i) => _lines[i].Top;

    public double LineBottom(int i) => _lines[i].Bottom;

    public double LineBaseline(int i) => _lines[i].Baseline;

    /// <summary>The widest line, from the layout's left edge.</summary>
    public double MaxRight => _lines.Count == 0 ? 0 : _lines.Max(l => l.Left + l.Width);

    // ------------------------------------------------------------------------------------------ Fragments

    private static bool IsBreakingSpace(int c) => c is ' ' or 0x1680 or (>= 0x2000 and <= 0x2006) or 0x2008 or 0x2009 or 0x200A or 0x205F or 0x3000;

    private static bool IsIdeograph(int c) => c is (>= 0x2E80 and <= 0x9FFF) or (>= 0xF900 and <= 0xFAFF) or (>= 0x20000 and <= 0x2FFFF);

    private List<Frag> Fragments(RichText text)
    {
        var output = new List<Frag>();
        foreach (var piece in text.Pieces)
        {
            if (piece is RichText.BoxPiece box)
            {
                output.Add(new Frag { Kind = FragKind.Box, Box = box, Width = box.Width, BreakAfter = true });
                if (output.Count > 1)
                {
                    output[^2].BreakAfter = true;
                }
                continue;
            }
            var tp = (RichText.TextPiece)piece;
            var style = tp.Style;
            var s = tp.Text;
            var word = new StringBuilder();
            Face? wordFace = null;
            void FlushWord(bool breakAfter)
            {
                if (word.Length > 0)
                {
                    output.Add(new Frag { Kind = FragKind.Word, Text = word.ToString(), Style = style, Face = wordFace, Width = wordFace!.Width(word.ToString(), style.Size), BreakAfter = breakAfter });
                    word.Clear();
                }
            }
            for (var i = 0; i < s.Length; i++)
            {
                int cp = s[i];
                var len = 1;
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    cp = char.ConvertToUtf32(s[i], s[i + 1]);
                    len = 2;
                }
                if (cp == '\n' || cp == 0x2028 || cp == 0x2029 || cp == '\r')
                {
                    FlushWord(true);
                    if (cp == '\r' && i + 1 < s.Length && s[i + 1] == '\n')
                    {
                        i++;
                    }
                    output.Add(new Frag { Kind = FragKind.Break, Style = style, Face = style.Face, BreakAfter = true });
                }
                else if (cp == '\t')
                {
                    FlushWord(true);
                    output.Add(new Frag { Kind = FragKind.Tab, Style = style, Face = style.Face, BreakAfter = true });
                }
                else if (IsBreakingSpace(cp))
                {
                    FlushWord(true);
                    var f = _fonts.For(cp, style.Face);
                    output.Add(new Frag { Kind = FragKind.Space, Text = char.ConvertFromUtf32(cp), Style = style, Face = f, Width = f.Advance(cp) * style.Size, BreakAfter = true });
                }
                else if (cp == 0x200B)
                {
                    // Zero width space: only a place where the line may break.
                    if (word.Length > 0)
                    {
                        FlushWord(true);
                    }
                    else if (output.Count > 0)
                    {
                        output[^1].BreakAfter = true;
                    }
                }
                else if (cp < 0x20 || cp == 0xAD || cp is >= 0x7F and < 0xA0 || cp is 0xFEFF or 0xFFFE or 0xFFFF)
                {
                    // Control characters and soft hyphens are not drawn.
                }
                else
                {
                    var f = _fonts.For(cp, style.Face);
                    if (wordFace is not null && f != wordFace)
                    {
                        FlushWord(false);
                    }
                    wordFace = f;
                    if (IsIdeograph(cp) && word.Length > 0)
                    {
                        FlushWord(true);
                        wordFace = f;
                    }
                    word.Append(s, i, len);
                    // A line may break after a hyphen or a dash, and between ideographs.
                    if (cp is '-' or 0x2010 or 0x2013 or 0x2014 || IsIdeograph(cp))
                    {
                        FlushWord(true);
                    }
                }
                i += len - 1;
            }
            FlushWord(false);
        }
        return output;
    }

    // ------------------------------------------------------------------------------------------ Line breaking

    private double Indent(int line) => line == 0 ? _format.FirstIndent : _format.RestIndent;

    private double NextTab(double x)
    {
        if (_format.TabStops is { } stops)
        {
            foreach (var s in stops)
            {
                if (s > x + 0.01)
                {
                    return s;
                }
            }
        }
        var interval = Math.Max(4, _format.TabInterval);
        return (Math.Floor(x / interval + 1e-6) + 1) * interval;
    }

    // The line being filled while breaking, and the position on it.
    private Line _line = new();
    private double _x;

    private double Avail() => Math.Max(1, _format.Width - Indent(_lines.Count));

    private void Finish(bool hard)
    {
        _line.HardEnd = hard;
        _lines.Add(_line);
        _line = new Line();
        _x = 0;
    }

    private void Put(Frag f, double width)
    {
        _line.Items.Add(new Placed { Frag = f, X = _x, Width = width });
        _x += width;
    }

    private void Break(List<Frag> frags)
    {
        var wrap = !_format.NoWrap;
        var i = 0;
        while (i < frags.Count)
        {
            var f = frags[i];
            switch (f.Kind)
            {
                case FragKind.Break:
                    if (_line.Items.Count == 0)
                    {
                        // An empty line keeps the height of its text style.
                        _line.Items.Add(new Placed { Frag = f, X = 0, Width = 0 });
                    }
                    Finish(true);
                    i++;
                    continue;
                case FragKind.Tab:
                {
                    var stop = NextTab(_x);
                    if (wrap && HasContent(_line) && stop > Avail() + 0.01)
                    {
                        Finish(false);
                        stop = NextTab(0);
                    }
                    Put(f, stop - _x);
                    i++;
                    continue;
                }
                case FragKind.Space:
                    Put(f, f.Width);
                    i++;
                    continue;
            }
            // A "word": fragments up to the next place where the line may break.
            var end = i;
            double wordW = 0;
            while (end < frags.Count && frags[end].Kind is FragKind.Word or FragKind.Box)
            {
                wordW += frags[end].Width;
                end++;
                if (frags[end - 1].BreakAfter)
                {
                    break;
                }
            }
            if (wrap && HasContent(_line) && _x + wordW > Avail() + 0.01)
            {
                Finish(false);
            }
            if (wrap && !HasContent(_line) && _x + wordW > Avail() + 0.01)
            {
                // Longer than a whole line: cut it by characters.
                for (var k = i; k < end; k++)
                {
                    PlaceCut(frags[k]);
                }
            }
            else
            {
                for (var k = i; k < end; k++)
                {
                    Put(frags[k], frags[k].Width);
                }
            }
            i = end;
        }
        if (_line.Items.Count > 0 || _lines.Count == 0 || _lines[^1].HardEnd)
        {
            if (_line.Items.Count == 0)
            {
                _line.Items.Add(new Placed { Frag = new Frag { Kind = FragKind.Break, Style = _format.EmptyStyle, Face = _format.EmptyStyle.Face }, X = 0, Width = 0 });
            }
            Finish(true);
        }
        else
        {
            _lines[^1].HardEnd = true;
        }
    }

    private static bool HasContent(Line line) => line.Items.Any(p => p.Frag.Kind is FragKind.Word or FragKind.Box or FragKind.Tab);

    /// <summary>Places a fragment of a word longer than a line, cutting it between characters where needed.</summary>
    private void PlaceCut(Frag f)
    {
        if (f.Kind == FragKind.Box || f.Text.Length <= 1 || f.Face is null || f.Style is null)
        {
            if (HasContent(_line) && _x + f.Width > Avail() + 0.01)
            {
                Finish(false);
            }
            Put(f, f.Width);
            return;
        }
        var text = f.Text;
        var start = 0;
        while (start < text.Length)
        {
            var room = Avail() - _x;
            var idx = start;
            double w = 0;
            while (idx < text.Length)
            {
                var step = char.IsHighSurrogate(text[idx]) && idx + 1 < text.Length ? 2 : 1;
                var cw = f.Face.Width(text.Substring(idx, step), f.Style.Size);
                if (w + cw > room + 0.01 && idx > start)
                {
                    break;
                }
                w += cw;
                idx += step;
            }
            if (idx == start || (w > room + 0.01 && HasContent(_line)))
            {
                if (HasContent(_line))
                {
                    Finish(false);
                    continue;
                }
            }
            Put(new Frag { Kind = FragKind.Word, Text = text[start..idx], Style = f.Style, Face = f.Face, Width = w }, w);
            start = idx;
            if (start < text.Length)
            {
                Finish(false);
            }
        }
    }

    // ------------------------------------------------------------------------------------------ Metrics

    private void Measure()
    {
        double y = 0;
        for (var li = 0; li < _lines.Count; li++)
        {
            var line = _lines[li];
            double ascent = 0, descent = 0;
            foreach (var p in line.Items)
            {
                var f = p.Frag;
                if (f.Kind == FragKind.Box)
                {
                    ascent = Math.Max(ascent, f.Box!.Height);
                    continue;
                }
                if (f.Style is null)
                {
                    continue;
                }
                var face = f.Face ?? f.Style.Face;
                ascent = Math.Max(ascent, face.Ascent * f.Style.Size - f.Style.Shift);
                descent = Math.Max(descent, face.Descent * f.Style.Size + f.Style.Shift);
            }
            if (ascent <= 0 && descent <= 0)
            {
                var e = _format.EmptyStyle;
                ascent = e.Face.Ascent * e.Size;
                descent = e.Face.Descent * e.Size;
            }
            var natural = ascent + descent;
            var height = Math.Max(0.5, natural * _format.LineMultiplier + _format.LineAdd);
            line.Ascent = ascent;
            line.Descent = descent;
            line.Top = y;
            line.Baseline = _format.ExtraAbove ? y + height - descent : y + ascent;
            line.Bottom = y + height;
            y = line.Bottom;

            // Width without trailing spaces, and alignment.
            var last = line.Items.Count - 1;
            while (last >= 0 && line.Items[last].Frag.Kind is FragKind.Space or FragKind.Break)
            {
                last--;
            }
            var content = last >= 0 ? line.Items[last].X + line.Items[last].Width : 0;
            line.Width = content;
            var indent = Indent(li);
            var avail = Math.Max(0, _format.Width - indent);
            var align = _format.Align;
            if (align == TextAlign.Justify && (line.HardEnd || _format.NoWrap))
            {
                align = TextAlign.Left;
            }
            switch (align)
            {
                case TextAlign.Center:
                    line.Left = indent + (avail - content) / 2;
                    break;
                case TextAlign.Right:
                    line.Left = indent + avail - content;
                    break;
                case TextAlign.Justify:
                    line.Left = indent;
                    var spaces = line.Items.Take(last + 1).Count(p => p.Frag.Kind == FragKind.Space);
                    if (spaces > 0 && avail > content)
                    {
                        var extra = (avail - content) / spaces;
                        double shift = 0;
                        foreach (var p in line.Items)
                        {
                            p.X += shift;
                            if (p.Frag.Kind == FragKind.Space && shift < (avail - content) - 0.001)
                            {
                                p.Width += extra;
                                shift += extra;
                            }
                        }
                        line.Width = avail;
                    }
                    break;
                default:
                    line.Left = indent;
                    break;
            }
        }
    }

    // ------------------------------------------------------------------------------------------ Drawing

    /// <summary>Draws lines <paramref name="from"/>..<paramref name="to"/> (exclusive) with the layout's top left at the origin.</summary>
    public void Draw(PdfCanvas canvas, double originX, double originY, int from = 0, int to = int.MaxValue)
    {
        to = Math.Min(to, _lines.Count);
        for (var li = Math.Max(0, from); li < to; li++)
        {
            var line = _lines[li];
            var lastContent = line.Items.FindLastIndex(p => p.Frag.Kind is FragKind.Word or FragKind.Box or FragKind.Tab);
            // Backgrounds first, then text.
            for (var k = 0; k < line.Items.Count; k++)
            {
                var p = line.Items[k];
                if (p.Frag.Style?.Background is int bg && p.Width > 0 && k <= lastContent)
                {
                    canvas.FillRect(new XRect(originX + line.Left + p.X, originY + line.Top, p.Width, line.Bottom - line.Top), bg);
                }
            }
            var k2 = 0;
            while (k2 < line.Items.Count)
            {
                var p = line.Items[k2];
                var f = p.Frag;
                var x = originX + line.Left + p.X;
                if (f.Kind == FragKind.Box)
                {
                    var b = f.Box!;
                    f.Box!.Draw(canvas, new XRect(x, originY + line.Baseline - b.Height, b.Width, b.Height));
                    k2++;
                    continue;
                }
                if (f.Kind is not (FragKind.Word or FragKind.Space) || f.Style is null || f.Face is null)
                {
                    k2++;
                    continue;
                }
                // Neighbouring pieces of the same look are drawn as one string (spaces stay real spaces).
                var sb = new StringBuilder(f.Text);
                var width = p.Width;
                var end = k2 + 1;
                while (end < line.Items.Count && end <= lastContent)
                {
                    var q = line.Items[end];
                    if (q.Frag.Kind is not (FragKind.Word or FragKind.Space) || q.Frag.Style != f.Style || q.Frag.Face != f.Face
                        || Math.Abs(q.Width - q.Frag.Width) > 0.01 || Math.Abs(p.Width - f.Width) > 0.01)
                    {
                        break;
                    }
                    sb.Append(q.Frag.Text);
                    width += q.Width;
                    end++;
                }
                var baseline = originY + line.Baseline + f.Style.Shift;
                var text = sb.ToString();
                if (k2 <= lastContent && text.Trim().Length > 0)
                {
                    canvas.DrawString(text, f.Face.Font(f.Style.Size), f.Style.Color, x, baseline);
                }
                var decoWidth = Math.Min(width, Math.Max(0, (lastContent >= 0 ? line.Items[lastContent].X + line.Items[lastContent].Width : 0) - p.X));
                if (k2 <= lastContent && decoWidth > 0)
                {
                    var size = f.Style.Size;
                    var thickness = Math.Max(0.4, size * 0.055);
                    if (f.Style.Underline)
                    {
                        canvas.Line(x, baseline + size * 0.11, x + decoWidth, baseline + size * 0.11, f.Style.Color, thickness);
                    }
                    if (f.Style.Strike)
                    {
                        canvas.Line(x, baseline - size * 0.28, x + decoWidth, baseline - size * 0.28, f.Style.Color, thickness);
                    }
                }
                k2 = end;
            }
        }
    }
}
