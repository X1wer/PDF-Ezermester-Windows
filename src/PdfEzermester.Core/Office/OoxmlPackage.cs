// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text;

namespace PdfEzermester.Core.Office;

/// <summary>A relationship of a part: <see cref="Target"/> is the resolved part name (no leading slash) unless external.</summary>
public sealed record Rel(string Id, string Type, string Target, bool External)
{
    /// <summary>The last segment of the relationship type, e.g. "image", "slideLayout" (transitional and strict alike).</summary>
    public string Kind => Type[(Type.LastIndexOf('/') + 1)..];
}

/// <summary>
/// An Office Open XML package (a .docx, .xlsx or .pptx file: a ZIP archive of XML parts), read with limits so that
/// damaged or hostile files ("ZIP bombs") cannot exhaust the memory. External links are never followed, and parts are
/// only read into memory, never written to disk.
/// </summary>
public sealed class OoxmlPackage : IDisposable
{
    public const int MaxEntries = 20_000;
    public const long MaxXmlBytes = 120L * 1024 * 1024;
    public const long MaxMediaBytes = 40L * 1024 * 1024;

    private readonly FileStream _file;
    private readonly ZipArchive _zip;
    private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Rel>> _relCache = new(StringComparer.Ordinal);

    public OoxmlPackage(string path)
    {
        try
        {
            _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new OfficeException(OfficeProblem.Damaged, "cannot open package", e);
        }
        try
        {
            _zip = new ZipArchive(_file, ZipArchiveMode.Read);
            var count = 0;
            foreach (var e in _zip.Entries)
            {
                if (++count > MaxEntries)
                {
                    throw new OfficeException(OfficeProblem.TooLarge, "too many parts");
                }
                if (e.FullName.EndsWith('/'))
                {
                    continue;
                }
                _entries[Norm(e.FullName)] = e;
            }
        }
        catch (InvalidDataException e)
        {
            _file.Dispose();
            throw new OfficeException(OfficeProblem.NotOffice, "not a ZIP package", e);
        }
        catch
        {
            _file.Dispose();
            throw;
        }
        if (!Exists("[Content_Types].xml"))
        {
            Dispose();
            throw new OfficeException(OfficeProblem.NotOffice, "not an Office package");
        }
    }

    /// <summary>
    /// Opens a Word, Excel or PowerPoint file, telling apart the cases where it is not one: an old binary file or a
    /// password-protected one (both are OLE compound files), or something else entirely.
    /// </summary>
    public static OoxmlPackage OpenChecked(string path)
    {
        byte[] head = new byte[8];
        int n;
        try
        {
            using var s = File.OpenRead(path);
            n = s.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new OfficeException(OfficeProblem.Damaged, "cannot open file", e);
        }
        if (n == 0)
        {
            throw new OfficeException(OfficeProblem.Empty, "empty file");
        }
        if (n >= 4 && head[0] == 0xD0 && head[1] == 0xCF && head[2] == 0x11 && head[3] == 0xE0)
        {
            // An OLE compound file: an encrypted OOXML package keeps its usual extension, old files have their own.
            var ext = Path.GetExtension(path).ToLowerInvariant();
            var encrypted = ext is ".docx" or ".xlsx" or ".pptx" or ".docm" or ".xlsm" or ".pptm";
            throw new OfficeException(encrypted ? OfficeProblem.Encrypted : OfficeProblem.OldFormat, "OLE compound file");
        }
        if (n < 4 || head[0] != (byte)'P' || head[1] != (byte)'K')
        {
            throw new OfficeException(OfficeProblem.NotOffice, "not a ZIP package");
        }
        return new OoxmlPackage(path);
    }

    public bool Exists(string path) => _entries.ContainsKey(Norm(path));

    private static string Norm(string path) => path.TrimStart('/').ToLowerInvariant();

    private Stream? Open(string path, long limit)
    {
        if (!_entries.TryGetValue(Norm(path), out var e))
        {
            return null;
        }
        if (e.Length > limit)
        {
            throw new OfficeException(OfficeProblem.TooLarge, "part too large: " + path);
        }
        try
        {
            return new LimitedStream(e.Open(), limit);
        }
        catch (InvalidDataException ex)
        {
            throw new OfficeException(OfficeProblem.Damaged, "damaged part: " + path, ex);
        }
    }

