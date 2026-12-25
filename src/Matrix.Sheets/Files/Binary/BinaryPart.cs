// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Text;
using System.Xml.Linq;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files.Binary;

/// <summary>
/// Goes through the records of a part of a binary workbook (MS-XLSB): each has a number that tells its kind, a length and its data. Nothing
/// outside of the record is ever read, whatever the lengths in it say.
/// </summary>
internal sealed class BinaryPart(byte[] data)
{
    private int _next;
    private int _at;
    private int _end;

    /// <summary>Which kind of record it is; -1 before the first and after the last one.</summary>
    public int Kind { get; private set; } = -1;

    /// <summary>The part has ended in the middle of a record.</summary>
    public bool IsCut { get; private set; }

    /// <summary>What has not been read of the record yet.</summary>
    public int Left => _end - _at;

    /// <summary>Goes to the next record; false at the end.</summary>
    public bool Next()
    {
        Kind = -1;
        (_at, _end) = (_next, data.Length);
        if (_at >= _end)
        {
            _at = _end;
            return false;
        }
        int kind = data[_at++], size = 0;
        if ((kind & 0x80) != 0)
        {
            if (_at == _end)
            {
                IsCut = true;
                return false;
            }
            kind = (kind & 0x7F) | ((data[_at++] & 0x7F) << 7);
        }
        for (var shift = 0; shift < 28; shift += 7)
        {
            if (_at == _end)
            {
                IsCut = true;
                return false;
            }
            var b = data[_at++];
            size |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                break;
            }
        }
        if (size > _end - _at)
        {
            (IsCut, _next, _at) = (true, _end, _end);
            return false;
        }
        (Kind, _end) = (kind, _at + size);
        _next = _end;
        return true;
    }

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || count > _end - _at)
        {
            throw new ShortRecordException();
        }
        _at += count;
        return data.AsSpan(_at - count, count);
    }

    public byte Byte() => Take(1)[0];

    public int Short() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    public int Int() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    public uint UInt() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public double Double() => BinaryPrimitives.ReadDoubleLittleEndian(Take(8));

    /// <summary>A yes or no that takes four bytes.</summary>
    public bool Flag() => Int() != 0;

    public byte[] Bytes(int count) => Take(count).ToArray();

    public void Skip(int count) => Take(count);

    // ---- Texts ----

    /// <summary>A text; empty where none is said.</summary>
    public string Text() => TextOrNull() ?? "";

    /// <summary>A text, or null where the file says there is none.</summary>
    public string? TextOrNull()
    {
        var length = Int();
        return length == -1 ? null : length < 0 || length > Left / 2 ? throw new ShortRecordException() : Encoding.Unicode.GetString(Take(length * 2));
    }

    /// <summary>A text of a cell, whose letters may have several looks.</summary>
    public (string Letters, (int At, int Font)[] Runs, (string Letters, int From, int Length, int Font, int Kind)[] Hints) Rich()
    {
        var kind = Byte();
        var letters = Text();
        (int, int)[] runs = [];
        if ((kind & 1) != 0)
        {
            var count = Int();
            runs = count < 0 || count > Left / 4 ? throw new ShortRecordException() : new (int, int)[count];
            for (var i = 0; i < count; i++)
            {
                runs[i] = (Short(), Short());
            }
        }
        if ((kind & 2) == 0)
        {
            return (letters, runs, []);
        }
        // How to pronounce it (Japanese): each hint belongs to some letters of the text.
        var said = Text();
        var many = Int();
        var hints = many < 0 || many > Left / 10 ? throw new ShortRecordException() : new (string, int, int, int, int)[many];
        var starts = new int[many];
        for (var i = 0; i < many; i++)
        {
            starts[i] = Short();
            hints[i] = ("", Short(), Short(), Short(), Short());
        }
        for (var i = 0; i < many; i++)
        {
            var (from, to) = (Math.Min(starts[i], said.Length), i + 1 < many ? Math.Min(starts[i + 1], said.Length) : said.Length);
            hints[i].Item1 = to > from ? said[from..to] : "";
        }
        return (letters, runs, hints);
    }

    // ---- Places ----

    /// <summary>An area; null for one that lies outside of the sheet.</summary>
    public Area? Area()
    {
        int row1 = Int(), row2 = Int(), col1 = Int(), col2 = Int();
        return row1 >= 0 && row1 <= row2 && row2 < A1.MaxRows && col1 >= 0 && col1 <= col2 && col2 < A1.MaxCols ? new Area(row1, col1, row2, col2) : null;
    }

    /// <summary>A list of areas; those outside of the sheet are left out.</summary>
    public List<Area> Areas()
    {
        var count = Int();
        if (count > Left / 16)
        {
            throw new ShortRecordException();
        }
        var all = new List<Area>(Math.Max(0, count));
        for (var i = 0; i < count; i++)
        {
            if (Area() is { } a)
            {
                all.Add(a);
            }
        }
        return all;
    }

    // ---- Formulas ----

    /// <summary>A formula: the tokens with their length in front, then what belongs to them with its own.</summary>
    public OldFormula Formula(IOldNames names, OldPlace place)
    {
        var tokens = Bytes(Int());
        return new OldFormula(tokens, Bytes(Int()), names, place, isBinary: true);
    }

    /// <summary>
    /// What stands at the beginning of many records of Excel 2010 and later: the areas it is about, the formulas, and the id of another part.
    /// </summary>
    public Head Head(IOldNames names, OldPlace place)
    {
        var kind = Int();
        var head = new Head();
        for (int i = 0, n = (kind & 1) != 0 ? Int() : 0; i < n; i++)
        {
            Int();
            Area();
        }
        for (int i = 0, n = (kind & 2) != 0 ? Int() : 0; i < n; i++)
        {
            Int();
            head.Areas.AddRange(Areas());
        }
        for (int i = 0, n = (kind & 4) != 0 ? Int() : 0; i < n; i++)
        {
            Int();
            int size = Int(), more = Int();
            var tokens = Bytes(size);
            head.Formulas.Add(new OldFormula(tokens, Bytes(more), names, place, isBinary: true));
        }
        if ((kind & 8) != 0)
        {
            head.Rel = Encoding.Unicode.GetString(Take(Short() * 2));
        }
        return head;
    }
}

