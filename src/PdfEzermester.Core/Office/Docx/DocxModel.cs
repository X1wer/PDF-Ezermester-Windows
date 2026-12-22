// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace PdfEzermester.Core.Office.Docx;

/// <summary>Character formatting; null means "inherited". Sizes in points.</summary>
public sealed record RunProps(
    bool? Bold = null,
    bool? Italic = null,
    bool? Underline = null,
    bool? Strike = null,
    float? Size = null,
    int? Color = null,
    string? Font = null,
    int? Highlight = null,
    string? VertAlign = null,
    bool? Caps = null,
    bool? Hidden = null,
    string? Style = null)
{
    // <paramref name="over"/> wins where it says something.
    public RunProps Merge(RunProps? over) => over is null ? this : new RunProps(
        over.Bold ?? Bold, over.Italic ?? Italic, over.Underline ?? Underline, over.Strike ?? Strike, over.Size ?? Size,
        over.Color ?? Color, over.Font ?? Font, over.Highlight ?? Highlight, over.VertAlign ?? VertAlign, over.Caps ?? Caps,
        over.Hidden ?? Hidden, over.Style ?? Style);
}

/// <summary>A border line: width in points, colour (null: automatic, black).</summary>
public sealed record BorderLine(float Width, int? Color, string Style)
{
    public bool Visible => Style is not ("nil" or "none") && Width > 0f;
}

public sealed record Borders(
    BorderLine? Top = null,
    BorderLine? Left = null,
    BorderLine? Bottom = null,
    BorderLine? Right = null,
    BorderLine? InsideH = null,
    BorderLine? InsideV = null)
{
    public Borders Merge(Borders? over) => over is null ? this : new Borders(
        over.Top ?? Top, over.Left ?? Left, over.Bottom ?? Bottom, over.Right ?? Right, over.InsideH ?? InsideH, over.InsideV ?? InsideV);
}

/// <summary>Paragraph formatting; null means "inherited". Lengths in points.</summary>
public sealed record ParaProps(
    string? StyleId = null,
    string? Align = null,
    float? IndLeft = null,
    float? IndRight = null,
    // Positive: first line indent; negative: hanging indent.
    float? IndFirst = null,
    float? SpaceBefore = null,
    float? SpaceAfter = null,
    // Line spacing: for "auto" a multiplier (1.0 = single), otherwise points.
    float? Line = null,
    string? LineRule = null,
    int? NumId = null,
    int? Ilvl = null,
    bool? PageBreakBefore = null,
    bool? KeepNext = null,
    int? Shading = null,
    bool? ContextualSpacing = null,
    Borders? Borders = null)
{
    public ParaProps Merge(ParaProps? over) => over is null ? this : new ParaProps(
        over.StyleId ?? StyleId, over.Align ?? Align, over.IndLeft ?? IndLeft, over.IndRight ?? IndRight, over.IndFirst ?? IndFirst,
        over.SpaceBefore ?? SpaceBefore, over.SpaceAfter ?? SpaceAfter, over.Line ?? Line, over.LineRule ?? LineRule,
        over.NumId ?? NumId, over.Ilvl ?? Ilvl, over.PageBreakBefore ?? PageBreakBefore, over.KeepNext ?? KeepNext,
        over.Shading ?? Shading, over.ContextualSpacing ?? ContextualSpacing,
        Borders is null ? over.Borders : Borders.Merge(over.Borders));
}

public abstract record Inline
{
    public sealed record Text(string Value, RunProps Props) : Inline;

    public sealed record Tab(RunProps Props) : Inline;

    public sealed record Break(string Kind, RunProps Props) : Inline;

    // A picture: part name of the image, size in points; anchored ones are placed on the page by position.
    public sealed record Picture(string Part, float Width, float Height, Anchor? Anchor = null) : Inline;

    // PAGE or NUMPAGES.
    public sealed record Field(string Code, RunProps Props) : Inline;
}

/// <summary>Where a floating picture goes: relative to the page, margin or paragraph, offsets in points.</summary>
public sealed record Anchor(string HRelative, string? HAlign, float X, string VRelative, string? VAlign, float Y, bool Behind);

public abstract record Block;

public sealed record Para(ParaProps Props, RunProps? MarkProps, IReadOnlyList<Inline> Inlines) : Block;

