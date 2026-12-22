// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using PdfEzermester.App.Localization;
using PdfEzermester.Core.Pdf;

namespace PdfEzermester.App.ViewModels.ToolPages;

/// <summary>
/// Something placed on a page. Position and size are fractions of the page as shown (0..1 from the left and from the
/// top), so they do not depend on the size of the picture on the screen.
/// </summary>
public abstract class EditItem : ObservableObject
{
    private double _x;
    private double _y;
    private bool _isSelected;

    protected EditItem(int page) => Page = page;

    public int Page { get; }

    public double X
    {
        get => _x;
        set => Set(ref _x, value);
    }

    public double Y
    {
        get => _y;
        set => Set(ref _y, value);
    }

    public abstract double W { get; }

    public abstract double H { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    public bool IsText => this is TextItem;

    public bool IsCover => this is CoverItem;

    public bool IsResizable => this is not TextItem;

    /// <summary>Grows or shrinks around its centre.</summary>
    public abstract void Scale(double factor);

    /// <summary>Called when the corner dot is dragged to the new width/height fractions.</summary>
    public virtual void Resize(double w, double h)
    {
    }

    public void KeepInside()
    {
        X = Math.Clamp(X, 0, Math.Max(0, 1 - Math.Min(W, 1)));
        Y = Math.Clamp(Y, 0, Math.Max(0, 1 - Math.Min(H, 1)));
    }

    public abstract Overlay ToOverlay();
}

public sealed class TextItem : EditItem
{
    private string _text;
    private double _size;
    private uint _color;
    private bool _bold;

    public TextItem(int page, string text, double size, uint color, bool bold, double pageWidth, double pageHeight)
        : base(page)
    {
        _text = text;
        _size = size;
        _color = color;
        _bold = bold;
        PageWidth = pageWidth;
        PageHeight = pageHeight;
    }

    /// <summary>The page size in points (text sizes are points).</summary>
    public double PageWidth { get; }

    public double PageHeight { get; }

    public string Text
    {
        get => _text;
        set
        {
            if (Set(ref _text, value))
            {
                RaiseSize();
            }
        }
    }

    /// <summary>Font size in points of the page.</summary>
    public double Size
    {
        get => _size;
        set
        {
            if (Set(ref _size, Math.Clamp(value, 4, 200)))
            {
                RaiseSize();
            }
        }
    }

    public uint Color
    {
        get => _color;
        set => Set(ref _color, value);
    }

    public bool Bold
    {
        get => _bold;
        set
        {
            if (Set(ref _bold, value))
            {
                RaiseSize();
            }
        }
    }

    private void RaiseSize()
    {
        Raise(nameof(W));
        Raise(nameof(H));
    }

    public override double W => Measure().W / PageWidth;

    public override double H => Measure().H / PageHeight;

    private (double W, double H) Measure()
    {
        var lines = Text.Replace("\r\n", "\n").Split('\n');
        var font = Stamper.Font(Size, Bold);
        var w = lines.Select(l => Stamper.Width(Stamper.Printable(l, Bold), font)).DefaultIfEmpty(0).Max();
        return (Math.Max(w, Size * 0.5), Size * Stamper.LineHeight * lines.Length);
    }

    public override void Scale(double factor) => Size *= factor;

    public override Overlay ToOverlay() => new TextOverlay(Page, X, Y, Text, Size, Color, Bold);
}

public sealed class PictureItem : EditItem
{
    private double _w;
    private double _h;

    /// <param name="aspect">height / width of the picture in page units (already converted from pixels).</param>
    public PictureItem(int page, string file, double w, double aspect, bool signature)
        : base(page)
    {
        File = file;
        Aspect = aspect;
        IsSignature = signature;
        _w = w;
        _h = w * aspect;
        Image = LoadImage(file);
    }

    public string File { get; }

    public double Aspect { get; }

    public bool IsSignature { get; }

    public BitmapSource Image { get; }

    public override double W => _w;

    public override double H => _h;

    private static BitmapSource LoadImage(string file)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(file);
        image.EndInit();
        image.Freeze();
        return image;
    }

    public override void Scale(double factor)
    {
        var cx = X + W / 2;
        var cy = Y + H / 2;
        Resize(W * factor, 0);
        X = cx - W / 2;
        Y = cy - H / 2;
    }