    /// <summary>Parses an XML part with <paramref name="block"/>; default when the part does not exist.</summary>
    public T? Xml<T>(string path, Func<MiniXml, T> block)
    {
        using var stream = Open(path, MaxXmlBytes);
        if (stream is null)
        {
            return default;
        }
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, bufferSize: 32 * 1024);
        try
        {
            return block(new MiniXml(reader));
        }
        catch (InvalidDataException e)
        {
            throw new OfficeException(OfficeProblem.Damaged, "damaged part: " + path, e);
        }
    }

    /// <summary>Parses an XML part when it exists; returns whether it did.</summary>
    public bool Xml(string path, Action<MiniXml> block) => Xml(path, x =>
    {
        block(x);
        return true;
    });

    /// <summary>The bytes of a binary part (an image); null when it does not exist, is damaged or is larger than the limit.</summary>
    public byte[]? Bytes(string path, long limit = MaxMediaBytes)
    {
        try
        {
            using var s = Open(path, limit);
            if (s is null)
            {
                return null;
            }
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
        catch (Exception e) when (e is OfficeException or InvalidDataException or IOException)
        {
            return null;
        }
    }

    /// <summary>The relationships of a part ("" for the package's own).</summary>
    public IReadOnlyList<Rel> Rels(string source)
    {
        var key = Norm(source);
        if (_relCache.TryGetValue(key, out var cached))
        {
            return cached;
        }
        var src = source.TrimStart('/');
        var slash = src.LastIndexOf('/');
        var dir = slash < 0 ? "" : src[..slash];
        var relsPath = src.Length == 0 ? "_rels/.rels" : (dir.Length == 0 ? "" : dir + "/") + "_rels/" + src[(slash + 1)..] + ".rels";
        var list = Xml(relsPath, x =>
        {
            var output = new List<Rel>();
            while (x.Next() != MiniXml.XmlEvent.Eof)
            {
                if (x.Event == MiniXml.XmlEvent.Start && x.Name == "Relationship")
                {
                    var id = x.Attr("Id");
                    if (id is null)
                    {
                        continue;
                    }
                    var type = x.Attr("Type") ?? "";
                    var target = x.Attr("Target") ?? "";
                    var external = string.Equals(x.Attr("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
                    output.Add(new Rel(id, type, external ? target : Resolve(dir, target), external));
                }
            }
            return output;
        }) ?? [];
        _relCache[key] = list;
        return list;
    }

    public Rel? Rel(string source, string? id) => id is null ? null : Rels(source).FirstOrDefault(r => r.Id == id && !r.External);

    public Rel? RelOfKind(string source, string kind) => Rels(source).FirstOrDefault(r => r.Kind == kind && !r.External);

    /// <summary>The main part of the document (word/document.xml, xl/workbook.xml, ppt/presentation.xml).</summary>
    public string? MainPart() => RelOfKind("", "officeDocument")?.Target;

    /// <summary>Resolves a relationship target against the folder of its source part.</summary>
    public static string Resolve(string dir, string target)
    {
        var hash = target.IndexOf('#');
        var t = hash >= 0 ? target[..hash] : target;
        var parts = new List<string>();
        if (!t.StartsWith('/'))
        {
            parts.AddRange(dir.Split('/', StringSplitOptions.RemoveEmptyEntries));
        }
        foreach (var seg in t.Split('/'))
        {
            switch (seg)
            {
                case "":
                case ".":
                    break;
                case "..":
                    if (parts.Count > 0)
                    {
                        parts.RemoveAt(parts.Count - 1);
                    }
                    break;
                default:
                    string decoded;
                    try
                    {
                        decoded = Uri.UnescapeDataString(seg);
                    }
                    catch (UriFormatException)
                    {
                        decoded = seg;
                    }
                    parts.Add(decoded);
                    break;
            }
        }
        return string.Join('/', parts);
    }

    public void Dispose()
    {
        _zip?.Dispose();
        _file.Dispose();
    }
}

/// <summary>Stops reading (with an error) after a limit: the sizes in a ZIP's directory cannot be trusted.</summary>
internal sealed class LimitedStream(Stream inner, long limit) : Stream
{
    private long _count;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => _count;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        int n;
        try
        {
            n = inner.Read(buffer);
        }
        catch (InvalidDataException e)
        {
            throw new OfficeException(OfficeProblem.Damaged, "damaged part", e);
        }
        _count += n;
        if (_count > limit)
        {
            throw new OfficeException(OfficeProblem.TooLarge, "part too large");
        }
        return n;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }
        base.Dispose(disposing);
    }
}
