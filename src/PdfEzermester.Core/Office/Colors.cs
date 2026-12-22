// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace PdfEzermester.Core.Office;

/// <summary>Colours as 0xAARRGGBB integers, and the colour arithmetic of Office files.</summary>
public static class Colors
{
    public const int Black = unchecked((int)0xFF000000);
    public const int White = unchecked((int)0xFFFFFFFF);

    public static int Opaque(int rgb) => unchecked((int)0xFF000000) | (rgb & 0xFFFFFF);

    /// <summary>"RRGGBB" or "AARRGGBB" (Excel writes the alpha first, often as FF or 00 meaning opaque).</summary>
    public static int? Hex(string? s)
    {
        if (s is null)
        {
            return null;
        }
        var v = s.Trim().TrimStart('#');
        if (v.Length is not (6 or 8) || !long.TryParse(v, System.Globalization.NumberStyles.HexNumber, null, out var n))
        {
            return null;
        }
        return Opaque((int)(n & 0xFFFFFF));
    }

    public static int R(int c) => (c >> 16) & 0xFF;

    public static int G(int c) => (c >> 8) & 0xFF;

    public static int B(int c) => c & 0xFF;

    public static int A(int c) => (int)(((uint)c >> 24) & 0xFF);

    public static int Rgb(int r, int g, int b, int a = 255) =>
        (Math.Clamp(a, 0, 255) << 24) | (Math.Clamp(r, 0, 255) << 16) | (Math.Clamp(g, 0, 255) << 8) | Math.Clamp(b, 0, 255);

    public static int WithAlpha(int c, float alpha) => (c & 0xFFFFFF) | ((int)Math.Round(Math.Clamp(alpha, 0f, 1f) * 255) << 24);

    /// <summary>RGB to hue (0..360), saturation and lightness (0..1).</summary>
    public static (float H, float S, float L) ToHsl(int c)
    {
        var rf = R(c) / 255f;
        var gf = G(c) / 255f;
        var bf = B(c) / 255f;
        var mx = Math.Max(rf, Math.Max(gf, bf));
        var mn = Math.Min(rf, Math.Min(gf, bf));
        var l = (mx + mn) / 2;
        if (mx == mn)
        {
            return (0f, 0f, l);
        }
        var d = mx - mn;
        var s = l > 0.5f ? d / (2 - mx - mn) : d / (mx + mn);
        float h;
        if (mx == rf)
        {
            h = (gf - bf) / d + (gf < bf ? 6 : 0);
        }
        else if (mx == gf)
        {
            h = (bf - rf) / d + 2;
        }
        else
        {
            h = (rf - gf) / d + 4;
        }
        return (h * 60f, s, l);
    }

    public static int FromHsl(float h, float s, float l, int alpha = 255)
    {
        var ss = Math.Clamp(s, 0f, 1f);
        var ll = Math.Clamp(l, 0f, 1f);
        if (ss == 0f)
        {
            var v = (int)Math.Round(ll * 255);
            return Rgb(v, v, v, alpha);
        }
        var q = ll < 0.5f ? ll * (1 + ss) : ll + ss - ll * ss;
        var p = 2 * ll - q;
        float Hue(float t)
        {
            if (t < 0)
            {
                t += 1;
            }
            if (t > 1)
            {
                t -= 1;
            }
            return t < 1f / 6 ? p + (q - p) * 6 * t : t < 1f / 2 ? q : t < 2f / 3 ? p + (q - p) * (2f / 3 - t) * 6 : p;
        }
        var hh = h / 360f;
        return Rgb((int)Math.Round(Hue(hh + 1f / 3) * 255), (int)Math.Round(Hue(hh) * 255), (int)Math.Round(Hue(hh - 1f / 3) * 255), alpha);
    }

