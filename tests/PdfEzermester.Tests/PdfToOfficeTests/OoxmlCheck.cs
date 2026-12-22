// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace PdfEzermester.Tests.PdfToOfficeTests;

/// <summary>
/// Opens a written .docx/.xlsx/.pptx and checks the package: every XML part is well-formed, every part has a
/// content type, every overridden part exists, and every internal relationship points to an existing part.
/// </summary>
internal sealed class OoxmlCheck
{
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";

    private readonly Dictionary<string, byte[]> _parts = new(StringComparer.OrdinalIgnoreCase);

    public OoxmlCheck(string path)
    {
        using (var zip = ZipFile.OpenRead(path))
        {
            foreach (var e in zip.Entries)
            {
                using var s = e.Open();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                Assert.True(_parts.TryAdd(e.FullName, ms.ToArray()), "duplicate part " + e.FullName);
            }
        }
        Assert.Equal("[Content_Types].xml", _parts.Keys.First());
        foreach (var name in _parts.Keys.Where(n => n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)))
        {
            Xml(name);
        }
        var types = Xml("[Content_Types].xml").Root!;
        var defaults = types.Elements(Ct + "Default").ToDictionary(d => (string)d.Attribute("Extension")!, d => (string)d.Attribute("ContentType")!, StringComparer.OrdinalIgnoreCase);
        var overrides = types.Elements(Ct + "Override").ToDictionary(d => ((string)d.Attribute("PartName")!).TrimStart('/'), d => (string)d.Attribute("ContentType")!, StringComparer.OrdinalIgnoreCase);
        foreach (var part in overrides.Keys)
        {
            Assert.True(_parts.ContainsKey(part), "override for a missing part: " + part);
        }
        foreach (var part in _parts.Keys.Where(p => p != "[Content_Types].xml"))
        {
            var ext = Path.GetExtension(part).TrimStart('.');
            Assert.True(overrides.ContainsKey(part) || defaults.ContainsKey(ext), "no content type for " + part);
        }
        foreach (var rels in _parts.Keys.Where(p => p.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)))
        {
            // "word/_rels/document.xml.rels" belongs to "word/document.xml": targets are relative to "word/".
            var folder = Path.GetDirectoryName(Path.GetDirectoryName(rels))!.Replace('\\', '/');
            foreach (var r in Xml(rels).Root!.Elements(Rel + "Relationship"))
            {
                if ((string?)r.Attribute("TargetMode") == "External")
                {
                    continue;
                }
                var target = Resolve(folder, (string)r.Attribute("Target")!);
                Assert.True(_parts.ContainsKey(target), $"{rels}: missing target {target}");
            }
        }
    }

    public IReadOnlyCollection<string> Parts => _parts.Keys;

    public bool Has(string part) => _parts.ContainsKey(part);

    public XDocument Xml(string part)
    {
        Assert.True(_parts.TryGetValue(part, out var bytes), "missing part " + part);
        // UTF-8 without a byte order mark, as Office writes it.
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "BOM in " + part);
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using var reader = XmlReader.Create(new MemoryStream(bytes), settings);
        return XDocument.Load(reader);
    }

    public byte[] Bytes(string part) => _parts[part];

    private static string Resolve(string folder, string target)
    {
        if (target.StartsWith('/'))
        {
            return target.TrimStart('/');
        }
        var segments = folder.Length == 0 ? new List<string>() : folder.Split('/').ToList();
        foreach (var s in target.Split('/'))
        {
            if (s == "..")
            {
                segments.RemoveAt(segments.Count - 1);
            }
            else if (s != ".")
            {
                segments.Add(s);
            }
        }
        return string.Join('/', segments);
    }
}
