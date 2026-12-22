// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;

namespace PdfEzermester.Core.Pdf;

/// <summary>
/// The PDFium functions the app uses (fpdfview.h, fpdf_text.h, fpdf_save.h, fpdf_edit.h). PDFium is not thread-safe:
/// every call goes through <see cref="Pdfium.Lock"/>. On Windows <c>unsigned long</c> is 32 bits.
/// </summary>
internal static unsafe partial class PdfiumNative
{
    private const string Lib = "pdfium";

    public const int FPDF_ERR_SUCCESS = 0;
    public const int FPDF_ERR_UNKNOWN = 1;
    public const int FPDF_ERR_FILE = 2;
    public const int FPDF_ERR_FORMAT = 3;
    public const int FPDF_ERR_PASSWORD = 4;
    public const int FPDF_ERR_SECURITY = 5;
    public const int FPDF_ERR_PAGE = 6;

    public const int FPDF_ANNOT = 0x01;
    public const int FPDF_LCD_TEXT = 0x02;
    public const int FPDF_GRAYSCALE = 0x08;
    public const int FPDF_PRINTING = 0x800;

    public const uint FPDF_NO_INCREMENTAL = 2;
    public const uint FPDF_REMOVE_SECURITY = 3;

    public const int FPDF_PAGEOBJ_TEXT = 1;
    public const int FPDF_PAGEOBJ_PATH = 2;
    public const int FPDF_PAGEOBJ_IMAGE = 3;
    public const int FPDF_PAGEOBJ_SHADING = 4;
    public const int FPDF_PAGEOBJ_FORM = 5;

    [StructLayout(LayoutKind.Sequential)]
    public struct FpdfFileAccess
    {
        public uint FileLen;
        public delegate* unmanaged<IntPtr, uint, byte*, uint, int> GetBlock;
        public IntPtr Param;
    }

    /// <summary>FPDF_FILEWRITE followed by our own field: PDFium hands the struct back to the callback.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FpdfFileWrite
    {
        public int Version;
        public delegate* unmanaged<FpdfFileWrite*, byte*, uint, int> WriteBlock;
        public IntPtr Handle;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RectF
    {
        public float Left;
        public float Top;
        public float Right;
        public float Bottom;
    }

    [LibraryImport(Lib)]
    public static partial void FPDF_InitLibrary();

    [LibraryImport(Lib)]
    public static partial uint FPDF_GetLastError();

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr FPDF_LoadCustomDocument(FpdfFileAccess* access, string? password);

    [LibraryImport(Lib)]
    public static partial void FPDF_CloseDocument(IntPtr document);

    [LibraryImport(Lib)]
    public static partial int FPDF_GetPageCount(IntPtr document);

    [LibraryImport(Lib)]
    public static partial int FPDF_GetSecurityHandlerRevision(IntPtr document);

    [LibraryImport(Lib)]
    public static partial uint FPDF_GetDocPermissions(IntPtr document);

    [LibraryImport(Lib)]
    public static partial IntPtr FPDF_LoadPage(IntPtr document, int index);

    [LibraryImport(Lib)]
    public static partial void FPDF_ClosePage(IntPtr page);

    [LibraryImport(Lib)]
    public static partial float FPDF_GetPageWidthF(IntPtr page);

    [LibraryImport(Lib)]
    public static partial float FPDF_GetPageHeightF(IntPtr page);

    [LibraryImport(Lib)]
    public static partial int FPDFPage_GetRotation(IntPtr page);

    [LibraryImport(Lib)]
    public static partial IntPtr FPDFBitmap_Create(int width, int height, int alpha);

    [LibraryImport(Lib)]
    public static partial void FPDFBitmap_Destroy(IntPtr bitmap);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);

    [LibraryImport(Lib)]
    public static partial IntPtr FPDFBitmap_GetBuffer(IntPtr bitmap);

    [LibraryImport(Lib)]
    public static partial int FPDFBitmap_GetStride(IntPtr bitmap);

    [LibraryImport(Lib)]
    public static partial void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FPDF_PageToDevice(IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate,
        double pageX, double pageY, out int deviceX, out int deviceY);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FPDF_SaveAsCopy(IntPtr document, FpdfFileWrite* fileWrite, uint flags);

    [LibraryImport(Lib)]
    public static partial IntPtr FPDFText_LoadPage(IntPtr page);

    [LibraryImport(Lib)]
    public static partial void FPDFText_ClosePage(IntPtr textPage);

    [LibraryImport(Lib)]
    public static partial int FPDFText_CountChars(IntPtr textPage);

    [LibraryImport(Lib)]
    public static partial uint FPDFText_GetUnicode(IntPtr textPage, int index);

    [LibraryImport(Lib)]
    public static partial int FPDFText_IsGenerated(IntPtr textPage, int index);

    [LibraryImport(Lib)]
    public static partial double FPDFText_GetFontSize(IntPtr textPage, int index);

    [LibraryImport(Lib)]
    public static partial int FPDFText_GetFontWeight(IntPtr textPage, int index);

    [LibraryImport(Lib)]
    public static partial uint FPDFText_GetFontInfo(IntPtr textPage, int index, byte* buffer, uint bufferLength, out int flags);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FPDFText_GetCharBox(IntPtr textPage, int index, out double left, out double right, out double bottom, out double top);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FPDFText_GetLooseCharBox(IntPtr textPage, int index, out RectF rect);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FPDFText_GetCharOrigin(IntPtr textPage, int index, out double x, out double y);

    [LibraryImport(Lib)]
    public static partial float FPDFText_GetCharAngle(IntPtr textPage, int index);

    [LibraryImport(Lib)]
    public static partial int FPDFPage_CountObjects(IntPtr page);

    [LibraryImport(Lib)]
    public static partial IntPtr FPDFPage_GetObject(IntPtr page, int index);

    [LibraryImport(Lib)]
    public static partial int FPDFPageObj_GetType(IntPtr pageObject);

    [LibraryImport(Lib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool FPDFPageObj_GetBounds(IntPtr pageObject, out float left, out float bottom, out float right, out float top);
}