    /// <summary>The picture keeps its shape: the width decides.</summary>
    public override void Resize(double w, double h)
    {
        _w = Math.Clamp(w, 0.02, 1);
        _h = _w * Aspect;
        if (_h > 1)
        {
            _h = 1;
            _w = _h / Aspect;
        }
        Raise(nameof(W));
        Raise(nameof(H));
    }

    public override Overlay ToOverlay() => new ImageOverlay(Page, X, Y, W, H, File);
}

public sealed class CoverItem : EditItem
{
    private double _w;
    private double _h;
    private uint _color;

    public CoverItem(int page, uint color, double w, double h)
        : base(page)
    {
        _color = color;
        _w = w;
        _h = h;
    }

    public uint Color
    {
        get => _color;
        set => Set(ref _color, value);
    }

    public override double W => _w;

    public override double H => _h;

    public override void Scale(double factor)
    {
        var cx = X + W / 2;
        var cy = Y + H / 2;
        Resize(W * factor, H * factor);
        X = cx - W / 2;
        Y = cy - H / 2;
    }

    public override void Resize(double w, double h)
    {
        _w = Math.Clamp(w, 0.01, 1);
        _h = Math.Clamp(h, 0.005, 1);
        Raise(nameof(W));
        Raise(nameof(H));
    }

    public override Overlay ToOverlay() => new BoxOverlay(Page, X, Y, W, H, Color);
}

/// <summary>Text, pictures, signatures and covers put onto the pages.</summary>
public sealed class EditTool : SinglePdfTool
{
    public static readonly uint[] TextColors = [0x000000, 0x1E3A8A, 0xB71C1C];

    private int _pageIndex;
    private BitmapSource? _pageImage;
    private EditItem? _selected;
    private bool _rememberSignature = true;

    public EditTool(MainViewModel main)
        : base(main, ToolKind.Edit)
    {
        PreviousCommand = new RelayCommand(() => PageIndex--, () => HasDoc && PageIndex > 0);
        NextCommand = new RelayCommand(() => PageIndex++, () => HasDoc && PageIndex < Doc!.PageCount - 1);
        AddTextCommand = new AsyncCommand(AddTextAsync, () => HasDoc);
        AddPictureCommand = new AsyncCommand(AddPictureAsync, () => HasDoc);
        AddSignatureCommand = new AsyncCommand(AddSignatureAsync, () => HasDoc);
        AddCoverCommand = new RelayCommand(() => Add(new CoverItem(PageIndex, 0xFFFFFF, 0.3, 0.06), center: true), () => HasDoc);
        BiggerCommand = new RelayCommand(() => ScaleSelected(1.25), () => Selected is not null);
        SmallerCommand = new RelayCommand(() => ScaleSelected(0.8), () => Selected is not null);
        ChangeTextCommand = new AsyncCommand(ChangeTextAsync, () => Selected is TextItem);
        CoverColorCommand = new RelayCommand(() =>
        {
            if (Selected is CoverItem c)
            {
                c.Color = c.Color == 0xFFFFFF ? 0x000000u : 0xFFFFFF;
                Raise(nameof(CoverColorText));
            }
        }, () => Selected is CoverItem);
        TextColorCommand = new RelayCommand(o =>
        {
            if (Selected is TextItem t && o is uint c)
            {
                t.Color = c;
            }
        }, _ => Selected is TextItem);
        BoldCommand = new RelayCommand(() =>
        {
            if (Selected is TextItem t)
            {
                t.Bold = !t.Bold;
                Selected.KeepInside();
            }
        }, () => Selected is TextItem);
        RemoveCommand = new RelayCommand(RemoveSelected, () => Selected is not null);
        DeselectCommand = new RelayCommand(() => Selected = null);
    }

    public override string Explain => Loc.Get("Edit_Explain");

    public override string ActionText => Loc.Get("Action_Save");

    public override bool IsReady => HasDoc && Items.Count > 0;

    public ObservableCollection<EditItem> Items { get; } = [];

    /// <summary>The items of the page on the screen.</summary>
    public ObservableCollection<EditItem> PageItems { get; } = [];

    public int PageIndex
    {
        get => _pageIndex;
        set
        {
            if (Doc is null)
            {
                return;
            }
            if (Set(ref _pageIndex, Math.Clamp(value, 0, Doc.PageCount - 1)))
            {
                Selected = null;
                ShowPage();
            }
        }
    }

    public string PageText => Doc is null ? "" : Loc.F("Page_Of", PageIndex + 1, Doc.PageCount);

    public BitmapSource? PageImage
    {
        get => _pageImage;
        private set => Set(ref _pageImage, value);
    }

