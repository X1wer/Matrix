// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Text;

namespace Matrix.Common.Files;

/// <summary>
/// Writes a compound file (MS-CFB, version 3, sectors of 512 bytes): the container Office puts around a workbook with a password.
/// Times and other marks of the computer are left out.
/// </summary>
public static class CompoundWriter
{
    private const int SectorSize = 512, SmallSize = 64, EntrySize = 128, SmallBelow = 4096;
    private const int NumbersPerSector = SectorSize / 4, InHeader = 109;
    private const uint Free = 0xFFFFFFFF, End = 0xFFFFFFFE, TableSector = 0xFFFFFFFD, ListSector = 0xFFFFFFFC;

    private sealed class Node(string name, byte type, byte[] bytes)
    {
        public readonly string Name = name;
        public readonly byte Type = type;
        public readonly byte[] Bytes = bytes;
        public readonly List<Node> Children = [];
        public int Id;
        public uint Left = Free, Right = Free, Child = Free, First = type == 1 ? 0 : End;
        public int Size = bytes.Length;
        public bool IsBlack = true;
        public Guid Class;

        public bool IsSmall => Type == 2 && Bytes.Length is > 0 and < SmallBelow;
    }

    /// <param name="streams">The name of each with those of the folders it is in ("VBA/dir"), and what it holds.</param>
    /// <param name="classes">Which program's thing is kept in a folder, by its name.</param>
    public static byte[] Write(IReadOnlyList<(string Path, byte[] Bytes)> streams, IReadOnlyDictionary<string, Guid>? classes = null)
    {
        var root = new Node("Root Entry", 5, []);
        var nodes = new List<Node> { root };
        foreach (var (path, bytes) in streams)
        {
            var parts = path.Split('/');
            var at = root;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                at = at.Children.Find(c => c.Type == 1 && c.Name == parts[i]) ?? Add(at, new Node(parts[i], 1, []) { Class = classes?.GetValueOrDefault(string.Join('/', parts[..(i + 1)])) ?? default });
            }
            Add(at, new Node(parts[^1], 2, bytes));
        }
        Node Add(Node to, Node n)
        {
            n.Id = nodes.Count;
            nodes.Add(n);
            to.Children.Add(n);
            return n;
        }
        foreach (var n in nodes.Where(n => n.Children.Count > 0))
        {
            // Shorter names come first, then the letters count, as capital ones.
            n.Child = Tree([.. n.Children.OrderBy(c => c.Name.Length).ThenBy(c => c.Name.ToUpperInvariant(), StringComparer.Ordinal)], 0, n.Children.Count, 0, n.Children.Count);
        }

        // Where everything goes: large streams, the small ones together, the table of these, the directory, the table of sectors, the list of its parts.
        long sectors = 0;
        uint Place(long bytes)
        {
            var first = sectors;
            sectors += (bytes + SectorSize - 1) / SectorSize;
            return bytes == 0 ? End : checked((uint)first);
        }
        foreach (var n in nodes.Where(n => n.Type == 2 && !n.IsSmall))
        {
            n.First = Place(n.Bytes.Length);
        }
        var smalls = 0;
        foreach (var n in nodes.Where(n => n.IsSmall))
        {
            n.First = (uint)smalls;
            smalls += (n.Bytes.Length + SmallSize - 1) / SmallSize;
        }
        root.Size = smalls * SmallSize;
        root.First = Place(root.Size);
        var smallTable = Place(smalls * 4L);
        var directory = Place((long)nodes.Count * EntrySize);
        var body = sectors;
        long tables = 1, lists = 0;
        while (tables * NumbersPerSector < body + tables + lists || lists * (NumbersPerSector - 1) < tables - InHeader)
        {
            // Each part of the table takes a sector itself, and so does each part of the list of parts.
            tables = Math.Max(tables, (body + tables + lists + NumbersPerSector - 1) / NumbersPerSector);
            lists = Math.Max(0, (tables - InHeader + NumbersPerSector - 2) / (NumbersPerSector - 1));
        }
        var length = (body + tables + lists + 1) * SectorSize;
        if (length > Array.MaxLength)
        {
            throw new IOException("too large for a compound file");
        }

