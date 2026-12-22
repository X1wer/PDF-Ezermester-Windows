// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.Win32;
using PdfEzermester.Core.Platform;
using PdfEzermester.Core.Settings;

namespace PdfEzermester.Tests;

public class PlatformTests
{
    [Fact]
    public void FileNamesAreSafeAndNeverOverwrite()
    {
        using var tmp = new TempDir();
        Assert.Equal("a_b_c", FileNames.Safe("a/b:c"));
        Assert.Equal("_CON", FileNames.Safe("CON"));
        Assert.Equal("PDF", FileNames.Safe("..."));
        Assert.Equal(120, FileNames.Safe(new string('x', 300)).Length);
        var first = FileNames.Unique(tmp.Path, "minta (egyesítve)", ".pdf");
        Assert.EndsWith("minta (egyesítve).pdf", first);
        File.WriteAllText(first, "x");
        Assert.EndsWith("minta (egyesítve) (2).pdf", FileNames.Unique(tmp.Path, "minta (egyesítve)", ".pdf"));
        var folder = FileNames.UniqueFolder(tmp.Path, "részek");
        Assert.True(Directory.Exists(folder));
        Assert.EndsWith("részek (2)", FileNames.UniqueFolder(tmp.Path, "részek"));
    }

    [Fact]
    public void TestModeKeepsEverythingInItsFolder()
    {
        using var tmp = new TempDir();
        var paths = AppPaths.Default(tmp.Path);
        Assert.True(paths.IsTestMode);
        Assert.StartsWith(tmp.Path, paths.DefaultOutputDir);
        Assert.StartsWith(tmp.Path, paths.WorkRoot);
        Assert.EndsWith(Path.Combine("Downloads", "PDF Ezermester"), paths.DefaultOutputDir);
        Assert.False(AppPaths.Default(null).IsTestMode);
        Assert.EndsWith("PDF Ezermester", AppPaths.Default(null).DefaultOutputDir);
    }

    [Fact]
    public void WorkFoldersAreRemoved()
    {
        using var tmp = new TempDir();
        string dir;
        using (var work = WorkDir.Create(tmp.Path))
        {
            dir = work.Path;
            File.WriteAllText(work.NewFile("a.pdf"), "x");
            Assert.True(Directory.Exists(work.NewFolder()));
        }
        Assert.False(Directory.Exists(dir));
        var old = Path.Combine(tmp.Path, "old");
        Directory.CreateDirectory(old);
        Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-3));
        var fresh = Path.Combine(tmp.Path, "fresh");
        Directory.CreateDirectory(fresh);
        WorkDir.CleanUp(tmp.Path);
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(fresh));
    }

    [Fact]
    public void SettingsAreKeptAndClamped()
    {
        using var tmp = new TempDir();
        var store = new SettingsStore(tmp.Path);
        Assert.Equal(1.0, store.Current.ClampedTextScale);
        Assert.True(store.Current.OpenWithMenu);
        store.Update(s =>
        {
            s.TextScale = 0.7;
            s.Theme = ThemeChoice.Dark;
            s.AskWhereToSave = true;
        });
        var again = new SettingsStore(tmp.Path);
        Assert.Equal(0.7, again.Current.ClampedTextScale);
        Assert.Equal(ThemeChoice.Dark, again.Current.Theme);
        Assert.True(again.Current.AskWhereToSave);
        again.Update(s => s.TextScale = 9);
        Assert.Equal(AppSettings.MaxTextScale, again.Current.ClampedTextScale);
        File.WriteAllText(Path.Combine(tmp.Path, "settings.json"), "{ broken");
        Assert.Equal(1.0, new SettingsStore(tmp.Path).Current.TextScale);
    }

    /// <summary>The "Open with" entries, written under a test key of the current user (not the real file types).</summary>
    [Fact]
    public void OpenWithMenuIsAddedAndRemoved()
    {
        var root = @"Software\PdfEzermesterTests-" + Guid.NewGuid().ToString("N");
        var classes = root + @"\Classes";
        const string exe = @"C:\Programs\PDF Ezermester\PdfEzermester.exe";
        try
        {
            Assert.False(OpenWithMenu.IsRegistered(exe, classes));
            OpenWithMenu.Register(exe, "PDF Ezermester", classes);
            Assert.True(OpenWithMenu.IsRegistered(exe, classes));
            Assert.False(OpenWithMenu.IsRegistered(@"C:\Elsewhere\PdfEzermester.exe", classes));
            using (var pdf = Registry.CurrentUser.OpenSubKey(classes + @"\.pdf\OpenWithProgids"))
            {
                Assert.Contains(OpenWithMenu.ProgId, pdf!.GetValueNames());
            }
            using (var types = Registry.CurrentUser.OpenSubKey(classes + @"\Applications\PdfEzermester.exe\SupportedTypes"))
            {
                Assert.Contains(".docx", types!.GetValueNames());
            }
            using (var command = Registry.CurrentUser.OpenSubKey(classes + @"\" + OpenWithMenu.ProgId + @"\shell\open\command"))
            {
                Assert.Equal("\"" + exe + "\" \"%1\"", command!.GetValue(""));
            }
            // The default program of .pdf is not touched.
            using (var ext = Registry.CurrentUser.OpenSubKey(classes + @"\.pdf"))
            {
                Assert.Null(ext!.GetValue(""));
            }
            OpenWithMenu.Unregister("PdfEzermester.exe", classes);
            Assert.False(OpenWithMenu.IsRegistered(exe, classes));
            using (var pdf = Registry.CurrentUser.OpenSubKey(classes + @"\.pdf\OpenWithProgids"))
            {
                Assert.DoesNotContain(OpenWithMenu.ProgId, pdf!.GetValueNames());
            }
            Assert.Null(Registry.CurrentUser.OpenSubKey(classes + @"\Applications\PdfEzermester.exe"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
        }
    }
}
