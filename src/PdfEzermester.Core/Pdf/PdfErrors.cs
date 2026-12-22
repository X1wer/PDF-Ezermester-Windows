// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace PdfEzermester.Core.Pdf;

/// <summary>The PDF needs a password to be opened; <see cref="Wrong"/> when the one given did not open it.</summary>
public sealed class PasswordNeededException(bool wrong) : IOException("password needed")
{
    public bool Wrong { get; } = wrong;
}

/// <summary>The file is not a PDF, or so damaged that it cannot be read.</summary>
public sealed class NotAPdfException(Exception? cause = null) : IOException("not a PDF", cause);

/// <summary>A page or result would be too large to process.</summary>
public sealed class TooLargeException(Exception? cause = null) : IOException("too large", cause);

/// <summary>The image cannot be read (unknown format or damaged file).</summary>
public sealed class UnsupportedImageException(Exception? cause = null) : IOException("unsupported image", cause);

/// <summary>Reports progress (0..1). Cancellation goes through the <see cref="CancellationToken"/>.</summary>
public delegate void Progress(double fraction);

public static class ProgressExtensions
{
    /// <summary>A part of the whole: <paramref name="from"/>..<paramref name="to"/> of the outer progress.</summary>
    public static Progress Part(this Progress outer, double from, double to) => f => outer(from + (to - from) * Math.Clamp(f, 0, 1));

    public static readonly Progress None = _ => { };
}
