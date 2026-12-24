// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;

namespace Matrix.Sheets.Vba;

/// <summary>How the texts and the list of modules are packed in a project of macros (Microsoft's MS-OVBA).</summary>
internal static class VbaStreams
{
    private const int ChunkSize = 4096;

    /// <summary>Unpacks a text (MS-OVBA 2.4.1). What comes before a damaged place is kept.</summary>
    /// <param name="data">The packed bytes, with the sign they begin with.</param>
    /// <param name="most">No more than these are made: a few bytes can stand for thousands.</param>
    /// <param name="isWhole">False when something is missing.</param>
    public static byte[] Unpack(ReadOnlySpan<byte> data, int most, out bool isWhole)
    {
        isWhole = false;
        if (data.IsEmpty || data[0] != 1)
        {
            return [];
        }
        var made = new byte[Math.Min(most, Math.Max(ChunkSize, data.Length * 2))];
        var (count, at) = (0, 1);
        while (at + 2 <= data.Length)
        {
            var header = BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);
            var end = at + (header & 0x0FFF) + 3;
            if ((header >> 12 & 7) != 3)
            {
                // Nothing but zeros after the end is only filling.
                isWhole = !data[at..].ContainsAnyExcept((byte)0);
                return made[..count];
            }
            if (count + ChunkSize > made.Length)
            {
                Array.Resize(ref made, (int)Math.Min(most, Math.Max(count + ChunkSize, made.Length * 2L)));
            }
            var cut = end > data.Length;
            end = Math.Min(end, data.Length);
            at += 2;
            var from = count;
            // Never more than one chunk makes, and never more than what is wanted.
            var room = Math.Min(from + ChunkSize, made.Length);
            if ((header & 0x8000) == 0)
            {
                var n = Math.Min(end - at, room - count);
                data.Slice(at, n).CopyTo(made.AsSpan(count));
                count += n;
                cut |= n < end - at;
                at = end;
            }
            while (at < end && !cut)
            {
                int flags = data[at++];
                for (var bit = 0; bit < 8 && at < end && !cut; bit++)
                {
                    if ((flags >> bit & 1) == 0)
                    {
                        cut = count >= room;
                        if (!cut)
                        {
                            made[count++] = data[at++];
                        }
                        continue;
                    }
                    if (at + 2 > end || count == from)
                    {
                        cut = true;
                        break;
                    }
                    // How the two numbers share the sixteen bits depends on how much there is to look back to.
                    var token = BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);
                    at += 2;
                    var bits = Math.Max(4, 32 - BitOperations.LeadingZeroCount((uint)(count - from - 1)));
                    var length = (token & (0xFFFF >> bits)) + 3;
                    var back = (token >> (16 - bits)) + 1;
                    if (back > count - from)
                    {
                        cut = true;
                        break;
                    }
                    if (count + length > room)
                    {
                        (length, cut) = (room - count, true);
                    }
                    for (; length > 0; length--, count++)
                    {
                        made[count] = made[count - back];
                    }
                }
            }
            if (cut)
            {
                return made[..count];
            }
        }
        isWhole = !data[at..].ContainsAnyExcept((byte)0);
        return made.Length == count ? made : made[..count];
    }

    /// <summary>
    /// Where a packed text begins in a stream whose list says nothing about it: every module begins with the word "Attribute",
    /// which is not packed yet at that place. -1 when there is none.
    /// </summary>
    public static int FindText(ReadOnlySpan<byte> stream)
    {
        for (var from = 0; from < stream.Length;)
        {
            var at = stream[from..].IndexOf("\0Attribut"u8);
            if (at < 0)
            {
                return -1;
            }
            at += from;
            if (at >= 3 && stream[at - 3] == 1 && (stream[at - 1] & 0x70) == 0x30)
            {
                return at - 3;
            }
            from = at + 1;
        }
        return -1;
    }

    /// <summary>One entry of the list called "dir": a number that says what it is, and its bytes.</summary>
    public readonly record struct Record(int Id, int At, int Length);

    /// <summary>The entries of the list. It ends at the first one that does not fit.</summary>
    public static List<Record> Records(ReadOnlySpan<byte> dir)
    {
        var all = new List<Record>();
        for (var at = 0; at + 6 <= dir.Length;)
        {
            var id = BinaryPrimitives.ReadUInt16LittleEndian(dir[at..]);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(dir[(at + 2)..]);
            // The version says 4 and has 6 bytes.
            length = id == 0x0009 ? 6 : length;
            at += 6;
            if (length > dir.Length - at)
            {
                break;
            }
            all.Add(new Record(id, at, (int)length));
            at += (int)length;
        }
        return all;
    }

    /// <summary>
    /// The author has locked the project in Excel with a password. The texts are not hidden by that: the lock only tells the
    /// editor of Excel not to show them. (MS-OVBA 2.4.3)
    /// </summary>
    public static bool IsLocked(string? protection)
    {
        var data = Reveal(protection);
        return data.Length > 0 && (data[0] & 1) != 0;
    }

    private static byte[] Reveal(string? hex)
    {
        if (hex is null || hex.Length is < 14 or > 1000 || hex.Length % 2 != 0)
        {
            return [];
        }
        var bytes = new byte[hex.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            if (!byte.TryParse(hex.AsSpan(i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[i]))
            {
                return [];
            }
        }
        var key = (byte)(bytes[0] ^ bytes[2]);
        var (plain, last, before) = (key, bytes[2], bytes[1]);
        for (var i = 3; i < bytes.Length; i++)
        {
            var now = (byte)(bytes[i] ^ (byte)(before + plain));
            (before, last, plain) = (last, bytes[i], now);
            bytes[i] = now;
        }
        // First some bytes that mean nothing, then the length, then what it is about.
        var from = 3 + ((bytes[0] & 6) / 2) + 4;
        return from <= bytes.Length ? bytes[from..] : [];
    }
}
