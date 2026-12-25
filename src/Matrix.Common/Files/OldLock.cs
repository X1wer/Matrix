// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Matrix.Common.Files;

/// <summary>
/// The encryption inside an old workbook (.xls; MS-XLS 2.2.10 and MS-OFFCRYPTO): the container is an ordinary one, and only the contents of
/// the records of the workbook are encrypted. There are three kinds: a simple one of the earliest versions, RC4 with a key of 40 bits
/// (Excel 97 and 2000), and RC4 through the cryptography of Windows, which Excel still writes today. All of them are weak by now: they are read, never
/// written. Excel also encrypts a workbook whose sheets are protected against moving, with a password everybody knows.
/// </summary>
internal static class OldLock
{
    private const int Protected = 0x2F, Beginning = 0x809, Block = 1024;

    /// <summary>The kinds of records that stand there open: the beginning, who has the file open, and the like.</summary>
    private static bool IsOpen(int kind) => kind is Beginning or Protected or 0xE1 or 0x194 or 0x195 or 0x138 or 0x196;

    /// <summary>The way a password opens one of them.</summary>
    internal interface IKey
    {
        /// <summary>Decrypts bytes that stand at a place in the stream, in a record of this length.</summary>
        void Decrypt(Span<byte> bytes, int at, int length);
    }

    /// <summary>What the file says about its encryption, and where; null when it is open or no old workbook.</summary>
    public static (string Stream, int At, byte[] About)? Find(byte[] file)
    {
        if (file.Length < 512 || !file.AsSpan(0, 4).SequenceEqual((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0]))
        {
            return null;
        }
        try
        {
            var box = CompoundFile.Read(file);
            if ((box.Find("Workbook") ?? box.Find("Book")) is not { } entry)
            {
                return null;
            }
            // It is one of the first records.
            var bytes = box.Bytes(entry, 1 << 16, out _);
            for (var at = 0; at + 4 <= bytes.Length;)
            {
                int kind = Short(bytes, at), length = Short(bytes, at + 2);
                if (kind == Protected && at + 4 + length <= bytes.Length)
                {
                    return (entry.Path, at, bytes[(at + 4)..(at + 4 + length)]);
                }
                if (kind is 0x0A or 0x85 or 0 || at == 0 && (kind != Beginning || length < 4 || Short(bytes, 4) < 0x600))
                {
                    return null;
                }
                at += 4 + length;
            }
        }
        catch (InvalidDataException)
        {
        }
        return null;
    }

    private static int Short(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);

    /// <summary>The key a password gives; null when it is another one.</summary>
    /// <exception cref="FileOpenException">It is protected in a way that is not known here.</exception>
    public static IKey? KeyFrom(byte[] about, string password)
    {
        if (about.Length < 6)
        {
            throw new FileOpenException(OpenProblem.Damaged, "the description of the encryption");
        }
        if (Short(about, 0) == 0)
        {
            return Simple.From(password, Short(about, 2), Short(about, 4));
        }
        var (major, minor) = (Short(about, 2), Short(about, 4));
        return (major, minor) switch
        {
            (1, 1) when about.Length >= 54 => Rc4.Early(about.AsSpan(6, 16), about.AsSpan(22, 16), about.AsSpan(38, 16), password),
            (2 or 3 or 4, 2) => Rc4.Later(about.AsSpan(6), password),
            _ => throw new FileOpenException(OpenProblem.Encrypted, $"encryption of an old workbook, version {major}.{minor}"),
        };
    }

