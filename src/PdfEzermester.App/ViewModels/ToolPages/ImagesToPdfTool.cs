// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using PdfEzermester.App.Localization;
using PdfEzermester.Core.Pdf;

namespace PdfEzermester.App.ViewModels.ToolPages;

/// <summary>One picture of the list: its file, a small preview, and how much the user turned it.</summary>
public sealed class ImageEntry : ObservableObject
{
    private BitmapSource? _thumb;
    private int _rotation;
    private int _camera;

    public ImageEntry(string file)
    {
        File = file;
    }

    public string File { get; }

    public string Name => Path.GetFileName(File);

    public BitmapSource? Thumb
    {
        get => _thumb;
        private set => Set(ref _thumb, value);
    }

    /// <summary>The user's turn (clockwise degrees).</summary>
    public int Rotation
    {
        get => _rotation;
        set
        {
            if (Set(ref _rotation, ((value % 360) + 360) % 360))
            {
                Raise(nameof(ShownRotation));
            }
        }
    }

    /// <summary>The picture as it will be in the PDF: the camera's turn and the user's.</summary>
    public int ShownRotation => (_camera + _rotation) % 360;

    /// <summary>Reads the picture in the background; false when it is not a picture Windows can read.</summary>
    public async Task<bool> LoadAsync()
    {
        try
        {
            var (thumb, camera) = await Task.Run(() => (Images.Decode(File, 360), Images.OrientationDegrees(File)));
            _camera = camera;
            Thumb = thumb;
            Raise(nameof(ShownRotation));
            return true;
        }
        catch (Exception e) when (e is UnsupportedImageException or TooLargeException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

public sealed class ImagesToPdfTool : ToolViewModel
{
    private PageSizeChoice _pageSize = PageSizeChoice.A4;
    private OrientationChoice _orientation = OrientationChoice.Auto;
    private MarginChoice _margin = MarginChoice.Small;

    public ImagesToPdfTool(MainViewModel main)
        : base(main, ToolKind.ImagesToPdf)
    {
        Items.CollectionChanged += (_, _) =>
        {
            Raise(nameof(IsReady));
            Raise(nameof(HasItems));
            Raise(nameof(OrderText));
            Raise(nameof(PickText));
        };
        MoveEarlierCommand = new RelayCommand(o => Move(o as ImageEntry, -1), o => o is ImageEntry e && Items.IndexOf(e) > 0);
        MoveLaterCommand = new RelayCommand(o => Move(o as ImageEntry, 1), o => o is ImageEntry e && Items.IndexOf(e) < Items.Count - 1);
        RotateLeftCommand = new RelayCommand(o => { if (o is ImageEntry e) { e.Rotation -= 90; } });
        RotateRightCommand = new RelayCommand(o => { if (o is ImageEntry e) { e.Rotation += 90; } });
        RemoveCommand = new RelayCommand(o => { if (o is ImageEntry e) { Items.Remove(e); } });
    }

    public ObservableCollection<ImageEntry> Items { get; } = [];

    public bool HasItems => Items.Count > 0;

    public string OrderText => Loc.F("Images_Order", Items.Count);

    public override string Explain => Loc.Get("Images_Explain");

    public override string ActionText => Loc.Get("Action_MakePdf");

    public override string PickText => Loc.Get(HasItems ? "Pick_MoreImages" : "Pick_Images");

    public override bool IsReady => Items.Count > 0;

    protected override bool PickMultiple => true;

    public ICommand MoveEarlierCommand { get; }

    public ICommand MoveLaterCommand { get; }

    public ICommand RotateLeftCommand { get; }

    public ICommand RotateRightCommand { get; }

    public ICommand RemoveCommand { get; }

    public PageSizeChoice PageSize
    {
        get => _pageSize;
        set
        {
            if (Set(ref _pageSize, value))
            {
                Raise(nameof(UsesOrientation));
            }
        }
    }

    /// <summary>The orientation only matters for A4 and Letter.</summary>
    public bool UsesOrientation => PageSize != PageSizeChoice.FitImage;

    public OrientationChoice Orientation
    {
        get => _orientation;
        set => Set(ref _orientation, value);
    }

    public MarginChoice Margin
    {
        get => _margin;
        set => Set(ref _margin, value);
    }

    private void Move(ImageEntry? e, int by)
    {
        if (e is null)
        {
            return;
        }
        var i = Items.IndexOf(e);
        var j = i + by;
        if (i >= 0 && j >= 0 && j < Items.Count)
        {
            Items.Move(i, j);
        }
    }

    public override async Task AcceptFilesAsync(IReadOnlyList<string> files)
    {
        var skipped = 0;
        var added = new List<ImageEntry>();
        foreach (var f in files)
        {
            if (Tools.KindOf(f) != InputKind.Images)
            {
                skipped++;
                continue;
            }
            var entry = new ImageEntry(f);
            Items.Add(entry);
            added.Add(entry);
        }
        foreach (var entry in added)
        {
            if (!await entry.LoadAsync())
            {
                Items.Remove(entry);
                skipped++;
            }
        }
        if (skipped > 0)
        {
            Main.ShowToast(Loc.F("Error_ImagesSkipped", skipped));
        }
    }

    public override RunResult Run(Progress progress, CancellationToken ct)
    {
        var items = Items.Select(i => new ImageItem(i.File, i.Rotation)).ToList();
        var output = Output(OutputName(), ".pdf");
        ImagesToPdf.Convert(items, PageSize, Orientation, Margin, output.TempPath, progress, ct);
        return new RunResult([output]);
    }

    private string OutputName()
    {
        var first = Path.GetFileNameWithoutExtension(Items[0].File);
        if (first.All(char.IsDigit) || first.Length == 0)
        {
            return Loc.F("Name_ImagesDated", DateTime.Now.ToString("yyyy-MM-dd HH.mm", Loc.Instance.Culture));
        }
        return Items.Count == 1 ? first : Loc.F("Name_Images", first, Items.Count - 1);
    }
}
