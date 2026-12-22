// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Reflection;
using System.Windows.Input;
using PdfEzermester.App.Localization;
using PdfEzermester.Core.Platform;
using PdfEzermester.Core.Settings;

namespace PdfEzermester.App.ViewModels;

/// <summary>A tile of the home page.</summary>
public sealed class ToolTile(ToolKind kind, ICommand open)
{
    public ToolKind Kind { get; } = kind;

    public string Title => Kind.Title();

    public string Subtitle => Kind.Subtitle();

    public Badge? From => Kind.Badges()?.From;

    public Badge? To => Kind.Badges()?.To;

    public bool HasBadges => Kind.Badges() is not null;

    public ICommand Open { get; } = open;
}

public sealed class ToolGroupView(string title, IReadOnlyList<ToolTile> tools)
{
    public string Title { get; } = title;

    public IReadOnlyList<ToolTile> Tools { get; } = tools;
}

/// <summary>The home page: the tools in three groups.</summary>
public sealed class HomeViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public HomeViewModel(MainViewModel main)
    {
        _main = main;
        Loc.Instance.PropertyChanged += (_, _) => Build();
        Build();
    }

    public IReadOnlyList<ToolGroupView> Groups { get; private set; } = [];

    private void Build()
    {
        var open = new RelayCommand(o =>
        {
            if (o is ToolKind k)
            {
                _main.OpenTool(k);
            }
        });
        Groups = Enum.GetValues<ToolGroup>()
            .Select(g => new ToolGroupView(Loc.Get("Group_" + g), Tools.All.Where(t => t.Group() == g).Select(t => new ToolTile(t, open)).ToList()))
            .ToList();
        Raise(nameof(Groups));
    }
}

/// <summary>"Done": where the results are, and buttons to open them.</summary>
public sealed class ResultViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public ResultViewModel(MainViewModel main, ToolKind kind, IReadOnlyList<string> files, string folder, bool chosen)
    {
        _main = main;
        Kind = kind;
        Files = files;
        Folder = folder;
        SavedText = files.Count == 1 ? Loc.Get("Result_SavedOne") : Loc.F("Result_SavedMany", files.Count);
        WhereText = Loc.F("Result_Where", FriendlyFolder(folder, main.Services.Paths));
        Shown = files.Take(6).Select(Path.GetFileName).ToList()!;
        MoreText = files.Count > 6 ? Loc.F("Result_AndMore", files.Count - 6) : "";
        OpenCommand = new RelayCommand(Open);
        OpenFolderCommand = new RelayCommand(() => Shell.ShowInFolder(Files[0]));
        AgainCommand = new RelayCommand(() => _main.OpenTool(Kind));
        HomeCommand = new AsyncCommand(_main.GoHomeAsync);
    }

    public ToolKind Kind { get; }

    public IReadOnlyList<string> Files { get; }

    public string Folder { get; }

    public string SavedText { get; }

    public string WhereText { get; }

    public IReadOnlyList<string> Shown { get; }

    public string MoreText { get; }

    public string AgainText => Loc.Get("Result_Again") + ": " + Kind.Title();

    public ICommand OpenCommand { get; }

    public ICommand OpenFolderCommand { get; }

    public ICommand AgainCommand { get; }

    public ICommand HomeCommand { get; }

    private void Open()
    {
        // Several pictures or parts: the folder shows them all.
        if (Files.Count > 1)
        {
            Shell.ShowInFolder(Files[0]);
            return;
        }
        if (!Shell.Open(Files[0]))
        {
            _ = _main.ShowErrorAsync(Loc.Get("Error_CannotOpenResult"));
        }
    }

    /// <summary>"Downloads › PDF Ezermester" instead of a long path when it is there.</summary>
    public static string FriendlyFolder(string folder, AppPaths paths)
    {
        var downloads = paths.IsTestMode ? Path.GetDirectoryName(paths.DefaultOutputDir)! : AppPaths.DownloadsFolder();
        var full = Path.GetFullPath(folder).TrimEnd('\\');
        var root = Path.GetFullPath(downloads).TrimEnd('\\');
        if (full.Equals(root, StringComparison.OrdinalIgnoreCase) || full.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
        {
            var rest = full[root.Length..].Trim('\\');
            var parts = new List<string> { Loc.Get("Result_Downloads") };
            parts.AddRange(rest.Split('\\', StringSplitOptions.RemoveEmptyEntries));
            return string.Join(" › ", parts);
        }
        return full;
    }
}

/// <summary>Opening files and folders with Windows.</summary>
public static class Shell
{
    public static bool Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    /// <summary>Opens Explorer with the file selected.</summary>
    public static void ShowInFolder(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
            }
            else if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = false })?.Dispose();
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }
}

