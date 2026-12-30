// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Media;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace PdfEzermester.Core.Render;

/// <summary>
/// One installed font face (family, weight, slant): its metrics for laying out text, and PDFsharp fonts of any size
/// for drawing it. Measuring and drawing use the same font file, so lines break where the text really ends.
/// </summary>
internal sealed class Face
{
    private readonly GlyphTypeface _glyphs;
    private readonly IDictionary<int, ushort> _cmap;
    private readonly IDictionary<ushort, double> _advances;
    private readonly Dictionary<int, double> _widthCache = [];
    private readonly Dictionary<double, XFont> _fonts = [];
    private readonly XStyleSimulations _simulations;
    private XGlyphTypeface? _pdfFace;

    /// <param name="simulateBold">The family has no bold face: thicken the regular one.</param>
    /// <param name="simulateItalic">The family has no italic face: slant the upright one.</param>
    public Face(string family, Typeface typeface, GlyphTypeface glyphs, bool bold, bool italic, bool simulateBold, bool simulateItalic)
    {
        Family = family;
        Typeface = typeface;
        _glyphs = glyphs;
        _cmap = glyphs.CharacterToGlyphMap;
        _advances = glyphs.AdvanceWidths;
        Bold = bold;
        Italic = italic;
        Ascent = glyphs.Baseline;
        Descent = Math.Max(0.05, glyphs.Height - glyphs.Baseline);
        if (Ascent <= 0.1 || Ascent > 3)
        {
            Ascent = 0.9;
        }
        var s = XStyleSimulations.None;
        if (simulateBold || (glyphs.StyleSimulations & StyleSimulations.BoldSimulation) != 0)
        {
            s |= XStyleSimulations.BoldSimulation;
        }
        if (simulateItalic || (glyphs.StyleSimulations & StyleSimulations.ItalicSimulation) != 0)
        {
            s |= XStyleSimulations.ItalicSimulation;
        }
        _simulations = s;
    }

    public string Family { get; }

    public Typeface Typeface { get; }

    /// <summary>The font file the face was loaded from.</summary>
    public Uri Source => _glyphs.FontUri;

    public bool Bold { get; }

    public bool Italic { get; }

    /// <summary>Ascent and descent as fractions of the font size (Windows line metrics, as Office uses them).</summary>
    public double Ascent { get; }

    public double Descent { get; }

    public bool Has(int codePoint) => _cmap.ContainsKey(codePoint);

    /// <summary>Advance width of a character as a fraction of the font size (0.5 for characters the face lacks).</summary>
    public double Advance(int codePoint)
    {
        if (_widthCache.TryGetValue(codePoint, out var w))
        {
            return w;
        }
        w = _cmap.TryGetValue(codePoint, out var glyph) && _advances.TryGetValue(glyph, out var a) ? a : 0.5;
        _widthCache[codePoint] = w;
        return w;
    }

    public double Width(string text, double size)
    {
        double sum = 0;
        for (var i = 0; i < text.Length; i++)
        {
            int cp = text[i];
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                cp = char.ConvertToUtf32(text[i], text[i + 1]);
                i++;
            }
            sum += Advance(cp);
        }
        return sum * size;
    }

    public XFont Font(double size)
    {
        var key = Math.Round(Math.Clamp(size, 0.5, 4000), 2);
        if (!_fonts.TryGetValue(key, out var f))
        {
            _pdfFace ??= XGlyphTypeface.GetOrCreateFromWpf(Typeface) ?? throw new InvalidOperationException("font not usable");
            f = new XFont(_pdfFace, key, new XPdfFontOptions(PdfFontEncoding.Unicode), _simulations);
            _fonts[key] = f;
        }
        return f;
    }

    /// <summary>
    /// Whether PDFsharp can use this face; a face of a font collection (.ttc, for example Cambria) is first copied out
    /// into a font file of its own, because PDFsharp cannot embed collections. False: use another font.
    /// </summary>
    public bool Usable()
    {
        try
        {
            Font(10);
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArgumentException or IOException or IndexOutOfRangeException)
        {
            _fonts.Clear();
            _pdfFace = null;
        }
        try
        {
            var index = int.TryParse(_glyphs.FontUri.Fragment.TrimStart('#'), out var i) ? i : 0;
            byte[] data;
            using (var stream = _glyphs.GetFontStream())
            using (var ms = new MemoryStream())
            {
                stream.CopyTo(ms);
                data = ms.ToArray();
            }
            if (FontCollection.Extract(data, index) is not byte[] ttf)
            {
                return false;
            }
            _pdfFace = new XGlyphTypeface(XFontSource.GetOrCreateFrom(ttf));
            Font(10);
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArgumentException or IOException or IndexOutOfRangeException or OverflowException)
        {
            _pdfFace = null;
            _fonts.Clear();
            return false;
        }
    }
}

