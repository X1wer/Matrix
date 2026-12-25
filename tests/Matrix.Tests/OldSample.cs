// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Matrix.Common.Files;

namespace Matrix.Tests;

/// <summary>
/// Makes old workbooks (.xls) for the tests, record by record, after Microsoft's description of the format (MS-XLS). The program itself
/// never writes one.
/// </summary>
internal sealed class OldSample
{
    /// <summary>A record: what kind it is, and its data. What does not fit into one goes on in others.</summary>
    public sealed record Rec(int Kind, byte[] Data);

    public sealed record Page(string Name, List<Rec> Records, int State = 0, int Kind = 0);

    /// <summary>What stands before the sheets, after the formats.</summary>
    public List<Rec> Globals { get; } = [];

    public List<Page> Pages { get; } = [];

    /// <summary>Formats of cells after the plain one: the first of these has the number 16.</summary>
    public List<Rec> Looks { get; } = [];

    /// <summary>Fonts after the usual ones: the first of these has the number 5 (4 does not exist).</summary>
    public List<Rec> Fonts { get; } = [];

    public List<(string Path, byte[] Bytes)> Others { get; } = [];

    public int Version { get; init; } = 0x600;

    /// <summary>Bytes in a row: a byte, a ushort (2), a uint or an int (4), a double (8), or others put together already.</summary>
    public static byte[] Raw(params object[] parts)
    {
        var all = new List<byte>();
        foreach (var p in parts)
        {
            all.AddRange(p switch
            {
                byte b => [b],
                ushort s => BitConverter.GetBytes(s),
                short s => BitConverter.GetBytes(s),
                uint i => BitConverter.GetBytes(i),
                int i => BitConverter.GetBytes(i),
                double d => BitConverter.GetBytes(d),
                byte[] a => a,
                _ => throw new ArgumentException(p.GetType().Name),
            });
        }
        return [.. all];
    }

    public static ushort S(int v) => unchecked((ushort)v);

    public static byte B(int v) => unchecked((byte)v);

    /// <summary>The letters of a text, with the byte in front that tells whether they have one byte or two.</summary>
    public static byte[] Letters(string s) => s.All(c => c < 256) ? [0, .. Encoding.Latin1.GetBytes(s)] : [1, .. Encoding.Unicode.GetBytes(s)];

    /// <summary>With the length in two bytes.</summary>
    public static byte[] Text(string s) => Raw(S(s.Length), Letters(s));

    /// <summary>With the length in one byte.</summary>
    public static byte[] Short(string s) => Raw(B(s.Length), Letters(s));

    public static Rec Of(int kind, params object[] parts) => new(kind, Raw(parts));

    public static Rec Font(string name, double size = 10, int flags = 0, int color = 0x7FFF, int weight = 400, int raised = 0, int underline = 0) =>
        Of(0x31, S((int)(size * 20)), S(flags), S(color), S(weight), S(raised), B(underline), B(0), B(0), B(0), Short(name));

    /// <summary>A format of cells.</summary>
    public static Rec Look(int font = 0, int format = 0, int align = 0x20, int turn = 0, int indent = 0, uint border1 = 0, uint border2 = 0, int fill = 0x20C0, int flags = 1) =>
        Of(0xE0, S(font), S(format), S(flags), B(align), B(turn), B(indent), B(0), border1, border2, S(fill));

    public static Rec Number(int row, int col, double v, int look = 15) => Of(0x203, S(row), S(col), S(look), v);

    /// <summary>A text that stands in the cell itself.</summary>
    public static Rec Label(int row, int col, string s, int look = 15) => Of(0x204, S(row), S(col), S(look), Text(s));

    /// <param name="tokens">The formula.</param>
    /// <param name="result">A number, a bool, an error by its number (byte), or null for a text, which follows in a record of its own.</param>
    /// <param name="more">What belongs to the tokens.</param>
    public static Rec Formula(int row, int col, byte[] tokens, object? result = null, byte[]? more = null, int look = 15) => Of(0x06, S(row), S(col), S(look),
        result switch { double d => Raw(d), bool b => Raw(B(1), B(0), B(b ? 1 : 0), B(0), B(0), B(0), S(0xFFFF)), byte e => Raw(B(2), B(0), e, B(0), B(0), B(0), S(0xFFFF)), _ => Raw(B(0), B(0), B(0), B(0), B(0), B(0), S(0xFFFF)) },
        S(0), 0, S(tokens.Length), tokens, more ?? []);

