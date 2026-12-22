// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;

namespace PdfEzermester.Core.Platform;

/// <summary>
/// Where the app keeps its things. Normally: settings in %LOCALAPPDATA%\PdfEzermester, results in Downloads › PDF
/// Ezermester, work copies in %TEMP%\PdfEzermester. In test mode (<c>--data-dir</c>) everything stays in that folder.
/// </summary>
public sealed class AppPaths
{
    public const string FolderName = "PDF Ezermester";

    private AppPaths(string dataDir, string workRoot, string outputDir, bool testMode)
    {
        DataDir = dataDir;
        WorkRoot = workRoot;
        DefaultOutputDir = outputDir;
        IsTestMode = testMode;
    }

    public string DataDir { get; }

    public string WorkRoot { get; }

    /// <summary>Downloads › PDF Ezermester (Downloads, unlike Documents, is not uploaded by OneDrive's folder backup).</summary>
    public string DefaultOutputDir { get; }

    /// <summary>Started with <c>--data-dir</c>: nothing outside that folder is touched (no registry, no Downloads).</summary>
    public bool IsTestMode { get; }

    public string LogsDir => Path.Combine(DataDir, "logs");

    public string SignatureFile => Path.Combine(DataDir, "signature.png");

    public static AppPaths Default(string? dataDirOverride)
    {
        if (!string.IsNullOrEmpty(dataDirOverride))
        {
            var root = Path.GetFullPath(dataDirOverride);
            return new AppPaths(root, Path.Combine(root, "work"), Path.Combine(root, "Downloads", FolderName), testMode: true);
        }
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new AppPaths(Path.Combine(local, "PdfEzermester"), Path.Combine(Path.GetTempPath(), "PdfEzermester"),
            Path.Combine(DownloadsFolder(), FolderName), testMode: false);
    }

    /// <summary>The user's Downloads folder, wherever they moved it.</summary>
    public static string DownloadsFolder()
    {
        var downloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        if (SHGetKnownFolderPath(downloads, 0, IntPtr.Zero, out var path) == 0 && !string.IsNullOrEmpty(path))
        {
            return path;
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token,
        [MarshalAs(UnmanagedType.LPWStr)] out string path);
}

/// <summary>A private folder for one task; deleted when the task ends (and old leftovers at start).</summary>
public sealed class WorkDir : IDisposable
{
    private int _counter;

    private WorkDir(string path) => Path = path;

    public string Path { get; }

    public static WorkDir Create(string root)
    {
        var path = System.IO.Path.Combine(root, DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        return new WorkDir(path);
    }

    /// <summary>A new file name in the folder (the file is not created).</summary>
    public string NewFile(string name)
    {
        var n = Interlocked.Increment(ref _counter);
        return System.IO.Path.Combine(Path, $"{n:D3}-{name}");
    }

    /// <summary>A sub-folder for results that keep their final names.</summary>
    public string NewFolder()
    {
        var n = Interlocked.Increment(ref _counter);
        var dir = System.IO.Path.Combine(Path, $"out{n:D3}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A file may still be open (for example a preview); the next start removes it.
        }
    }

    /// <summary>Removes work folders left over by an earlier run (older than a day, so a running copy keeps its own).</summary>
    public static void CleanUp(string root)
    {
        try
        {
            if (!Directory.Exists(root))
            {
                return;
            }
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddDays(-1))
                {
                    try
                    {
                        Directory.Delete(dir, recursive: true);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
