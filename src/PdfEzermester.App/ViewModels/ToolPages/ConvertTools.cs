// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using PdfEzermester.App.Localization;
using PdfEzermester.Core.Convert;
using PdfEzermester.Core.Office;
using PdfEzermester.Core.Pdf;
using PdfEzermester.Core.Render;
using PdfEzermester.Core.Util;

namespace PdfEzermester.App.ViewModels.ToolPages;

/// <summary>Word, Excel or PowerPoint to PDF, with the app's own converter.</summary>
public sealed class OfficeToPdfTool(MainViewModel main, ToolKind kind) : ToolViewModel(main, kind)
{
    private string? _file;
    private bool _gridlines;
    private bool _fitWidth = true;

    public string? File
    {
        get => _file;
        private set
        {
            if (Set(ref _file, value))
            {
                Raise(nameof(HasFile));
                Raise(nameof(FileName));
                Raise(nameof(IsReady));
                Raise(nameof(PickText));
            }
        }
    }

    public bool HasFile => File is not null;

    public string FileName => File is null ? "" : Path.GetFileName(File);

    public Badge FileBadge => Kind switch
    {
        ToolKind.WordToPdf => Badge.Word,
        ToolKind.ExcelToPdf => Badge.Excel,
        _ => Badge.Ppt,
    };

    public bool IsExcel => Kind == ToolKind.ExcelToPdf;

    public bool Gridlines
    {
        get => _gridlines;
        set => Set(ref _gridlines, value);
    }

    public bool FitWidth
    {
        get => _fitWidth;
        set => Set(ref _fitWidth, value);
    }

    private string Prefix => Kind switch
    {
        ToolKind.WordToPdf => "WordToPdf",
        ToolKind.ExcelToPdf => "ExcelToPdf",
        _ => "PptToPdf",
    };

    public override string Explain => Loc.Get(Prefix + "_Explain");

    public override string? Limits => Loc.Get(Prefix + "_Limits");

    public override string ActionText => Loc.Get("Action_MakePdf");

    public override string PickText => Loc.Get(HasFile ? "Pick_OtherFile" : Kind switch
    {
        ToolKind.WordToPdf => "Pick_Word",
        ToolKind.ExcelToPdf => "Pick_Excel",
        _ => "Pick_Ppt",
    });

    public override bool IsReady => HasFile;

    public override string? MainFileName => FileName;

    public override async Task AcceptFilesAsync(IReadOnlyList<string> files)
    {
        var wanted = Kind.Input();
        var file = files.FirstOrDefault(f => Tools.KindOf(f) == wanted);
        if (file is null)
        {
            var name = Path.GetFileName(files[0]);
            await Main.ShowErrorAsync(Tools.IsOldOffice(files[0]) ? Loc.F("Error_OldFormat", name) : Loc.F("Error_WrongType", name));
            return;
        }
        File = file;
    }

    public override RunResult Run(Progress progress, CancellationToken ct)
    {
        var output = Output(Path.GetFileNameWithoutExtension(File!), ".pdf");
        switch (Kind)
        {
            case ToolKind.WordToPdf:
                OfficeToPdf.WordToPdf(File!, output.TempPath, progress, ct);
                break;
            case ToolKind.ExcelToPdf:
                OfficeToPdf.ExcelToPdf(File!, output.TempPath,
                    new ExcelOptions(Gridlines, FitWidth, Loc.Instance.Culture, Loc.Get("Bool_True"), Loc.Get("Bool_False")), progress, ct);
                break;
            default:
                OfficeToPdf.PowerPointToPdf(File!, output.TempPath, progress, ct);
                break;
        }
        return new RunResult([output]);
    }
}

/// <summary>PDF to Word, Excel or PowerPoint.</summary>
public sealed class PdfToOfficeTool(MainViewModel main, ToolKind kind) : SinglePdfTool(main, kind)
{
    private bool _oneSheet = true;
    private bool _notes = true;