    public OldSample Add(string name, params Rec[] records)
    {
        Pages.Add(new Page(name, [.. records]));
        return this;
    }

    /// <summary>The common texts, cut into records wherever they are full: also in the middle of a text.</summary>
    /// <param name="texts">The texts; a rich one brings its fonts.</param>
    /// <param name="most">How much goes into one record.</param>
    public static byte[] Texts(IReadOnlyList<(string Text, (int At, int Font)[] Runs)> texts, int most = 8224)
    {
        using var stream = new MemoryStream();
        var now = new List<byte>(Raw(texts.Count, texts.Count));
        var kind = 0xFC;
        void Flush()
        {
            stream.Write(Raw(S(kind), S(now.Count), now.ToArray()));
            now.Clear();
            kind = 0x3C;
        }
        foreach (var (text, runs) in texts)
        {
            // Letters of one byte and of two change with every record it needs, as Excel writes it.
            var head = Raw(S(text.Length), B((runs.Length > 0 ? 8 : 0) | (text.All(c => c < 256) ? 0 : 1)), runs.Length > 0 ? S(runs.Length) : Array.Empty<byte>());
            if (now.Count + head.Length + 2 > most)
            {
                Flush();
            }
            now.AddRange(head);
            var isWide = (head[2] & 1) != 0;
            for (var i = 0; i < text.Length; i++)
            {
                if (now.Count + (isWide ? 2 : 1) > most)
                {
                    Flush();
                    isWide = text.AsSpan(i).ContainsAnyExceptInRange((char)0, (char)255);
                    now.Add(B(isWide ? 1 : 0));
                }
                now.AddRange(isWide ? BitConverter.GetBytes(text[i]) : [(byte)text[i]]);
            }
            foreach (var (at, font) in runs)
            {
                if (now.Count + 4 > most)
                {
                    Flush();
                }
                now.AddRange(Raw(S(at), S(font)));
            }
        }
        Flush();
        return stream.ToArray();
    }

    /// <summary>Goes in as it is, with its CONTINUE records.</summary>
    public byte[] CommonTexts { get; set; } = [];

    private static void Write(Stream s, Rec r)
    {
        for (var at = 0; at == 0 || at < r.Data.Length; at += 8224)
        {
            var n = Math.Min(8224, r.Data.Length - at);
            s.Write(Raw(S(at == 0 ? r.Kind : 0x3C), S(n), r.Data[at..(at + n)]));
        }
    }

    /// <summary>The records of the whole workbook.</summary>
    public byte[] Stream()
    {
        Rec Begin(int kind) => Of(0x809, S(Version), S(kind), S(0x0DBB), S(0x07CC), 0, 0x306);
        using var s = new MemoryStream();
        Write(s, Begin(5));
        Write(s, Of(0x42, S(1200)));
        Write(s, Of(0x3D, S(0), S(0), S(100), S(100), S(0x38), S(0), S(0), S(1), S(600)));
        for (var i = 0; i < 4; i++)
        {
            Write(s, Font("Arial"));
        }
        Fonts.ForEach(f => Write(s, f));
        for (var i = 0; i < 15; i++)
        {
            Write(s, Of(0xE0, S(0), S(0), S(0xFFF5), B(0x20), B(0), B(0), B(0), 0, 0, S(0x20C0)));
        }
        Write(s, Look());
        Looks.ForEach(l => Write(s, l));
        Write(s, Of(0x293, S(0x8000), B(0), B(0xFF)));
        var places = new List<long>();
        foreach (var p in Pages)
        {
            places.Add(s.Position + 4);
            Write(s, Of(0x85, 0, B(p.State), B(p.Kind), Short(p.Name)));
        }
        Globals.ForEach(g => Write(s, g));
        s.Write(CommonTexts);
        Write(s, Of(0x0A));
        for (var i = 0; i < Pages.Count; i++)
        {
            var at = (int)s.Position;
            s.Position = places[i];
            s.Write(BitConverter.GetBytes(at));
            s.Position = s.Length;
            Write(s, Begin(Pages[i].Kind switch { 1 => 0x40, 2 => 0x20, _ => 0x10 }));
            Pages[i].Records.ForEach(r => Write(s, r));
            Write(s, Of(0x0A));
        }
        // Excel fills a small workbook up, so that it does not lie among the small streams.
        s.Write(new byte[Math.Max(0, 4096 - s.Length)]);
        return s.ToArray();
    }

