// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Matrix.Sheets.Files.Old;

/// <summary>A piece of a drawing (MS-ODRAW): everything in it is made of such, one inside the other.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Instance">What this means depends on the kind.</param>
/// <param name="From">Where its data begin.</param>
/// <param name="To">Where they end; never outside of the data.</param>
internal readonly record struct DrawingRecord(int Kind, int Instance, int From, int To)
{
    /// <summary>The pieces in a stretch of the data, one after the other.</summary>
    public static IEnumerable<DrawingRecord> In(byte[] data, int from, int to)
    {
        while (from + 8 <= to)
        {
            int head = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(from)), kind = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(from + 2));
            var end = Math.Min(to, from + 8L + BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(from + 4)));
            yield return new DrawingRecord(kind, head >> 4, from + 8, (int)end);
            from = (int)end;
        }
    }

    public IEnumerable<DrawingRecord> Inside(byte[] data) => In(data, From, To);

    public int Length => To - From;
}

/// <summary>A picture of the workbook, ready to be put into a file of its own.</summary>
internal sealed record OldPicture(byte[] Bytes, string Extension, string Type);

/// <summary>The pictures of an old workbook. They are kept once for all sheets, and the shapes name them by their numbers.</summary>
internal static class OldPictures
{
    /// <summary>What all packed pictures together may grow to.</summary>
    private const long MostBytes = 300_000_000;

    /// <summary>In the order of their numbers, from 1; null for one that cannot be read.</summary>
    public static List<OldPicture?> Read(byte[] data)
    {
        var all = new List<OldPicture?>();
        var room = MostBytes;
        foreach (var store in DrawingRecord.In(data, 0, data.Length).Where(d => d.Kind == 0xF000).SelectMany(d => d.Inside(data)).Where(d => d.Kind == 0xF001))
        {
            foreach (var entry in store.Inside(data))
            {
                if (entry.Kind == 0xF007 && entry.Length >= 36)
                {
                    var from = entry.From + 36 + data[entry.From + 33];
                    all.Add(DrawingRecord.In(data, from, entry.To).Take(1).ToList() is [var p] ? One(data, p, ref room) : null);
                }
                else
                {
                    all.Add(One(data, entry, ref room));
                }
            }
        }
        return all;
    }

    private static OldPicture? One(byte[] data, DrawingRecord p, ref long room)
    {
        // One or two sums over the picture stand in front of it.
        var sums = (p.Instance & 1) != 0 ? 32 : 16;
        if (p.Kind is 0xF01A or 0xF01B)
        {
            var at = p.From + sums;
            if (at + 34 > p.To)
            {
                return null;
            }
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 28));
            var bytes = data[(at + 34)..(int)Math.Min(p.To, at + 34L + size)];
            if (data[at + 32] == 0)
            {
                if (Unpack(bytes, ref room) is not { } unpacked)
                {
                    return null;
                }
                bytes = unpacked;
            }
            return p.Kind == 0xF01A ? new OldPicture(bytes, "emf", "image/x-emf") : new OldPicture([.. Head(data.AsSpan(at + 4, 16)), .. bytes], "wmf", "image/x-wmf");
        }
        var start = p.From + sums + 1;
        if (start >= p.To)
        {
            return null;
        }
        var content = data[start..p.To];
        return p.Kind switch
        {
            0xF01D or 0xF02A => new OldPicture(content, "jpeg", "image/jpeg"),
            0xF01E => new OldPicture(content, "png", "image/png"),
            0xF01F when content.Length > 40 => new OldPicture([.. BitmapHead(content), .. content], "bmp", "image/bmp"),
            0xF029 => new OldPicture(content, "tiff", "image/tiff"),
            _ => null,
        };
    }

    private static byte[]? Unpack(byte[] bytes, ref long room)
    {
        try
        {
            using var zip = new ZLibStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var ms = new MemoryStream();
            var buffer = new byte[1 << 16];
            for (int n; (n = zip.Read(buffer)) > 0;)
            {
                ms.Write(buffer, 0, n);
                room -= n;
                if (room < 0)
                {
                    return null;
                }
            }
            return ms.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>What a file with an old metafile has in front, and the workbook has not: its size.</summary>
    private static byte[] Head(ReadOnlySpan<byte> bounds)
    {
        var head = new byte[22];
        BinaryPrimitives.WriteUInt32LittleEndian(head, 0x9AC6CDD7);
        for (var i = 0; i < 4; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(head.AsSpan(6 + (i * 2)), (short)Math.Clamp(BinaryPrimitives.ReadInt32LittleEndian(bounds[(i * 4)..]), short.MinValue, short.MaxValue));
        }
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(14), 1000);
        ushort sum = 0;
        for (var i = 0; i < 20; i += 2)
        {
            sum ^= BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(i));
        }
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(20), sum);
        return head;
    }

    /// <summary>What a file with a bitmap has in front: its length, and where the colours of the points begin.</summary>
    private static byte[] BitmapHead(byte[] bitmap)
    {
        var size = BinaryPrimitives.ReadInt32LittleEndian(bitmap);
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(bitmap.AsSpan(14)), packing = BinaryPrimitives.ReadInt32LittleEndian(bitmap.AsSpan(16)), used = BinaryPrimitives.ReadInt32LittleEndian(bitmap.AsSpan(32));
        var colors = used is > 0 and <= 256 ? used : bits <= 8 ? 1 << bits : 0;
        var head = new byte[14];
        Encoding.ASCII.GetBytes("BM", head);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(2), bitmap.Length + 14);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(10), 14 + Math.Clamp(size, 0, bitmap.Length) + (colors * 4) + (packing == 3 && size == 40 ? 12 : 0));
        return head;
    }
}
