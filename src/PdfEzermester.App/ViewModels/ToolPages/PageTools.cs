// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows.Input;
using PdfEzermester.App.Localization;
using PdfEzermester.Core.Pdf;
using PdfEzermester.Core.Util;

namespace PdfEzermester.App.ViewModels.ToolPages;

/// <summary>Several PDFs into one, in the order of the list.</summary>
public sealed class MergeTool : ToolViewModel
{
    public MergeTool(MainViewModel main)
        : base(main, ToolKind.Merge)
    {
        Docs.CollectionChanged += (_, _) =>
        {
            Raise(nameof(IsReady));
            Raise(nameof(HasDocs));
            Raise(nameof(NeedMore));
            Raise(nameof(PickText));
        };
        MoveEarlierCommand = new RelayCommand(o => Move(o as PageThumb, -1), o => o is PageThumb t && Docs.IndexOf(t) > 0);
        MoveLaterCommand = new RelayCommand(o => Move(o as PageThumb, 1), o => o is PageThumb t && Docs.IndexOf(t) < Docs.Count - 1);
        RemoveCommand = new RelayCommand(o =>
        {
            if (o is PageThumb t)
            {
                Docs.Remove(t);
                Forget(t.Doc);
            }
        });
    }

    /// <summary>The chosen PDFs (each shown by its first page).</summary>
    public ObservableCollection<PageThumb> Docs { get; } = [];

    public bool HasDocs => Docs.Count > 0;

    public bool NeedMore => Docs.Count == 1;

    public override string Explain => Loc.Get("Merge_Explain");

    public override string ActionText => Loc.Get("Action_Merge");

    public override string PickText => Loc.Get(HasDocs ? "Pick_MorePdfs" : "Pick_Pdfs");

    public override bool IsReady => Docs.Count >= 2;

    protected override bool PickMultiple => true;

    public ICommand MoveEarlierCommand { get; }

    public ICommand MoveLaterCommand { get; }

    public ICommand RemoveCommand { get; }

    private void Move(PageThumb? t, int by)
    {
        if (t is null)
        {
            return;
        }
        var i = Docs.IndexOf(t);
        var j = i + by;
        if (i >= 0 && j >= 0 && j < Docs.Count)
        {
            Docs.Move(i, j);
        }
    }

    public override async Task AcceptFilesAsync(IReadOnlyList<string> files)
    {
        foreach (var f in files)
        {
            var doc = await ImportPdfAsync(f);
            if (doc is null)
            {
                continue;
            }
            var thumb = new PageThumb(doc, 0) { Label = Loc.F("Pages_Count", doc.PageCount) };
            thumb.Load(120);
            Docs.Add(thumb);
        }
    }

    public override RunResult Run(Progress progress, CancellationToken ct)
    {
        var output = Output(Loc.F("Name_Merged", Docs[0].Doc.BaseName), ".pdf");
        PdfTools.Merge(Docs.Select(d => d.Doc.File).ToList(), output.TempPath, progress, ct);
        return new RunResult([output]);
    }
}

public enum SplitMode { Each, Ranges, Every, Extract }

/// <summary>One PDF into several, or some pages into a new one.</summary>
public sealed class SplitTool : SinglePdfTool
{
    private SplitMode _mode = SplitMode.Each;
    private string _ranges = "";
    private string? _rangeError;
    private int _every = 2;
    private List<IReadOnlyList<int>>? _parts;

    public SplitTool(MainViewModel main)
        : base(main, ToolKind.Split)
    {
        EveryLessCommand = new RelayCommand(() => Every--, () => Every > 1);
        EveryMoreCommand = new RelayCommand(() => Every++, () => Doc is null || Every < Doc.PageCount);
        ToggleCommand = new RelayCommand(o =>
        {
            if (o is PageThumb t)
            {
                t.IsSelected = !t.IsSelected;
                Raise(nameof(ExtractHint));
                Raise(nameof(IsReady));
            }
        });
    }

    public override string Explain => Loc.Get("Split_Explain");

    public override string ActionText => Loc.Get("Action_Split");

    public ObservableCollection<PageThumb> Pages { get; } = [];

    public ICommand ToggleCommand { get; }

    public ICommand EveryLessCommand { get; }

    public ICommand EveryMoreCommand { get; }

    public string EachText => Doc is null ? "" : Loc.F("Split_Each", Doc.PageCount);

    public string ExtractHint => Loc.F("Split_ExtractHint", Pages.Count(p => p.IsSelected));

    public SplitMode Mode
    {
        get => _mode;
        set
        {
            if (Set(ref _mode, value))
            {
                Raise(nameof(IsReady));
                if (value == SplitMode.Extract)
                {
                    LoadPages();
                }
            }
        }
    }

    public string Ranges
    {
        get => _ranges;
        set
        {
            if (Set(ref _ranges, value))
            {
                RangeError = null;
                Mode = SplitMode.Ranges;
            }
        }
    }

    public string? RangeError
    {
        get => _rangeError;
        set => Set(ref _rangeError, value);
    }