    public byte[] File() => Boxed(Stream());

    public byte[] Boxed(byte[] stream) => CompoundWriter.Write([(Version < 0x600 ? "Book" : "Workbook", stream), .. Others]);

    // ---- For the window test ----

    /// <summary>A small workbook of the old kind as somebody may have it: a list with a sum, a note, and a chart that does not come along.</summary>
    public static OldSample Costs()
    {
        var sample = new OldSample();
        sample.Fonts.Add(Font("Arial", 12, color: 9, weight: 700));
        sample.Looks.AddRange([Look(font: 5, align: 0x22, fill: 0x12 | (64 << 7), border2: 1u << 26), Look(format: 3), Look(format: 14), Look(format: 3, border1: 6u << 12, border2: 8u << 7)]);
        (string What, int Day, int Much)[] rows = [("Élelmiszer", 36161, 24500), ("Rezsi", 36170, 31000), ("Utazás", 36175, 8900), ("Ruha", 36182, 15600)];
        var sum = Raw(B(0x25), S(1), S(4), S(0xC002), S(0xC002), B(0x42), B(1), S(4));
        List<Rec> records =
        [
            Of(0x0D, S(1)), Of(0x55, S(8)), Of(0x7D, S(0), S(2), S(16 * 256), S(15), S(2), S(0)), Label(0, 0, "Mire", 16), Label(0, 1, "Mikor", 16), Label(0, 2, "Mennyi", 16),
            .. rows.SelectMany((r, i) => (Rec[])[Label(i + 1, 0, r.What), Number(i + 1, 1, r.Day, 18), Number(i + 1, 2, r.Much, 17)]), Label(5, 0, "Összesen"), Formula(5, 2, sum, 80_000.0, look: 19),
            Of(0x5D, S(0x15), S(0x12), S(5), S(3), S(0x6011), new byte[12], 0), Of(0x809, S(0x600), S(0x20), new byte[12]), Of(0x0A),
            Of(0x5D, S(0x15), S(0x12), S(0x19), S(1), S(0x4011), new byte[12], 0), Of(0x1B6, S(0x212), S(0), new byte[6], S(20), S(16), 0), Of(0x3C, Letters("Ez egy régi jegyzet.")), Of(0x3C, S(0), S(0), 0, S(20), S(0), 0), Of(0x1C, S(1), S(0), S(0), S(1), Text("")),
            Of(0x23E, S(0x6B6 | 8 | 0x100), S(0), S(0), S(64), S(0), S(0), S(0), 0), Of(0x41, S(0), S(1), S(1), S(0), B(2)), Of(0x1D, B(2), S(1), S(0), S(0), S(1), S(1), S(1), B(0), B(0)),
        ];
        sample.Pages.Add(new Page("Kiadások 1999", records));
        sample.Add("Üres lap");
        return sample;
    }

    /// <summary>The same with a macro in it.</summary>
    public static OldSample CostsWithMacro()
    {
        var sample = Costs();
        var project = CompoundFile.Read(new VbaSample { Modules = [new("Module1", Sheets.Vba.VbaModuleKind.Standard, VbaSample.Budget)] }.Build());
        sample.Others.AddRange(project.Entries.Where(e => !e.IsStorage).Select(e => ("_VBA_PROJECT_CUR/" + e.Path, project.Bytes(e, int.MaxValue, out _))));
        return sample;
    }

    // ---- Names and references ----

    /// <summary>Makes references to the sheets of the workbook possible: number i leads to sheet i, the one after them to all together.</summary>
    public OldSample WithReferences()
    {
        Globals.Add(Of(0x1AE, S(Pages.Count), S(0x0401)));
        Globals.Add(Of(0x17, S(Pages.Count + 1), Pages.SelectMany((_, i) => Raw(S(0), S(i), S(i))).ToArray(), S(0), S(0), S(Pages.Count - 1)));
        return this;
    }

    public static Rec Name(string name, byte[] tokens, int sheet = 0, int flags = 0, byte[]? more = null) =>
        Of(0x18, S(flags), B(0), B(name.Length), S(tokens.Length), S(0), S(sheet), 0, Letters(name), tokens, more ?? []);

    /// <summary>Row and column of a reference; "a" and "b" tell whether they are relative.</summary>
    public static byte[] Place(int row, int col, bool a = true, bool b = true) => Raw(S(row), S(col | (a ? 0x8000 : 0) | (b ? 0x4000 : 0)));

