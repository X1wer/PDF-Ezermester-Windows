// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PdfEzermester.Core.Platform;

/// <summary>
/// Puts PDF Ezermester into Windows' "Open with" menu of the file types it works with, for the current user only
/// (HKEY_CURRENT_USER, no administrator rights). It never becomes the default program of a file type: Windows leaves
/// that choice to the user.
/// </summary>
public static class OpenWithMenu
{
    public const string ProgId = "PdfEzermester.File";

    public static readonly string[] Extensions = [".pdf", ".docx", ".xlsx", ".pptx", ".jpg", ".jpeg", ".png"];

    /// <summary>The user's file types. Tests use a key of their own instead.</summary>
    public const string UserClasses = @"Software\Classes";

    public static string Command(string exePath) => $"\"{exePath}\" \"%1\"";

    public static void Register(string exePath, string friendlyName, string classesKey = UserClasses)
    {
        using var classes = Registry.CurrentUser.CreateSubKey(classesKey);
        using (var prog = classes.CreateSubKey(ProgId))
        {
            prog.SetValue("", friendlyName);
            using (var icon = prog.CreateSubKey("DefaultIcon"))
            {
                icon.SetValue("", $"\"{exePath}\",0");
            }
            using var command = prog.CreateSubKey(@"shell\open\command");
            command.SetValue("", Command(exePath));
        }
        using (var app = classes.CreateSubKey(@"Applications\" + Path.GetFileName(exePath)))
        {
            app.SetValue("FriendlyAppName", friendlyName);
            using (var command = app.CreateSubKey(@"shell\open\command"))
            {
                command.SetValue("", Command(exePath));
            }
            using var types = app.CreateSubKey("SupportedTypes");
            foreach (var ext in Extensions)
            {
                types.SetValue(ext, "");
            }
        }
        foreach (var ext in Extensions)
        {
            using var list = classes.CreateSubKey(ext + @"\OpenWithProgids");
            list.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
        }
        Notify(classesKey);
    }

    public static void Unregister(string exeName, string classesKey = UserClasses)
    {
        using var classes = Registry.CurrentUser.OpenSubKey(classesKey, writable: true);
        if (classes is null)
        {
            return;
        }
        foreach (var ext in Extensions)
        {
            using var list = classes.OpenSubKey(ext + @"\OpenWithProgids", writable: true);
            list?.DeleteValue(ProgId, throwOnMissingValue: false);
        }
        classes.DeleteSubKeyTree(ProgId, throwOnMissingSubKey: false);
        classes.DeleteSubKeyTree(@"Applications\" + exeName, throwOnMissingSubKey: false);
        Notify(classesKey);
    }

    /// <summary>The menu entry exists and starts this very program (it is checked at every start: the program may have moved).</summary>
    public static bool IsRegistered(string exePath, string classesKey = UserClasses)
    {
        using var command = Registry.CurrentUser.OpenSubKey($@"{classesKey}\{ProgId}\shell\open\command");
        return command?.GetValue("") is string s && string.Equals(s, Command(exePath), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Tells Explorer that the file types changed (only for the real ones).</summary>
    private static void Notify(string classesKey)
    {
        if (classesKey == UserClasses)
        {
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED, SHCNF_IDLIST
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
