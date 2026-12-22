# PDF Handyman (PDF Ezermester) – Windows

[Magyar változat](README.md)

A PDF toolbox for Windows that works **entirely without the internet**: it makes PDFs from pictures and Word, Excel
and PowerPoint files, turns PDFs into pictures, Word, Excel or PowerPoint files, merges, splits, organizes pages, and
puts text, pictures, signatures, page numbers or watermarks on PDFs. Everything happens on the computer; files are not
uploaded anywhere. Big buttons, big text, adjustable text and symbol size: for older people and people with low vision
too.

The sibling of the [Android PDF Ezermester](https://github.com/X1wer/PDF-Ezermester): the same tools and words, made
for Windows.

> **Download:** from the [releases page](https://github.com/X1wer/PDF-Ezermester-Windows/releases/latest)
> (`PdfEzermester-<version>-Windows-x64-portable.zip`, with its checksum in `SHA256SUMS`). After unpacking,
> `PdfEzermester.exe` starts without installation. The [RepoShelf Windows](https://github.com/X1wer/reposhelf-windows)
> app store installs and updates it with one button once it is in its catalogue.

<p>
<img src="docs/screenshots/01-kezdolap.png" width="400" alt="Home">
<img src="docs/screenshots/02-szerkesztes.png" width="400" alt="Edit">
</p>

## What it does

**Make a PDF**
- **Images to PDF** – JPG, PNG, BMP, GIF, TIFF (and WebP, HEIC when Windows has the extension for them); order,
  turning, page size (A4, Letter, the picture's size), orientation, margin. JPEG photos go into the PDF unchanged,
  without quality loss; the camera's rotation flag is respected.
- **Word to PDF** (.docx) – paragraphs, fonts, headings, lists, tables, pictures, headers and footers with page
  numbers, page breaks, sections.
- **Excel to PDF** (.xlsx) – every visible sheet on a new page; column widths, fonts, colours, borders, merged cells,
  number formats (currency, date, percent…), print area; a wide table is scaled to the page width, landscape when
  needed.
- **PowerPoint to PDF** (.pptx) – every (not hidden) slide is a page: master, layout, backgrounds, text boxes, lists,
  pictures, shapes, tables, groups.

**Convert a PDF**
- **PDF to images** – JPG or PNG per page, normal (150 dpi) or print (300 dpi) resolution, all or the given pages.
- **PDF to Word** – the text in paragraphs, with headings, bold and italic; scanned pages as pictures.
- **PDF to Excel** – tables in rows and columns; numbers, amounts („120 000 Ft”), percentages and dates become real
  numbers in the cells.
- **PDF to PowerPoint** – one slide (a picture) of every page, the text in the slide notes.

**PDF tools**
- **Merge**, **split** (every page, given parts, equal parts, chosen pages), **organize pages** (turn, remove,
  reorder), **edit** (text, picture, signature drawn with the mouse, cover), **page numbers**, **watermark**.
- Opens password-protected PDFs (it asks for the password).

**On Windows**
- Files can be dragged into the window; the program asks what to do with them (pictures, Word, Excel and PowerPoint
  files, or two or more PDFs open the right tool at once).
- Right-click a PDF, Word, Excel, PowerPoint or picture file: **Open with › PDF Ezermester**. This is the user's own
  setting (no administrator rights); it does not change the default PDF program and can be switched off in Settings.
- One window at a time: when it is already open, a new file arrives in the same window.
- Works with the keyboard: Tab between buttons, Enter, Esc = back; in the editor the arrow keys move the chosen item,
  Delete removes it, Page Up / Page Down turn the page.

## Good to know (limits)

- Office files are converted with the program's **own, simplified rendering**: it uses neither Microsoft Office nor
  LibreOffice. Simple documents look right; what may differ or be missing: charts, equations, conditional formatting,
  the exact place of text boxes, EMF/WMF pictures, vertical text, effects. The program draws with the fonts of Windows
  (the document's font when the computer has it; Calibri instead of Aptos).
- Excel formulas are not recalculated: the result Excel last saved in the file is shown.
- Only the new formats (.docx, .xlsx, .pptx); not the old .doc, .xls, .ppt, and not password-protected Office files.
- PDF → Word/Excel works from the text stored in the PDF; it cannot recognise text on scanned (photographed) pages.
  The slides of PDF → PowerPoint are pictures, their text cannot be edited.
- Text already in a PDF cannot be rewritten, only covered, with new text written over it. **Covering only hides: the
  covered text stays in the file** and can be copied. Do not remove confidential data this way.

## Privacy

- The program does not use the internet. No ads, no tracking, no account.
- It reads only the files you choose or drag in. It does not change the originals: the result always goes into a new
  file.
- Results go to **Downloads › PDF Ezermester** (several files in a sub-folder), or where you choose (Settings: “Ask
  where to save”). Unlike Documents, the Downloads folder is not uploaded by OneDrive's folder backup.
- Working copies are in Windows' temporary folder and are deleted when the task ends. The signature is kept only if
  you ask (`%LOCALAPPDATA%\PdfEzermester\signature.png`); the settings are in the same folder.

## Settings

Text size (70–250%), text weight (normal, semi-bold, bold), size of symbols and page pictures (small, medium, large,
extra large), colours (as Windows, light, dark), language (Windows', Hungarian, English), where to save, the “Open with”
menu.

## Requirements

Windows 10 (version 2004 or later) or Windows 11, 64-bit. No installation: `PdfEzermester.exe` from the ZIP starts on
its own (.NET is inside). [RepoShelf Windows](https://github.com/X1wer/reposhelf-windows) installs and updates it with
one button. The program is not digitally signed, so Windows SmartScreen may warn at the first start.

## Building

Needed: .NET SDK 10, Windows. Commands from the repository root:

```
dotnet test PdfEzermester.slnx                         # the tests
python -X utf8 -I tools/check_project.py               # texts, licences, sources
dotnet run --project src/PdfEzermester.App -- --data-dir <test folder>
powershell -ExecutionPolicy Bypass -File tools/build-release.ps1   # dist/PdfEzermester-<version>-Windows-x64-portable.zip + SHA256SUMS
```

`--data-dir <folder>` is test mode: settings, results and working files all stay in that folder, and the program does
not change Windows (no “Open with” entry).

**Window test**: with `PDFEZERMESTER_NO_ACTIVATE=1`,
`PdfEzermester.exe --data-dir <folder> --ui-test tests/PdfEzermester.Tests/testdata` starts the program behind all other
windows (it does not take the keyboard), goes through the tools with the sample files, runs them, saves a picture of
every step under `<folder>\ui-test` and writes the result into `report.txt` (exit code 0 = all passed).

## Structure

- `src/PdfEzermester.Core` – the processing logic (independent of the user interface, tested):
  - `Pdf/` – PDFium (page pictures, text, protected and damaged PDFs) and PDFsharp (merge, split, organize, drawing
    on pages, images to PDF);
  - `Office/` – safe reading of .docx/.xlsx/.pptx (no DTD, size and ZIP limits), `Office/Writing/` the writers;
  - `Render/` – Office → PDF: own line breaking, font substitution, drawing with PDFsharp (the text stays searchable);
  - `Text/` and `Convert/` – lines, paragraphs and tables rebuilt from the characters of a PDF, PDF → Office;
  - `Platform/`, `Settings/`, `Util/` – folders, file names, “Open with”, settings, page ranges.
- `src/PdfEzermester.App` – the WPF user interface (`ViewModels/`, `Views/`, texts: `Localization/Strings.hu.json`
  and `Strings.en.json`) and the window test (`UiTest.cs`).
- `tests/PdfEzermester.Tests` – xunit tests with the sample files (`testdata/`).

## Licence

GNU General Public License 3.0 or later (GPL-3.0-or-later), see [LICENSE](LICENSE). The licences of the components it
uses: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