    public int Every
    {
        get => _every;
        set
        {
            var max = Math.Max(1, Doc?.PageCount ?? 1);
            if (Set(ref _every, Math.Clamp(value, 1, max)))
            {
                Mode = SplitMode.Every;
            }
        }
    }

    public override bool IsReady => HasDoc && (Mode != SplitMode.Extract || Pages.Any(p => p.IsSelected));

    protected override void OnDocChanged()
    {
        Pages.Clear();
        Raise(nameof(EachText));
        Raise(nameof(ExtractHint));
        if (Doc is not null)
        {
            _every = Math.Clamp(_every, 1, Math.Max(1, Doc.PageCount));
            Raise(nameof(Every));
            if (Mode == SplitMode.Extract)
            {
                LoadPages();
            }
        }
    }

    private void LoadPages()
    {
        if (Doc is null || Pages.Count > 0)
        {
            return;
        }
        var width = (int)Appearance.ThumbWidth(Main.Settings.IconSize);
        for (var i = 0; i < Doc.PageCount; i++)
        {
            var t = new PageThumb(Doc, i) { Label = Loc.F("Page_N", i + 1) };
            Pages.Add(t);
            t.Load(width);
        }
        Raise(nameof(ExtractHint));
    }

    public override async Task<bool> CheckBeforeRunAsync()
    {
        var n = Doc!.PageCount;
        try
        {
            _parts = Mode switch
            {
                SplitMode.Each => PageRanges.EachPage(n).Cast<IReadOnlyList<int>>().ToList(),
                SplitMode.Every => PageRanges.Chunks(n, Every).Cast<IReadOnlyList<int>>().ToList(),
                SplitMode.Extract => [Pages.Where(p => p.IsSelected).Select(p => p.Index).ToList()],
                _ => PageRanges.Parse(Ranges, n).Cast<IReadOnlyList<int>>().ToList(),
            };
            return true;
        }
        catch (PageRangeException e)
        {
            RangeError = MainViewModel.RangeText(e);
            await Main.ShowErrorAsync(RangeError);
            return false;
        }
    }

    public override RunResult Run(Progress progress, CancellationToken ct)
    {
        var doc = Doc!;
        var parts = _parts!;
        var outputs = parts.Select(p => Output(Loc.F("Name_Part", doc.BaseName, PageRanges.Describe(p)), ".pdf")).ToList();
        PdfTools.Split(doc.File, parts, i => outputs[i].TempPath, progress, ct);
        return new RunResult(outputs, Loc.F("Name_PartsFolder", doc.BaseName));
    }
}

/// <summary>Turning, removing and reordering pages.</summary>
public sealed class OrganizeTool : SinglePdfTool
{
    private PageThumb? _selected;

    public OrganizeTool(MainViewModel main)
        : base(main, ToolKind.Organize)
    {
        SelectCommand = new RelayCommand(o => Selected = o as PageThumb);
        RotateLeftCommand = new RelayCommand(() => Turn(-90), () => Selected is not null);
        RotateRightCommand = new RelayCommand(() => Turn(90), () => Selected is not null);
        MoveEarlierCommand = new RelayCommand(() => Move(-1), () => Selected is not null && Pages.IndexOf(Selected) > 0);
        MoveLaterCommand = new RelayCommand(() => Move(1), () => Selected is not null && Pages.IndexOf(Selected) < Pages.Count - 1);
        RemoveCommand = new RelayCommand(Remove, () => Selected is not null);
        ResetCommand = new RelayCommand(Reset, () => HasDoc);
    }

    public override string Explain => Loc.Get("Organize_Explain");

    public override string ActionText => Loc.Get("Action_Save");

    public ObservableCollection<PageThumb> Pages { get; } = [];

    public ICommand SelectCommand { get; }

    public ICommand RotateLeftCommand { get; }

    public ICommand RotateRightCommand { get; }

    public ICommand MoveEarlierCommand { get; }

    public ICommand MoveLaterCommand { get; }

    public ICommand RemoveCommand { get; }

    public ICommand ResetCommand { get; }

    public PageThumb? Selected
    {
        get => _selected;
        set
        {
            var old = _selected;
            if (Set(ref _selected, value))
            {
                if (old is not null)
                {
                    old.IsSelected = false;
                }
                if (value is not null)
                {
                    value.IsSelected = true;
                }
                Raise(nameof(HasSelection));
                Raise(nameof(SelectedText));
            }
        }
    }

    public bool HasSelection => Selected is not null;

    public string SelectedText => Selected is null ? Loc.Get("Organize_Hint") : Loc.F("Organize_Selected", Pages.IndexOf(Selected) + 1, Selected.Number);

    public override bool IsReady => HasDoc && Pages.Count > 0;

    protected override void OnDocChanged() => Reset();

    private void Reset()
    {
        Selected = null;
        Pages.Clear();
        if (Doc is null)
        {
            return;
        }
        var width = (int)Appearance.ThumbWidth(Main.Settings.IconSize);
        for (var i = 0; i < Doc.PageCount; i++)
        {
            var t = new PageThumb(Doc, i);
            Pages.Add(t);
            t.Load(width);
        }
        Relabel();
    }

