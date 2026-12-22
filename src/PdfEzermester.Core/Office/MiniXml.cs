// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;

namespace PdfEzermester.Core.Office;

/// <summary>
/// A small, namespace-aware XML pull parser for the parts of Office documents. It reads the text as it comes (large
/// sheets are not held in memory twice) and refuses document type declarations: Office files never have them, so no
/// entity tricks ("billion laughs", external entities) can reach the app. Names are reported by local name and
/// namespace URI.
/// </summary>
public sealed class MiniXml
{
    public enum XmlEvent
    {
        Start,
        End,
        Text,
        Eof,
    }

    public const string NoNamespace = "";

    /// <summary>The deepest element nesting accepted.</summary>
    public const int MaxDepth = 256;

    private static readonly Dictionary<string, string> DefaultPrefixes = new() { ["xml"] = "http://www.w3.org/XML/1998/namespace" };

    private readonly TextReader _reader;
    private readonly char[] _buf = new char[16 * 1024];
    private int _len;
    private int _pos;

    private readonly List<string> _attrLocal = [];
    private readonly List<string> _attrNs = [];
    private readonly List<string> _attrValue = [];
    private readonly List<(Dictionary<string, string> Prefixes, string QName)> _scopes = [];
    private bool _pendingEnd;
    private string _pendingEndName = "";
    private string _pendingEndNs = "";

    public MiniXml(TextReader reader) => _reader = reader;

    public XmlEvent Event { get; private set; } = XmlEvent.Eof;

    /// <summary>Local name of the current element (Start and End).</summary>
    public string Name { get; private set; } = "";

    public string Namespace { get; private set; } = "";

    /// <summary>Text of a Text event.</summary>
    public string Text { get; private set; } = "";

    /// <summary>Nesting depth: 1 inside the root element.</summary>
    public int Depth { get; private set; }

    public int AttributeCount => _attrLocal.Count;

    public string AttributeName(int i) => _attrLocal[i];

    public string AttributeNamespace(int i) => _attrNs[i];

    public string AttributeValue(int i) => _attrValue[i];

    /// <summary>The attribute with this local name; <paramref name="ns"/> null means any namespace.</summary>
    public string? Attr(string local, string? ns = NoNamespace)
    {
        for (var i = 0; i < _attrLocal.Count; i++)
        {
            if (_attrLocal[i] == local && (ns is null || _attrNs[i] == ns))
            {
                return _attrValue[i];
            }
        }
        return null;
    }

    /// <summary>An attribute in any namespace, preferring one without namespace.</summary>
    public string? AttrAny(string local) => Attr(local, NoNamespace) ?? Attr(local, null);

    public XmlEvent Next()
    {
        if (_pendingEnd)
        {
            _pendingEnd = false;
            Name = _pendingEndName;
            Namespace = _pendingEndNs;
            ClearAttributes();
            Depth--;
            return Event = XmlEvent.End;
        }
        while (true)
        {
            if (!Ensure(1))
            {
                return Event = XmlEvent.Eof;
            }
            if (_buf[_pos] != '<')
            {
                Text = ReadCharData();
                return Event = XmlEvent.Text;
            }
            if (StartsWith("<!--"))
            {
                ReadUntil("-->");
                continue;
            }
            if (StartsWith("<![CDATA["))
            {
                _pos += 9;
                Text = ReadUntil("]]>");
                return Event = XmlEvent.Text;
            }
            if (StartsWith("<?"))
            {
                ReadUntil("?>");
                continue;
            }
            if (StartsWith("<!"))
            {
                throw new OfficeException("DTD or declaration not allowed");
            }
            if (StartsWith("</"))
            {
                _pos += 2;
                var q = ReadName();
                SkipSpaces();
                Expect('>');
                if (_scopes.Count == 0)
                {
                    throw new OfficeException("unexpected end tag " + q);
                }
                var scope = _scopes[^1];
                _scopes.RemoveAt(_scopes.Count - 1);
                if (scope.QName != q)
                {
                    throw new OfficeException("mismatched end tag " + q);
                }
                ResolveElement(q, scope.Prefixes);
                ClearAttributes();
                Depth--;
                return Event = XmlEvent.End;
            }
            _pos++;
            ReadStartTag();
            return Event = XmlEvent.Start;
        }
    }

