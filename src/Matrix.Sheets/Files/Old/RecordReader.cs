// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Text;

namespace Matrix.Sheets.Files.Old;

/// <summary>A record ends before everything that belongs into it.</summary>
internal sealed class ShortRecordException() : Exception("a record is too short");

/// <summary>
/// Goes through the records of an old workbook (BIFF8): each has a number that tells its kind, a length and its data. What does not
/// fit into one record goes on in CONTINUE records, which are read here as if they were a part of it. Nothing outside the stream is
/// ever read, whatever the lengths say.
/// </summary>
internal sealed class RecordReader(byte[] stream, int from = 0)
{
    public const int Continue = 0x3C;

    private readonly List<(int From, int To)> _pieces = [];
    private int _next = from;
    private int _piece;
    private int _at;
    private int _end;

    /// <summary>How much there is in the pieces after this one.</summary>
    private int _later;

    /// <summary>Which kind of record it is.</summary>
    public int Kind { get; private set; } = -1;

    /// <summary>Where it begins in the stream.</summary>
    public int Start { get; private set; }

    /// <summary>The stream has ended in the middle of a record.</summary>
    public bool IsCut { get; private set; }

    /// <summary>How many records its data take, with those that go on.</summary>
    public int Pieces => _pieces.Count;

    /// <summary>What has not been read of it yet.</summary>
    public int Left => _end - _at + _later;

    /// <summary>What has not been read of the piece it is at.</summary>
    public int LeftOfPiece => _end - _at;

    /// <summary>The first piece could hold no more, so what follows belongs to it.</summary>
    public bool IsFull => _pieces[0].To - _pieces[0].From >= 8_224;

    /// <summary>Goes to the next record; false at the end of the stream.</summary>
    public bool Next()
    {
        _pieces.Clear();
        _later = 0;
        if (!Head(_next, out var kind, out var end))
        {
            Kind = -1;
            return false;
        }
        (Kind, Start) = (kind, _next);
        _pieces.Add((_next + 4, end));
        _next = end;
        while (Head(_next, out kind, out end) && kind == Continue)
        {
            _pieces.Add((_next + 4, end));
            _later += end - _next - 4;
            _next = end;
        }
        (_piece, _at, _end) = (0, _pieces[0].From, _pieces[0].To);
        return true;
    }

    private bool Head(int at, out int kind, out int end)
    {
        (kind, end) = (-1, at);
        if (at + 4 > stream.Length)
        {
            IsCut |= at < stream.Length && stream.AsSpan(at).IndexOfAnyExcept((byte)0) >= 0;
            return false;
        }
        kind = BinaryPrimitives.ReadUInt16LittleEndian(stream.AsSpan(at));
        end = at + 4 + BinaryPrimitives.ReadUInt16LittleEndian(stream.AsSpan(at + 2));
        if (end > stream.Length)
        {
            IsCut = true;
            return false;
        }
        return true;
    }

    /// <summary>Goes on with the next piece; false when there is none.</summary>
    public bool NextPiece()
    {
        if (_piece + 1 >= _pieces.Count)
        {
            return false;
        }
        _piece++;
        (_at, _end) = _pieces[_piece];
        _later -= _end - _at;
        return true;
    }

    private void Need()
    {
        while (_at == _end)
        {
            if (!NextPiece())
            {
                throw new ShortRecordException();
            }
        }
    }

    public byte Byte()
    {
        Need();
        return stream[_at++];
    }

    public ushort Short()
    {
        if (_end - _at < 2)
        {
            return (ushort)(Byte() | (Byte() << 8));
        }
        var v = BinaryPrimitives.ReadUInt16LittleEndian(stream.AsSpan(_at));
        _at += 2;
        return v;
    }

    public uint Int()
    {
        if (_end - _at < 4)
        {
            return Short() | ((uint)Short() << 16);
        }
        var v = BinaryPrimitives.ReadUInt32LittleEndian(stream.AsSpan(_at));
        _at += 4;
        return v;
    }

    public double Double() => BitConverter.Int64BitsToDouble(Int() | ((long)Int() << 32));

    public void Skip(int count)
    {
        while (count > 0)
        {
            Need();
            var n = Math.Min(count, _end - _at);
            _at += n;
            count -= n;
        }
    }

    public byte[] Bytes(int count)
    {
        if (count < 0 || count > Left)
        {
            throw new ShortRecordException();
        }
        var bytes = new byte[count];
        for (var done = 0; done < count;)
        {
            Need();
            var n = Math.Min(count - done, _end - _at);
            stream.AsSpan(_at, n).CopyTo(bytes.AsSpan(done));
            _at += n;
            done += n;
        }
        return bytes;
    }

    /// <summary>Everything that is left.</summary>
    public byte[] Rest() => Bytes(Left);

    // ---- Texts ----

    /// <summary>A text with its length in front (two bytes) and nothing but letters.</summary>
    public string Text() => Text(Short());

    /// <summary>A text whose length is known: a byte tells whether its letters have one byte or two.</summary>
    public string Text(int length) => Letters(length, (Byte() & 1) != 0);

    /// <summary>
    /// The letters of a text. Where it goes on in another record, that begins with a byte which tells anew how many bytes a letter has.
    /// </summary>
    public string Letters(int length, bool isWide)
    {
        if (length == 0)
        {
            return "";
        }
        if ((long)length << (isWide ? 1 : 0) <= _end - _at)
        {
            var bytes = stream.AsSpan(_at, isWide ? length * 2 : length);
            _at += bytes.Length;
            return isWide ? Encoding.Unicode.GetString(bytes) : Encoding.Latin1.GetString(bytes);
        }
        if (length > Left)
        {
            throw new ShortRecordException();
        }
        var sb = new StringBuilder(length);
        while (true)
        {
            var n = Math.Min(length - sb.Length, isWide ? (_end - _at) / 2 : _end - _at);
            for (var i = 0; i < n; i++)
            {
                sb.Append(isWide ? (char)BinaryPrimitives.ReadUInt16LittleEndian(stream.AsSpan(_at + (i * 2))) : (char)stream[_at + i]);
            }
            _at += isWide ? n * 2 : n;
            if (sb.Length == length)
            {
                return sb.ToString();
            }
            if (!NextPiece())
            {
                throw new ShortRecordException();
            }
            isWide = (Byte() & 1) != 0;
        }
    }

    /// <summary>A text of a cell: its letters may have several looks, told by the place where a font begins and its number.</summary>
    public OldText Rich(int length)
    {
        var kind = Byte();
        var runs = (kind & 8) != 0 ? Short() : 0;
        var more = (kind & 4) != 0 ? Int() : 0;
        var letters = Letters(length, (kind & 1) != 0);
        var fonts = runs == 0 ? null : Runs(runs);
        // Hints how to pronounce it (Japanese).
        Skip((int)Math.Min(more, int.MaxValue));
        return new OldText(letters, fonts);
    }

    public (int At, int Font)[] Runs(int count)
    {
        if (count * 4L > Left)
        {
            throw new ShortRecordException();
        }
        var runs = new (int, int)[count];
        for (var i = 0; i < count; i++)
        {
            runs[i] = (Short(), Short());
        }
        return runs;
    }
}

/// <summary>A text, and where in it another font begins.</summary>
internal readonly record struct OldText(string Letters, (int At, int Font)[]? Runs);
