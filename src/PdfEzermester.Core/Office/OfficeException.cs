// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace PdfEzermester.Core.Office;

/// <summary>Why an Office document cannot be converted.</summary>
public enum OfficeProblem
{
    /// <summary>Not a Word, Excel or PowerPoint file at all.</summary>
    NotOffice,

    /// <summary>An old binary file (.doc, .xls, .ppt): only the newer formats are supported.</summary>
    OldFormat,

    /// <summary>The file is protected with a password.</summary>
    Encrypted,

    /// <summary>The file is damaged or not really of its format.</summary>
    Damaged,

    /// <summary>The file (or a part of it) is too large to process.</summary>
    TooLarge,

    /// <summary>There is nothing to show (for example no visible sheet or slide).</summary>
    Empty,
}

/// <summary>An Office document that cannot be read: damaged, not really of this format, protected, or too large.</summary>
public sealed class OfficeException : IOException
{
    public OfficeException(OfficeProblem problem, string message, Exception? inner = null)
        : base(message, inner)
    {
        Problem = problem;
    }

    public OfficeException(string message, Exception? inner = null)
        : this(OfficeProblem.Damaged, message, inner)
    {
    }

    public OfficeProblem Problem { get; }
}
