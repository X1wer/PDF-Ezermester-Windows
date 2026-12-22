// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Text.RegularExpressions;

namespace PdfEzermester.Core.Text;

/// <summary>A word of a line: its left and right edge (points), text, font size and style.</summary>
public sealed record Word(float X0, float X1, string Text, float Size, bool Bold, bool Italic);

/// <summary>A line of text: its baseline (from the top of the page), font size and words, left to right.</summary>
public sealed record Line(float Y, float Size, IReadOnlyList<Word> Words)
{
    public float X0 => Words[0].X0;

    public float X1 => Words[^1].X1;

    public string Text => string.Join(" ", Words.Select(w => w.Text));
}

/// <summary>A piece of a paragraph in one style.</summary>
public sealed record TextRun(string Text, bool Bold, bool Italic);

/// <summary>A paragraph for a Word document: its runs, and a heading level (0: body text).</summary>
public sealed record Paragraph(IReadOnlyList<TextRun> Runs, int Heading, float Size);

/// <summary>A piece of a line separated from the rest by a gap wider than a space between words.</summary>
public sealed record Chunk(float X0, float X1, string Text);

/// <summary>
/// Rebuilds lines, words, paragraphs and tables from the characters of a page. PDFs only store where each
/// character is drawn; everything else is reconstructed from the gaps between them.
/// </summary>
public static partial class TextLayout
{
    public static IReadOnlyList<Line> Lines(IEnumerable<Glyph> glyphs)
    {
        var visible = glyphs.Where(g => g.Text.Length > 0 && g.Size > 0.5f).ToList();
        if (visible.Count == 0)
        {
            return [];
        }
        // OrderBy is stable, like Kotlin's sortedWith.
        var sorted = visible.OrderBy(g => g.Y).ThenBy(g => g.X).ToList();
        var groups = new List<List<Glyph>>();
        var current = new List<Glyph>();
        var lineY = sorted[0].Y;
        var lineSize = sorted[0].Size;
        foreach (var g in sorted)
        {
            var tolerance = Math.Max(lineSize, g.Size) * 0.45f;
            if (current.Count > 0 && g.Y - lineY > tolerance)
            {
                groups.Add(current);
                current = [];
                lineY = g.Y;
                lineSize = g.Size;
            }
            if (current.Count == 0)
            {
                lineY = g.Y;
                lineSize = g.Size;
            }
            current.Add(g);
            lineSize = Math.Max(lineSize, g.Size);
        }
        if (current.Count > 0)
        {
            groups.Add(current);
        }
        var lines = new List<Line>();
        foreach (var group in groups)
        {
            var ws = Words(group.OrderBy(g => g.X).ToList());
            if (ws.Count > 0)
            {
                lines.Add(new Line((float)group.Average(g => (double)g.Y), Median(group.Select(g => g.Size)), ws));
            }
        }
        return lines;
    }

    private static List<Word> Words(List<Glyph> glyphs)
    {
        var output = new List<Word>();
        var sb = new StringBuilder();
        float x0 = 0, x1 = 0, size = 0;
        int bold = 0, italic = 0, count = 0;

        void Flush()
        {
            if (!IsBlank(sb.ToString()))
            {
                output.Add(new Word(x0, x1, sb.ToString().Trim(), size, bold * 2 > count, italic * 2 > count));
            }
            sb.Clear();
            bold = 0;
            italic = 0;
            count = 0;
        }

        foreach (var g in glyphs)
        {
            if (IsBlank(g.Text))
            {
                Flush();
                continue;
            }
            if (sb.Length > 0)
            {
                var gap = g.X - x1;
                // Characters drawn over each other (bold imitation, duplicates): keep one.
                if (Math.Abs(g.X - (x1 - g.W)) < 0.05f * g.Size && sb.ToString().EndsWith(g.Text, StringComparison.Ordinal))
                {
                    continue;
                }
                if (gap > g.Size * 0.2f)
                {
                    Flush();
                }
            }
            if (sb.Length == 0)
            {
                x0 = g.X;
                size = g.Size;
            }
            sb.Append(g.Text);
            x1 = sb.Length == g.Text.Length ? g.X + g.W : Math.Max(x1, g.X + g.W);
            size = Math.Max(size, g.Size);
            count++;
            if (g.Bold)
            {
                bold++;
            }
            if (g.Italic)
            {
                italic++;
            }
        }
        Flush();
        return output;
    }

