// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using PdfEzermester.App.Localization;
using PdfEzermester.App.ViewModels.ToolPages;
using PdfEzermester.Core.Pdf;
using PdfEzermester.Core.Platform;

namespace PdfEzermester.App.ViewModels;

/// <summary>A result of a tool, still in the work folder: its file, the name to save it under, and its extension.</summary>
public sealed record OutputFile(string TempPath, string Name, string Extension);

/// <summary>The results of a tool, and the folder name used when there are several.</summary>
public sealed record RunResult(IReadOnlyList<OutputFile> Outputs, string? Subfolder = null);

/// <summary>
/// One open tool: its explanation, files, choices and the work behind its big button. The page layout (explanation,
/// file, choices, big button at the bottom) is the same for every tool; the choices differ.
/// </summary>
public abstract class ToolViewModel : ObservableObject, IDisposable
{
    private WorkDir? _work;
    private readonly List<PdfDoc> _docs = [];

    protected ToolViewModel(MainViewModel main, ToolKind kind)
    {
        Main = main;
        Kind = kind;
        RunCommand = new AsyncCommand(() => Main.RunToolAsync(this), () => IsReady && !Main.IsBusy);
        PickCommand = new AsyncCommand(PickAsync, () => !Main.IsBusy);
    }

    public static ToolViewModel Create(MainViewModel main, ToolKind kind) => kind switch
    {
        ToolKind.ImagesToPdf => new ImagesToPdfTool(main),
        ToolKind.WordToPdf or ToolKind.ExcelToPdf or ToolKind.PptToPdf => new OfficeToPdfTool(main, kind),
        ToolKind.PdfToImages => new PdfToImagesTool(main),
        ToolKind.PdfToWord or ToolKind.PdfToExcel or ToolKind.PdfToPpt => new PdfToOfficeTool(main, kind),
        ToolKind.Merge => new MergeTool(main),
        ToolKind.Split => new SplitTool(main),
        ToolKind.Organize => new OrganizeTool(main),
        ToolKind.Edit => new EditTool(main),
        ToolKind.Numbers => new NumbersTool(main),
        ToolKind.Watermark => new WatermarkTool(main),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public MainViewModel Main { get; }

    public ToolKind Kind { get; }

    public string Title => Kind.Title();

    public abstract string Explain { get; }

    /// <summary>What works and what does not (the Office conversions).</summary>
    public virtual string? Limits => null;

    public abstract string ActionText { get; }

    /// <summary>The big button can be pressed.</summary>
    public abstract bool IsReady { get; }

    /// <summary>Whether the big button sits at the bottom (the editor has its own).</summary>
    public virtual bool ShowsActionBar => true;

    /// <summary>Files dragged into the window go to this tool (not to the "what should I do with it" question).</summary>
    public virtual bool AcceptsDrops => true;

    /// <summary>The label of the button that chooses the file(s).</summary>
    public abstract string PickText { get; }

    /// <summary>The name used in error messages (the chosen file).</summary>
    public virtual string? MainFileName => null;

    public ICommand RunCommand { get; }

    public ICommand PickCommand { get; }

    protected WorkDir Work => _work ??= WorkDir.Create(Main.Services.Paths.WorkRoot);

    /// <summary>Runs in the background: the files go into the work folder.</summary>
    public abstract RunResult Run(Progress progress, CancellationToken ct);

    /// <summary>A last check on the UI thread before the work starts (for example a page range); false stops.</summary>
    public virtual Task<bool> CheckBeforeRunAsync() => Task.FromResult(true);

    /// <summary>Files chosen with the button or dragged into the window.</summary>
    public abstract Task AcceptFilesAsync(IReadOnlyList<string> files);

    /// <summary>Asked before leaving the tool; false keeps it open.</summary>
    public virtual Task<bool> ConfirmLeaveAsync() => Task.FromResult(true);

    protected virtual bool PickMultiple => false;

    private async Task PickAsync()
    {
        var files = PickFiles(Kind.Input(), PickMultiple);
        if (files.Count > 0)
        {
            await AcceptFilesAsync(files);
        }
    }

    /// <summary>The Windows file dialog, filtered to the right kind of file.</summary>
    public static IReadOnlyList<string> PickFiles(InputKind kind, bool multiple)
    {
        var dialog = new OpenFileDialog
        {
            Filter = kind.Filter(),
            Multiselect = multiple,
            CheckFileExists = true,
        };
        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FileNames : [];
    }

    /// <summary>
    /// Opens a PDF for the tool: checks it, asks for its password when it has one, and unlocks it into the work folder.
    /// Null when it is not usable (the user has been told) or the user gave up.
    /// </summary>
    protected async Task<PdfDoc?> ImportPdfAsync(string path)
    {
        var name = Path.GetFileName(path);
        if (!Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase) && !LooksLikePdf(path))
        {
            await Main.ShowErrorAsync(Loc.F("Error_NotPdf", name));
            return null;
        }
        string? password = null;
        while (true)
        {
            var pw = password;
            Exception? failure = null;
            var prepared = await Main.RunBusyAsync<PreparedPdf?>(Loc.Get("Busy_Loading"), (_, _) =>
            {
                try
                {
                    // The unlocked copy keeps the original name: the converters use it as the title.
                    return PdfTools.Prepare(path, pw, () => Path.Combine(Work.NewFolder(), name));
                }
                catch (PasswordNeededException e)
                {
                    failure = e;
                    return null;
                }
            }, cancellable: false, fileName: name);
            if (prepared is not null)
            {
                var doc = new PdfDoc(path, prepared.File, prepared.PageCount);
                _docs.Add(doc);
                return doc;
            }
            if (failure is not PasswordNeededException needed)
            {
                return null;
            }
            password = await Main.AskPasswordAsync(name, needed.Wrong);
            if (password is null)
            {
                return null;
            }
        }
    }

