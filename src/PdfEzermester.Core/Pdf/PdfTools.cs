// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace PdfEzermester.Core.Pdf;

/// <summary>A PDF ready for the tools: a local, unprotected copy that PDFsharp can read, and its page count.</summary>
public sealed record PreparedPdf(string File, int PageCount);

/// <summary>One page of the new order: which page of the original, and how much to turn it (clockwise, degrees).</summary>
public readonly record struct PagePlan(int Source, int ExtraRotation);

/// <summary>Joining, splitting and rearranging pages (PDFsharp), after PDFium has checked and unlocked the file.</summary>
public static class PdfTools
{
    /// <summary>
    /// Opens the PDF once to check it and count its pages. An encrypted PDF (opened with the right password, or one
    /// that only restricts editing) and a PDF that PDFsharp cannot read are saved again by PDFium into
    /// <paramref name="cleanCopy"/>, so that every tool can read it.
    /// </summary>
    public static PreparedPdf Prepare(string file, string? password, Func<string> cleanCopy)
    {
        using var doc = PdfiumDocument.Open(file, password);
        if (!doc.IsEncrypted && CanRead(file))
        {
            return new PreparedPdf(file, doc.PageCount);
        }
        var copy = cleanCopy();
        doc.SaveCopy(copy, removeSecurity: true);
        if (!CanRead(copy))
        {
            throw new NotAPdfException();
        }
        return new PreparedPdf(copy, doc.PageCount);
    }

    private static bool CanRead(string file)
    {
        try
        {
            using var d = PdfReader.Open(file, PdfDocumentOpenMode.Import);
            return d.PageCount > 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>Opens a prepared PDF for changing it.</summary>
    public static PdfDocument OpenForChange(string file) => Wrap(() => PdfReader.Open(file, PdfDocumentOpenMode.Modify));

    /// <summary>Opens a prepared PDF for copying its pages into another document.</summary>
    public static PdfDocument OpenForImport(string file) => Wrap(() => PdfReader.Open(file, PdfDocumentOpenMode.Import));

    private static PdfDocument Wrap(Func<PdfDocument> open)
    {
        try
        {
            return open();
        }
        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException))
        {
            throw new NotAPdfException(e);
        }
    }

    /// <summary>Joins the PDFs in the given order into <paramref name="output"/>.</summary>
    public static void Merge(IReadOnlyList<string> inputs, string output, Progress progress, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfZero(inputs.Count);
        using var result = NewDocument();
        for (var i = 0; i < inputs.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var source = OpenForImport(inputs[i]);
            if (i == 0)
            {
                result.Info.Title = source.Info.Title;
            }
            foreach (var page in source.Pages)
            {
                result.AddPage(page);
            }
            progress((i + 1.0) / inputs.Count * 0.9);
        }
        Save(result, output);
        progress(1);
    }

    /// <summary>Saves each list of (0-based) pages as a separate PDF.</summary>
    public static void Split(string input, IReadOnlyList<IReadOnlyList<int>> parts, Func<int, string> outputFor, Progress progress, CancellationToken ct = default)
    {
        using var source = OpenForImport(input);
        for (var i = 0; i < parts.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var part = NewDocument();
            part.Info.Title = source.Info.Title;
            foreach (var p in parts[i])
            {
                part.AddPage(source.Pages[p]);
            }
            Save(part, outputFor(i));
            progress((i + 1.0) / parts.Count);
        }
    }

    /// <summary>Rearranges the pages: the order of <paramref name="plan"/>, turned as given; other pages are left out.</summary>
    public static void Organize(string input, IReadOnlyList<PagePlan> plan, string output, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfZero(plan.Count);
        using var source = OpenForImport(input);
        using var result = NewDocument();
        result.Info.Title = source.Info.Title;
        foreach (var step in plan)
        {
            ct.ThrowIfCancellationRequested();
            var page = result.AddPage(source.Pages[step.Source]);
            page.Rotate = Normalize(page.Rotate + step.ExtraRotation);
        }
        Save(result, output);
    }

    public static int PageCount(string file)
    {
        using var doc = PdfiumDocument.Open(file);
        return doc.PageCount;
    }

    internal static PdfDocument NewDocument()
    {
        var doc = new PdfDocument();
        doc.Info.Creator = "PDF Ezermester";
        doc.Options.CompressContentStreams = true;
        doc.Options.NoCompression = false;
        return doc;
    }

    internal static void Save(PdfDocument doc, string output)
    {
        doc.Info.Creator = "PDF Ezermester";
        doc.Save(output);
    }

    public static int Normalize(int degrees) => ((degrees % 360) + 360) % 360;
}