public sealed record Option<T>(T Value, string Text);

/// <summary>The settings page: every change applies at once.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public SettingsViewModel(MainViewModel main)
    {
        _main = main;
        SmallerCommand = new RelayCommand(() => TextPercent -= 10, () => TextPercent > (int)Math.Round(AppSettings.MinTextScale * 100));
        LargerCommand = new RelayCommand(() => TextPercent += 10, () => TextPercent < (int)Math.Round(AppSettings.MaxTextScale * 100));
        ResetTextCommand = new RelayCommand(() => TextPercent = 100, () => TextPercent != 100);
        OpenFolderCommand = new RelayCommand(() =>
        {
            Directory.CreateDirectory(_main.Services.Paths.DefaultOutputDir);
            Shell.ShowInFolder(_main.Services.Paths.DefaultOutputDir);
        });
        AboutCommand = main.AboutCommand;
        Loc.Instance.PropertyChanged += (_, _) => RaiseAll();
    }

    private AppSettings S => _main.Settings;

    private void Change(Action<AppSettings> change, string name)
    {
        _main.Services.Settings.Update(change);
        Raise(name);
    }

    public int TextPercent
    {
        get => (int)Math.Round(S.ClampedTextScale * 100);
        set
        {
            var v = Math.Clamp(value, (int)(AppSettings.MinTextScale * 100), (int)(AppSettings.MaxTextScale * 100));
            Change(s => s.TextScale = v / 100.0, nameof(TextPercent));
            Raise(nameof(TextPercentText));
        }
    }

    public string TextPercentText => Loc.F("Settings_TextSizeValue", TextPercent);

    public TextWeight Weight
    {
        get => S.TextWeight;
        set => Change(s => s.TextWeight = value, nameof(Weight));
    }

    public IconSize IconSize
    {
        get => S.IconSize;
        set => Change(s => s.IconSize = value, nameof(IconSize));
    }

    public ThemeChoice Theme
    {
        get => S.Theme;
        set => Change(s => s.Theme = value, nameof(Theme));
    }

    public string Language
    {
        get => S.Language;
        set
        {
            Change(s => s.Language = value, nameof(Language));
            Loc.Instance.SetLanguage(value);
            _main.RefreshTitle();
        }
    }

    public bool AskWhere
    {
        get => S.AskWhereToSave;
        set
        {
            Change(s => s.AskWhereToSave = value, nameof(AskWhere));
            Raise(nameof(SavingText));
        }
    }

    public string SavingText => AskWhere
        ? Loc.Get("Settings_AskWhereOn")
        : Loc.F("Settings_AskWhereOff", ResultViewModel.FriendlyFolder(_main.Services.Paths.DefaultOutputDir, _main.Services.Paths));

    public bool OpenWith
    {
        get => S.OpenWithMenu;
        set
        {
            Change(s => s.OpenWithMenu = value, nameof(OpenWith));
            App.ApplyOpenWithMenu(_main.Services);
        }
    }

    public bool IsTestMode => _main.Services.Paths.IsTestMode;

    public ICommand SmallerCommand { get; }

    public ICommand LargerCommand { get; }

    public ICommand ResetTextCommand { get; }

    public ICommand OpenFolderCommand { get; }

    public ICommand AboutCommand { get; }
}

/// <summary>Version, privacy, licences.</summary>
public sealed class AboutViewModel : ObservableObject
{
    private string? _shownText;

    public AboutViewModel(MainViewModel main)
    {
        ShowLicensesCommand = new RelayCommand(() => ShownText = ShownText == Notices ? null : Notices);
        ShowGplCommand = new RelayCommand(() => ShownText = ShownText == Gpl ? null : Gpl);
    }

    public static string VersionNumber =>
        typeof(AboutViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(AboutViewModel).Assembly.GetName().Version?.ToString(3) ?? "";

    public string Version => Loc.F("About_Version", VersionNumber);

    public ICommand ShowLicensesCommand { get; }

    public ICommand ShowGplCommand { get; }

    /// <summary>The licence text that is open, if any.</summary>
    public string? ShownText
    {
        get => _shownText;
        private set => Set(ref _shownText, value);
    }

    private static string Notices => Resource("PdfEzermester.App.THIRD_PARTY_NOTICES.md");

    private static string Gpl => Resource("PdfEzermester.App.LICENSE");

    private static string Resource(string name)
    {
        using var stream = typeof(AboutViewModel).Assembly.GetManifestResourceStream(name);
        if (stream is null)
        {
            return "";
        }
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