    // ---- Passwords ----

    /// <summary>
    /// Encrypts a workbook as Excel 97 and 2000 did ("early"), as later ones do ("later", with a key of so many bits), or as the earliest did ("simple").
    /// </summary>
    public byte[] Locked(string kind, string password, int bits = 128)
    {
        var random = new Random(8);
        byte[] salt = new byte[16], check = new byte[16];
        random.NextBytes(salt);
        random.NextBytes(check);
        byte[] about;
        Func<int, byte[]> stream;
        if (kind == "simple")
        {
            var bytes = OldLock.Simple.Bytes(password);
            var (key, start, sum) = OldLock.Simple.Make(bytes);
            about = Raw(S(0), S(start), S(sum));
            stream = _ => key;
        }
        else if (kind == "early")
        {
            var first = MD5.HashData(Encoding.Unicode.GetBytes(password))[..5];
            var all = MD5.HashData([.. Enumerable.Range(0, 16).SelectMany(_ => (byte[])[.. first, .. salt])])[..5];
            stream = block => Stream4(MD5.HashData([.. all, .. BitConverter.GetBytes(block)]), 1024);
            about = Raw(S(1), S(1), S(1), salt, Mixed([.. check, .. MD5.HashData(check)], stream(0), 0));
        }
        else
        {
            var all = SHA1.HashData([.. salt, .. Encoding.Unicode.GetBytes(password)]);
            stream = block => Stream4([.. SHA1.HashData([.. all, .. BitConverter.GetBytes(block)]).AsSpan(0, bits / 8), .. new byte[bits == 40 ? 11 : 0]], 1024);
            var provider = Encoding.Unicode.GetBytes("Microsoft Enhanced Cryptographic Provider v1.0\0");
            var locked = Mixed([.. check, .. SHA1.HashData(check)], stream(0), 0);
            about = Raw(S(1), S(2), S(2), 4, 32 + provider.Length, 4, 0, 0x6801, 0x8004, bits, 1, 0, 0, provider, 16, salt, locked[..16], 20, locked[16..]);
        }

        var plain = Stream();
        // The description goes right behind the beginning, and what the list of the sheets says moves with it.
        var head = 4 + BinaryPrimitives.ReadUInt16LittleEndian(plain.AsSpan(2));
        byte[] file = [.. plain[..head], .. Raw(S(0x2F), S(about.Length), about), .. plain[head..]];
        for (var at = 0; at + 4 <= file.Length;)
        {
            int record = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at)), length = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at + 2)), from = 0;
            if (record == 0)
            {
                break;
            }
            if (record == 0x85)
            {
                BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at + 4), BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at + 4)) + about.Length + 4);
                from = 4;
            }
            for (var i = at + 4 + from; i < at + 4 + length && record is not (0x809 or 0x2F or 0xE1); i++)
            {
                file[i] = kind == "simple" ? Turned(file[i], stream(0)[(i + length) & 15]) : (byte)(file[i] ^ Cached(i / 1024)[i % 1024]);
            }
            at += 4 + length;
        }
        return Boxed(file);

        byte[] Cached(int block)
        {
            if (_cached.Block != block || _cached.Of != stream)
            {
                _cached = (stream, block, stream(block));
            }
            return _cached.Bytes;
        }
        static byte Turned(byte b, byte key)
        {
            var v = b ^ key;
            return (byte)((v << 5) | (v >> 3));
        }
    }

    private (Func<int, byte[]>? Of, int Block, byte[] Bytes) _cached = (null, -1, []);

    private static byte[] Mixed(byte[] bytes, byte[] with, int at) => [.. bytes.Select((b, i) => (byte)(b ^ with[at + i]))];

    /// <summary>RC4, written out once more, so that a mistake in the program does not go unseen.</summary>
    internal static byte[] Stream4(byte[] key, int count)
    {
        var s = Enumerable.Range(0, 256).ToArray();
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + s[i] + key[i % key.Length]) % 256;
            (s[i], s[j]) = (s[j], s[i]);
        }
        var result = new byte[count];
        for (int n = 0, i = 0, j = 0; n < count; n++)
        {
            i = (i + 1) % 256;
            j = (j + s[i]) % 256;
            (s[i], s[j]) = (s[j], s[i]);
            result[n] = (byte)s[(s[i] + s[j]) % 256];
        }
        return result;
    }
}