    /// <summary>The same file without the encryption.</summary>
    public static byte[] Open(byte[] file, string stream, IKey key, CancellationToken stop)
    {
        var box = CompoundFile.Read(file);
        var entry = box.Find(stream)!;
        var bytes = box.Bytes(entry, int.MaxValue, out var isWhole);
        if (!isWhole)
        {
            throw new FileOpenException(OpenProblem.Damaged, "the workbook is cut off");
        }
        var records = 0;
        for (var at = 0; at + 4 <= bytes.Length;)
        {
            if ((++records & 0xFFFF) == 0)
            {
                stop.ThrowIfCancellationRequested();
            }
            int kind = Short(bytes, at), length = Math.Min(Short(bytes, at + 2), bytes.Length - at - 4);
            if (kind == Protected)
            {
                // From now on it is a record nobody asks for.
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at), 0xFFFF);
            }
            else if (!IsOpen(kind))
            {
                // Where a sheet begins is never encrypted.
                var from = kind == 0x85 ? Math.Min(4, length) : 0;
                key.Decrypt(bytes.AsSpan(at + 4 + from, length - from), at + 4 + from, length);
            }
            at += 4 + length;
        }
        return box.With(entry, bytes);
    }

    /// <summary>RC4: the key changes every 1024 bytes, and the headers of the records count, though they are not encrypted.</summary>
    private sealed class Rc4(byte[] start, int keyBytes, HashAlgorithmName hash, int used) : IKey
    {
        private readonly byte[] _state = new byte[256];
        private readonly byte[] _stream = new byte[Block];
        private int _block = -1;

        public static Rc4? Early(ReadOnlySpan<byte> salt, ReadOnlySpan<byte> check, ReadOnlySpan<byte> checkHash, string password)
        {
            var first = MD5.HashData(Encoding.Unicode.GetBytes(password)).AsSpan(0, 5);
            var all = new byte[21 * 16];
            for (var i = 0; i < 16; i++)
            {
                first.CopyTo(all.AsSpan(i * 21));
                salt.CopyTo(all.AsSpan((i * 21) + 5));
            }
            return new Rc4(MD5.HashData(all)[..5], 16, HashAlgorithmName.MD5, 16).Checked(check, checkHash, MD5.HashData);
        }

        public static Rc4? Later(ReadOnlySpan<byte> info, string password)
        {
            const int StreamCipher = 0x6801, Sha1 = 0x8004;
            if (info.Length < 8 || BinaryPrimitives.ReadInt32LittleEndian(info[4..]) is var size && (size < 32 || 8L + size + 4 + 16 + 16 + 4 + 20 > info.Length))
            {
                throw new FileOpenException(OpenProblem.Damaged, "the description of the encryption");
            }
            var header = info[8..];
            int cipher = BinaryPrimitives.ReadInt32LittleEndian(header[8..]), hash = BinaryPrimitives.ReadInt32LittleEndian(header[12..]), bits = BinaryPrimitives.ReadInt32LittleEndian(header[16..]);
            if (cipher != StreamCipher && cipher != 0 || hash != Sha1 && hash != 0 || bits is not (0 or (>= 40 and <= 128)) || bits % 8 != 0)
            {
                throw new FileOpenException(OpenProblem.Encrypted, $"encryption of an old workbook: cipher {cipher:x}, hash {hash:x}, {bits} bits");
            }
            var about = header[size..];
            var key = (bits == 0 ? 40 : bits) / 8;
            // A key of 40 bits is filled up with zeros.
            return new Rc4(SHA1.HashData([.. about.Slice(4, 16), .. Encoding.Unicode.GetBytes(password)]), key == 5 ? 16 : key, HashAlgorithmName.SHA1, key).Checked(about.Slice(20, 16), about.Slice(40, 20), SHA1.HashData);
        }

        /// <summary>The file holds a number and the sum of it, both encrypted: with the right key they fit.</summary>
        private Rc4? Checked(ReadOnlySpan<byte> check, ReadOnlySpan<byte> checkHash, Func<byte[], byte[]> sum)
        {
            byte[] number = check.ToArray(), expected = checkHash.ToArray();
            Fill(0);
            for (var i = 0; i < number.Length; i++)
            {
                number[i] ^= _stream[i];
            }
            for (var i = 0; i < expected.Length; i++)
            {
                expected[i] ^= _stream[number.Length + i];
            }
            return CryptographicOperations.FixedTimeEquals(sum(number), expected) ? this : null;
        }

        private void Fill(int block)
        {
            var number = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(number, block);
            var key = new byte[keyBytes];
            CryptographicOperations.HashData(hash, [.. start, .. number]).AsSpan(0, used).CopyTo(key);
            for (var i = 0; i < 256; i++)
            {
                _state[i] = (byte)i;
            }
            for (int i = 0, j = 0; i < 256; i++)
            {
                j = (j + _state[i] + key[i % key.Length]) & 0xFF;
                (_state[i], _state[j]) = (_state[j], _state[i]);
            }
            for (int n = 0, i = 0, j = 0; n < Block; n++)
            {
                i = (i + 1) & 0xFF;
                j = (j + _state[i]) & 0xFF;
                (_state[i], _state[j]) = (_state[j], _state[i]);
                _stream[n] = _state[(_state[i] + _state[j]) & 0xFF];
            }
            _block = block;
        }

        public void Decrypt(Span<byte> bytes, int at, int length)
        {
            for (var i = 0; i < bytes.Length; i++)
            {
                if ((at + i) / Block != _block)
                {
                    Fill((at + i) / Block);
                }
                bytes[i] ^= _stream[(at + i) % Block];
            }
        }
    }

    /// <summary>The earliest kind: every byte is turned and mixed with one of sixteen that come from the password.</summary>
    internal sealed class Simple : IKey
    {
        private static readonly ushort[] Starts = [0xE1F0, 0x1D0F, 0xCC9C, 0x84C0, 0x110C, 0x0E10, 0xF1CE, 0x313E, 0x1872, 0xE139, 0xD40F, 0x84F9, 0x280C, 0xA96A, 0x4EC3];

        private static readonly ushort[] Matrix =
        [
            0xAEFC, 0x4DD9, 0x9BB2, 0x2745, 0x4E8A, 0x9D14, 0x2A09, 0x7B61, 0xF6C2, 0xFDA5, 0xEB6B, 0xC6F7, 0x9DCF, 0x2BBF, 0x4563, 0x8AC6, 0x05AD, 0x0B5A, 0x16B4, 0x2D68, 0x5AD0, 0x0375, 0x06EA, 0x0DD4, 0x1BA8, 0x3750, 0x6EA0, 0xDD40,
            0xD849, 0xA0B3, 0x5147, 0xA28E, 0x553D, 0xAA7A, 0x44D5, 0x6F45, 0xDE8A, 0xAD35, 0x4A4B, 0x9496, 0x390D, 0x721A, 0xEB23, 0xC667, 0x9CEF, 0x29FF, 0x53FE, 0xA7FC, 0x5FD9, 0x47D3, 0x8FA6, 0x0F6D, 0x1EDA, 0x3DB4, 0x7B68, 0xF6D0,
            0xB861, 0x60E3, 0xC1C6, 0x93AD, 0x377B, 0x6EF6, 0xDDEC, 0x45A0, 0x8B40, 0x06A1, 0x0D42, 0x1A84, 0x3508, 0x6A10, 0xAA51, 0x4483, 0x8906, 0x022D, 0x045A, 0x08B4, 0x1168, 0x76B4, 0xED68, 0xCAF1, 0x85C3, 0x1BA7, 0x374E, 0x6E9C,
            0x3730, 0x6E60, 0xDCC0, 0xA9A1, 0x4363, 0x86C6, 0x1DAD, 0x3331, 0x6662, 0xCCC4, 0x89A9, 0x0373, 0x06E6, 0x0DCC, 0x1021, 0x2042, 0x4084, 0x8108, 0x1231, 0x2462, 0x48C4,
        ];

        private static readonly byte[] Padding = [0xBB, 0xFF, 0xFF, 0xBA, 0xFF, 0xFF, 0xB9, 0x80, 0x00, 0xBE, 0x0F, 0x00, 0xBF, 0x0F, 0x00];

        private readonly byte[] _key;

        private Simple(byte[] key) => _key = key;

        /// <summary>It knows passwords of up to 15 letters, each of one byte.</summary>
        internal static byte[] Bytes(string password)
        {
            var text = password.Length > 15 ? password[..15] : password;
            var bytes = new byte[text.Length];
            for (var i = 0; i < bytes.Length; i++)
            {
                // Of each letter the lower half, or the upper one where that is empty.
                bytes[i] = (byte)text[i] != 0 ? (byte)text[i] : (byte)(text[i] >> 8);
            }
            return bytes;
        }

        internal static (byte[] Key, int Start, int Check) Make(byte[] password)
        {
            var start = (int)Starts[password.Length - 1];
            var at = Matrix.Length - 1;
            for (var i = password.Length - 1; i >= 0; i--)
            {
                for (int bit = 0, c = password[i]; bit < 7; bit++, c <<= 1)
                {
                    if ((c & 0x40) != 0)
                    {
                        start ^= Matrix[at];
                    }
                    at--;
                }
            }
            var check = 0;
            foreach (var c in password.Reverse())
            {
                check = ((check >> 14) & 1) | ((check << 1) & 0x7FFF);
                check ^= c;
            }
            check = (((check >> 14) & 1) | ((check << 1) & 0x7FFF)) ^ password.Length ^ 0xCE4B;

            var key = new byte[16];
            password.CopyTo(key, 0);
            Padding.AsSpan(0, 16 - password.Length).CopyTo(key.AsSpan(password.Length));
            for (var i = 0; i < 16; i++)
            {
                var v = key[i] ^ ((i & 1) == 0 ? start & 0xFF : start >> 8);
                key[i] = (byte)((v << 2) | (v >> 6));
            }
            return (key, start, check);
        }

        public static Simple? From(string password, int start, int check)
        {
            var bytes = Bytes(password);
            return bytes.Length > 0 && Make(bytes) is var made && made.Start == start && made.Check == check ? new Simple(made.Key) : null;
        }

        public void Decrypt(Span<byte> bytes, int at, int length)
        {
            // Which of the sixteen comes first depends on the length of the record, too.
            var i = at + length;
            for (var n = 0; n < bytes.Length; n++)
            {
                var b = bytes[n];
                bytes[n] = (byte)(((b << 3) | (b >> 5)) ^ _key[(i + n) & 15]);
            }
        }
    }
}