    /// <summary>Page size in points as shown.</summary>
    public double PageWidth { get; private set; } = 595;

    public double PageHeight { get; private set; } = 842;

    /// <summary>Height / width of the page.</summary>
    public double PageAspect => PageHeight / PageWidth;

    public EditItem? Selected
    {
        get => _selected;
        set
        {
            var old = _selected;
            if (Set(ref _selected, value))
            {
                if (old is not null)
                {
                    old.IsSelected = false;
                }
                if (value is not null)
                {
                    value.IsSelected = true;
                }
                Raise(nameof(HasSelection));
                Raise(nameof(SelectedIsText));
                Raise(nameof(SelectedIsCover));
                Raise(nameof(CoverColorText));
            }
        }
    }

    public bool HasSelection => Selected is not null;

    public bool SelectedIsText => Selected is TextItem;

    public bool SelectedIsCover => Selected is CoverItem;

    public string CoverColorText => Loc.Get(Selected is CoverItem { Color: 0xFFFFFF } ? "Edit_CoverBlack" : "Edit_CoverWhite");

    public ICommand PreviousCommand { get; }

    public ICommand NextCommand { get; }

    public ICommand AddTextCommand { get; }

    public ICommand AddPictureCommand { get; }

    public ICommand AddSignatureCommand { get; }

    public ICommand AddCoverCommand { get; }

    public ICommand BiggerCommand { get; }

    public ICommand SmallerCommand { get; }

    public ICommand ChangeTextCommand { get; }

    public ICommand CoverColorCommand { get; }

    public ICommand TextColorCommand { get; }

    public ICommand BoldCommand { get; }

    public ICommand RemoveCommand { get; }

    public ICommand DeselectCommand { get; }

    protected override void OnDocChanged()
    {
        Items.Clear();
        PageItems.Clear();
        Selected = null;
        _pageIndex = 0;
        Raise(nameof(PageIndex));
        Raise(nameof(IsReady));
        ShowPage();
    }

    private async void ShowPage()
    {
        Raise(nameof(PageText));
        PageItems.Clear();
        if (Doc is null)
        {
            return;
        }
        foreach (var item in Items.Where(i => i.Page == PageIndex))
        {
            PageItems.Add(item);
        }
        var (w, h) = Doc.PageSize(PageIndex);
        PageWidth = w;
        PageHeight = h;
        Raise(nameof(PageWidth));
        Raise(nameof(PageHeight));
        Raise(nameof(PageAspect));
        var index = PageIndex;
        var image = await Doc.RenderAsync(index, 1100);
        if (index == PageIndex)
        {
            PageImage = image;
        }
    }

    private void Add(EditItem item, bool center)
    {
        if (center)
        {
            item.X = (1 - item.W) / 2;
            item.Y = (1 - item.H) / 2;
        }
        item.KeepInside();
        Items.Add(item);
        PageItems.Add(item);
        Selected = item;
        Raise(nameof(IsReady));
    }

    private void RemoveSelected()
    {
        if (Selected is not { } s)
        {
            return;
        }
        Items.Remove(s);
        PageItems.Remove(s);
        Selected = null;
        Raise(nameof(IsReady));
    }

    private void ScaleSelected(double factor)
    {
        if (Selected is { } s)
        {
            s.Scale(factor);
            s.KeepInside();
        }
    }

    private async Task AddTextAsync()
    {
        var text = await Main.AskTextAsync(Loc.Get("Edit_TextTitle"), Loc.Get("Edit_TextLabel"), "");
        if (text is null)
        {
            return;
        }
        // About 14 points on an A4 page: easy to read when printed.
        var size = Math.Round(Math.Max(10, Math.Min(PageWidth, PageHeight) / 42));
        Add(new TextItem(PageIndex, text, size, 0x000000, false, PageWidth, PageHeight), center: true);
    }

    private async Task ChangeTextAsync()
    {
        if (Selected is not TextItem t)
        {
            return;
        }
        var text = await Main.AskTextAsync(Loc.Get("Edit_TextTitle"), Loc.Get("Edit_TextLabel"), t.Text);
        if (text is not null)
        {
            t.Text = text;
            t.KeepInside();
        }
    }