/// <summary>What a record of Excel 2010 and later begins with.</summary>
internal sealed class Head
{
    public List<Area> Areas { get; } = [];

    public List<OldFormula> Formulas { get; } = [];

    public string? Rel { get; set; }
}

/// <summary>Short ways to write elements.</summary>
internal static class Make
{
    public static readonly XNamespace N = Sheet.Ns;
    public static readonly XNamespace X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    public static readonly XNamespace X15 = "http://schemas.microsoft.com/office/spreadsheetml/2010/11/main";
    public static readonly XNamespace Xm = "http://schemas.microsoft.com/office/excel/2006/main";

    public static XElement E(string name, params object?[] content) => new(N + name, content);

    public static XAttribute? On(string name, bool on) => on ? new XAttribute(name, 1) : null;

    public static XAttribute? Off(string name, bool off) => off ? new XAttribute(name, 0) : null;

    /// <summary>An attribute that stands there only when its value is not the usual one.</summary>
    public static XAttribute? Unless(string name, long value, long usual) => value == usual ? null : new XAttribute(name, value);

    public static XAttribute? If(string name, string? value) => value is null ? null : new XAttribute(name, XText.Encode(value));

    /// <summary>The same for a text that would mean nothing when it is empty.</summary>
    public static XAttribute? IfAny(string name, string? value) => value is { Length: > 0 } ? new XAttribute(name, XText.Encode(value)) : null;

    public static XAttribute Rel(string id) => new(Sheet.RelNs + "id", id);

    public static string Number(double v) => OldFormula.NumberText(v);

    /// <summary>Null for an element with nothing in it.</summary>
    public static XElement? Any(XElement e) => e.HasAttributes || e.HasElements ? e : null;

    /// <summary>A list with its count; null when it is empty.</summary>
    public static XElement? List(string name, IReadOnlyCollection<XElement> all) => all.Count == 0 ? null : new XElement(N + name, new XAttribute("count", all.Count), all);

    public static string Ranges(IEnumerable<Area> areas) => string.Join(' ', areas.Select(A1.Range));

    /// <summary>A part of what newer versions put at the end.</summary>
    public static XElement Ext(string uri, XNamespace ns, string prefix, params object?[] content) => new(N + "ext", new XAttribute(XNamespace.Xmlns + prefix, ns.NamespaceName), new XAttribute("uri", uri), content);
}
