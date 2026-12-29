// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files;

/// <summary>Texts of cells in the file: characters XML has no way for are written as _x0007_.</summary>
internal static class XText
{
    public static string Decode(string s)
    {
        var i = s.IndexOf("_x", StringComparison.Ordinal);
        if (i < 0)
        {
            return s;
        }
        var sb = new StringBuilder(s.Length);
        var from = 0;
        while (i >= 0)
        {
            if (i + 6 < s.Length && s[i + 6] == '_' && ushort.TryParse(s.AsSpan(i + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
            {
                sb.Append(s, from, i - from).Append((char)code);
                from = i + 7;
                i = s.IndexOf("_x", from, StringComparison.Ordinal);
            }
            else
            {
                i = s.IndexOf("_x", i + 2, StringComparison.Ordinal);
            }
        }
        return sb.Append(s, from, s.Length - from).ToString();
    }

    public static string Encode(string s)
    {
        StringBuilder? sb = null;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            var bad = c < 32 && c is not ('\t' or '\n') || c >= 0xFFFE
                || char.IsHighSurrogate(c) && !(i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) || char.IsLowSurrogate(c) && !(i > 0 && char.IsHighSurrogate(s[i - 1]))
                || c == '_' && i + 6 < s.Length && s[i + 1] == 'x' && s[i + 6] == '_' && ushort.TryParse(s.AsSpan(i + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);
            if (bad)
            {
                sb ??= new StringBuilder(s, 0, i, s.Length + 16);
                sb.Append("_x").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture)).Append('_');
            }
            else
            {
                sb?.Append(c);
            }
        }
        return sb?.ToString() ?? s;
    }

    /// <summary>The text of an "si" or "is" element, without phonetic hints.</summary>
    public static string TextOf(XElement si)
    {
        var n = si.Name.Namespace;
        // Each piece by itself: "_x00" and "41_" are not "A", only because one of them is bold.
        return string.Concat(si.Elements().Select(e => Decode(e.Name == n + "t" ? e.Value : e.Name == n + "r" ? e.Element(n + "t")?.Value ?? "" : "")));
    }

    /// <summary>Whether a text holds more than its letters.</summary>
    public static bool IsRich(XElement si) => si.Elements().Any(e => e.Name.LocalName != "t");
}

/// <summary>The common texts of the cells. The old entries keep their numbers, because kept sheets refer to them by number.</summary>
internal sealed class SharedStrings
{
    private readonly List<(string Text, XElement? Rich)> _items = [];
    private readonly HashSet<XElement> _usedRich = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _plain = new(StringComparer.Ordinal);
    private readonly Dictionary<XElement, int> _rich = new(ReferenceEqualityComparer.Instance);
    private int _original;

    public int Count => _items.Count;

    public (string Text, XElement? Rich) this[int i] => i >= 0 && i < _items.Count ? _items[i] : ("", null);

    public static SharedStrings Read(OoxmlPackage package, string? part)
    {
        var list = new SharedStrings();
        using var r = part is null ? null : package.Reader(part);
        if (r is not null)
        {
            r.MoveToContent();
            if (!r.IsEmptyElement)
            {
                r.Read();
                while (!r.EOF && r.NodeType != System.Xml.XmlNodeType.EndElement)
                {
                    if (r.NodeType == System.Xml.XmlNodeType.Element && r.LocalName == "si")
                    {
                        var si = OoxmlPackage.Element(r);
                        list._items.Add((XText.TextOf(si), XText.IsRich(si) ? si : null));
                    }
                    else if (r.NodeType == System.Xml.XmlNodeType.Element)
                    {
                        r.Skip();
                    }
                    else
                    {
                        r.Read();
                    }
                }
            }
        }
        list._original = list._items.Count;
        return list;
    }

    /// <summary>A copy to write with: it starts from the same entries.</summary>
    public SharedStrings ForWriting()
    {
        var copy = new SharedStrings { _original = _original };
        for (var i = 0; i < _original; i++)
        {
            copy._items.Add(_items[i]);
            if (_items[i].Rich is { } rich)
            {
                copy._rich[rich] = i;
            }
            else
            {
                copy._plain.TryAdd(_items[i].Text, i);
            }
        }
        return copy;
    }

    public void Use(string text, XElement? rich)
    {
        if (rich is not null)
        {
            _usedRich.Add(rich);
        }
        else
        {
            _used.Add(text);
        }
    }

    public int Index(string text, XElement? rich)
    {
        Use(text, rich);
        int i;
        if (rich is not null)
        {
            if (!_rich.TryGetValue(rich, out i))
            {
                _rich[rich] = i = _items.Count;
                _items.Add((text, rich));
            }
            return i;
        }
        if (!_plain.TryGetValue(text, out i))
        {
            _plain[text] = i = _items.Count;
            _items.Add((text, null));
        }
        return i;
    }

    public bool Changed => _items.Count != _original;

    /// <summary>The part's XML. Texts no cell has any more are emptied, so that what was deleted does not stay in the file.</summary>
    public void Write(Stream target, bool blankUnused)
    {
        using (var w = System.Xml.XmlWriter.Create(target, new System.Xml.XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = System.Xml.NewLineHandling.Entitize }))
        {
            w.WriteStartDocument(true);
            w.WriteStartElement("sst", Sheet.Ns.NamespaceName);
            w.WriteAttributeString("uniqueCount", _items.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var (text, rich) in _items)
            {
                var gone = blankUnused && (rich is not null ? !_usedRich.Contains(rich) : !_used.Contains(text));
                if (rich is not null && !gone)
                {
                    new XElement(Sheet.Ns + "si", rich.Nodes()).WriteTo(w);
                    continue;
                }
                w.WriteStartElement("si", Sheet.Ns.NamespaceName);
                WriteText(w, "t", gone ? "" : XText.Encode(text));
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
    }

    internal static void WriteText(System.Xml.XmlWriter w, string name, string text)
    {
        w.WriteStartElement(name, Sheet.Ns.NamespaceName);
        if (text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]) || text.Contains('\n')))
        {
            w.WriteAttributeString("xml", "space", null, "preserve");
        }
        w.WriteString(text);
        w.WriteEndElement();
    }
}