public sealed record TableCell(
    IReadOnlyList<Block> Blocks,
    int Span,
    // "restart", "continue" or null.
    string? VMerge,
    int? Shading,
    Borders? Borders,
    string? VAlign,
    float[]? Margins);

public sealed record TableRow(IReadOnlyList<TableCell> Cells, float? Height, bool Exact, bool Header);

public sealed record Table(
    IReadOnlyList<float> Grid,
    IReadOnlyList<TableRow> Rows,
    string? StyleId,
    Borders? Borders,
    float? Width,
    float? WidthPct,
    string? Align,
    float Indent,
    // Default cell margins: top, left, bottom, right.
    float[]? CellMargins) : Block;

public sealed record Section(
    float PageW = 595.3f,
    float PageH = 841.9f,
    float Top = 72f,
    float Right = 72f,
    float Bottom = 72f,
    float Left = 72f,
    float HeaderDist = 36f,
    float FooterDist = 36f,
    IReadOnlyDictionary<string, IReadOnlyList<Block>>? Headers = null,
    IReadOnlyDictionary<string, IReadOnlyList<Block>>? Footers = null,
    bool TitlePage = false,
    // "nextPage", "continuous", "evenPage", "oddPage".
    string Type = "nextPage");

/// <summary>The end of a section: the blocks before it (since the previous one) use <see cref="Section"/>.</summary>
public sealed record SectionBreak(Section Section) : Block;

public sealed record NumLevel(string Format, string Text, int Start, float? IndLeft, float? IndFirst, string? Font, RunProps? Props);

public sealed class Numbering(IReadOnlyDictionary<int, (int Abstract, IReadOnlyDictionary<int, int> Overrides)> nums, IReadOnlyDictionary<int, IReadOnlyDictionary<int, NumLevel>> abstracts)
{
    public static readonly Numbering Empty = new(new Dictionary<int, (int, IReadOnlyDictionary<int, int>)>(), new Dictionary<int, IReadOnlyDictionary<int, NumLevel>>());

    // numId → (abstract id, start overrides by level).
    public IReadOnlyDictionary<int, (int Abstract, IReadOnlyDictionary<int, int> Overrides)> Nums { get; } = nums;

    // abstract id → levels.
    public IReadOnlyDictionary<int, IReadOnlyDictionary<int, NumLevel>> Abstracts { get; } = abstracts;

    public NumLevel? Level(int numId, int ilvl) =>
        Nums.TryGetValue(numId, out var n) && Abstracts.TryGetValue(n.Abstract, out var levels) && levels.TryGetValue(ilvl, out var l) ? l : null;

    public int? StartOverride(int numId, int ilvl) =>
        Nums.TryGetValue(numId, out var n) && n.Overrides.TryGetValue(ilvl, out var s) ? s : null;
}

public sealed record StyleDef(string Id, string Type, string? BasedOn, ParaProps? Para, RunProps? Run, Borders? TableBorders, float[]? TableCellMargins);

public sealed class DocStyles(RunProps defaultRun, ParaProps defaultPara, IReadOnlyDictionary<string, StyleDef> styles, string? defaultParagraphId, string? defaultTableId)
{
    public RunProps DefaultRun { get; } = defaultRun;

    public ParaProps DefaultPara { get; } = defaultPara;

    public IReadOnlyDictionary<string, StyleDef> Styles { get; } = styles;

    // The style of paragraphs and tables that name none.
    public string? DefaultParagraphId { get; } = defaultParagraphId;

    public string? DefaultTableId { get; } = defaultTableId;

    // The style and the ones it is based on, from the most basic.
    public List<StyleDef> Chain(string? id)
    {
        var output = new List<StyleDef>();
        var seen = new HashSet<string>();
        var cur = id is not null && Styles.TryGetValue(id, out var s) ? s : null;
        while (cur is not null && seen.Add(cur.Id))
        {
            output.Insert(0, cur);
            cur = cur.BasedOn is not null && Styles.TryGetValue(cur.BasedOn, out var b) ? b : null;
        }
        return output;
    }
}

public sealed record DocxDocument(IReadOnlyList<Block> Blocks, Section FinalSection, DocStyles Styles, Numbering Numbering, float DefaultTab);