    public static float Median(IEnumerable<float> values)
    {
        var s = values.Order().ToList();
        return s.Count == 0 ? 0f : s[s.Count / 2];
    }

    internal static bool IsBlank(string s)
    {
        foreach (var c in s)
        {
            if (!char.IsWhiteSpace(c))
            {
                return false;
            }
        }
        return true;
    }

    // ------------------------------------------------------------------------------------------ Paragraphs

    public static IReadOnlyList<Paragraph> Paragraphs(IReadOnlyList<Line> lines) => Paragraphs(lines, Median(lines.Select(l => l.Size)));

    public static IReadOnlyList<Paragraph> Paragraphs(IReadOnlyList<Line> lines, float bodySize)
    {
        if (lines.Count == 0)
        {
            return [];
        }
        var output = new List<Paragraph>();
        var cur = new List<Line>();

        void Flush()
        {
            if (cur.Count == 0)
            {
                return;
            }
            output.Add(MakeParagraph(cur, bodySize));
            cur = [];
        }

        var widest = lines.Max(l => l.X1);
        Line? prev = null;
        foreach (var line in lines)
        {
            if (prev is { } p)
            {
                var gap = line.Y - p.Y;
                var sameSize = Math.Abs(line.Size - p.Size) <= 0.15f * Math.Max(line.Size, p.Size);
                var normalGap = gap <= Math.Max(line.Size, p.Size) * 1.65f;
                // A line much shorter than the one before ends a paragraph (unless it is the first line).
                var prevText = p.Text.TrimEnd();
                var prevShort = cur.Count >= 1 && p.X1 < widest * 0.72f && prevText.Length > 0 && EndPunctuation.Contains(prevText[^1]);
                var first = line.Words[0].Text;
                var bulletStart = Bullets.Contains(first) || Numbered().IsMatch(first);
                if (!(sameSize && normalGap) || prevShort || bulletStart)
                {
                    Flush();
                }
            }
            cur.Add(line);
            prev = line;
        }
        Flush();
        return output;
    }

    private static readonly HashSet<char> EndPunctuation = ['.', '!', '?', ':', ';'];

    /// <summary>
    /// Marks that start a list item: bullets of several fonts (U+F0B7 is the bullet of the Symbol font that Word
    /// uses), dashes and the asterisk. Built from code points: see the note on escapes in the root CLAUDE.md.
    /// </summary>
    private static readonly HashSet<string> Bullets =
        new[] { 0x2022, 0x25CF, 0x25CB, 0x25A0, 0x25A1, 0x25AA, 0x2013, '-', '*', 0xF0B7, 0x25E6 }.Select(char.ConvertFromUtf32).ToHashSet();

    [GeneratedRegex("^([0-9]{1,3}|[a-zA-Z])[.)]$")]
    private static partial Regex Numbered();

    private static bool IsHyphen(char c) => c == '-' || c == 0x00AD || c == 0x2010;

