// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PdfEzermester.App.Localization;
using PdfEzermester.App.ViewModels;
using PdfEzermester.App.ViewModels.ToolPages;
using PdfEzermester.Core.Settings;

namespace PdfEzermester.App;

/// <summary>
/// The automated window test: <c>--data-dir &lt;folder&gt; --ui-test &lt;samples folder&gt;</c> (with
/// PDFEZERMESTER_NO_ACTIVATE=1). The program walks through its pages in its real window, behind all other windows,
/// fills in tools with the sample files, runs them, checks the results, saves a picture of every step into
/// &lt;data-dir&gt;\ui-test, writes report.txt there and exits (exit code 0 = every check passed).
/// </summary>
public sealed class UiTest(MainViewModel main, Window window, string samples)
{
    private readonly List<string> _report = [];
    private int _failures;
    private int _shot;

    private string OutDir => Path.Combine(main.Services.Paths.DataDir, "ui-test");

    private string Sample(string name) => Path.Combine(samples, name);

    public async Task<int> RunAsync()
    {
        Directory.CreateDirectory(OutDir);
        try
        {
            await StepsAsync();
        }
        catch (Exception e)
        {
            Fail("crash: " + e);
        }
        _report.Add(_failures == 0 ? "RESULT: all checks passed" : $"RESULT: {_failures} check(s) failed");
        File.WriteAllLines(Path.Combine(OutDir, "report.txt"), _report);
        return _failures == 0 ? 0 : 1;
    }

    private void Check(bool ok, string what)
    {
        _report.Add((ok ? "ok   " : "FAIL ") + what);
        if (!ok)
        {
            _failures++;
        }
    }

    private void Fail(string what) => Check(false, what);

    /// <summary>Lets WPF lay out and draw (and background work report back).</summary>
    private static async Task Settle(int ms = 250)
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(ms);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private async Task Shot(string name)
    {
        await Settle();
        // The window's own visual: the content with its zoom (text size setting) applied.
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var dpi = VisualTreeHelper.GetDpi(window);
        var w = (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX);
        var h = (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY);
        var bitmap = new RenderTargetBitmap(Math.Max(1, w), Math.Max(1, h), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle((Brush)Application.Current.Resources["PeWindowBrush"], null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        _shot++;
        await using var file = File.Create(Path.Combine(OutDir, $"{_shot:D2}-{name}.png"));
        encoder.Save(file);
    }

    private async Task WaitIdle(int maxSeconds = 120)
    {
        for (var i = 0; i < maxSeconds * 10 && main.IsBusy; i++)
        {
            await Task.Delay(100);
        }
        await Settle(150);
    }

    private async Task<T> Open<T>(ToolKind kind) where T : ToolViewModel
    {
        await main.GoHomeAsync();
        var tool = (T)main.OpenTool(kind);
        await Settle();
        return tool;
    }

    /// <summary>Runs the tool like the big button does, and checks that a result page with existing files follows.</summary>
    private async Task<IReadOnlyList<string>> RunTool(ToolViewModel tool, string what)
    {
        Check(tool.IsReady, what + ": the big button can be pressed");
        if (!await Watch(main.RunToolAsync(tool), what))
        {
            return [];
        }
        await WaitIdle();
        if (main.Content is not ResultViewModel result)
        {
            Fail(what + ": no result page");
            return [];
        }
        var allThere = result.Files.All(File.Exists) && result.Files.All(f => new FileInfo(f).Length > 0);
        // A picture of the first page of a PDF result, for a person to look at.
        if (allThere && result.Files[0].EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var pdf = Core.Pdf.PdfiumDocument.Open(result.Files[0]);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(pdf.Render(0, 60)));
                await using var png = File.Create(Path.Combine(OutDir, $"result-{Core.Platform.FileNames.Safe(what)}.png"));
                encoder.Save(png);
            }
            catch (Exception e) when (e is IOException or Core.Pdf.NotAPdfException)
            {
                Fail(what + ": the result cannot be read back: " + e.Message);
            }
        }
        Check(result.Files.Count > 0 && allThere, $"{what}: {result.Files.Count} file(s) saved: {string.Join(", ", result.Files.Select(Path.GetFileName))}");
        return result.Files;
    }

