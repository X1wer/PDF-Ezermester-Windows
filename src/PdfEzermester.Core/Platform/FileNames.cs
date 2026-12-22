// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;

namespace PdfEzermester.Core.Platform;

/// <summary>File names for the results: safe on Windows, never overwriting an existing file.</summary>
public static class FileNames
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>A name (without folder) that Windows accepts: forbidden characters become "_", at most 120 characters.</summary>
    public static string Safe(string name, string fallback = "PDF")
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            sb.Append(c < 32 || Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        }
        var s = sb.ToString().Trim().TrimEnd('.', ' ');
        if (s.Length > 120)
        {
            s = s[..120].TrimEnd('.', ' ');
        }
        if (s.Length == 0 || s.All(c => c is '_' or '.'))
        {
            s = fallback;
        }
        if (Reserved.Contains(s.Split('.')[0]))
        {
            s = "_" + s;
        }
        return s;
    }

    /// <summary>The file name without its extension, as shown to the user.</summary>
    public static string BaseName(string path) => Path.GetFileNameWithoutExtension(path);

    /// <summary>
    /// A free path in <paramref name="folder"/> for <paramref name="name"/> + <paramref name="extension"/>: when the name is
    /// taken, "name (2)", "name (3)"…
    /// </summary>
    public static string Unique(string folder, string name, string extension)
    {
        var safe = Safe(name);
        var candidate = Path.Combine(folder, safe + extension);
        for (var i = 2; File.Exists(candidate) || Directory.Exists(candidate); i++)
        {
            candidate = Path.Combine(folder, $"{safe} ({i}){extension}");
        }
        return candidate;
    }

    /// <summary>A free folder name in <paramref name="parent"/> (created).</summary>
    public static string UniqueFolder(string parent, string name)
    {
        var path = Unique(parent, name, "");
        Directory.CreateDirectory(path);
        return path;
    }
}
