// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using PdfEzermester.App.Localization;
using PdfEzermester.Core.Pdf;
using PdfEzermester.Core.Platform;
using PdfEzermester.Core.Settings;
using PdfEzermester.Core.Util;

namespace PdfEzermester.App.ViewModels;

/// <summary>What the app needs everywhere.</summary>
public sealed class AppServices(AppPaths paths)
{
    public AppPaths Paths { get; } = paths;

    public SettingsStore Settings { get; } = new(paths.DataDir);
}

/// <summary>
/// The window's state: the page shown (home, a tool, the result, settings, about), the "please wait" cover with its
/// progress and stop button, the in-window questions and short messages.
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly Stack<object> _history = new();
    private object _content;
    private bool _isBusy;
    private string _busyText = "";
    private double _busyProgress = -1;
    private bool _busyCancellable;
    private CancellationTokenSource? _busyCts;
    private DialogViewModel? _dialog;
    private SignatureViewModel? _signature;
    private string? _toast;
    private CancellationTokenSource? _toastCts;

    public MainViewModel(AppServices services)
    {
        Services = services;
        Home = new HomeViewModel(this);
        _content = Home;
        BackCommand = new AsyncCommand(GoBackAsync, () => CanGoBack && !IsBusy);
        HomeCommand = new AsyncCommand(GoHomeAsync, () => !IsHome && !IsBusy);
        SettingsCommand = new RelayCommand(() => Open(new SettingsViewModel(this)), () => Content is not SettingsViewModel && !IsBusy);
        AboutCommand = new RelayCommand(() => Open(new AboutViewModel(this)), () => Content is not AboutViewModel && !IsBusy);
        CancelBusyCommand = new RelayCommand(() => _busyCts?.Cancel(), () => IsBusy && _busyCancellable);
    }

    public AppServices Services { get; }

    public AppSettings Settings => Services.Settings.Current;

    public HomeViewModel Home { get; }

    public object Content
    {
        get => _content;
        private set
        {
            if (Set(ref _content, value))
            {
                Raise(nameof(IsHome));
                Raise(nameof(CanGoBack));
                Raise(nameof(Title));
            }
        }
    }

    public bool IsHome => Content is HomeViewModel;

    public bool CanGoBack => !IsHome;

    public string Title => Content switch
    {
        ToolViewModel t => t.Title,
        SettingsViewModel => Loc.Get("Common_Settings"),
        AboutViewModel => Loc.Get("Common_About"),
        ResultViewModel => Loc.Get("Result_Title"),
        _ => Loc.Get("App_Name"),
    };

    public ICommand BackCommand { get; }

    public ICommand HomeCommand { get; }

    public ICommand SettingsCommand { get; }

    public ICommand AboutCommand { get; }

    public ICommand CancelBusyCommand { get; }

    /// <summary>Moves the keyboard focus to the new page (set by the window).</summary>
    public Action? FocusContent { get; set; }

    public void RefreshTitle() => Raise(nameof(Title));

    // ----- Navigation -----

    public void Open(object page)
    {
        _history.Push(Content);
        Content = page;
        FocusContent?.Invoke();
    }

    /// <summary>Replaces the current page (the result page replaces its tool, so "Back" goes home).</summary>
    public void Replace(object page)
    {
        Dispose(Content);
        Content = page;
        FocusContent?.Invoke();
    }

    public async Task GoBackAsync()
    {
        if (Content is ToolViewModel tool && !await tool.ConfirmLeaveAsync())
        {
            return;
        }
        Dispose(Content);
        Content = _history.Count > 0 ? _history.Pop() : Home;
        FocusContent?.Invoke();
    }

    public async Task GoHomeAsync()
    {
        if (Content is ToolViewModel tool && !await tool.ConfirmLeaveAsync())
        {
            return;
        }
        Dispose(Content);
        while (_history.Count > 0)
        {
            Dispose(_history.Pop());
        }
        Content = Home;
        FocusContent?.Invoke();
    }

    private static void Dispose(object page)
    {
        if (page is IDisposable d)
        {
            d.Dispose();
        }
    }

    public ToolViewModel OpenTool(ToolKind kind)
    {
        var tool = ToolViewModel.Create(this, kind);
        if (Content is ResultViewModel)
        {
            Replace(tool);
        }
        else
        {
            Open(tool);
        }
        return tool;
    }

    // ----- Busy cover -----

    public bool IsBusy
    {
        get => _isBusy;
        private set => Set(ref _isBusy, value);
    }

    public string BusyText
    {
        get => _busyText;
        private set => Set(ref _busyText, value);
    }

    /// <summary>0..1, or below 0 when the length of the work is unknown.</summary>
    public double BusyProgress
    {
        get => _busyProgress;
        private set
        {
            if (Set(ref _busyProgress, value))
            {
                Raise(nameof(BusyIndeterminate));
                Raise(nameof(BusyPercent));
            }
        }
    }

    public bool BusyIndeterminate => BusyProgress < 0;

    public double BusyPercent => Math.Max(0, BusyProgress) * 100;

    public bool BusyCancellable
    {
        get => _busyCancellable;
        private set => Set(ref _busyCancellable, value);
    }

    /// <summary>
    /// Runs <paramref name="work"/> in the background behind the "please wait" cover. Errors are shown to the user
    /// and give the default value; so does stopping.
    /// </summary>
    public async Task<T?> RunBusyAsync<T>(string text, Func<Progress, CancellationToken, T> work, bool cancellable = true, string? fileName = null)
    {
        using var cts = new CancellationTokenSource();
        _busyCts = cts;
        BusyText = text;
        BusyProgress = -1;
        BusyCancellable = cancellable;
        IsBusy = true;
        var dispatcher = Application.Current.Dispatcher;
        var lastReport = DateTime.MinValue;
        void Report(double f)
        {
            if ((DateTime.UtcNow - lastReport).TotalMilliseconds < 80 && f < 1)
            {
                return;
            }
            lastReport = DateTime.UtcNow;
            dispatcher.BeginInvoke(() =>
            {
                if (IsBusy)
                {
                    BusyProgress = Math.Clamp(f, 0, 1);
                }
            });
        }
        try
        {
            return await Task.Run(() => work(Report, cts.Token), cts.Token);
        }
        catch (OperationCanceledException)
        {
            return default;
        }
        catch (Exception e)
        {
            IsBusy = false;
            await ShowErrorAsync(e, fileName);
            return default;
        }
        finally
        {
            IsBusy = false;
            _busyCts = null;
        }
    }

    public Task RunBusyAsync(string text, Action<Progress, CancellationToken> work, bool cancellable = true, string? fileName = null) =>
        RunBusyAsync<bool>(text, (p, ct) =>
        {
            work(p, ct);
            return true;
        }, cancellable, fileName);

    // ----- Questions and messages -----

    public DialogViewModel? Dialog
    {
        get => _dialog;
        private set
        {
            if (Set(ref _dialog, value))
            {
                Raise(nameof(HasDialog));
            }
        }
    }

    public bool HasDialog => Dialog is not null;

    public SignatureViewModel? Signature
    {
        get => _signature;
        private set
        {
            if (Set(ref _signature, value))
            {
                Raise(nameof(HasSignature));
            }
        }
    }

    public bool HasSignature => Signature is not null;

    public async Task<(bool Ok, int Choice, string Input)> ShowDialogAsync(DialogViewModel dialog)
    {
        // One question at a time: a new one waits for the one on screen.
        while (Dialog is { } open)
        {
            await open.Result;
        }
        Dialog = dialog;
        try
        {
            return await dialog.Result;
        }
        finally
        {
            Dialog = null;
            FocusContent?.Invoke();
        }
    }

    public async Task<bool> AskAsync(string title, string text, string yes, string? no = null, bool danger = false) =>
        (await ShowDialogAsync(new DialogViewModel(title, text, yes, no ?? Loc.Get("Common_Cancel"), danger))).Ok;

    public Task ShowMessageAsync(string title, string text) =>
        ShowDialogAsync(new DialogViewModel(title, text, Loc.Get("Common_Ok")));

    public Task ShowErrorAsync(string text) => ShowMessageAsync(Loc.Get("Error_Title"), text);

    public Task ShowErrorAsync(Exception e, string? fileName = null)
    {
        if (ErrorText(e, fileName) is not { } text)
        {
            return Task.CompletedTask;
        }
        return ShowErrorAsync(text);
    }

    public async Task<string?> AskPasswordAsync(string fileName, bool wrong)
    {
        var dialog = new DialogViewModel(Loc.Get("Password_Title"), Loc.F("Password_Text", fileName), Loc.Get("Common_Ok"),
            Loc.Get("Common_Cancel"), inputLabel: Loc.Get("Password_Label"), password: true)
        {
            Error = wrong ? Loc.Get("Password_Wrong") : null,
        };
        var (ok, _, input) = await ShowDialogAsync(dialog);
        return ok ? input : null;
    }

    public async Task<string?> AskTextAsync(string title, string label, string initial)
    {
        var (ok, _, input) = await ShowDialogAsync(new DialogViewModel(title, "", Loc.Get("Common_Ok"), Loc.Get("Common_Cancel"),
            inputLabel: label, input: initial, multiline: true));
        return ok && input.Trim().Length > 0 ? input.TrimEnd() : null;
    }

    /// <summary>A choice among big buttons; -1 when the user cancels.</summary>
    public async Task<int> ChooseAsync(string title, string text, IReadOnlyList<string> choices)
    {
        var (ok, choice, _) = await ShowDialogAsync(new DialogViewModel(title, text, Loc.Get("Common_Ok"), Loc.Get("Common_Cancel"), choices: choices));
        return ok ? choice : -1;
    }

    public async Task<(byte[]? Png, bool Remember)> DrawSignatureAsync(bool remember)
    {
        var pad = new SignatureViewModel(File.Exists(Services.Paths.SignatureFile), remember);
        Signature = pad;
        try
        {
            return await pad.Result;
        }
        finally
        {
            Signature = null;
            FocusContent?.Invoke();
        }
    }

    public string? Toast
    {
        get => _toast;
        private set
        {
            if (Set(ref _toast, value))
            {
                Raise(nameof(HasToast));
            }
        }
    }

    public bool HasToast => Toast is not null;

    public async void ShowToast(string text)
    {
        _toastCts?.Cancel();
        var cts = new CancellationTokenSource();
        _toastCts = cts;
        Toast = text;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cts.Token);
            Toast = null;
        }
        catch (TaskCanceledException)
        {
        }
    }

    /// <summary>The message for an error, in plain words; null when nothing should be shown (the user stopped it).</summary>
    public static string? ErrorText(Exception e, string? fileName)
    {
        var name = fileName ?? "";
        return e switch
        {
            OperationCanceledException => null,
            AggregateException { InnerException: { } inner } => ErrorText(inner, fileName),
            UserMessageException m => m.Message,
            PasswordNeededException => Loc.Get("Error_BadPdf"),
            NotAPdfException => Loc.Get("Error_BadPdf"),
            TooLargeException or OutOfMemoryException or InsufficientMemoryException => Loc.Get("Error_TooLarge"),
            UnsupportedImageException => Loc.Get("Error_BadImage"),
            PageRangeException r => RangeText(r),
            Core.Office.OfficeException o => o.Problem switch
            {
                Core.Office.OfficeProblem.OldFormat => Loc.F("Error_OldFormat", name),
                Core.Office.OfficeProblem.Encrypted => Loc.F("Error_OfficeEncrypted", name),
                Core.Office.OfficeProblem.NotOffice => Loc.F("Error_WrongType", name),
                Core.Office.OfficeProblem.TooLarge => Loc.Get("Error_TooLarge"),
                Core.Office.OfficeProblem.Empty => Loc.Get("Error_NoOutput"),
                _ => Loc.Get("Error_BadOffice"),
            },
            IOException or UnauthorizedAccessException => Loc.Get("Error_Io"),
            _ => Unexpected(e),
        };
    }

    private static string Unexpected(Exception e)
    {
        App.Log(e);
        return Loc.Get("Error_General");
    }

    public static string RangeText(PageRangeException e) => e switch
    {
        EmptyPageRangeException => Loc.Get("Range_ErrorEmpty"),
        PageOutOfRangeException o => Loc.F("Range_ErrorOut", o.PageCount),
        _ => Loc.Get("Range_ErrorInvalid"),
    };

    // ----- Running a tool and saving its results -----

    public async Task RunToolAsync(ToolViewModel tool)
    {
        if (!await tool.CheckBeforeRunAsync())
        {
            return;
        }
        var result = await RunBusyAsync(Loc.Get("Busy_Working"), tool.Run, cancellable: true, fileName: tool.MainFileName);
        if (result is null)
        {
            return;
        }
        if (result.Outputs.Count == 0)
        {
            await ShowErrorAsync(Loc.Get("Error_NoOutput"));
            return;
        }
        var saved = await SaveAsync(result);
        if (saved is null)
        {
            return;
        }
        Replace(new ResultViewModel(this, tool.Kind, saved.Value.Files, saved.Value.Folder, saved.Value.Chosen));
    }

    /// <summary>Moves the results from the work folder to Downloads › PDF Ezermester (or where the user chooses).</summary>
    private async Task<(IReadOnlyList<string> Files, string Folder, bool Chosen)?> SaveAsync(RunResult result)
    {
        string folder;
        var chosen = false;
        if (Settings.AskWhereToSave)
        {
            chosen = true;
            if (result.Outputs.Count == 1)
            {
                var o = result.Outputs[0];
                var dialog = new SaveFileDialog
                {
                    FileName = FileNames.Safe(o.Name) + o.Extension,
                    DefaultExt = o.Extension,
                    Filter = $"{o.Extension.TrimStart('.').ToUpperInvariant()}|*{o.Extension}",
                    InitialDirectory = ExistingOrDefaultFolder(),
                    OverwritePrompt = true,
                };
                if (dialog.ShowDialog(Application.Current.MainWindow) != true)
                {
                    return null;
                }
                var target = dialog.FileName;
                return await MoveAllAsync([(o, target)], Path.GetDirectoryName(target)!, chosen);
            }
            var folderDialog = new OpenFolderDialog { Title = Loc.Get("Save_FolderTitle"), InitialDirectory = ExistingOrDefaultFolder() };
            if (folderDialog.ShowDialog(Application.Current.MainWindow) != true)
            {
                return null;
            }
            folder = folderDialog.FolderName;
        }
        else
        {
            folder = Services.Paths.DefaultOutputDir;
        }
        try
        {
            Directory.CreateDirectory(folder);
            if (result.Outputs.Count > 1 && result.Subfolder is { } sub)
            {
                folder = FileNames.UniqueFolder(folder, sub);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await ShowErrorAsync(e);
            return null;
        }
        var plan = new List<(OutputFile, string)>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in result.Outputs)
        {
            var target = FileNames.Unique(folder, o.Name, o.Extension);
            for (var i = 2; !taken.Add(target); i++)
            {
                target = FileNames.Unique(folder, $"{o.Name} ({i})", o.Extension);
            }
            plan.Add((o, target));
        }
        return await MoveAllAsync(plan, folder, chosen);
    }

    private async Task<(IReadOnlyList<string> Files, string Folder, bool Chosen)?> MoveAllAsync(List<(OutputFile Output, string Target)> plan, string folder, bool chosen)
    {
        var ok = await RunBusyAsync(Loc.Get("Busy_Saving"), (p, _) =>
        {
            for (var i = 0; i < plan.Count; i++)
            {
                File.Move(plan[i].Output.TempPath, plan[i].Target, overwrite: true);
                p((i + 1.0) / plan.Count);
            }
            return true;
        }, cancellable: false);
        return ok ? (plan.Select(p => p.Target).ToList(), folder, chosen) : null;
    }

    private string ExistingOrDefaultFolder()
    {
        var d = Services.Paths.DefaultOutputDir;
        return Directory.Exists(d) ? d : Path.GetDirectoryName(d) ?? d;
    }

    // ----- Files from outside (dragged into the window, "Open with", command line) -----

    public async Task HandleIncomingAsync(IReadOnlyList<string> paths)
    {
        var files = paths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0 || IsBusy)
        {
            return;
        }
        if (HasDialog || HasSignature)
        {
            return;
        }
        if (Content is ToolViewModel open && open.AcceptsDrops)
        {
            await open.AcceptFilesAsync(files);
            return;
        }
        var old = files.FirstOrDefault(Tools.IsOldOffice);
        var kinds = files.Select(Tools.KindOf).ToList();
        if (kinds.All(k => k is null))
        {
            await ShowErrorAsync(old is not null ? Loc.F("Error_OldFormat", Path.GetFileName(old)) : Loc.F("Error_Unknown", Path.GetFileName(files[0])));
            return;
        }
        var known = kinds.Where(k => k is not null).Select(k => k!.Value).Distinct().ToList();
        if (known.Count > 1)
        {
            await ShowErrorAsync(Loc.Get("Error_IncomingMixed"));
            return;
        }
        var kind = known[0];
        var usable = files.Where((_, i) => kinds[i] == kind).ToList();
        ToolKind? tool = kind switch
        {
            InputKind.Images => ToolKind.ImagesToPdf,
            InputKind.Word => ToolKind.WordToPdf,
            InputKind.Excel => ToolKind.ExcelToPdf,
            InputKind.Ppt => ToolKind.PptToPdf,
            _ when usable.Count > 1 => ToolKind.Merge,
            _ => null,
        };
        if (tool is null)
        {
            var options = Tools.For(InputKind.Pdf).Where(t => t != ToolKind.Merge).ToList();
            var text = usable.Count == 1 ? Path.GetFileName(usable[0]) : Loc.F("Incoming_Many", usable.Count);
            var choice = await ChooseAsync(Loc.Get("Incoming_Title"), text, options.Select(t => t.Title()).ToList());
            if (choice < 0)
            {
                return;
            }
            tool = options[choice];
        }
        if (Content is not HomeViewModel)
        {
            await GoHomeAsync();
            if (Content is not HomeViewModel)
            {
                return;
            }
        }
        var t = OpenTool(tool.Value);
        await t.AcceptFilesAsync(usable);
    }
}

/// <summary>An error whose message is already written for the user.</summary>
public sealed class UserMessageException(string message) : Exception(message);
