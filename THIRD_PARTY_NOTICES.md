# Third-party components

PDF Ezermester for Windows is licensed under the GNU General Public License 3.0 or later. It includes the following
components, whose licences are compatible with it. The full licence texts are in the [`licenses`](licenses) folder,
which is also part of the release ZIP (next to `PdfEzermester.exe`).

| Component | Version | Licence | Use | Licence text |
|---|---|---|---|---|
| [.NET](https://github.com/dotnet/runtime) and [WPF](https://github.com/dotnet/wpf) runtime (bundled in the program) | 10.0 | MIT | language runtime, user interface | `licenses/dotnet/` (with the .NET third-party notices) |
| [PDFsharp](https://github.com/empira/PDFsharp) (WPF build) | 6.2.4 | MIT | changing and writing PDFs: merging, splitting, pages, text, pictures, page numbers, watermarks; drawing Word, Excel and PowerPoint documents | `licenses/PDFsharp-LICENSE.txt` |
| [PDFium](https://pdfium.googlesource.com/pdfium/), binaries by [pdfium-binaries](https://github.com/bblanchon/pdfium-binaries) | chromium/8218 (NuGet `bblanchon.PDFium.Win32` 161.0.8218) | BSD-3-Clause (PDFium); MIT (pdfium-binaries build scripts) | page pictures, reading text, opening protected or damaged PDFs | `licenses/pdfium/` |

PDFsharp is used in its version 6.2.4, the last one published under the MIT licence; later versions (6.5 and up) are
under the AGPL-3.0 and are not used.

The PDFium library contains further open-source components, each under its own permissive licence; their texts come
from the pdfium-binaries release `chromium/8218` (whose `pdfium.dll` is byte-identical to the one in the program):
Abseil, Anti-Grain Geometry, Brotli, Dragonbox, fast_float, FreeType, HarfBuzz, Highway, ICU, Little CMS,
libjpeg-turbo (with the IJG licence), OpenJPEG, libyuv, LLVM libc, simdutf, zlib, and the Rust standard library
(`rust-library.html`). Portions of this software are copyright © The FreeType Project (www.freetype.org). All rights
reserved. This software is based in part on the work of the Independent JPEG Group.

All graphics of the app (the program icon, the format labels and the tool symbols) were drawn for this app. The
program uses the fonts installed with Windows; it does not include fonts.