    /// <summary>Skips the rest of the current element (call at Start); afterwards the parser is at its End.</summary>
    public void Skip()
    {
        if (Event != XmlEvent.Start)
        {
            return;
        }
        var target = Depth - 1;
        while (true)
        {
            var e = Next();
            if (e == XmlEvent.Eof || (e == XmlEvent.End && Depth == target))
            {
                return;
            }
        }
    }

    /// <summary>All text inside the current element (call at Start), ending at its End.</summary>
    public string ReadText()
    {
        if (Event != XmlEvent.Start)
        {
            return "";
        }
        var sb = new StringBuilder();
        var target = Depth - 1;
        while (true)
        {
            switch (Next())
            {
                case XmlEvent.Text:
                    sb.Append(Text);
                    break;
                case XmlEvent.End when Depth == target:
                case XmlEvent.Eof:
                    return sb.ToString();
            }
        }
    }

    /// <summary>
    /// Calls <paramref name="onChild"/> for every direct child element of the current element (call at Start). The
    /// callback is at the child's Start and must leave the parser at the child's End (by reading it or with
    /// <see cref="Skip"/>); if it does not move, the child is skipped. Returns at the current element's End.
    /// </summary>
    public void Children(Action<MiniXml> onChild)
    {
        var level = Depth;
        while (true)
        {
            switch (Next())
            {
                case XmlEvent.Start:
                    if (Depth == level + 1)
                    {
                        var before = Depth;
                        onChild(this);
                        if (Event == XmlEvent.Start && Depth == before)
                        {
                            Skip();
                        }
                    }
                    break;
                case XmlEvent.End:
                    if (Depth < level)
                    {
                        return;
                    }
                    break;
                case XmlEvent.Eof:
                    return;
            }
        }
    }

    private void ClearAttributes()
    {
        _attrLocal.Clear();
        _attrNs.Clear();
        _attrValue.Clear();
    }

    private string ReadCharData()
    {
        var sb = new StringBuilder();
        while (Ensure(1) && _buf[_pos] != '<')
        {
            var c = _buf[_pos];
            if (c == '&')
            {
                sb.Append(ReadEntity());
            }
            else
            {
                sb.Append(c);
                _pos++;
            }
        }
        return sb.ToString();
    }

    private void ReadStartTag()
    {
        var q = ReadName();
        var rawNames = new List<string>();
        var rawValues = new List<string>();
        var selfClosing = false;
        while (true)
        {
            SkipSpaces();
            if (!Ensure(1))
            {
                throw new OfficeException("unexpected end in tag");
            }
            var c = _buf[_pos];
            if (c == '/')
            {
                _pos++;
                Expect('>');
                selfClosing = true;
                break;
            }
            if (c == '>')
            {
                _pos++;
                break;
            }
            var an = ReadName();
            SkipSpaces();
            Expect('=');
            SkipSpaces();
            if (!Ensure(1))
            {
                throw new OfficeException("bad attribute");
            }
            var quote = _buf[_pos];
            if (quote != '"' && quote != '\'')
            {
                throw new OfficeException("bad attribute");
            }
            _pos++;
            var sb = new StringBuilder();
            while (true)
            {
                if (!Ensure(1))
                {
                    throw new OfficeException("unexpected end in attribute");
                }
                var ch = _buf[_pos];
                if (ch == quote)
                {
                    _pos++;
                    break;
                }
                if (ch == '&')
                {
                    sb.Append(ReadEntity());
                }
                else
                {
                    // Attribute value normalization: tabs and line breaks become spaces.
                    sb.Append(ch is '\t' or '\n' or '\r' ? ' ' : ch);
                    _pos++;
                }
            }
            rawNames.Add(an);
            rawValues.Add(sb.ToString());
        }
        var parent = _scopes.Count > 0 ? _scopes[^1].Prefixes : DefaultPrefixes;
        var prefixes = parent;
        for (var i = 0; i < rawNames.Count; i++)
        {
            var n = rawNames[i];
            if (n == "xmlns" || n.StartsWith("xmlns:", StringComparison.Ordinal))
            {
                if (ReferenceEquals(prefixes, parent))
                {
                    prefixes = new Dictionary<string, string>(parent);
                }
                prefixes[n == "xmlns" ? "" : n[6..]] = rawValues[i];
            }
        }
        ClearAttributes();
        for (var i = 0; i < rawNames.Count; i++)
        {
            var n = rawNames[i];
            if (n == "xmlns" || n.StartsWith("xmlns:", StringComparison.Ordinal))
            {
                continue;
            }
            var colon = n.IndexOf(':');
            if (colon < 0)
            {
                _attrLocal.Add(n);
                _attrNs.Add(NoNamespace);
            }
            else
            {
                _attrLocal.Add(n[(colon + 1)..]);
                _attrNs.Add(prefixes.TryGetValue(n[..colon], out var u) ? u : "");
            }
            _attrValue.Add(rawValues[i]);
        }
        ResolveElement(q, prefixes);
        Depth++;
        if (selfClosing)
        {
            _pendingEnd = true;
            _pendingEndName = Name;
            _pendingEndNs = Namespace;
        }
        else
        {
            // Real documents nest a few dozen levels; a limit keeps the readers' recursion far from the stack's end.
            if (_scopes.Count >= MaxDepth)
            {
                throw new OfficeException("nesting too deep");
            }
            _scopes.Add((prefixes, q));
        }
    }

