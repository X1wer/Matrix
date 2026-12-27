// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers;
using System.Globalization;
using System.Text;

namespace Matrix.Sheets.Files;

/// <summary>The sheet holds something the quick reader does not know: it is read again the thorough way.</summary>
internal sealed class UnusualSheetException : Exception;

/// <summary>An attribute as it stands in the file; its name has no prefix, except "xml:space".</summary>
internal readonly record struct ScannedAttribute(string Name, string Value);

/// <summary>What the scanner hands over for every cell.</summary>
internal ref struct ScannedCell
{
    /// <summary>-1 when the file does not say it: then it is the one after the last.</summary>
    public int Row;
    public int Col;
    public int Style;
    public ReadOnlySpan<byte> Type;

    /// <summary>What stands in "v", as in the file (with &amp;amp; and the like); see <see cref="SheetScanner.Text"/>.</summary>
    public ReadOnlySpan<byte> Value;
    public bool HasValue;
    public bool HasFormula;
    public ReadOnlySpan<byte> Formula;
    public List<ScannedAttribute>? FormulaAttributes;

    /// <summary>The text of a cell that holds it itself ("inlineStr"), when it has no formats of its own.</summary>
    public ReadOnlySpan<byte> Inline;
    public bool HasInline;

    /// <summary>The attributes that are not one of the above.</summary>
    public List<ScannedAttribute>? Rest;
}

/// <summary>
/// Reads the rows of a sheet straight from the bytes. In a long list they are nearly all of the file, and they always look the
/// same; an XML reader takes three times as long for them. The scanner passes itself off as the file without its rows: whoever
/// reads the rest of the sheet with an XML reader gets an empty list of rows, and the rows go to the receiver meanwhile. It is strict: at
/// anything it does not know for certain it gives up (<see cref="UnusualSheetException"/>), and the sheet is read the thorough way.
/// </summary>
internal sealed class SheetScanner(Stream source, SheetScanner.IReceiver receiver) : Stream
{
    public interface IReceiver
    {
        /// <summary>A row begins. "number" is -1 when the file does not say it.</summary>
        void Row(int number, List<ScannedAttribute> attributes);

        void Cell(in ScannedCell cell);

        void EndRow();
    }

    /// <summary>One cell longer than this is not usual.</summary>
    private const int MaxBuffer = 1 << 24;

    private static ReadOnlySpan<byte> Opening => "<sheetData>"u8;

    private static ReadOnlySpan<byte> Closing => "</sheetData>"u8;

    private static readonly UTF8Encoding Strict = new(false, true);

    private byte[] _buffer = new byte[1 << 18];
    private int _pos;
    private int _end;
    private bool _atEnd;

    /// <summary>Up to here the bytes go to the XML reader as they are.</summary>
    private int _given;
    private bool _started;
    private bool _done;

