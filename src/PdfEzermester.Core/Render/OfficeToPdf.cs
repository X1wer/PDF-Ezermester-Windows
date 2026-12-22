// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using PdfEzermester.Core.Office;
using PdfEzermester.Core.Pdf;

namespace PdfEzermester.Core.Render;

/// <summary>
/// Excel options: grid lines on every sheet, shrink wide sheets to the page width, and the display language (number
/// and date formats, decimal and thousands separators) with its words for TRUE and FALSE.
/// </summary>
public sealed record ExcelOptions(bool Gridlines, bool FitWidth, CultureInfo Culture, string TrueText, string FalseText);

/// <summary>
/// Word, Excel and PowerPoint files (.docx, .xlsx, .pptx) to PDF with the app's own, simplified converter: no Office
/// is needed. Text stays real text with the fonts embedded. Throws <see cref="OfficeException"/> for files that cannot
/// be converted (not Office, an old format, password-protected, damaged, too large, empty).
/// </summary>
public static class OfficeToPdf
{
    public static void WordToPdf(string input, string output, Progress progress, CancellationToken ct = default) =>
        Run(output, () => DocxRenderer.Render(input, output, progress, ct));

    public static void ExcelToPdf(string input, string output, ExcelOptions options, Progress progress, CancellationToken ct = default) =>
        Run(output, () => XlsxRenderer.Render(input, output, options, progress, ct));

    public static void PowerPointToPdf(string input, string output, Progress progress, CancellationToken ct = default) =>
        Run(output, () => PptxRenderer.Render(input, output, progress, ct));

    /// <summary>Runs a conversion; a failed one leaves no half-written file behind, and unexpected errors become "damaged".</summary>
    private static void Run(string output, Action convert)
    {
        try
        {
            convert();
        }
        catch (Exception e)
        {
            TryDelete(output);
            switch (e)
            {
                case OfficeException:
                case OperationCanceledException:
                    throw;
                case OutOfMemoryException or InsufficientExecutionStackException:
                    throw new OfficeException(OfficeProblem.TooLarge, "too large", e);
                case IOException when e is not FileNotFoundException and not DirectoryNotFoundException:
                    // Writing the result failed (disk full, no access): not the document's fault.
                    throw;
                case UnauthorizedAccessException or FileNotFoundException or DirectoryNotFoundException:
                    throw;
                default:
                    throw new OfficeException(OfficeProblem.Damaged, "cannot convert: " + e.Message, e);
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
