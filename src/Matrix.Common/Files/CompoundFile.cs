// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Text;

namespace Matrix.Common.Files;

/// <summary>A stream or a storage (a folder) in a compound file.</summary>
/// <param name="Path">Its name with those of the storages it is in: "VBA/dir".</param>
/// <param name="IsStorage">It holds others and has no bytes itself.</param>
/// <param name="Size">How long the file says it is; never more than the file itself.</param>
public sealed record CompoundEntry(string Path, bool IsStorage, int Size)
{
    internal uint First { get; init; }

    /// <summary>For a storage: which program's thing is kept in it.</summary>
    public Guid Class { get; init; }

    public string Name => Path[(Path.LastIndexOf('/') + 1)..];
}

/// <summary>
/// Reads a compound file (OLE structured storage): a small file system in one file, in which Office keeps macros. It is only
/// read, never written. Nothing in it is believed: every chain of sectors has an end, whatever the file says, and nothing takes
/// more memory than the file itself.
/// </summary>
public sealed class CompoundFile
{
    /// <summary>More entries than this are not looked at; a project of macros has a few per module.</summary>
    public const int MaxEntries = 50_000;

    /// <summary>Storages deeper than this are not looked into: the names would add up without end.</summary>
    private const int MaxDepth = 20;

    private const uint LastSector = 0xFFFFFFFA;
    private const int EntrySize = 128;

    private readonly byte[] _file;
    private readonly int _shift;
    private readonly int _smallShift;
    private readonly int _smallBelow;
    private readonly uint[] _next;
    private readonly uint[] _nextSmall;
    private readonly byte[] _small;
    private readonly CompoundEntry? _root;

    private CompoundFile(byte[] file)
    {
        _file = file;
        if (file.Length < 512 || !file.AsSpan(0, 8).SequenceEqual((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]))
        {
            throw new InvalidDataException("not a compound file");
        }
        _shift = Short(30);
        _smallShift = Short(32);
        if (_shift is not (9 or 12) || _smallShift != 6)
        {
            throw new InvalidDataException("sectors of an unknown size");
        }
        _smallBelow = (int)Math.Min(Int(56), 1 << 20);
        _next = ReadTable();
        _nextSmall = ReadSmallTable();
        Entries = ReadEntries(out var root);
        _root = root;
        // The small streams lie one after the other in a stream of their own, which belongs to the root.
        _small = root is null ? [] : Chain(root.First, root.Size, out _);
    }

    /// <summary>Everything that can be reached from the root.</summary>
    public IReadOnlyList<CompoundEntry> Entries { get; }

    /// <exception cref="InvalidDataException">It is none, or its beginning is damaged.</exception>
    public static CompoundFile Read(byte[] file) => new(file);

    public CompoundEntry? Find(string path) => Entries.FirstOrDefault(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>The bytes of a stream, as many as there are.</summary>
    /// <param name="entry">Which one.</param>
    /// <param name="most">No more than these are read.</param>
    /// <param name="isWhole">False when some are missing because the file is damaged, or because of the limit.</param>
    public byte[] Bytes(CompoundEntry entry, int most, out bool isWhole)
    {
        var size = Math.Min(entry.Size, most);
        var bytes = entry.IsStorage ? [] : entry.Size < _smallBelow ? SmallChain(entry.First, size, out isWhole) : Chain(entry.First, size, out isWhole);
        isWhole = bytes.Length == entry.Size;
        return bytes;
    }

    /// <summary>The whole file with other bytes in a stream; there have to be as many as before.</summary>
    internal byte[] With(CompoundEntry entry, byte[] bytes)
    {
        var file = (byte[])_file.Clone();
        var isSmall = entry.Size < _smallBelow;
        // The small streams lie in one stream, whose sectors may lie anywhere.
        var home = new List<long>();
        if (isSmall)
        {
            var sector = _root!.First;
            for (var turns = 0; sector < _next.Length && turns < _next.Length; turns++)
            {
                home.Add(PlaceOf(sector));
                sector = _next[sector];
            }
        }
        var (at, now, size, next) = (0, entry.First, 1 << (isSmall ? _smallShift : _shift), isSmall ? _nextSmall : _next);
        for (var turns = 0; at < bytes.Length && now < next.Length && turns < next.Length; turns++)
        {
            var inside = (long)now << _smallShift;
            if (isSmall && inside >> _shift >= home.Count)
            {
                break;
            }
            var place = isSmall ? home[(int)(inside >> _shift)] + (inside & ((1 << _shift) - 1)) : PlaceOf(now);
            var n = (int)Math.Min(Math.Min(size, Math.Max(0, file.Length - place)), bytes.Length - at);
            bytes.AsSpan(at, n).CopyTo(file.AsSpan((int)Math.Min(place, file.Length)));
            at += n;
            now = next[now];
        }
        return at == bytes.Length ? file : throw new InvalidDataException("a stream is cut off");
    }

    private int Sectors => (int)((((long)_file.Length + (1 << _shift) - 1) >> _shift) - 1);

    private ushort Short(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_file.AsSpan(at));

    private uint Int(int at) => BinaryPrimitives.ReadUInt32LittleEndian(_file.AsSpan(at));

    private uint IntOr(long at, uint otherwise) => at >= 0 && at + 4 <= _file.Length ? Int((int)at) : otherwise;

    private long PlaceOf(uint sector) => ((long)sector + 1) << _shift;

    /// <summary>For each sector the one that follows it.</summary>
    private uint[] ReadTable()
    {
        var count = Math.Max(0, Sectors);
        var next = new uint[count];
        Array.Fill(next, uint.MaxValue);
        var perSector = 1 << (_shift - 2);
        var needed = (count + perSector - 1) / perSector;
        var at = 0;
        void Take(uint sector)
        {
            for (var i = 0; i < perSector && (at * perSector) + i < count; i++)
            {
                next[(at * perSector) + i] = IntOr(PlaceOf(sector) + (i * 4), uint.MaxValue);
            }
            at++;
        }
        for (var i = 0; i < 109 && at < needed && Int(76 + (i * 4)) is < LastSector and var sector; i++)
        {
            Take(sector);
        }
        // The rest of the list is in sectors of its own, each of which names the next one.
        var more = Int(68);
        for (var turns = 0; more < count && at < needed && turns <= count; turns++)
        {
            for (var i = 0; i < perSector - 1 && at < needed && IntOr(PlaceOf(more) + (i * 4), uint.MaxValue) is < LastSector and var sector; i++)
            {
                Take(sector);
            }
            more = IntOr(PlaceOf(more) + ((perSector - 1) * 4), uint.MaxValue);
        }
        return next;
    }

    private uint[] ReadSmallTable()
    {
        var bytes = Chain(Int(60), _file.Length, out _);
        var next = new uint[bytes.Length / 4];
        for (var i = 0; i < next.Length; i++)
        {
            next[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * 4));
        }
        return next;
    }