    private static Paragraph MakeParagraph(List<Line> lines, float bodySize)
    {
        var runs = new List<TextRun>();

        void Add(string text, bool bold, bool italic)
        {
            if (runs.Count > 0 && runs[^1] is { } last && last.Bold == bold && last.Italic == italic)
            {
                runs[^1] = new TextRun(last.Text + text, bold, italic);
            }
            else
            {
                runs.Add(new TextRun(text, bold, italic));
            }
        }

        for (var li = 0; li < lines.Count; li++)
        {
            var line = lines[li];
            for (var wi = 0; wi < line.Words.Count; wi++)
            {
                var word = line.Words[wi];
                var text = word.Text;
                var lastOfLine = wi == line.Words.Count - 1;
                var nextLine = li + 1 < lines.Count ? lines[li + 1] : null;
                // A word broken at the end of the line with a hyphen (also a soft hyphen U+00AD or U+2010): join it
                // with its other half.
                var hyphenated = lastOfLine && nextLine is not null && text.Length > 2 && IsHyphen(text[^1]) &&
                    char.IsLetter(text[^2]) && char.IsLower(nextLine.Words[0].Text[0]);
                if (hyphenated)
                {
                    text = text[..^1];
                }
                Add(text, word.Bold, word.Italic);
                if (!hyphenated && !(lastOfLine && li == lines.Count - 1))
                {
                    Add(" ", word.Bold, word.Italic);
                }
            }
        }
        var size = Median(lines.Select(l => l.Size));
        var ratio = bodySize > 0 ? size / bodySize : 1f;
        var heading = 0;
        if (lines.Count <= 3)
        {
            if (ratio >= 1.6f)
            {
                heading = 1;
            }
            else if (ratio >= 1.3f)
            {
                heading = 2;
            }
            else if (ratio >= 1.15f && runs.All(r => r.Bold || IsBlank(r.Text)))
            {
                heading = 3;
            }
        }
        return new Paragraph(runs, heading, size);
    }

    // ------------------------------------------------------------------------------------------ Tables

    public static IReadOnlyList<Chunk> Chunks(Line line)
    {
        var output = new List<Chunk>();
        var start = line.Words[0];
        var end = start;
        var sb = new StringBuilder(start.Text);
        foreach (var w in line.Words.Skip(1))
        {
            var gap = w.X0 - end.X1;
            // A gap wider than about two spaces separates two cells.
            if (gap > Math.Max(w.Size, end.Size) * 0.5f)
            {
                output.Add(new Chunk(start.X0, end.X1, sb.ToString()));
                sb.Clear();
                start = w;
                sb.Append(w.Text);
            }
            else
            {
                sb.Append(' ').Append(w.Text);
            }
            end = w;
        }
        output.Add(new Chunk(start.X0, end.X1, sb.ToString()));
        return output;
    }

