// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using PdfEzermester.Core.Text;

namespace PdfEzermester.Tests.PdfToOfficeTests;

public class TextLayoutTests
{
    /// <summary>Characters of a word, 6 points wide each, size 10.</summary>
    private static List<Glyph> Word(string text, float x, float y, bool bold = false) =>
        text.Select((c, i) => new Glyph(x + i * 6f, y, 6f, 10f, c.ToString(), bold)).ToList();

    [Fact]
    public void LinesAndWords()
    {
        var glyphs = Word("Hello", 10f, 100f).Concat(Word("world", 46f, 100.5f)).Concat(Word("Next", 10f, 115f)).ToList();
        var shuffled = glyphs.OrderBy(_ => Random.Shared.Next()).ToList();
        var lines = TextLayout.Lines(shuffled);
        Assert.Equal(2, lines.Count);
        Assert.Equal("Hello world", lines[0].Text);
        Assert.Equal("Next", lines[1].Text);
    }

    [Fact]
    public void ParagraphsJoinLinesAndFindHeadings()
    {
        var g = Word("Title", 10f, 50f).Select(x => x with { Size = 20f, W = 12f, Bold = true })
            .Concat(Word("First", 10f, 80f)).Concat(Word("line", 50f, 80f))
            .Concat(Word("second", 10f, 92f)).Concat(Word("line.", 56f, 92f)).ToList();
        var paras = TextLayout.Paragraphs(TextLayout.Lines(g));
        Assert.Equal(2, paras.Count);
        Assert.Equal(1, paras[0].Heading);
        Assert.Equal("First line second line.", string.Concat(paras[1].Runs.Select(r => r.Text)));
    }

    [Fact]
    public void HyphenatedWordsAreJoined()
    {
        var g = Word("tükör-", 10f, 80f).Concat(Word("fúrógép", 10f, 92f)).ToList();
        var p = Assert.Single(TextLayout.Paragraphs(TextLayout.Lines(g)));
        Assert.Equal("tükörfúrógép", string.Concat(p.Runs.Select(r => r.Text)));
        var soft = Word("tükör" + (char)0x00AD, 10f, 80f).Concat(Word("fúrógép", 10f, 92f)).ToList();
        Assert.Equal("tükörfúrógép", string.Concat(Assert.Single(TextLayout.Paragraphs(TextLayout.Lines(soft))).Runs.Select(r => r.Text)));
        // A capital letter after the dash: two words (for example "Észak- Magyarország" stays as it is).
        var capital = Word("Észak-", 10f, 80f).Concat(Word("Magyarország", 10f, 92f)).ToList();
        Assert.Equal("Észak- Magyarország", string.Concat(Assert.Single(TextLayout.Paragraphs(TextLayout.Lines(capital))).Runs.Select(r => r.Text)));
    }

    [Fact]
    public void BulletsStartNewParagraphs()
    {
        var bullet = char.ConvertFromUtf32(0xF0B7);
        var g = Word("Intro", 10f, 80f)
            .Concat(new[] { new Glyph(10f, 92f, 6f, 10f, bullet) }).Concat(Word("one", 30f, 92f))
            .Concat(new[] { new Glyph(10f, 104f, 6f, 10f, bullet) }).Concat(Word("two", 30f, 104f)).ToList();
        var paras = TextLayout.Paragraphs(TextLayout.Lines(g));
        Assert.Equal(3, paras.Count);
    }

    [Fact]
    public void TableColumnsFromAlignedGaps()
    {
        // Three rows: a date, an item, an amount (right-aligned, with a space between thousands) and "Ft".
        static List<Glyph> Row(float y, string date, string item, string amount)
        {
            var x = 300f - amount.Length * 6f;
            var amountGlyphs = new List<Glyph>();
            foreach (var w in amount.Split(' '))
            {
                amountGlyphs.AddRange(Word(w, x, y));
                x += (w.Length + 1) * 6f;
            }
            return Word(date, 10f, y).Concat(Word(item, 78f, y)).Concat(amountGlyphs).Concat(Word("Ft", 306f, y)).ToList();
        }
        var g = Row(100f, "2026.01.01", "Lakbér", "120 000").Concat(Row(114f, "2026.01.04", "Villany", "14 500")).Concat(Row(128f, "2026.01.07", "Gáz", "9 800")).ToList();
        var table = TextLayout.Table(TextLayout.Lines(g));
        Assert.Equal(["2026.01.01", "Lakbér", "120 000 Ft"], table[0]);
        Assert.Equal(["2026.01.07", "Gáz", "9 800 Ft"], table[2]);
    }

    [Fact]
    public void ATitleStaysWhole()
    {
        // A normal space between words is narrow (a quarter of the font size).
        var g = Word("Havi", 60f, 50f).Concat(Word("kiadások", 86.5f, 50f)).Concat(Word("Tétel", 10f, 80f)).Concat(Word("Összeg", 120f, 80f))
            .Concat(Word("Gáz", 10f, 94f)).Concat(Word("9800", 120f, 94f)).ToList();
        var table = TextLayout.Table(TextLayout.Lines(g));
        Assert.Contains("Havi kiadások", table[0]);
        Assert.Equal(["Gáz", "9800"], table[^1]);
    }

    [Fact]
    public void MergeIntervalsJoinsOverlaps()
    {
        var merged = TextLayout.MergeIntervals([(10f, 20f), (0f, 5f), (19f, 30f), (40f, 41f)]);
        Assert.Equal([(0f, 5f), (10f, 30f), (40f, 41f)], merged);
    }
}