/// <summary>
/// The installed fonts for the font names of Office documents. A name that is not installed gets a similar font
/// (Aptos → Calibri, serif names → Times New Roman, and so on); characters a font lacks are drawn with a font that has
/// them (Segoe UI, Segoe UI Symbol, Segoe UI Emoji, …), so nothing crashes on unusual text. A name that is really a place
/// (a path or an address) counts as not installed: a document cannot make the program load anything from elsewhere.
/// </summary>
internal sealed class FontSet
{
    private static readonly string[] Serif = ["times", "cambria", "georgia", "garamond", "book antiqua", "palatino", "constantia", "century", "baskerville", "bookman", "serif", "minion", "liberation serif", "noto serif", "droid serif"];
    private static readonly string[] Mono = ["courier", "consolas", "lucida console", "mono", "menlo", "inconsolata"];

    /// <summary>Fonts tried, in order, for a character the chosen font does not have.</summary>
    private static readonly string[] Fallbacks =
    [
        "Segoe UI", "Arial", "Segoe UI Symbol", "Segoe UI Emoji", "Cambria Math", "Segoe UI Historic", "Nirmala UI", "Ebrima",
        "Leelawadee UI", "Gadugi", "Microsoft Himalaya", "Mongolian Baiti", "Yu Gothic", "Microsoft YaHei", "Microsoft JhengHei",
        "Malgun Gothic", "MS Gothic", "SimSun", "Javanese Text", "Myanmar Text", "Sylfaen", "Arial Unicode MS",
    ];

    private readonly Dictionary<(string, bool, bool), Face> _faces = [];
    private readonly Dictionary<(string, bool, bool), Face?> _exact = [];
    private readonly Dictionary<(int, bool, bool), Face?> _fallback = [];

    /// <summary>Every face loaded so far.</summary>
    public IEnumerable<Face> Loaded => _exact.Values.OfType<Face>();

    /// <summary>The installed face for a document's font name (null: the body font).</summary>
    public Face Get(string? name, bool bold, bool italic)
    {
        var n = string.IsNullOrWhiteSpace(name) ? "Calibri" : name.Trim();
        var key = (n.ToLowerInvariant(), bold, italic);
        if (_faces.TryGetValue(key, out var face))
        {
            return face;
        }
        face = Exact(n, bold, italic);
        if (face is null)
        {
            foreach (var candidate in Substitutes(n))
            {
                face = Exact(candidate, bold, italic);
                if (face is not null)
                {
                    break;
                }
            }
        }
        face ??= Exact("Segoe UI", bold, italic) ?? Exact("Arial", bold, italic) ?? throw new InvalidOperationException("no usable font installed");
        _faces[key] = face;
        return face;
    }

    /// <summary>A face that has <paramref name="codePoint"/>, preferring <paramref name="primary"/>.</summary>
    public Face For(int codePoint, Face primary)
    {
        if (primary.Has(codePoint))
        {
            return primary;
        }
        var key = (codePoint, primary.Bold, primary.Italic);
        if (!_fallback.TryGetValue(key, out var found))
        {
            found = null;
            foreach (var name in Fallbacks)
            {
                var f = Exact(name, primary.Bold, primary.Italic);
                if (f is not null && f.Has(codePoint))
                {
                    found = f;
                    break;
                }
            }
            _fallback[key] = found;
        }
        return found ?? primary;
    }

    private Face? Exact(string name, bool bold, bool italic)
    {
        var key = (name.ToLowerInvariant(), bold, italic);
        if (_exact.TryGetValue(key, out var face))
        {
            return face;
        }
        face = null;
        try
        {
            face = Resolve(name, bold, italic);
        }
        catch (Exception e) when (e is ArgumentException or UriFormatException or IOException or InvalidOperationException)
        {
            face = null;
        }
        _exact[key] = face;
        return face;
    }