    protected void Forget(PdfDoc doc)
    {
        _docs.Remove(doc);
        doc.Dispose();
    }

    private static bool LooksLikePdf(string path)
    {
        try
        {
            using var s = File.OpenRead(path);
            var b = new byte[1024];
            var n = s.Read(b, 0, b.Length);
            return System.Text.Encoding.Latin1.GetString(b, 0, n).Contains("%PDF-", StringComparison.Ordinal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>A new result file in the work folder.</summary>
    protected OutputFile Output(string name, string extension) => new(Work.NewFile("result" + extension), name, extension);

    public virtual void Dispose()
    {
        foreach (var d in _docs)
        {
            d.Dispose();
        }
        _docs.Clear();
        _work?.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// <summary>A tool that works on one PDF: the file card, "Choose another PDF".</summary>
public abstract class SinglePdfTool(MainViewModel main, ToolKind kind) : ToolViewModel(main, kind)
{
    private PdfDoc? _doc;

    public PdfDoc? Doc
    {
        get => _doc;
        private set
        {
            if (Set(ref _doc, value))
            {
                Raise(nameof(HasDoc));
                Raise(nameof(PageCountText));
                Raise(nameof(IsReady));
                Raise(nameof(PickText));
                Raise(nameof(FirstPage));
                OnDocChanged();
            }
        }
    }

    public bool HasDoc => Doc is not null;

    public string PageCountText => Doc is null ? "" : Loc.F("Pages_Count", Doc.PageCount);

    public override string PickText => Loc.Get(HasDoc ? "Pick_OtherPdf" : "Pick_Pdf");

    public override bool IsReady => HasDoc;

    public override string? MainFileName => Doc?.Name;

    /// <summary>A picture of the first page for the file card.</summary>
    public PageThumb? FirstPage { get; private set; }

    public override async Task AcceptFilesAsync(IReadOnlyList<string> files)
    {
        var pdf = files.FirstOrDefault(f => Tools.KindOf(f) == InputKind.Pdf) ?? files[0];
        var doc = await ImportPdfAsync(pdf);
        if (doc is null)
        {
            return;
        }
        if (Doc is { } old)
        {
            Forget(old);
        }
        FirstPage = new PageThumb(doc, 0);
        FirstPage.Load(160);
        Doc = doc;
    }

    protected virtual void OnDocChanged()
    {
    }
}
