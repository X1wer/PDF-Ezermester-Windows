// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace PdfEzermester.Core.Text;

/// <summary>
/// One character as a PDF page draws it, in the page as the reader sees it (rotation applied): <paramref name="X"/>
/// from the left, <paramref name="Y"/> the baseline from the top of the page (points), <paramref name="W"/> its
/// advance width, <paramref name="Size"/> the font size.
/// </summary>
public sealed record Glyph(float X, float Y, float W, float Size, string Text, bool Bold = false, bool Italic = false);
