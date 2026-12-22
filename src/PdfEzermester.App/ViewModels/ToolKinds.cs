// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using PdfEzermester.App.Localization;

namespace PdfEzermester.App.ViewModels;

public enum ToolGroup { Create, Convert, Pages }

public enum ToolKind
{
    ImagesToPdf,
    WordToPdf,
    ExcelToPdf,
    PptToPdf,
    PdfToImages,
    PdfToWord,
    PdfToExcel,
    PdfToPpt,
    Merge,
    Split,
    Organize,
    Edit,
    Numbers,
    Watermark,
}

/// <summary>The kinds of file the tools start from.</summary>
public enum InputKind { Pdf, Images, Word, Excel, Ppt }

/// <summary>A coloured format label on the tool tiles ("KÉP → PDF").</summary>
public enum Badge { Pdf, Word, Excel, Ppt, Image }

public static class Tools
{
    public static readonly ToolKind[] All = Enum.GetValues<ToolKind>();

    public static ToolGroup Group(this ToolKind k) => k switch
    {
        ToolKind.ImagesToPdf or ToolKind.WordToPdf or ToolKind.ExcelToPdf or ToolKind.PptToPdf => ToolGroup.Create,
        ToolKind.PdfToImages or ToolKind.PdfToWord or ToolKind.PdfToExcel or ToolKind.PdfToPpt => ToolGroup.Convert,
        _ => ToolGroup.Pages,
    };

    public static string Title(this ToolKind k) => Loc.Get("Tool_" + k);

    public static string Subtitle(this ToolKind k) => Loc.Get("Tool_" + k + "_Sub");

    public static InputKind Input(this ToolKind k) => k switch
    {
        ToolKind.ImagesToPdf => InputKind.Images,
        ToolKind.WordToPdf => InputKind.Word,
        ToolKind.ExcelToPdf => InputKind.Excel,
        ToolKind.PptToPdf => InputKind.Ppt,
        _ => InputKind.Pdf,
    };

    /// <summary>The "from → to" labels of the conversions; null for the page tools (they show a symbol).</summary>
    public static (Badge From, Badge To)? Badges(this ToolKind k) => k switch
    {
        ToolKind.ImagesToPdf => (Badge.Image, Badge.Pdf),
        ToolKind.WordToPdf => (Badge.Word, Badge.Pdf),
        ToolKind.ExcelToPdf => (Badge.Excel, Badge.Pdf),
        ToolKind.PptToPdf => (Badge.Ppt, Badge.Pdf),
        ToolKind.PdfToImages => (Badge.Pdf, Badge.Image),
        ToolKind.PdfToWord => (Badge.Pdf, Badge.Word),
        ToolKind.PdfToExcel => (Badge.Pdf, Badge.Excel),
        ToolKind.PdfToPpt => (Badge.Pdf, Badge.Ppt),
        _ => null,
    };

    public static string[] Extensions(this InputKind k) => k switch
    {
        InputKind.Pdf => [".pdf"],
        InputKind.Images => Core.Pdf.Images.Extensions,
        InputKind.Word => [".docx"],
        InputKind.Excel => [".xlsx"],
        InputKind.Ppt => [".pptx"],
        _ => [],
    };

    /// <summary>The filter of the Windows file dialog, for example "PDF files|*.pdf|All files|*.*".</summary>
    public static string Filter(this InputKind k)
    {
        var name = Loc.Get(k switch
        {
            InputKind.Pdf => "Picker_Pdf",
            InputKind.Images => "Picker_Images",
            InputKind.Word => "Picker_Word",
            InputKind.Excel => "Picker_Excel",
            _ => "Picker_Ppt",
        });
        var patterns = string.Join(";", k.Extensions().Select(e => "*" + e));
        return $"{name}|{patterns}|{Loc.Get("Picker_All")}|*.*";
    }

    /// <summary>What kind of input a file is, by its extension (null: none of ours).</summary>
    public static InputKind? KindOf(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        foreach (var k in Enum.GetValues<InputKind>())
        {
            if (k.Extensions().Contains(ext))
            {
                return k;
            }
        }
        return null;
    }

    public static bool IsOldOffice(string path) => Path.GetExtension(path).ToLowerInvariant() is ".doc" or ".xls" or ".ppt" or ".rtf" or ".odt" or ".ods" or ".odp";

    /// <summary>The tools that start from this kind of file.</summary>
    public static IEnumerable<ToolKind> For(InputKind kind) => All.Where(t => t.Input() == kind);
}