    private void ResolveElement(string q, Dictionary<string, string> prefixes)
    {
        var colon = q.IndexOf(':');
        if (colon < 0)
        {
            Name = q;
            Namespace = prefixes.TryGetValue("", out var d) ? d : "";
        }
        else
        {
            Name = q[(colon + 1)..];
            Namespace = prefixes.TryGetValue(q[..colon], out var u) ? u : "";
        }
    }

    private string ReadEntity()
    {
        _pos++;
        var sb = new StringBuilder();
        while (true)
        {
            if (!Ensure(1))
            {
                throw new OfficeException("unterminated entity");
            }
            var c = _buf[_pos++];
            if (c == ';')
            {
                break;
            }
            sb.Append(c);
            if (sb.Length > 12)
            {
                throw new OfficeException("bad entity");
            }
        }
        var e = sb.ToString();
        return e switch
        {
            "amp" => "&",
            "lt" => "<",
            "gt" => ">",
            "quot" => "\"",
            "apos" => "'",
            _ when e.StartsWith("#x", StringComparison.OrdinalIgnoreCase) =>
                CodePoint(int.TryParse(e[2..], System.Globalization.NumberStyles.HexNumber, null, out var h) ? h : -1),
            _ when e.StartsWith('#') => CodePoint(int.TryParse(e[1..], out var d) ? d : -1),
            _ => throw new OfficeException("unknown entity &" + e + ";"),
        };
    }

    private static string CodePoint(int cp)
    {
        if (cp is < 0 or > 0x10FFFF || cp is >= 0xD800 and <= 0xDFFF)
        {
            throw new OfficeException("bad character reference");
        }
        return char.ConvertFromUtf32(cp);
    }

    private string ReadName()
    {
        var sb = new StringBuilder();
        while (Ensure(1))
        {
            var c = _buf[_pos];
            if (char.IsWhiteSpace(c) || c is '>' or '/' or '=')
            {
                break;
            }
            sb.Append(c);
            _pos++;
            if (sb.Length > 1000)
            {
                throw new OfficeException("name too long");
            }
        }
        if (sb.Length == 0)
        {
            throw new OfficeException("empty name");
        }
        return sb.ToString();
    }

    private void SkipSpaces()
    {
        while (Ensure(1) && char.IsWhiteSpace(_buf[_pos]))
        {
            _pos++;
        }
    }

    private void Expect(char c)
    {
        if (!Ensure(1) || _buf[_pos] != c)
        {
            throw new OfficeException("expected '" + c + "'");
        }
        _pos++;
    }