    /// <summary>Excel's tint: negative darkens, positive lightens (applied to the lightness).</summary>
    public static int Tint(int c, double tint)
    {
        if (tint == 0.0)
        {
            return c;
        }
        var (h, s, l) = ToHsl(c);
        var t = (float)tint;
        var nl = tint < 0 ? l * (1 + t) : l * (1 - t) + t;
        return FromHsl(h, s, nl, A(c));
    }

    /// <summary>DrawingML lumMod/lumOff (fractions, e.g. 0.75 and 0.25).</summary>
    public static int Lum(int c, float mod, float off)
    {
        var (h, s, l) = ToHsl(c);
        return FromHsl(h, s, l * mod + off, A(c));
    }

    public static int SatMod(int c, float mod)
    {
        var (h, s, l) = ToHsl(c);
        return FromHsl(h, s * mod, l, A(c));
    }

    /// <summary>DrawingML tint (towards white): a fraction 0..1 of the original colour.</summary>
    public static int DrawingTint(int c, float t) => Rgb(
        (int)Math.Round(255 - (255 - R(c)) * t), (int)Math.Round(255 - (255 - G(c)) * t), (int)Math.Round(255 - (255 - B(c)) * t), A(c));

    /// <summary>DrawingML shade (towards black).</summary>
    public static int Shade(int c, float s) => Rgb((int)Math.Round(R(c) * s), (int)Math.Round(G(c) * s), (int)Math.Round(B(c) * s), A(c));

    /// <summary>The standard palette of Excel's indexed colours.</summary>
    public static readonly int[] Indexed = new[]
    {
        0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
        0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF,
        0x800000, 0x008000, 0x000080, 0x808000, 0x800080, 0x008080, 0xC0C0C0, 0x808080,
        0x9999FF, 0x993366, 0xFFFFCC, 0xCCFFFF, 0x660066, 0xFF8080, 0x0066CC, 0xCCCCFF,
        0x000080, 0xFF00FF, 0xFFFF00, 0x00FFFF, 0x800080, 0x800000, 0x008080, 0x0000FF,
        0x00CCFF, 0xCCFFFF, 0xCCFFCC, 0xFFFF99, 0x99CCFF, 0xFF99CC, 0xCC99FF, 0xFFCC99,
        0x3366FF, 0x33CCCC, 0x99CC00, 0xFFCC00, 0xFF9900, 0xFF6600, 0x666699, 0x969696,
        0x003366, 0x339966, 0x003300, 0x333300, 0x993300, 0x993366, 0x333399, 0x333333,
    }.Select(Opaque).ToArray();

    /// <summary>Named DrawingML preset colours (the common ones).</summary>
    public static readonly IReadOnlyDictionary<string, int> Preset = new Dictionary<string, int>
    {
        ["black"] = 0x000000, ["white"] = 0xFFFFFF, ["red"] = 0xFF0000, ["green"] = 0x008000, ["blue"] = 0x0000FF,
        ["yellow"] = 0xFFFF00, ["gray"] = 0x808080, ["grey"] = 0x808080, ["darkGray"] = 0xA9A9A9, ["lightGray"] = 0xD3D3D3,
        ["orange"] = 0xFFA500, ["purple"] = 0x800080, ["navy"] = 0x000080, ["maroon"] = 0x800000, ["silver"] = 0xC0C0C0,
        ["cyan"] = 0x00FFFF, ["magenta"] = 0xFF00FF, ["lime"] = 0x00FF00, ["teal"] = 0x008080, ["olive"] = 0x808000,
        ["darkBlue"] = 0x00008B, ["darkRed"] = 0x8B0000, ["darkGreen"] = 0x006400, ["brown"] = 0xA52A2A, ["pink"] = 0xFFC0CB,
        ["gold"] = 0xFFD700, ["indigo"] = 0x4B0082, ["violet"] = 0xEE82EE, ["skyBlue"] = 0x87CEEB, ["tan"] = 0xD2B48C,
    }.ToDictionary(kv => kv.Key, kv => Opaque(kv.Value));
}