    public bool IsExcel => Kind == ToolKind.PdfToExcel;

    public bool IsPpt => Kind == ToolKind.PdfToPpt;

    public bool OneSheet
    {
        get => _oneSheet;
        set => Set(ref _oneSheet, value);
    }

    public bool Notes
    {
        get => _notes;
        set => Set(ref _notes, value);
    }

    private string Prefix => Kind switch
    {
        ToolKind.PdfToWord => "PdfToWord",
        ToolKind.PdfToExcel => "PdfToExcel",
        _ => "PdfToPpt",
    };

    public override string Explain => Loc.Get(Prefix + "_Explain");

    public override string? Limits => Loc.Get(Prefix + "_Limits");

    public override string ActionText => Loc.Get("Action_Convert");

    public override RunResult Run(Progress progress, CancellationToken ct)
    {
        var doc = Doc!;
        switch (Kind)
        {
            case ToolKind.PdfToWord:
            {
                var output = Output(doc.BaseName, ".docx");
                PdfToOffice.ToWord(doc.File, output.TempPath, progress, ct);
                return new RunResult([output]);
            }
            case ToolKind.PdfToExcel:
            {
                var output = Output(doc.BaseName, ".xlsx");
                PdfToOffice.ToExcel(doc.File, output.TempPath, OneSheet, Loc.Get("Sheet_PageName"), progress, ct);
                return new RunResult([output]);
            }
            default:
            {
                var output = Output(doc.BaseName, ".pptx");
                PdfToOffice.ToPowerPoint(doc.File, output.TempPath, Notes, progress, ct);
                return new RunResult([output]);
            }
        }
    }
}

/// <summary>Pages as pictures.</summary>
public sealed class PdfToImagesTool(MainViewModel main) : SinglePdfTool(main, ToolKind.PdfToImages)
{
    private bool _allPages = true;
    private string _ranges = "";
    private string? _rangeError;
    private ImageFormatChoice _format = ImageFormatChoice.Jpeg;
    private bool _high;

    public override string Explain => Loc.Get("PdfToImages_Explain");

    public override string ActionText => Loc.Get("Action_Convert");

    public string AllPagesText => Doc is null ? "" : Loc.F("Pages_All", Doc.PageCount);

    protected override void OnDocChanged() => Raise(nameof(AllPagesText));

    public bool AllPages
    {
        get => _allPages;
        set => Set(ref _allPages, value);
    }

    public string Ranges
    {
        get => _ranges;
        set
        {
            if (Set(ref _ranges, value))
            {
                RangeError = null;
                if (value.Length > 0)
                {
                    AllPages = false;
                }
            }
        }
    }

    public string? RangeError
    {
        get => _rangeError;
        set => Set(ref _rangeError, value);
    }

    public ImageFormatChoice Format
    {
        get => _format;
        set => Set(ref _format, value);
    }

    /// <summary>300 dpi (printing) instead of 150 dpi.</summary>
    public bool High
    {
        get => _high;
        set => Set(ref _high, value);
    }

    private List<int>? _pages;

    public override async Task<bool> CheckBeforeRunAsync()
    {
        try
        {
            _pages = AllPages ? Enumerable.Range(0, Doc!.PageCount).ToList() : PageRanges.Parse(Ranges, Doc!.PageCount).SelectMany(p => p).Distinct().ToList();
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
        var pages = _pages!;
        var ext = PdfToImages.Extension(Format);
        var outputs = pages.ToDictionary(p => p, p => Output(Loc.F("Name_PageImage", doc.BaseName, p + 1), ext));
        PdfToImages.Convert(doc.File, pages, High ? 300 : 150, Format, p => outputs[p].TempPath, progress, ct);
        return new RunResult(pages.Select(p => outputs[p]).ToList(), Loc.F("Name_ImagesFolder", doc.BaseName));
    }
}