    private bool StartsWith(string s)
    {
        if (!Ensure(s.Length))
        {
            return false;
        }
        for (var i = 0; i < s.Length; i++)
        {
            if (_buf[_pos + i] != s[i])
            {
                return false;
            }
        }
        return true;
    }

    private string ReadUntil(string end)
    {
        var sb = new StringBuilder();
        while (true)
        {
            if (StartsWith(end))
            {
                _pos += end.Length;
                return sb.ToString();
            }
            if (!Ensure(1))
            {
                throw new OfficeException("unterminated " + end);
            }
            sb.Append(_buf[_pos++]);
        }
    }

    /// <summary>At least <paramref name="n"/> characters available from the position (false at the end).</summary>
    private bool Ensure(int n)
    {
        if (_len - _pos >= n)
        {
            return true;
        }
        if (_pos > 0)
        {
            Array.Copy(_buf, _pos, _buf, 0, _len - _pos);
            _len -= _pos;
            _pos = 0;
        }
        while (_len < n)
        {
            var r = _reader.Read(_buf, _len, _buf.Length - _len);
            if (r <= 0)
            {
                return false;
            }
            _len += r;
        }
        return true;
    }
}

/// <summary>Namespaces of Office Open XML, transitional and strict.</summary>
public static class Ns
{
    public const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public const string RelStrict = "http://purl.oclc.org/ooxml/officeDocument/relationships";
    public const string Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    public static bool IsRel(string ns) => ns is Rel or RelStrict;
}

/// <summary>Attribute helpers in the Office Open XML way.</summary>
public static class MiniXmlExtensions
{
    /// <summary>The relationship id of an attribute such as r:embed or r:id.</summary>
    public static string? RelAttr(this MiniXml x, string local)
    {
        for (var i = 0; i < x.AttributeCount; i++)
        {
            if (x.AttributeName(i) == local && Ns.IsRel(x.AttributeNamespace(i)))
            {
                return x.AttributeValue(i);
            }
        }
        return null;
    }

    /// <summary>"1", "true", "on" (absent: <paramref name="defaultValue"/>).</summary>
    public static bool BoolAttr(this MiniXml x, string local, bool defaultValue)
    {
        var v = x.AttrAny(local);
        if (v is null)
        {
            return defaultValue;
        }
        return v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("on", StringComparison.OrdinalIgnoreCase);
    }

    public static double? DoubleAttr(this MiniXml x, string local) => ParseDouble(x.AttrAny(local));

    public static int? IntAttr(this MiniXml x, string local) => ParseDouble(x.AttrAny(local)) is double d && Math.Abs(d) < int.MaxValue ? (int)d : null;

    public static long? LongAttr(this MiniXml x, string local) => ParseDouble(x.AttrAny(local)) is double d && Math.Abs(d) < long.MaxValue ? (long)d : null;

    public static float? FloatAttr(this MiniXml x, string local) => ParseDouble(x.AttrAny(local)) is double d ? (float)d : null;

    public static double? ParseDouble(string? s)
    {
        if (s is null)
        {
            return null;
        }
        return double.TryParse(s.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
            && double.IsFinite(v) ? v : null;
    }

    /// <summary>
    /// Markup compatibility: at an mc:AlternateContent, the first mc:Choice whose requirements (namespace prefixes such
    /// as "wps") are all in <paramref name="supported"/>, otherwise the mc:Fallback. <paramref name="onChild"/> is
    /// called for each child element of the chosen branch.
    /// </summary>
    public static void AlternateContent(this MiniXml x, IReadOnlySet<string> supported, Action<MiniXml> onChild)
    {
        var chosen = false;
        x.Children(branch =>
        {
            if (chosen)
            {
                return;
            }
            if (branch.Name == "Choice")
            {
                var requires = (branch.AttrAny("Requires") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (requires.Length > 0 && requires.All(supported.Contains))
                {
                    chosen = true;
                    branch.Children(onChild);
                }
            }
            else if (branch.Name == "Fallback")
            {
                chosen = true;
                branch.Children(onChild);
            }
        });
    }
}
