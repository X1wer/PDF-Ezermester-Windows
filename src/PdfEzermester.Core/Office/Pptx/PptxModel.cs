// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace PdfEzermester.Core.Office.Pptx;

/// <summary>A DrawingML colour before the theme is applied: srgb value or scheme name, and its modifiers.</summary>
public sealed record ColorSpec(int? Rgb, string? Scheme, IReadOnlyList<(string Name, float Value)> Mods)
{
    public static ColorSpec OfScheme(string name) => new(null, name, []);

    public static ColorSpec OfRgb(int rgb) => new(rgb, null, []);
}

public abstract record FillSpec
{
    public sealed record None : FillSpec
    {
        public static readonly None Instance = new();
    }

    public sealed record Solid(ColorSpec Color) : FillSpec;

    public sealed record Gradient(IReadOnlyList<(float Pos, ColorSpec Color)> Stops, float Angle) : FillSpec;

    public sealed record Picture(string Part, float[]? Crop) : FillSpec;
}

public sealed record LineSpec(float? Width, FillSpec? Fill, string? Dash);

public sealed record Xfrm(float X, float Y, float W, float H, float Rot, bool FlipH, bool FlipV);

public sealed record RProps(
    float? Size = null,
    bool? Bold = null,
    bool? Italic = null,
    bool? Underline = null,
    bool? Strike = null,
    ColorSpec? Color = null,
    string? Font = null,
    float? Baseline = null,
    bool? Caps = null)
{
    public RProps Merge(RProps? o) => o is null ? this : new RProps(
        o.Size ?? Size, o.Bold ?? Bold, o.Italic ?? Italic, o.Underline ?? Underline, o.Strike ?? Strike,
        o.Color ?? Color, o.Font ?? Font, o.Baseline ?? Baseline, o.Caps ?? Caps);
}

public sealed record Bullet(string Kind, string? Char = null, string? AutoType = null, int StartAt = 1, string? Font = null, ColorSpec? Color = null, float? SizePct = null);

public sealed record PProps(
    string? Align = null,
    float? MarL = null,
    float? Indent = null,
    Bullet? Bullet = null,
    float? LineSpacingPct = null,
    float? LineSpacingPts = null,
    float? SpaceBeforePts = null,
    float? SpaceBeforePct = null,
    float? SpaceAfterPts = null,
    float? SpaceAfterPct = null,
    RProps? DefRun = null)
{
    public PProps Merge(PProps? o)
    {
        if (o is null)
        {
            return this;
        }
        // A bullet given by parts (only colour or size) keeps the inherited character.
        var bullet = o.Bullet is null ? Bullet
            : o.Bullet.Kind == "partial" ? Bullet is null ? null : Bullet with { Color = o.Bullet.Color ?? Bullet.Color, SizePct = o.Bullet.SizePct ?? Bullet.SizePct, Font = o.Bullet.Font ?? Bullet.Font }
            : o.Bullet;
        var lineGiven = o.LineSpacingPct is not null || o.LineSpacingPts is not null;
        var beforeGiven = o.SpaceBeforePts is not null || o.SpaceBeforePct is not null;
        var afterGiven = o.SpaceAfterPts is not null || o.SpaceAfterPct is not null;
        return new PProps(
            o.Align ?? Align, o.MarL ?? MarL, o.Indent ?? Indent, bullet,
            lineGiven ? o.LineSpacingPct : LineSpacingPct,
            lineGiven ? o.LineSpacingPts : LineSpacingPts,
            beforeGiven ? o.SpaceBeforePts : SpaceBeforePts,
            beforeGiven ? o.SpaceBeforePct : SpaceBeforePct,
            afterGiven ? o.SpaceAfterPts : SpaceAfterPts,
            afterGiven ? o.SpaceAfterPct : SpaceAfterPct,
            (DefRun ?? new RProps()).Merge(o.DefRun));
    }
}

/// <summary>Nine levels of paragraph properties (lstStyle, txStyles).</summary>
public sealed class Levels(PProps?[] levels)
{
    public PProps? this[int i] => i >= 0 && i < levels.Length ? levels[i] : null;
}

public abstract record TextItem
{
    public sealed record Run(string Text, RProps Props) : TextItem;

    public sealed record Break(RProps Props) : TextItem;
}

public sealed record ParaSpec(int Level, PProps Props, IReadOnlyList<TextItem> Items, RProps? EndProps);