    /// <summary>
    /// Whether a name can only mean an installed font. For Windows a font name can also be a place, "C:\folder\#Name" or
    /// "\\server\share\#Name", and it would load the font from there, even over the network: a document must never be able
    /// to do that.
    /// </summary>
    private static bool IsPlain(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 100 && !name.AsSpan().ContainsAny("/\\:#");

    /// <summary>
    /// The only way from a name to Windows' fonts, for names out of documents and out of font files alike. Null when the
    /// name is not plain or not installed.
    /// </summary>
    private static (Typeface Typeface, GlyphTypeface Glyphs)? Installed(string name, FontStyle style, FontWeight weight, FontStretch stretch)
    {
        if (!IsPlain(name))
        {
            return null;
        }
        var typeface = new Typeface(new FontFamily(name), style, weight, stretch);
        return typeface.TryGetGlyphTypeface(out var glyphs) ? (typeface, glyphs) : null;
    }

    private static Face? Resolve(string name, bool bold, bool italic)
    {
        var style = italic ? FontStyles.Italic : FontStyles.Normal;
        var weight = bold ? FontWeights.Bold : FontWeights.Normal;
        if (Installed(name, style, weight, FontStretches.Normal) is not var (typeface, glyphs))
        {
            return null;
        }
        // A family found by its legacy name ("Arial Narrow") may give its regular face for a bold request: look for the
        // real bold or italic face in its typographic family, with its width.
        if (!Matches(glyphs, bold, italic))
        {
            var families = new[] { name }.Concat(glyphs.FamilyNames.Values).Concat(glyphs.Win32FamilyNames.Values).Distinct();
            foreach (var family in families)
            {
                if (Installed(family, style, weight, glyphs.Stretch) is var (t2, g2) && Matches(g2, bold, italic) && Covers(g2, glyphs))
                {
                    typeface = t2;
                    glyphs = g2;
                    break;
                }
            }
        }
        var isBold = glyphs.Weight.ToOpenTypeWeight() >= 600 || (glyphs.StyleSimulations & StyleSimulations.BoldSimulation) != 0;
        var isItalic = glyphs.Style != FontStyles.Normal || (glyphs.StyleSimulations & StyleSimulations.ItalicSimulation) != 0;
        var face = new Face(name, typeface, glyphs, bold, italic, bold && !isBold, italic && !isItalic);
        return face.Usable() ? face : null;
    }

    private static bool Matches(GlyphTypeface g, bool bold, bool italic)
    {
        var isBold = g.Weight.ToOpenTypeWeight() >= 600 || (g.StyleSimulations & StyleSimulations.BoldSimulation) != 0;
        var isItalic = g.Style != FontStyles.Normal || (g.StyleSimulations & StyleSimulations.ItalicSimulation) != 0;
        return (!bold || isBold) && (!italic || isItalic);
    }

    /// <summary>The replacement face belongs to the same font (same stretch), not to some fallback.</summary>
    private static bool Covers(GlyphTypeface candidate, GlyphTypeface original) => candidate.Stretch == original.Stretch;

    /// <summary>Installed fonts that look like the named one, most similar first.</summary>
    private static IEnumerable<string> Substitutes(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.StartsWith("aptos", StringComparison.Ordinal))
        {
            yield return n.Contains("display") ? "Calibri Light" : n.Contains("narrow") ? "Arial Narrow" : "Calibri";
            yield return "Segoe UI";
        }
        if (Mono.Any(n.Contains))
        {
            yield return "Consolas";
            yield return "Courier New";
        }
        if (Serif.Any(n.Contains))
        {
            yield return n.Contains("cambria") ? "Cambria" : "Times New Roman";
            yield return "Times New Roman";
            yield return "Georgia";
        }
        if (n.Contains("narrow") || n.Contains("condensed"))
        {
            yield return "Arial Narrow";
        }
        if (n.Contains("light"))
        {
            yield return "Calibri Light";
            yield return "Segoe UI Light";
        }
        if (n.Contains("helvetica") || n.Contains("arial") || n.Contains("liberation sans") || n.Contains("roboto"))
        {
            yield return "Arial";
        }
        yield return "Calibri";
        yield return "Arial";
        yield return "Segoe UI";
    }
}

/// <summary>Copies one font out of a TrueType collection (.ttc) into a font file of its own.</summary>
internal static class FontCollection
{
    public static byte[]? Extract(byte[] data, int index)
    {
        static uint U32(byte[] d, int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);
        static ushort U16(byte[] d, int o) => (ushort)(d[o] << 8 | d[o + 1]);
        if (data.Length < 12 || data[0] != 't' || data[1] != 't' || data[2] != 'c' || data[3] != 'f')
        {
            return null;
        }
        var numFonts = U32(data, 8);
        if (index < 0 || index >= numFonts || 12 + 4 * index + 4 > data.Length)
        {
            return null;
        }
        var start = (int)U32(data, 12 + 4 * index);
        if (start < 0 || start + 12 > data.Length)
        {
            return null;
        }
        var numTables = U16(data, start + 4);
        if (start + 12 + 16 * numTables > data.Length)
        {
            return null;
        }
        var tables = new List<(int Record, int Offset, int Length)>();
        for (var t = 0; t < numTables; t++)
        {
            var rec = start + 12 + 16 * t;
            var offset = (int)U32(data, rec + 8);
            var length = (int)U32(data, rec + 12);
            if (offset < 0 || length < 0 || (long)offset + length > data.Length)
            {
                return null;
            }
            tables.Add((rec, offset, length));
        }
        using var output = new MemoryStream();
        // The font's header and table directory, then each table (4-byte aligned) at its new place.
        output.Write(data, start, 12);
        var dataStart = 12 + 16 * numTables;
        var pos = dataStart;
        var directory = new byte[16 * numTables];
        for (var t = 0; t < numTables; t++)
        {
            Array.Copy(data, tables[t].Record, directory, 16 * t, 8);
            var o = 16 * t + 8;
            directory[o] = (byte)(pos >> 24);
            directory[o + 1] = (byte)(pos >> 16);
            directory[o + 2] = (byte)(pos >> 8);
            directory[o + 3] = (byte)pos;
            Array.Copy(data, tables[t].Record + 12, directory, 16 * t + 12, 4);
            pos += (tables[t].Length + 3) & ~3;
        }
        output.Write(directory);
        foreach (var (_, offset, length) in tables)
        {
            output.Write(data, offset, length);
            var pad = ((length + 3) & ~3) - length;
            for (var k = 0; k < pad; k++)
            {
                output.WriteByte(0);
            }
        }
        return output.ToArray();
    }
}