    private async Task AddPictureAsync()
    {
        var files = PickFiles(InputKind.Images, multiple: false);
        if (files.Count == 0)
        {
            return;
        }
        var file = files[0];
        var prepared = await Main.RunBusyAsync(Loc.Get("Busy_Loading"), (_, _) => UprightCopy(file), cancellable: false, fileName: Path.GetFileName(file));
        if (prepared is null)
        {
            return;
        }
        AddPicture(prepared.File, prepared.PixelAspect, signature: false);
    }

    /// <summary>A copy of the picture standing upright (the camera's turn applied), at most 2000 pixels.</summary>
    private Picture UprightCopy(string file)
    {
        BitmapSource image = Images.Decode(file, 2000);
        var turn = Images.OrientationDegrees(file);
        if (turn != 0)
        {
            image = new TransformedBitmap(image, new System.Windows.Media.RotateTransform(turn));
            image.Freeze();
        }
        var transparent = Images.UsesTransparency(image);
        var target = Work.NewFile(transparent ? "picture.png" : "picture.jpg");
        File.WriteAllBytes(target, transparent ? Images.EncodePng(image) : Images.EncodeJpeg(image, 90));
        return new Picture(target, (double)image.PixelHeight / image.PixelWidth);
    }

    private void AddPicture(string file, double pixelAspect, bool signature)
    {
        // Height / width in page fractions: the page is not square.
        var aspect = pixelAspect * PageWidth / PageHeight;
        var w = signature ? 0.35 : 0.4;
        if (w * aspect > 0.5)
        {
            w = 0.5 / aspect;
        }
        Add(new PictureItem(PageIndex, file, w, aspect, signature), center: true);
    }

    private async Task AddSignatureAsync()
    {
        var saved = Main.Services.Paths.SignatureFile;
        if (File.Exists(saved))
        {
            var choice = await Main.ChooseAsync(Loc.Get("Signature_Title"), "",
                [Loc.Get("Signature_UseSaved"), Loc.Get("Signature_New"), Loc.Get("Signature_Forget")]);
            switch (choice)
            {
                case 0:
                {
                    var copy = Work.NewFile("signature.png");
                    File.Copy(saved, copy);
                    var img = Images.Decode(copy, 2000);
                    AddPicture(copy, (double)img.PixelHeight / img.PixelWidth, signature: true);
                    return;
                }
                case 2:
                    try
                    {
                        File.Delete(saved);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        await Main.ShowErrorAsync(e);
                    }
                    return;
                case 1:
                    break;
                default:
                    return;
            }
        }
        var (png, remember) = await Main.DrawSignatureAsync(_rememberSignature);
        if (png is null)
        {
            return;
        }
        _rememberSignature = remember;
        var file = Work.NewFile("signature.png");
        File.WriteAllBytes(file, png);
        if (remember)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
                File.WriteAllBytes(saved, png);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The signature is still used now; it is only not kept.
            }
        }
        var image = Images.Decode(file, 2000);
        AddPicture(file, (double)image.PixelHeight / image.PixelWidth, signature: true);
    }

    public override async Task<bool> ConfirmLeaveAsync()
    {
        if (Items.Count == 0)
        {
            return true;
        }
        return await Main.AskAsync(Loc.Get("Edit_LeaveTitle"), Loc.Get("Edit_LeaveText"), Loc.Get("Edit_LeaveYes"), Loc.Get("Common_Cancel"), danger: true);
    }

    public override async Task AcceptFilesAsync(IReadOnlyList<string> files)
    {
        // With a PDF open, a picture dragged in is put onto the page.
        if (HasDoc && files.All(f => Tools.KindOf(f) == InputKind.Images))
        {
            var file = files[0];
            var prepared = await Main.RunBusyAsync(Loc.Get("Busy_Loading"), (_, _) => UprightCopy(file), cancellable: false, fileName: Path.GetFileName(file));
            if (prepared is not null)
            {
                AddPicture(prepared.File, prepared.PixelAspect, signature: false);
            }
            return;
        }
        if (HasDoc && Items.Count > 0 && !await ConfirmLeaveAsync())
        {
            return;
        }
        await base.AcceptFilesAsync(files);
    }

    public override RunResult Run(Progress progress, CancellationToken ct)
    {
        var doc = Doc!;
        var output = Output(Loc.F("Name_Edited", doc.BaseName), ".pdf");
        Stamper.ApplyOverlays(doc.File, Items.Select(i => i.ToOverlay()).ToList(), output.TempPath, progress, ct);
        return new RunResult([output]);
    }

    /// <summary>A picture ready for the page: its upright copy and its height / width in pixels.</summary>
    private sealed record Picture(string File, double PixelAspect);
}