    /// <summary>
    /// Waits for <paramref name="task"/>; a message that comes up meanwhile is a failure (it is closed, so the task can
    /// end). False when a message came.
    /// </summary>
    private async Task<bool> Watch(Task task, string what, int maxSeconds = 180)
    {
        var clean = true;
        for (var i = 0; i < maxSeconds * 10 && !task.IsCompleted; i++)
        {
            if (main.Dialog is { } d && !main.IsBusy)
            {
                Fail($"{what}: a message came up: {d.Title} – {d.Text}");
                clean = false;
                await Shot("message");
                d.Cancel();
            }
            await Task.Delay(100);
        }
        if (!task.IsCompleted)
        {
            Fail(what + ": did not finish");
            return false;
        }
        await task;
        return clean;
    }

    private Task<bool> Accept(ToolViewModel tool, params string[] files) => Watch(tool.AcceptFilesAsync(files), "loading " + string.Join(", ", files.Select(Path.GetFileName)));

    private async Task StepsAsync()
    {
        await Settle(800);
        Check(main.IsHome, "starts on the home page");
        // Light colours first (as most people use them), dark ones later.
        main.Services.Settings.Update(s => s.Theme = ThemeChoice.Light);
        await Settle(300);
        await Shot("home");

        // Every tool opens.
        foreach (var kind in Tools.All)
        {
            await main.GoHomeAsync();
            main.OpenTool(kind);
            await Settle(150);
            Check(main.Content is ToolViewModel t && t.Kind == kind, "opens " + kind);
        }
        await main.GoHomeAsync();

        // Files from outside (dragged in, "Open with"): one PDF asks which tool; pictures and two PDFs need no question.
        var incoming = main.HandleIncomingAsync([Sample("minta-ppt.pdf")]);
        await Settle(400);
        Check(main.Dialog is { HasChoices: true, Choices.Count: 9 }, "a PDF from outside: the question with the 9 tools that start from one PDF");
        await Shot("incoming");
        main.Dialog?.Choices.FirstOrDefault(c => c.Text == ToolKind.Watermark.Title())?.Command.Execute(null);
        await Settle(200);
        await Watch(incoming, "a PDF from outside");
        await WaitIdle();
        Check(main.Content is WatermarkTool { HasDoc: true }, "... the chosen tool opens with the PDF");
        await main.GoHomeAsync();
        await Watch(main.HandleIncomingAsync([Sample("kep.png")]), "a picture from outside");
        await WaitIdle();
        Check(main.Content is ImagesToPdfTool { Items.Count: 1 }, "a picture from outside opens Images to PDF");
        await main.GoHomeAsync();
        await Watch(main.HandleIncomingAsync([Sample("minta-ppt.pdf"), Sample("minta-excel.pdf")]), "two PDFs from outside");
        await WaitIdle();
        Check(main.Content is MergeTool { Docs.Count: 2 }, "two PDFs from outside open Merge");
        await main.GoHomeAsync();
        var mixed = main.HandleIncomingAsync([Sample("minta-ppt.pdf"), Sample("kep.png")]);
        await Settle(300);
        Check(main.Dialog is { HasChoices: false } && main.Dialog.Text == Loc.Get("Error_IncomingMixed"), "a PDF and a picture together are refused with an explanation");
        main.Dialog?.Cancel();
        await mixed;
        var docx = main.HandleIncomingAsync([Sample("minta.docx")]);
        await Watch(docx, "a Word file from outside");
        Check(main.Content is OfficeToPdfTool { HasFile: true, Kind: ToolKind.WordToPdf }, "a Word file from outside opens Word to PDF");
        await main.GoHomeAsync();

        // Merge: two PDFs.
        var merge = await Open<MergeTool>(ToolKind.Merge);
        await Accept(merge, Sample("minta-excel.pdf"), Sample("minta-ppt.pdf"));
        await WaitIdle();
        Check(merge.Docs.Count == 2, "merge: two PDFs in the list");
        await Shot("merge");
        var merged = await RunTool(merge, "merge");
        await Shot("result");

        // Split into single pages.
        var split = await Open<SplitTool>(ToolKind.Split);
        await Accept(split, merged.Count > 0 ? merged[0] : Sample("minta-ppt.pdf"));
        await WaitIdle();
        split.Mode = SplitMode.Extract;
        await Settle(600);
        if (split.Pages.Count > 1)
        {
            split.ToggleCommand.Execute(split.Pages[0]);
            split.ToggleCommand.Execute(split.Pages[^1]);
        }
        await Shot("split-extract");
        await RunTool(split, "split (chosen pages)");

        // Organize: turn and move.
        var organize = await Open<OrganizeTool>(ToolKind.Organize);
        await Accept(organize, Sample("minta-ppt.pdf"));
        await WaitIdle();
        await Settle(600);
        if (organize.Pages.Count > 1)
        {
            organize.Selected = organize.Pages[1];
            organize.RotateRightCommand.Execute(null);
            organize.MoveEarlierCommand.Execute(null);
        }
        await Shot("organize");
        await RunTool(organize, "organize");

        // Page numbers and watermark.
        var numbers = await Open<NumbersTool>(ToolKind.Numbers);
        await Accept(numbers, Sample("minta-excel.pdf"));
        await WaitIdle();
        numbers.Format = Core.Pdf.NumberFormat.OfTotal;
        await Shot("numbers");
        await RunTool(numbers, "page numbers");

        var watermark = await Open<WatermarkTool>(ToolKind.Watermark);
        await Accept(watermark, Sample("minta-ppt.pdf"));
        await WaitIdle();
        watermark.Color = 0xC62828;
        await Shot("watermark");
        await RunTool(watermark, "watermark");

        // Pictures to PDF and back.
        var images = await Open<ImagesToPdfTool>(ToolKind.ImagesToPdf);
        await Accept(images, Sample("kep.png"), Sample("kep.png"));
        await WaitIdle();
        if (images.Items.Count > 1)
        {
            images.RotateRightCommand.Execute(images.Items[1]);
        }
        await Shot("images-to-pdf");
        await RunTool(images, "images to PDF");

        var toImages = await Open<PdfToImagesTool>(ToolKind.PdfToImages);
        await Accept(toImages, Sample("minta-ppt.pdf"));
        await WaitIdle();
        toImages.Ranges = "1-2";
        await Shot("pdf-to-images");
        var pictures = await RunTool(toImages, "PDF to images (pages 1-2)");
        Check(pictures.Count == 2, "PDF to images made 2 pictures");

        // A wrong page range is caught before the work starts.
        var badRange = await Open<PdfToImagesTool>(ToolKind.PdfToImages);
        await Accept(badRange, Sample("minta-ppt.pdf"));
        await WaitIdle();
        badRange.Ranges = "99";
        var run = main.RunToolAsync(badRange);
        await Settle(300);
        Check(main.Dialog is not null && badRange.RangeError is not null, "a wrong page range is explained");
        await Shot("range-error");
        main.Dialog?.Cancel();
        await run;

        // PDF to Office.
        foreach (var kind in new[] { ToolKind.PdfToWord, ToolKind.PdfToExcel, ToolKind.PdfToPpt })
        {
            var tool = await Open<PdfToOfficeTool>(kind);
            await Accept(tool, Sample(kind == ToolKind.PdfToExcel ? "minta-excel.pdf" : "minta-ppt.pdf"));
            await WaitIdle();
            await RunTool(tool, kind.ToString());
        }

        // Office to PDF.
        foreach (var (kind, file) in new[] { (ToolKind.WordToPdf, "minta.docx"), (ToolKind.ExcelToPdf, "minta.xlsx"), (ToolKind.PptToPdf, "minta.pptx") })
        {
            var tool = await Open<OfficeToPdfTool>(kind);
            await Accept(tool, Sample(file));
            await WaitIdle();
            if (kind == ToolKind.ExcelToPdf)
            {
                await Shot("excel-to-pdf");
            }
            await RunTool(tool, kind.ToString());
        }

        // A password-protected PDF: the question comes, a wrong answer is told, the right one opens it.
        var secret = Path.Combine(OutDir, "titkos.pdf");
        using (var doc = new PdfSharp.Pdf.PdfDocument())
        {
            var page = doc.AddPage();
            using (var g = PdfSharp.Drawing.XGraphics.FromPdfPage(page))
            {
                g.DrawString("Titkos", new PdfSharp.Drawing.XFont("Arial", 40), PdfSharp.Drawing.XBrushes.Black, 100, 200);
            }
            doc.SecuritySettings.UserPassword = "titok";
            doc.SecuritySettings.OwnerPassword = "titok-owner";
            doc.Save(secret);
        }
        {
            var tool = await Open<NumbersTool>(ToolKind.Numbers);
            var accepting = tool.AcceptFilesAsync([secret]);
            await Settle(500);
            Check(main.Dialog is { IsPassword: true }, "the password is asked");
            await Shot("password");
            if (main.Dialog is { } d1)
            {
                d1.Input = "rossz";
                d1.YesCommand.Execute(null);
            }
            await Settle(600);
            Check(main.Dialog is { IsPassword: true, Error: not null }, "a wrong password is told");
            if (main.Dialog is { } d2)
            {
                d2.Input = "titok";
                d2.YesCommand.Execute(null);
            }
            await accepting;
            await WaitIdle();
            Check(tool.HasDoc, "the protected PDF opened with the right password");
        }

        // Edit: a text, a cover, saved.
        var edit = await Open<EditTool>(ToolKind.Edit);
        await Accept(edit, Sample("minta-ppt.pdf"));
        await WaitIdle();
        await Settle(800);
        var text = new TextItem(0, "Árvíztűrő tükörfúrógép", 18, 0x1E3A8A, true, edit.PageWidth, edit.PageHeight) { X = 0.1, Y = 0.1 };
        edit.Items.Add(text);
        edit.PageItems.Add(text);
        edit.AddCoverCommand.Execute(null);
        // A signature: the pad opens, a stroke is drawn as with the mouse, "Done" puts it on the page and keeps it.
        edit.AddSignatureCommand.Execute(null);
        await Settle(400);
        Check(main.HasSignature, "the signature pad opens");
        if (main.HasSignature && window is Views.MainWindow mw)
        {
            var points = new System.Windows.Input.StylusPointCollection();
            for (var i = 0; i <= 40; i++)
            {
                points.Add(new System.Windows.Input.StylusPoint(80 + i * 12, 200 - 60 * Math.Sin(i / 4.0)));
            }
            mw.SignatureInk.Strokes.Add(new System.Windows.Ink.Stroke(points));
            await Shot("signature");
            mw.OnSignatureDone(null, null);
            await Settle(500);
        }
        Check(edit.Items.Any(i => i is PictureItem { IsSignature: true }), "the signature is on the page");
        Check(File.Exists(main.Services.Paths.SignatureFile), "the signature is kept for next time (asked by default)");
        await Settle(400);
        await Shot("edit");
        await RunTool(edit, "edit");

        // Settings: text size, dark colours, English.
        await main.GoHomeAsync();
        main.SettingsCommand.Execute(null);
        await Settle();
        var settings = (SettingsViewModel)main.Content;
        settings.TextPercent = 70;
        await Shot("settings-70");
        settings.TextPercent = 250;
        await main.GoHomeAsync();
        await Shot("home-250");
        var big = await Open<NumbersTool>(ToolKind.Numbers);
        await Accept(big, Sample("minta-excel.pdf"));
        await WaitIdle();
        await Shot("numbers-250");
        var bigEdit = await Open<EditTool>(ToolKind.Edit);
        await Accept(bigEdit, Sample("minta-ppt.pdf"));
        await WaitIdle();
        await Shot("edit-250");
        main.Services.Settings.Update(s => s.TextScale = 1.6);
        var midOrganize = await Open<OrganizeTool>(ToolKind.Organize);
        await Accept(midOrganize, Sample("minta-ppt.pdf"));
        await WaitIdle();
        await Shot("organize-160");
        main.SettingsCommand.Execute(null);
        await Settle();
        settings = (SettingsViewModel)main.Content;
        settings.TextPercent = 100;
        settings.IconSize = IconSize.ExtraLarge;
        settings.Theme = ThemeChoice.Dark;
        settings.Language = "en";
        await main.GoHomeAsync();
        await Shot("home-dark-en-xl");
        Check(main.Title == "PDF Handyman", "English title");
        main.SettingsCommand.Execute(null);
        await Settle();
        settings = (SettingsViewModel)main.Content;
        settings.Theme = ThemeChoice.Light;
        settings.Language = "hu";
        settings.IconSize = IconSize.Medium;
        main.AboutCommand.Execute(null);
        await Settle();
        await Shot("about");
        Check(Loc.Instance.Language == "hu", "back to Hungarian");
    }
}
