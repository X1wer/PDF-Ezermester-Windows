// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Media.Imaging;

namespace PdfEzermester.Tests;

/// <summary>Sample files (<c>testdata/</c>) and a temporary folder per test.</summary>
public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PdfEzermesterTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

public static class Samples
{
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "testdata");

    public static string Get(string name) => Path.Combine(Dir, name);

    /// <summary>Saves an image for a person to look at (only when PDFEZ_CHECK_DIR is set).</summary>
    public static void Keep(BitmapSource image, string name)
    {
        var dir = Environment.GetEnvironmentVariable("PDFEZ_CHECK_DIR");
        if (string.IsNullOrEmpty(dir))
        {
            return;
        }
        Directory.CreateDirectory(dir);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = System.IO.File.Create(Path.Combine(dir, name));
        encoder.Save(file);
    }

    /// <summary>The average brightness (0..255) of a rectangle of the image, given as fractions of its size.</summary>
    public static double Brightness(BitmapSource image, double fx0, double fy0, double fx1, double fy1)
    {
        var converted = new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgr32, null, 0);
        int w = converted.PixelWidth, h = converted.PixelHeight;
        var x0 = (int)(fx0 * w);
        var y0 = (int)(fy0 * h);
        var rw = Math.Max(1, (int)((fx1 - fx0) * w));
        var rh = Math.Max(1, (int)((fy1 - fy0) * h));
        var pixels = new byte[rw * rh * 4];
        converted.CopyPixels(new System.Windows.Int32Rect(x0, y0, rw, rh), pixels, rw * 4, 0);
        double sum = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            sum += (pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3.0;
        }
        return sum / (rw * rh);
    }
}
