// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text;

namespace PdfEzermester.Core.Office.Writing;

/// <summary>Writes the parts of a new Office Open XML package (a ZIP file).</summary>
public sealed class PackageWriter : IDisposable
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly ZipArchive _zip;

    public PackageWriter(Stream output) => _zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true, Utf8);

    public void Text(string path, string content) => Bytes(path, Utf8.GetBytes(content), compress: true);

    /// <summary>Pictures are already compressed: they are stored as they are.</summary>
    public void Bytes(string path, byte[] content, bool compress = false)
    {
        var entry = _zip.CreateEntry(path, compress ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
        using var s = entry.Open();
        s.Write(content);
    }

    /// <summary>A large XML part written piece by piece (UTF-8 without a byte order mark).</summary>
    public void Stream(string path, Action<TextWriter> write)
    {
        var entry = _zip.CreateEntry(path, CompressionLevel.Optimal);
        using var s = entry.Open();
        using var w = new StreamWriter(s, Utf8, 1 << 16);
        write(w);
    }

    public void Dispose() => _zip.Dispose();
}

/// <summary>Shared pieces of the packages: XML head, escaping, relationships, document properties.</summary>
public static class OoxmlText
{
    public const string XmlHead = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";

    public const string ContentTypesNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    public const string PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    public const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    public const string P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    public const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    public const string WP = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    public const string Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";

    public const string CoreType = "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties";
    public const string AppType = R + "/extended-properties";

    /// <summary>
    /// Escapes text for XML content and attribute values; leaves out the characters XML 1.0 does not allow
    /// (control characters, U+FFFE, U+FFFF and halves of broken surrogate pairs).
    /// </summary>
    public static string Escape(string s)
    {
        var sb = new StringBuilder(s.Length + 16);
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            switch (ch)
            {
                case '&':
                    sb.Append("&amp;");
                    break;
                case '<':
                    sb.Append("&lt;");
                    break;
                case '>':
                    sb.Append("&gt;");
                    break;
                case '"':
                    sb.Append("&quot;");
                    break;
                case '\t' or '\n' or '\r':
                    sb.Append(ch);
                    break;
                default:
                    if (ch < ' ' || ch == 0xFFFE || ch == 0xFFFF)
                    {
                        break;
                    }
                    if (char.IsHighSurrogate(ch))
                    {
                        if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                        {
                            sb.Append(ch).Append(s[i + 1]);
                            i++;
                        }
                        break;
                    }
                    if (char.IsLowSurrogate(ch))
                    {
                        break;
                    }
                    sb.Append(ch);
                    break;
            }
        }
        return sb.ToString();
    }

    public static string Rels(IEnumerable<(string Id, string Type, string Target)> rels)
    {
        var sb = new StringBuilder(XmlHead);
        sb.Append("<Relationships xmlns=\"").Append(PackageRelNs).Append("\">");
        foreach (var (id, type, target) in rels)
        {
            sb.Append("<Relationship Id=\"").Append(id).Append("\" Type=\"").Append(type)
                .Append("\" Target=\"").Append(Escape(target)).Append("\"/>");
        }
        sb.Append("</Relationships>");
        return sb.ToString();
    }

    public static string CoreProps(string title) =>
        XmlHead + "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" " +
        "xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" " +
        "xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">" +
        "<dc:title>" + Escape(title) + "</dc:title><dc:creator>PDF Ezermester</dc:creator></cp:coreProperties>";

    public static string AppProps() =>
        XmlHead + "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\">" +
        "<Application>PDF Ezermester</Application></Properties>";
}