        var file = new byte[length];
        void Int(long at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan((int)at), value);
        void Short(long at, int value) => BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan((int)at), (ushort)value);
        static long At(long sector) => (sector + 1) * SectorSize;
        var tableAt = At(body);
        void Follows(long sector, uint next) => Int(tableAt + (sector * 4), next);
        void Chain(uint first, long bytes)
        {
            if (bytes > 0)
            {
                var last = first + ((bytes - 1) / SectorSize);
                for (long s = first; s <= last; s++)
                {
                    Follows(s, s == last ? End : (uint)(s + 1));
                }
            }
        }

        foreach (var n in nodes.Where(n => n.Type == 2 && !n.IsSmall && n.Bytes.Length > 0))
        {
            n.Bytes.CopyTo(file.AsSpan((int)At(n.First)));
            Chain(n.First, n.Bytes.Length);
        }
        foreach (var n in nodes.Where(n => n.IsSmall))
        {
            n.Bytes.CopyTo(file.AsSpan((int)(At(root.First) + (n.First * SmallSize))));
            var count = (n.Bytes.Length + SmallSize - 1) / SmallSize;
            for (var i = 0; i < count; i++)
            {
                Int(At(smallTable) + ((n.First + i) * 4), i == count - 1 ? End : (uint)(n.First + i + 1));
            }
        }
        for (long i = smalls; i % NumbersPerSector != 0; i++)
        {
            Int(At(smallTable) + (i * 4), Free);
        }
        Chain(root.First, root.Size);
        Chain(smallTable, smalls * 4L);
        Chain(directory, (long)nodes.Count * EntrySize);
        for (var i = 0; i < nodes.Count || i % (SectorSize / EntrySize) != 0; i++)
        {
            var at = At(directory) + ((long)i * EntrySize);
            var n = i < nodes.Count ? nodes[i] : null;
            Int(at + 68, n?.Left ?? Free);
            Int(at + 72, n?.Right ?? Free);
            Int(at + 76, n?.Child ?? Free);
            if (n is not null)
            {
                Encoding.Unicode.GetBytes(n.Name, file.AsSpan((int)at, 62));
                Short(at + 64, (n.Name.Length + 1) * 2);
                file[at + 66] = n.Type;
                file[at + 67] = (byte)(n.IsBlack ? 1 : 0);
                n.Class.TryWriteBytes(file.AsSpan((int)at + 80));
                Int(at + 116, n.First);
                Int(at + 120, (uint)n.Size);
            }
        }
        for (var i = 0; i < tables; i++)
        {
            Follows(body + i, TableSector);
        }
        for (var i = 0; i < lists; i++)
        {
            Follows(body + tables + i, ListSector);
        }
        for (var i = body + tables + lists; i < tables * NumbersPerSector; i++)
        {
            Follows(i, Free);
        }

        ((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]).CopyTo(file);
        Short(24, 0x3E);
        Short(26, 3);
        Short(28, 0xFFFE);
        Short(30, 9);
        Short(32, 6);
        Int(44, (uint)tables);
        Int(48, directory);
        Int(56, SmallBelow);
        Int(60, smallTable);
        Int(64, (uint)((smalls + NumbersPerSector - 1) / NumbersPerSector));
        Int(68, lists == 0 ? End : (uint)(body + tables));
        Int(72, (uint)lists);
        for (var i = 0; i < InHeader; i++)
        {
            Int(76 + (i * 4), i < tables ? (uint)(body + i) : Free);
        }
        for (var l = 0; l < lists; l++)
        {
            var at = At(body + tables + l);
            for (var i = 0; i < NumbersPerSector - 1; i++)
            {
                var part = InHeader + ((long)l * (NumbersPerSector - 1)) + i;
                Int(at + (i * 4), part < tables ? (uint)(body + part) : Free);
            }
            Int(at + SectorSize - 4, l == lists - 1 ? End : (uint)(body + tables + l + 1));
        }
        return file;
    }

    /// <summary>The entries of a folder as a balanced red-black tree: all black but for a lowest row that is not full.</summary>
    private static uint Tree(List<Node> sorted, int from, int to, int depth, int all)
    {
        if (from == to)
        {
            return Free;
        }
        var middle = (from + to) / 2;
        var n = sorted[middle];
        n.Left = Tree(sorted, from, middle, depth + 1, all);
        n.Right = Tree(sorted, middle + 1, to, depth + 1, all);
        n.IsBlack = depth == 0 || all == (2 << depth) - 1 || (1 << (depth + 1)) <= all;
        return (uint)n.Id;
    }
}