    /// <summary>
    /// Turns the lines of a page into rows and columns. The lines that have several pieces are the table rows;
    /// a vertical strip of the page that none of their words touches separates two columns (so even a narrow gap
    /// counts when it is free in every row). Lines of one piece (titles, notes) stay whole, in the column where
    /// they start.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> Table(IReadOnlyList<Line> lines)
    {
        if (lines.Count == 0)
        {
            return [];
        }
        var lineChunks = lines.Select(Chunks).ToList();
        var rowsLike = Enumerable.Range(0, lines.Count).Where(i => lineChunks[i].Count >= 2).ToList();
        IReadOnlyList<(float A, float B)> bands = rowsLike.Count == 0
            ? []
            : MergeIntervals(rowsLike.SelectMany(i => lines[i].Words.Select(w => (w.X0, w.X1))).ToList(), 0.5f);
        var rows = new List<List<string>>();
        float? prevY = null;
        var prevSize = 0f;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (prevY is { } py && line.Y - py > Math.Max(prevSize, line.Size) * 2.6f)
            {
                rows.Add([]);
            }
            var row = Enumerable.Repeat("", Math.Max(bands.Count, 1)).ToList();

            void Put(int col, string text) => row[col] = row[col].Length == 0 ? text : row[col] + " " + text;

            if (bands.Count == 0)
            {
                Put(0, string.Join("  ", lineChunks[i].Select(c => c.Text)));
            }
            else if (lineChunks[i].Count < 2)
            {
                Put(BandOf(bands, line.X0, line.X0), line.Text);
            }
            else
            {
                foreach (var w in line.Words)
                {
                    Put(BandOf(bands, w.X0, w.X1), w.Text);
                }
            }
            rows.Add(row);
            prevY = line.Y;
            prevSize = line.Size;
        }
        return TidyColumns(rows);
    }

    /// <summary>Units written in a column of their own after numbers (1 200 | Ft) go back to the number.</summary>
    private static readonly HashSet<string> Units =
        ["Ft", "Ft.", "HUF", "€", "EUR", "$", "USD", "%", "db", "kg", "g", "l", "m", "km", "óra", "nap", "fő", "pcs"];

    [GeneratedRegex("^[0-9]{3}([.,][0-9]+)?$")]
    private static partial Regex GroupTail();

    /// <summary>A number with spaces between thousands; the sign may also be U+2212 (minus).</summary>
    private static readonly Regex GroupHead = new("^[-+" + (char)0x2212 + "]?[0-9]{1,3}( [0-9]{3})*$", RegexOptions.CultureInvariant);

    private static List<IReadOnlyList<string>> TidyColumns(List<List<string>> rows)
    {
        var width = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        static string At(List<string> r, int c) => c >= 0 && c < r.Count ? r[c] : "";
        // Right-aligned numbers with spaces between thousands ("120 000"): the spaces fall under each other in every
        // row and look like a column break. Put the groups back together.
        for (var c = width - 1; c >= 1; c--)
        {
            var filled = rows.Where(r => !IsBlank(At(r, c))).ToList();
            if (filled.Count == 0)
            {
                continue;
            }
            var ok = filled.All(r => GroupTail().IsMatch(r[c]) && GroupHead.IsMatch(At(r, c - 1)));
            if (!ok)
            {
                continue;
            }
            foreach (var r in filled)
            {
                r[c - 1] = r[c - 1] + " " + r[c];
                r[c] = "";
            }
        }
        for (var c = 1; c < width; c++)
        {
            var values = rows.Select(r => At(r, c)).Where(v => !IsBlank(v)).ToList();
            if (values.Count > 0 && values.All(Units.Contains))
            {
                foreach (var r in rows)
                {
                    var v = At(r, c);
                    if (IsBlank(v))
                    {
                        continue;
                    }
                    // To the nearest filled cell on the left (an emptied column may lie between).
                    var k = -1;
                    for (var j = c - 1; j >= 0; j--)
                    {
                        if (!IsBlank(r[j]))
                        {
                            k = j;
                            break;
                        }
                    }
                    if (k < 0)
                    {
                        continue;
                    }
                    r[k] = r[k] + " " + v;
                    r[c] = "";
                }
            }
        }
        var used = Enumerable.Range(0, width).Where(c => rows.Any(r => !IsBlank(At(r, c)))).ToList();
        return rows.Select(r => (IReadOnlyList<string>)used.Select(c => At(r, c)).ToList()).ToList();
    }

    private static int BandOf(IReadOnlyList<(float A, float B)> bands, float x0, float x1)
    {
        var best = 0;
        var bestScore = float.NegativeInfinity;
        for (var i = 0; i < bands.Count; i++)
        {
            var (a, b) = bands[i];
            var overlap = Math.Min(b, x1) - Math.Max(a, x0);
            var score = overlap > 0 || (x0 >= a && x0 <= b) ? overlap + 1000f : -Math.Min(Math.Abs(x0 - b), Math.Abs(a - x1));
            if (score > bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        return best;
    }

    public static IReadOnlyList<(float A, float B)> MergeIntervals(IReadOnlyList<(float A, float B)> intervals, float slack = 1f)
    {
        if (intervals.Count == 0)
        {
            return [];
        }
        var sorted = intervals.OrderBy(i => i.A).ToList();
        var output = new List<(float, float)>();
        var (a, b) = sorted[0];
        foreach (var (x0, x1) in sorted.Skip(1))
        {
            if (x0 <= b + slack)
            {
                b = Math.Max(b, x1);
            }
            else
            {
                output.Add((a, b));
                a = x0;
                b = x1;
            }
        }
        output.Add((a, b));
        return output;
    }
}