public sealed record BodySpec(
    float? LIns = null,
    float? TIns = null,
    float? RIns = null,
    float? BIns = null,
    string? Anchor = null,
    bool? Wrap = null,
    float? FontScale = null,
    float? LineReduction = null,
    bool? Vertical = null)
{
    public BodySpec Merge(BodySpec? o) => o is null ? this : new BodySpec(
        o.LIns ?? LIns, o.TIns ?? TIns, o.RIns ?? RIns, o.BIns ?? BIns, o.Anchor ?? Anchor, o.Wrap ?? Wrap,
        o.FontScale ?? FontScale, o.LineReduction ?? LineReduction, o.Vertical ?? Vertical);
}

public sealed record TextBody(BodySpec Body, Levels? LstStyle, IReadOnlyList<ParaSpec> Paras);

public sealed record Placeholder(string Type, int? Idx);

public sealed record StyleRefs(int FillIdx, ColorSpec? Fill, int LineIdx, ColorSpec? Line, ColorSpec? Font, string? FontRef);

public sealed record TableCellSpec(
    TextBody? Text,
    FillSpec? Fill,
    int GridSpan,
    int RowSpan,
    bool HMerge,
    bool VMerge,
    float[] Margins,
    string? Anchor,
    IReadOnlyDictionary<string, LineSpec> Borders);

public sealed record TableSpec(IReadOnlyList<float> Grid, IReadOnlyList<(float Height, IReadOnlyList<TableCellSpec> Cells)> Rows, bool FirstRow, bool BandRow, bool FirstCol, string? StyleId);

public abstract record ShapeItem
{
    public sealed record Sp(
        string Name,
        Placeholder? Ph,
        Xfrm? Xfrm,
        string? Geom,
        IReadOnlyDictionary<string, float> Adjust,
        IReadOnlyList<GeomPath>? Custom,
        FillSpec? Fill,
        LineSpec? Line,
        StyleRefs? Style,
        TextBody? Text,
        bool Connector) : ShapeItem;

    public sealed record Pic(Xfrm? Xfrm, Placeholder? Ph, string? Part, float[]? Crop, LineSpec? Line, string? Geom) : ShapeItem;

    public sealed record Group(Xfrm? Xfrm, (float X, float Y) ChOff, (float W, float H) ChExt, IReadOnlyList<ShapeItem> Children) : ShapeItem;

    public sealed record Tbl(Xfrm? Xfrm, TableSpec Table) : ShapeItem;

    /// <summary>A SmartArt diagram drawn from its stored shapes, placed at the frame.</summary>
    public sealed record Diagram(Xfrm? Xfrm, IReadOnlyList<ShapeItem> Shapes) : ShapeItem;
}

/// <summary>A custom geometry path: size and commands (M, L, C, Q, A, Z) with numbers in path units.</summary>
public sealed record GeomPath(float W, float H, IReadOnlyList<(char Cmd, float[] Args)> Commands, bool Fill, bool Stroke);

public sealed record Background(FillSpec? Fill, ColorSpec? RefColor);

public sealed class SlidePart(
    string path,
    Background? background,
    IReadOnlyList<ShapeItem> shapes,
    IReadOnlyDictionary<string, string>? clrMap,
    bool showMasterShapes,
    IReadOnlyDictionary<string, Levels>? txStyles = null,
    bool hidden = false)
{
    public string Path { get; } = path;

    public Background? Background { get; } = background;

    public IReadOnlyList<ShapeItem> Shapes { get; } = shapes;

    public IReadOnlyDictionary<string, string>? ClrMap { get; } = clrMap;

    public bool ShowMasterShapes { get; } = showMasterShapes;

    /// <summary>Master only: title, body and other text styles.</summary>
    public IReadOnlyDictionary<string, Levels> TxStyles { get; } = txStyles ?? new Dictionary<string, Levels>();

    public bool Hidden { get; } = hidden;
}

public sealed record SlideSet(SlidePart Slide, SlidePart? Layout, SlidePart? Master);

public sealed class Presentation(float width, float height, IReadOnlyList<SlideSet> slides, ThemeInfo theme, Levels? defaultText)
{
    public float Width { get; } = width;

    public float Height { get; } = height;

    public IReadOnlyList<SlideSet> Slides { get; } = slides;

    public ThemeInfo Theme { get; } = theme;

    public Levels? DefaultText { get; } = defaultText;
}