    // ---- The stream without the rows ----

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> target)
    {
        if (target.Length == 0)
        {
            return 0;
        }
        if (!_started)
        {
            Start();
        }
        if (_pos == _given && !_done)
        {
            Rows();
            _done = true;
            _given = _end;
        }
        if (_pos == _given)
        {
            // Behind the rows.
            if (_atEnd || !More())
            {
                return 0;
            }
            _given = _end;
        }
        var n = Math.Min(target.Length, _given - _pos);
        _buffer.AsSpan(_pos, n).CopyTo(target);
        _pos += n;
        return n;
    }

    /// <summary>Looks for the place where the rows begin.</summary>
    private void Start()
    {
        _started = true;
        More();
        var head = _buffer.AsSpan(0, _end);
        // The mark some programs put in front of UTF-8.
        head = head is [0xEF, 0xBB, 0xBF, ..] ? head[3..] : head;
        if (head.StartsWith("<?xml"u8))
        {
            var line = head[..Math.Max(0, head.IndexOf("?>"u8))];
            if (line.Length == 0 || line.IndexOf("encoding"u8) >= 0 && line.IndexOf("\"UTF-8\""u8) < 0 && line.IndexOf("\"utf-8\""u8) < 0 && line.IndexOf("'UTF-8'"u8) < 0 && line.IndexOf("'utf-8'"u8) < 0)
            {
                throw new UnusualSheetException();
            }
        }
        else if (!head.StartsWith("<"u8))
        {
            throw new UnusualSheetException();
        }
        int at;
        while ((at = _buffer.AsSpan(0, _end).IndexOf("<sheetData"u8)) < 0 || at + Opening.Length > _end)
        {
            if (!More())
            {
                throw new UnusualSheetException();
            }
        }
        head = _buffer.AsSpan(0, at);
        if (!_buffer.AsSpan(at, _end - at).StartsWith(Opening) || head.IndexOf("<!"u8) >= 0 || head[1..].IndexOf("<?"u8) >= 0 && head[1..].IndexOf("<?"u8) > 2)
        {
            throw new UnusualSheetException();
        }
        _given = at + Opening.Length;
    }

    /// <summary>Gets more bytes; what lies before the reading place goes. False at the end of the file.</summary>
    private bool More()
    {
        if (_atEnd)
        {
            return false;
        }
        if (_pos > 0)
        {
            _buffer.AsSpan(_pos, _end - _pos).CopyTo(_buffer);
            (_given, _end, _pos) = (_given - _pos, _end - _pos, 0);
        }
        if (_end == _buffer.Length)
        {
            if (_buffer.Length >= MaxBuffer)
            {
                throw new UnusualSheetException();
            }
            Array.Resize(ref _buffer, _buffer.Length * 2);
        }
        var before = _end;
        while (_end < _buffer.Length)
        {
            var n = source.Read(_buffer, _end, _buffer.Length - _end);
            if (n == 0)
            {
                _atEnd = true;
                break;
            }
            _end += n;
        }
        return _end > before;
    }

    // ---- The rows ----

    private readonly List<ScannedAttribute> _attributes = [];

    private void Rows()
    {
        while (true)
        {
            // Whatever is not whole yet is begun anew when there is more of the file.
            var line = _buffer.AsSpan(_pos, _end - _pos);
            var at = 0;
            if (Space(line, ref at) && at < line.Length)
            {
                line = line[at..];
                if (line.StartsWith("<row"u8))
                {
                    var end = line.IndexOf((byte)'>');
                    if (end > 0)
                    {
                        _pos += at + end + 1;
                        Row(line[4..end]);
                        continue;
                    }
                }
                else if (line.StartsWith(Closing))
                {
                    _pos += at;
                    return;
                }
                else if (line.Length >= Closing.Length)
                {
                    throw new UnusualSheetException();
                }
            }
            if (!More())
            {
                throw new UnusualSheetException();
            }
        }
    }

    private void Row(ReadOnlySpan<byte> tag)
    {
        var empty = tag.EndsWith("/"u8);
        tag = empty ? tag[..^1] : tag;
        var number = -1;
        _attributes.Clear();
        for (var i = 0; Attribute(tag, ref i, out var name, out var value);)
        {
            if (name.SequenceEqual("r"u8))
            {
                number = number < 0 && Number(value) is > 0 and var n ? n - 1 : throw new UnusualSheetException();
            }
            else if (name.SequenceEqual("spans"u8) || name.SequenceEqual("x14ac:dyDescent"u8))
            {
                continue;
            }
            else
            {
                Add(_attributes, Name(name), value);
            }
        }
        Common.Editing.StopSign.Look();
        receiver.Row(number, _attributes);
        while (!empty)
        {
            var line = _buffer.AsSpan(_pos, _end - _pos);
            var at = 0;
            if (Space(line, ref at) && at < line.Length)
            {
                line = line[at..];
                if (line.StartsWith("<c"u8))
                {
                    if (Cell(line) is > 0 and var n)
                    {
                        _pos += at + n;
                        continue;
                    }
                }
                else if (line.StartsWith("</row>"u8))
                {
                    _pos += at + 6;
                    break;
                }
                else if (line.Length >= 6)
                {
                    throw new UnusualSheetException();
                }
            }
            if (!More())
            {
                throw new UnusualSheetException();
            }
        }
        receiver.EndRow();
    }

    /// <summary>Hands over the cell the text begins with and returns its length; 0 when its end is not there yet.</summary>
    private int Cell(ReadOnlySpan<byte> line)
    {
        var end = line.IndexOf((byte)'>');
        if (end < 0)
        {
            return 0;
        }
        var tag = line[2..end];
        var empty = tag.EndsWith("/"u8);
        tag = empty ? tag[..^1] : tag;
        var cell = new ScannedCell { Row = -1, Col = -1 };
        var known = 0;
        for (var i = 0; Attribute(tag, ref i, out var name, out var value);)
        {
            var one = name.Length == 1 ? name[0] : (byte)0;
            var bit = one switch { (byte)'r' => 1, (byte)'s' => 2, (byte)'t' => 4, _ => 0 };
            if ((known & bit) != 0)
            {
                // Said twice: that is no XML.
                throw new UnusualSheetException();
            }
            known |= bit;
            if (one == 'r')
            {
                Place(value, out cell.Row, out cell.Col);
            }
            else if (one == 's')
            {
                cell.Style = Number(value);
            }
            else if (one == 't')
            {
                cell.Type = value;
            }
            else
            {
                Add(cell.Rest ??= [], Name(name), value);
            }
        }
        var at = end + 1;
        while (!empty)
        {
            if (!Space(line, ref at) || line.Length - at < 4)
            {
                return 0;
            }
            var rest = line[at..];
            if (rest.StartsWith("</c>"u8))
            {
                at += 4;
                break;
            }
            if (rest.StartsWith("<v>"u8) && !cell.HasValue)
            {
                var n = rest[3..].IndexOf((byte)'<');
                if (n < 0 || rest.Length < n + 7)
                {
                    return 0;
                }
                if (!rest[(n + 3)..].StartsWith("</v>"u8))
                {
                    throw new UnusualSheetException();
                }
                cell.Value = rest.Slice(3, n);
                cell.HasValue = true;
                at += n + 7;
            }
            else if (rest.StartsWith("<v/>"u8) && !cell.HasValue)
            {
                cell.HasValue = true;
                at += 4;
            }
            else if (rest.StartsWith("<v "u8) && !cell.HasValue)
            {
                // <v xml:space="preserve">
                if (!Part(rest, "</v>"u8, out var from, out var to, out var next))
                {
                    return 0;
                }
                cell.Value = rest[from..to];
                cell.HasValue = true;
                at += next;
            }
            else if (rest.StartsWith("<f"u8) && !cell.HasFormula)
            {
                if (!Part(rest, "</f>"u8, out var from, out var to, out var next))
                {
                    return 0;
                }
                cell.HasFormula = true;
                cell.Formula = rest[from..to];
                var inTag = rest[2..rest.IndexOf((byte)'>')];
                inTag = inTag.EndsWith("/"u8) ? inTag[..^1] : inTag;
                for (var i = 0; Attribute(inTag, ref i, out var name, out var value);)
                {
                    Add(cell.FormulaAttributes ??= [], name.SequenceEqual("xml:space"u8) ? "xml:space" : Name(name), value);
                }
                at += next;
            }
            else if (rest.StartsWith("<is>"u8) && !cell.HasInline)
            {
                var inside = rest[4..];
                if (inside.Length < 3)
                {
                    return 0;
                }
                if (!inside.StartsWith("<t>"u8) && !inside.StartsWith("<t "u8))
                {
                    throw new UnusualSheetException();
                }
                if (!Part(inside, "</t>"u8, out var from, out var to, out var next) || inside.Length < next + 5)
                {
                    return 0;
                }
                if (!inside[next..].StartsWith("</is>"u8))
                {
                    throw new UnusualSheetException();
                }
                cell.Inline = inside[from..to];
                cell.HasInline = true;
                at += next + 9;
            }
            else
            {
                throw new UnusualSheetException();
            }
        }
        receiver.Cell(cell);
        return at;
    }

    /// <summary>The text of an element without children that the text begins with; false when its end is not there yet.</summary>
    private static bool Part(ReadOnlySpan<byte> rest, ReadOnlySpan<byte> closing, out int from, out int to, out int next)
    {
        from = to = next = 0;
        var end = rest.IndexOf((byte)'>');
        if (end < 0)
        {
            return false;
        }
        from = to = next = end + 1;
        // "<f" could also be the beginning of a longer name.
        if (rest[2] is not ((byte)' ' or (byte)'>' or (byte)'/') || rest[1] != 'f' && rest[2..end] is var tag && tag.Length > 0 && !tag.SequenceEqual(" xml:space=\"preserve\""u8))
        {
            throw new UnusualSheetException();
        }
        if (rest[end - 1] == '/')
        {
            return true;
        }
        var n = rest[from..].IndexOf((byte)'<');
        if (n < 0 || rest.Length < from + n + closing.Length)
        {
            return false;
        }
        to = from + n;
        if (!rest[to..].StartsWith(closing))
        {
            throw new UnusualSheetException();
        }
        next = to + closing.Length;
        return true;
    }

    // ---- Pieces ----

    /// <summary>Goes over spaces and line breaks. Always true: it stands in conditions.</summary>
    private static bool Space(ReadOnlySpan<byte> s, ref int at)
    {
        while (at < s.Length && s[at] is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t')
        {
            at++;
        }
        return true;
    }

    /// <summary>The next attribute of a tag; false when there is none left.</summary>
    private static bool Attribute(ReadOnlySpan<byte> tag, scoped ref int at, out ReadOnlySpan<byte> name, out ReadOnlySpan<byte> value)
    {
        name = value = default;
        var from = at;
        Space(tag, ref at);
        if (at == tag.Length)
        {
            return false;
        }
        var rest = tag[at..];
        var equals = rest.IndexOf((byte)'=');
        // Without a space in front it would be a part of the name before it: <cat="1">.
        if (from == at || equals < 1 || equals + 2 >= rest.Length || rest[equals + 1] is not ((byte)'"' or (byte)'\''))
        {
            throw new UnusualSheetException();
        }
        name = rest[..equals];
        var length = rest[(equals + 2)..].IndexOf(rest[equals + 1]);
        if (length < 0 || name.IndexOfAny(" \t\r\n"u8) >= 0)
        {
            throw new UnusualSheetException();
        }
        value = rest.Slice(equals + 2, length);
        // (A line break in an attribute counts as a space.)
        if (value.IndexOf((byte)'<') >= 0 || value.IndexOfAnyInRange((byte)0, (byte)31) >= 0)
        {
            throw new UnusualSheetException();
        }
        at += equals + length + 3;
        return true;
    }

    private static void Add(List<ScannedAttribute> list, string name, ReadOnlySpan<byte> value)
    {
        foreach (var a in list)
        {
            if (a.Name == name)
            {
                throw new UnusualSheetException();
            }
        }
        // A tag with thousands of them is nothing any program writes.
        list.Add(list.Count < 32 ? new(name, Text(value)) : throw new UnusualSheetException());
    }

    /// <summary>Names with a prefix, or with letters that are not usual, are for the thorough reader.</summary>
    private static string Name(ReadOnlySpan<byte> name)
    {
        foreach (var b in name)
        {
            if (!char.IsAsciiLetterOrDigit((char)b))
            {
                throw new UnusualSheetException();
            }
        }
        return !char.IsAsciiLetter((char)name[0]) || name.SequenceEqual("xmlns"u8) ? throw new UnusualSheetException() : Encoding.ASCII.GetString(name);
    }

    private static int Number(ReadOnlySpan<byte> s)
    {
        if (s.Length is 0 or > 9)
        {
            throw new UnusualSheetException();
        }
        var n = 0;
        foreach (var b in s)
        {
            if (b is < (byte)'0' or > (byte)'9')
            {
                throw new UnusualSheetException();
            }
            n = n * 10 + b - '0';
        }
        return n;
    }

    /// <summary>"AB12".</summary>
    private static void Place(ReadOnlySpan<byte> s, out int row, out int col)
    {
        var i = 0;
        col = 0;
        while (i < s.Length && i < 4 && s[i] is >= (byte)'A' and <= (byte)'Z')
        {
            col = col * 26 + s[i++] - 'A' + 1;
        }
        if (i is 0 or 4 || i == s.Length || s[i] == '0')
        {
            throw new UnusualSheetException();
        }
        row = Number(s[i..]) - 1;
        col--;
    }

    private static readonly SearchValues<byte> Marks = SearchValues.Create([.. Enumerable.Range(0, 32).Where(b => b is not ('\t' or '\n')).Select(b => (byte)b), (byte)'&', 0xEF]);

    /// <summary>A text of the file as it is meant: "&amp;lt;" is a sign of its own.</summary>
    public static string Text(ReadOnlySpan<byte> s)
    {
        if (s.IndexOfAny(Marks) < 0)
        {
            return Plain(s);
        }
        var text = new StringBuilder(s.Length);
        while (s.Length > 0)
        {
            var n = s.IndexOf((byte)'&');
            var piece = Plain(n < 0 ? s : s[..n]);
            foreach (var c in piece)
            {
                if (c < 32 && c is not ('\t' or '\n') || c >= 0xFFFE)
                {
                    // A line break of two signs counts as one in XML; whatever else is here must not be.
                    throw new UnusualSheetException();
                }
            }
            text.Append(piece);
            if (n < 0)
            {
                break;
            }
            s = s[(n + 1)..];
            n = s.IndexOf((byte)';');
            if (n is < 2 or > 9)
            {
                throw new UnusualSheetException();
            }
            var name = s[..n];
            if (name.SequenceEqual("amp"u8))
            {
                text.Append('&');
            }
            else if (name.SequenceEqual("lt"u8))
            {
                text.Append('<');
            }
            else if (name.SequenceEqual("gt"u8))
            {
                text.Append('>');
            }
            else if (name.SequenceEqual("quot"u8))
            {
                text.Append('"');
            }
            else if (name.SequenceEqual("apos"u8))
            {
                text.Append('\'');
            }
            else
            {
                var hex = name[1] == 'x';
                if (name[0] != '#' || !int.TryParse(name[(hex ? 2 : 1)..], hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var code)
                    || !(code is '\t' or '\n' or '\r' or (>= 32 and < 0xD800) or (>= 0xE000 and < 0xFFFE) or (>= 0x10000 and <= 0x10FFFF)))
                {
                    throw new UnusualSheetException();
                }
                text.Append(char.ConvertFromUtf32(code));
            }
            s = s[(n + 1)..];
        }
        return text.ToString();
    }

    private static string Plain(ReadOnlySpan<byte> s)
    {
        try
        {
            return Strict.GetString(s);
        }
        catch (DecoderFallbackException)
        {
            throw new UnusualSheetException();
        }
    }

    // ---- The rest of a stream ----

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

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
            source.Dispose();
        }
        base.Dispose(disposing);
    }
}
