// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace PdfEzermester.Core.Util;

/// <summary>An affine transformation x' = a·x + c·y + e, y' = b·x + d·y + f, the way PDF writes matrices.</summary>
public readonly record struct Affine(double A, double B, double C, double D, double E, double F)
{
    public static readonly Affine Identity = new(1, 0, 0, 1, 0, 0);

    public double MapX(double x, double y) => A * x + C * y + E;

    public double MapY(double x, double y) => B * x + D * y + F;

    /// <summary>First <paramref name="other"/>, then this.</summary>
    public Affine Times(Affine other) => new(
        A * other.A + C * other.B,
        B * other.A + D * other.B,
        A * other.C + C * other.D,
        B * other.C + D * other.D,
        A * other.E + C * other.F + E,
        B * other.E + D * other.F + F);

    public Affine Inverse()
    {
        var det = A * D - B * C;
        if (Math.Abs(det) < 1e-12)
        {
            throw new InvalidOperationException("singular matrix");
        }
        return new Affine(D / det, -B / det, -C / det, A / det, (C * F - D * E) / det, (B * E - A * F) / det);
    }

    public static Affine Translate(double x, double y) => new(1, 0, 0, 1, x, y);

    public static Affine Scale(double sx, double sy) => new(sx, 0, 0, sy, 0, 0);

    public static Affine RotateDegrees(double degrees)
    {
        var r = degrees * Math.PI / 180;
        var cos = Math.Cos(r);
        var sin = Math.Sin(r);
        return new Affine(cos, sin, -sin, cos, 0, 0);
    }
}

/// <summary>A rectangle in PDF user space (lower-left and upper-right corner).</summary>
public readonly record struct PageBox(double Llx, double Lly, double Urx, double Ury)
{
    public double Width => Urx - Llx;

    public double Height => Ury - Lly;
}

/// <summary>
/// The page as the user sees it: rotated by the page's /Rotate value (clockwise, 0/90/180/270) and cut to its crop
/// box. "Display space" has its origin in the lower-left corner of the page as seen, y pointing up, in points.
/// </summary>
public readonly record struct DisplayedPage(PageBox Crop, int Rotation)
{
    private int R => ((Rotation % 360) + 360) % 360;

    public double Width => R is 90 or 270 ? Crop.Height : Crop.Width;

    public double Height => R is 90 or 270 ? Crop.Width : Crop.Height;

    /// <summary>Maps display space to the page's user space: drawing with this matrix appears upright to the reader.</summary>
    public Affine DisplayToUser() => R switch
    {
        90 => new Affine(0, 1, -1, 0, Crop.Urx, Crop.Lly),
        180 => new Affine(-1, 0, 0, -1, Crop.Urx, Crop.Ury),
        270 => new Affine(0, -1, 1, 0, Crop.Llx, Crop.Ury),
        _ => new Affine(1, 0, 0, 1, Crop.Llx, Crop.Lly),
    };

    /// <summary>
    /// A point given as a fraction of the shown page (0..1 from the left, 0..1 from the top, as on the screen) in
    /// display space.
    /// </summary>
    public (double X, double Y) FromScreenFraction(double fx, double fy) => (fx * Width, (1 - fy) * Height);
}