    /// <summary>The bytes of a chain of sectors. One that runs in a circle is read once round at the most.</summary>
    private byte[] Chain(uint first, int size, out bool isWhole)
    {
        // First how much there is: a short chain must not take the memory of the length it claims.
        long have = 0;
        var (sector, turns) = (first, 0);
        for (; have < size && sector < _next.Length && turns < _next.Length; turns++)
        {
            have += Math.Min(1 << _shift, Math.Max(0, _file.Length - PlaceOf(sector)));
            sector = _next[sector];
        }
        var bytes = new byte[(int)Math.Min(have, size)];
        var at = 0;
        for (sector = first; at < bytes.Length && turns > 0; turns--)
        {
            var n = (int)Math.Min(Math.Min(1 << _shift, Math.Max(0, _file.Length - PlaceOf(sector))), bytes.Length - at);
            _file.AsSpan((int)PlaceOf(sector), n).CopyTo(bytes.AsSpan(at));
            at += n;
            sector = _next[sector];
        }
        isWhole = bytes.Length == size;
        return bytes;
    }

    private byte[] SmallChain(uint first, int size, out bool isWhole)
    {
        var bytes = new byte[Math.Min(size, _small.Length)];
        var at = 0;
        var sector = first;
        for (var turns = 0; at < bytes.Length && sector < _nextSmall.Length && turns < _nextSmall.Length; turns++)
        {
            var from = (long)sector << _smallShift;
            var n = (int)Math.Min(Math.Min(1 << _smallShift, _small.Length - from), bytes.Length - at);
            if (n <= 0)
            {
                break;
            }
            _small.AsSpan((int)from, n).CopyTo(bytes.AsSpan(at));
            at += n;
            sector = _nextSmall[sector];
        }
        isWhole = at == size;
        return at == bytes.Length ? bytes : bytes[..at];
    }

    /// <summary>The directory is a tree in each storage: every entry names one on its left, one on its right, and its first child.</summary>
    private List<CompoundEntry> ReadEntries(out CompoundEntry? root)
    {
        var bytes = Chain(Int(48), (int)Math.Min(_file.Length, (long)MaxEntries * EntrySize), out _);
        var count = bytes.Length / EntrySize;
        uint Field(int entry, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((entry * EntrySize) + at));
        CompoundEntry Entry(int i, string folder)
        {
            var length = Math.Clamp(BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan((i * EntrySize) + 64)) - 2, 0, 62) / 2 * 2;
            var name = Encoding.Unicode.GetString(bytes, i * EntrySize, length).Replace('/', '_');
            // The upper half of the length only means something with large sectors.
            var size = _shift == 12 && Field(i, 124) != 0 ? uint.MaxValue : Field(i, 120);
            return new CompoundEntry(folder + name, bytes[(i * EntrySize) + 66] == 1, (int)Math.Min(size, _file.Length)) { First = Field(i, 116), Class = new Guid(bytes.AsSpan((i * EntrySize) + 80, 16)) };
        }
        root = null;
        var found = new List<CompoundEntry>();
        if (count == 0 || bytes[66] != 5)
        {
            return found;
        }
        root = Entry(0, "");
        var seen = new bool[count];
        seen[0] = true;
        var next = new Stack<(uint Entry, string Folder, int Depth)>([(Field(0, 76), "", 0)]);
        while (next.TryPop(out var at))
        {
            if (at.Entry >= count || seen[at.Entry])
            {
                continue;
            }
            var i = (int)at.Entry;
            seen[i] = true;
            next.Push((Field(i, 68), at.Folder, at.Depth));
            next.Push((Field(i, 72), at.Folder, at.Depth));
            if (bytes[(i * EntrySize) + 66] is not (1 or 2))
            {
                continue;
            }
            var entry = Entry(i, at.Folder);
            found.Add(entry);
            if (entry.IsStorage && at.Depth < MaxDepth)
            {
                next.Push((Field(i, 76), entry.Path + "/", at.Depth + 1));
            }
        }
        return found;
    }
}