/// <summary>The 12 colours of an Office theme, by their DrawingML names (dk1, lt1, accent1, …).</summary>
public sealed class ThemeColors(IReadOnlyDictionary<string, int> colors)
{
    private static readonly string[] ExcelOrder = ["lt1", "dk1", "lt2", "dk2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];

    public static readonly ThemeColors Default = new(new Dictionary<string, int>
    {
        ["dk1"] = 0x000000, ["lt1"] = 0xFFFFFF, ["dk2"] = 0x44546A, ["lt2"] = 0xE7E6E6,
        ["accent1"] = 0x4472C4, ["accent2"] = 0xED7D31, ["accent3"] = 0xA5A5A5, ["accent4"] = 0xFFC000,
        ["accent5"] = 0x5B9BD5, ["accent6"] = 0x70AD47, ["hlink"] = 0x0563C1, ["folHlink"] = 0x954F72,
    }.ToDictionary(kv => kv.Key, kv => Colors.Opaque(kv.Value)));

    public IReadOnlyDictionary<string, int> All { get; } = colors;

    public int? this[string name] => All.TryGetValue(name, out var c) ? c : null;

    /// <summary>Excel's theme colour index: 0 lt1, 1 dk1, 2 lt2, 3 dk2, 4–9 accents, 10 hlink, 11 folHlink.</summary>
    public int? Excel(int index) => index >= 0 && index < ExcelOrder.Length ? this[ExcelOrder[index]] : null;
}

/// <summary>Theme colours and fonts read from a theme part (a:theme).</summary>
public sealed record ThemeInfo(ThemeColors Colors, string? MajorFont, string? MinorFont)
{
    public static readonly ThemeInfo Default = new(ThemeColors.Default, "Calibri Light", "Calibri");

    private static readonly HashSet<string> SchemeNames = ["dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"];

    public static ThemeInfo Read(OoxmlPackage pkg, string? path)
    {
        if (path is null)
        {
            return Default;
        }
        return pkg.Xml(path, x =>
        {
            var colors = new Dictionary<string, int>(ThemeColors.Default.All);
            string? major = null;
            string? minor = null;
            var inScheme = false;
            string? section = null;
            while (x.Next() != MiniXml.XmlEvent.Eof)
            {
                if (x.Event != MiniXml.XmlEvent.Start)
                {
                    if (x.Event == MiniXml.XmlEvent.End && x.Name is "majorFont" or "minorFont")
                    {
                        section = null;
                    }
                    if (x.Event == MiniXml.XmlEvent.End && x.Name == "clrScheme")
                    {
                        inScheme = false;
                        section = null;
                    }
                    continue;
                }
                switch (x.Name)
                {
                    case "clrScheme":
                        inScheme = true;
                        break;
                    case var n when SchemeNames.Contains(n):
                        if (inScheme)
                        {
                            section = "c:" + n;
                        }
                        break;
                    case "srgbClr":
                        if (section?.StartsWith("c:", StringComparison.Ordinal) == true && Office.Colors.Hex(x.AttrAny("val")) is int c1)
                        {
                            colors[section[2..]] = c1;
                        }
                        break;
                    case "sysClr":
                        if (section?.StartsWith("c:", StringComparison.Ordinal) == true && Office.Colors.Hex(x.AttrAny("lastClr")) is int c2)
                        {
                            colors[section[2..]] = c2;
                        }
                        break;
                    case "majorFont":
                        section = "major";
                        break;
                    case "minorFont":
                        section = "minor";
                        break;
                    case "latin":
                        if (section == "major")
                        {
                            major ??= x.AttrAny("typeface");
                        }
                        else if (section == "minor")
                        {
                            minor ??= x.AttrAny("typeface");
                        }
                        break;
                }
            }
            return new ThemeInfo(new ThemeColors(colors), major, minor);
        }) ?? Default;
    }
}