    private void Relabel()
    {
        for (var i = 0; i < Pages.Count; i++)
        {
            Pages[i].Label = Loc.F("Organize_PageLabel", i + 1, Pages[i].Number);
        }
        Raise(nameof(SelectedText));
    }

    private void Turn(int degrees)
    {
        if (Selected is { } s)
        {
            s.Rotation = ((s.Rotation + degrees) % 360 + 360) % 360;
        }
    }

    private void Move(int by)
    {
        if (Selected is not { } s)
        {
            return;
        }
        var i = Pages.IndexOf(s);
        var j = i + by;
        if (j >= 0 && j < Pages.Count)
        {
            Pages.Move(i, j);
            Relabel();
        }
    }

    private void Remove()
    {
        if (Selected is not { } s)
        {
            return;
        }
        if (Pages.Count == 1)
        {
            Main.ShowToast(Loc.Get("Organize_KeepOne"));
            return;
        }
        var i = Pages.IndexOf(s);
        Pages.Remove(s);
        Selected = Pages.Count > 0 ? Pages[Math.Min(i, Pages.Count - 1)] : null;
        Relabel();
    }

    public override RunResult Run(Progress progress, CancellationToken ct)
    {
        var doc = Doc!;
        var plan = Pages.Select(p => new PagePlan(p.Index, p.Rotation)).ToList();
        var output = Output(Loc.F("Name_Organized", doc.BaseName), ".pdf");
        PdfTools.Organize(doc.File, plan, output.TempPath, ct);
        progress(1);
        return new RunResult([output]);
    }
}

/// <summary>Page numbers.</summary>
public sealed class NumbersTool : SinglePdfTool
{
    private NumberPosition _position = NumberPosition.BottomCenter;
    private NumberFormat _format = NumberFormat.Plain;
    private bool _skipFirst;
    private int _first = 1;

    public NumbersTool(MainViewModel main)
        : base(main, ToolKind.Numbers)
    {
        FirstLessCommand = new RelayCommand(() => First--, () => First > 0);
        FirstMoreCommand = new RelayCommand(() => First++, () => First < 9999);
    }

    public override string Explain => Loc.Get("Numbers_Explain");

    public override string ActionText => Loc.Get("Action_AddNumbers");

    public NumberPosition Position
    {
        get => _position;
        set => Set(ref _position, value);
    }

    public NumberFormat Format
    {
        get => _format;
        set => Set(ref _format, value);
    }

    public bool SkipFirst
    {
        get => _skipFirst;
        set => Set(ref _skipFirst, value);
    }

    public int First
    {
        get => _first;
        set => Set(ref _first, Math.Clamp(value, 0, 9999));
    }

    public ICommand FirstLessCommand { get; }

    public ICommand FirstMoreCommand { get; }

    public override RunResult Run(Progress progress, CancellationToken ct)
    {
        var doc = Doc!;
        var output = Output(Loc.F("Name_Numbered", doc.BaseName), ".pdf");
        var from = SkipFirst && doc.PageCount > 1 ? 1 : 0;
        Stamper.AddPageNumbers(doc.File, new PageNumbering(Position, Format, First, from), output.TempPath, progress, ct);
        return new RunResult([output]);
    }
}

/// <summary>A faint text on every page.</summary>
public sealed class WatermarkTool(MainViewModel main) : SinglePdfTool(main, ToolKind.Watermark)
{
    private string _text = Loc.Get("Watermark_Default");
    private uint _color = 0x808080;
    private double _opacity = 0.3;
    private bool _diagonal = true;

    public override string Explain => Loc.Get("Watermark_Explain");

    public override string ActionText => Loc.Get("Action_AddWatermark");

    public override bool IsReady => HasDoc && Text.Trim().Length > 0;

    public string Text
    {
        get => _text;
        set
        {
            if (Set(ref _text, value))
            {
                Raise(nameof(IsReady));
            }
        }
    }

    public uint Color
    {
        get => _color;
        set => Set(ref _color, value);
    }

    public double Opacity
    {
        get => _opacity;
        set => Set(ref _opacity, value);
    }

    public bool Diagonal
    {
        get => _diagonal;
        set
        {
            if (Set(ref _diagonal, value))
            {
                Raise(nameof(PreviewAngle));
            }
        }
    }

    /// <summary>The angle of the text on the preview (screen degrees, negative = upwards).</summary>
    public double PreviewAngle
    {
        get
        {
            if (!Diagonal || Doc is null)
            {
                return 0;
            }
            var (w, h) = Doc.PageSize(0);
            return -Math.Atan2(h, w) * 180 / Math.PI;
        }
    }

    protected override void OnDocChanged() => Raise(nameof(PreviewAngle));

    public override RunResult Run(Progress progress, CancellationToken ct)
    {
        var doc = Doc!;
        var output = Output(Loc.F("Name_Watermarked", doc.BaseName), ".pdf");
        Stamper.AddWatermark(doc.File, new Watermark(Text, Opacity, Color, Diagonal), output.TempPath, progress, ct);
        return new RunResult([output]);
    }
}
