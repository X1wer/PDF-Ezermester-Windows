// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfSharp.Drawing;

namespace PdfEzermester.Core.Pdf;

/// <summary>
/// Reading pictures with Windows' own codecs (JPEG, PNG, BMP, GIF, TIFF, and WebP/HEIC where Windows has them).
/// JPEG photos go into the PDF unchanged; other pictures are re-encoded (PNG when they have transparency or are PNG
/// screenshots, JPEG otherwise) and reduced to at most <see cref="MaxSide"/> pixels.
/// </summary>
public static class Images
{
    public const int MaxSide = 5000;

    public static readonly string[] Extensions = [".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif"];

    public static bool IsJpeg(string file) => Header(file, 3) is [0xFF, 0xD8, 0xFF];

    public static bool IsPng(string file) => Header(file, 4) is [0x89, (byte)'P', (byte)'N', (byte)'G'];

    private static byte[] Header(string file, int n)
    {
        using var s = File.OpenRead(file);
        var b = new byte[n];
        var read = s.ReadAtLeast(b, n, throwOnEndOfStream: false);
        return read == n ? b : b[..read];
    }

    /// <summary>The clockwise rotation recorded by the camera (EXIF orientation), 0 when there is none.</summary>
    public static int OrientationDegrees(string file)
    {
        try
        {
            using var s = File.OpenRead(file);
            var frame = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            if (frame.Metadata is BitmapMetadata meta && meta.GetQuery("System.Photo.Orientation") is ushort o)
            {
                return o switch
                {
                    3 or 4 => 180,
                    6 or 5 => 90,
                    8 or 7 => 270,
                    _ => 0,
                };
            }
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
        }
        return 0;
    }

    /// <summary>Decodes a picture (any format Windows knows), reduced so that its longer side is at most <paramref name="maxSide"/>.</summary>
    public static BitmapSource Decode(string file, int maxSide = MaxSide)
    {
        try
        {
            using var s = File.OpenRead(file);
            var decoder = BitmapDecoder.Create(s, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            BitmapSource frame = decoder.Frames[0];
            var longest = Math.Max(frame.PixelWidth, frame.PixelHeight);
            if (longest > maxSide)
            {
                var k = (double)maxSide / longest;
                frame = new TransformedBitmap(frame, new ScaleTransform(k, k));
            }
            if (frame.Format != PixelFormats.Bgra32 && frame.Format != PixelFormats.Bgr32)
            {
                frame = new FormatConvertedBitmap(frame, HasAlpha(frame.Format) ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, 0);
            }
            var copy = new WriteableBitmap(frame);
            copy.Freeze();
            return copy;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or InvalidOperationException or ArgumentException or OverflowException)
        {
            throw new UnsupportedImageException(e);
        }
        catch (OutOfMemoryException e)
        {
            throw new TooLargeException(e);
        }
    }

    private static bool HasAlpha(PixelFormat f) =>
        f == PixelFormats.Bgra32 || f == PixelFormats.Pbgra32 || f == PixelFormats.Prgba64 || f == PixelFormats.Rgba64
        || f == PixelFormats.Rgba128Float || f == PixelFormats.Prgba128Float || f == PixelFormats.Indexed8 || f == PixelFormats.Indexed4
        || f == PixelFormats.Indexed2 || f == PixelFormats.Indexed1;

    /// <summary>True when some pixel is not fully opaque.</summary>
    public static bool UsesTransparency(BitmapSource image)
    {
        if (image.Format != PixelFormats.Bgra32)
        {
            return false;
        }
        var stride = image.PixelWidth * 4;
        var pixels = new byte[stride * image.PixelHeight];
        image.CopyPixels(pixels, stride, 0);
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 255)
            {
                return true;
            }
        }
        return false;
    }

    public static byte[] EncodeJpeg(BitmapSource image, int quality = 90)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = quality };
        var source = image.Format == PixelFormats.Bgra32 ? new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0) : image;
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    public static byte[] EncodePng(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// A picture for PDFsharp. JPEGs (when PDFsharp accepts them) are embedded unchanged; the returned rotation is the
    /// camera's, still to be applied. Decoded pictures come back upright from Windows' codec only when their format
    /// carries no orientation, so the rotation is reported for every format.
    /// </summary>
    public static (XImage Image, int Rotation) ForPdf(string file)
    {
        var rotation = OrientationDegrees(file);
        if (IsJpeg(file))
        {
            try
            {
                return (XImage.FromStream(new MemoryStream(File.ReadAllBytes(file))), rotation);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // A JPEG that PDFsharp cannot take as it is: decode and encode it again below.
            }
        }
        var decoded = Decode(file);
        var lossless = UsesTransparency(decoded) || IsPng(file);
        var bytes = lossless ? EncodePng(decoded) : EncodeJpeg(decoded);
        return (XImage.FromStream(new MemoryStream(bytes)), rotation);
    }
}
