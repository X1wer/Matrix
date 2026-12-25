// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;

namespace Matrix.Tests;

/// <summary>Writes windows of macros for the tests, after Microsoft's description of the format (MS-OFORMS): what Excel itself cannot be made to write from outside, such as pictures. The program never writes one.</summary>
public sealed class FormSample
{
    /// <summary>A block: a sign for each value that is there, the values, each at a place its size divides, then texts and sizes.</summary>
    public sealed class Block(int version = 2, bool longMask = false)
    {
        private readonly List<byte> _values = [], _longer = [];
        private ulong _mask;

        public Block Value(int bit, int size, long value)
        {
            _mask |= 1UL << bit;
            while (_values.Count % size != 0)
            {
                _values.Add(0);
            }
            _values.AddRange(BitConverter.GetBytes(value)[..size]);
            return this;
        }

        public Block Sign(int bit)
        {
            _mask |= 1UL << bit;
            return this;
        }

        public Block Text(int bit, string text)
        {
            var isShort = text.All(c => c < 256);
            var bytes = isShort ? Encoding.Latin1.GetBytes(text) : Encoding.Unicode.GetBytes(text);
            Value(bit, 4, (uint)bytes.Length | (isShort ? 0x80000000 : 0));
            _longer.AddRange(bytes);
            Fill(_longer);
            return this;
        }

        /// <summary>A size or a place, in hundredths of a millimetre.</summary>
        public Block Pair(int bit, int x, int y)
        {
            _mask |= 1UL << bit;
            _longer.AddRange([.. BitConverter.GetBytes(x), .. BitConverter.GetBytes(y)]);
            return this;
        }

        private static void Fill(List<byte> bytes)
        {
            while (bytes.Count % 4 != 0)
            {
                bytes.Add(0);
            }
        }

        public byte[] Bytes()
        {
            Fill(_values);
            byte[] mask = longMask ? BitConverter.GetBytes(_mask) : BitConverter.GetBytes((uint)_mask);
            return [0, (byte)version, .. BitConverter.GetBytes((ushort)(mask.Length + _values.Count + _longer.Count)), .. mask, .. _values, .. _longer];
        }
    }

    private sealed record Site(string Name, int Type, int Id, int X, int Y, byte[] Bytes, uint Flags, string Source, string Rows);

    private readonly List<Site> _sites = [];
    private readonly List<(string Path, byte[] Bytes)> _inside = [];
    private int _last;

    /// <summary>The numbers begin here: on one window there is each of them only once, in the frames as well.</summary>
    public int First { init => _last = value - 1; }

    public string Caption { get; init; } = "Ablak";

    public byte[]? Picture { get; init; }

    public int Width { get; init; } = 8000;

    public int Height { get; init; } = 6000;

    public static byte[] Letters(string font = "Tahoma", int height = 165, int align = 1) => new Block().Text(0, font).Value(2, 4, height).Value(6, 1, align).Bytes();

    /// <summary>A picture as it stands behind a block.</summary>
    public static byte[] InFile(byte[] picture) => [.. new Guid("0BE35204-8F91-11CE-9DE3-00AA004BB851").ToByteArray(), .. BitConverter.GetBytes(0x746C), .. BitConverter.GetBytes(picture.Length), .. picture];

    /// <summary>A small picture of one colour.</summary>
    public static byte[] Bitmap(int width, int height, byte red, byte green, byte blue)
    {
        var line = (width * 3 + 3) / 4 * 4;
        var bytes = new List<byte>();
        bytes.AddRange([.. "BM"u8, .. BitConverter.GetBytes(54 + line * height), 0, 0, 0, 0, .. BitConverter.GetBytes(54), .. BitConverter.GetBytes(40), .. BitConverter.GetBytes(width), .. BitConverter.GetBytes(height), 1, 0, 24, 0, .. new byte[24]]);
        for (var y = 0; y < height; y++)
        {
            var row = new byte[line];
            for (var x = 0; x < width; x++)
            {
                (row[x * 3], row[x * 3 + 1], row[x * 3 + 2]) = (blue, green, red);
            }
            bytes.AddRange(row);
        }
        return [.. bytes];
    }

    /// <summary>Something on the window: which number its kind has (17 a button, 21 words, 12 a picture…), where it stands, and its own bytes.</summary>
    public FormSample Add(string name, int type, int x, int y, byte[] bytes)
    {
        _sites.Add(new Site(name, type, ++_last, x, y, bytes, type == 14 ? 0x40023u : 0x33, "", ""));
        return this;
    }

    private const uint Usual = 0x2C80081B, IsLocked = 4, NeedsMatch = 1 << 12, CanType = 1 << 14, TakesEnter = 1 << 20, TakesTab = 1 << 22, MovesOn = 1 << 30, HasLines = 1u << 31;

    /// <summary>Something of an ordinary kind, one below the other, with what matters when it is used.</summary>
    /// <param name="kind">TextBox, ComboBox, ListBox, CheckBox, OptionButton, ToggleButton, CommandButton, Label, ScrollBar, SpinButton, Image.</param>
    /// <param name="name">Its name.</param>
    /// <param name="value">What is in it, or whether it is chosen.</param>
    /// <param name="caption">Its words; its name when nothing is said.</param>
    /// <param name="how">More about it, in words: default, cancel, locked, lines, enter, tab, autotab, match, list (only chooses), hidden, off, three, several, extended, nostop, nofocus, max=, password, group=, letter=, source=, rows=, columns=, widths=, bound=.</param>
    public FormSample Put(string kind, string name, string value = "", string? caption = null, string how = "")
    {
        var words = how.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Is(string word) => words.Contains(word);
        string? Of(string key) => words.FirstOrDefault(w => w.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..].Replace('_', ' ');
        int Number(string key, int otherwise) => Of(key) is { } n ? int.Parse(n) : otherwise;
        var (y, type) = (200 + 700 * _sites.Count, kind switch { "Label" => 21, "CommandButton" => 17, "TextBox" => 23, "ListBox" => 24, "ComboBox" => 25, "CheckBox" => 26, "OptionButton" => 27, "ToggleButton" => 28, "ScrollBar" => 47, "SpinButton" => 16, "Image" => 12, _ => throw new ArgumentException(kind) });
        var various = (Is("off") ? 0x19u : 0x1B) | (Is("locked") ? IsLocked : 0);
        byte[] bytes;
        switch (kind)
        {
            case "Label" or "CommandButton":
                var words2 = new Block().Value(2, 4, various | 0x800000).Text(3, caption ?? name).Pair(5, 3000, 600);
                if (Of("letter") is { } letter)
                {
                    words2.Value(kind == "Label" ? 11 : 8, 2, letter[0]);
                }
                bytes = [.. (Is("nofocus") ? words2.Sign(9) : words2).Bytes(), .. Letters()];
                break;
            case "ScrollBar" or "SpinButton":
                bytes = new Block().Value(2, 4, various).Value(5, 4, Number("min", 0)).Value(6, 4, Number("max", 100)).Value(7, 4, value.Length > 0 ? int.Parse(value) : 0).Value(kind == "SpinButton" ? 10 : 11, 4, Number("small", 1)).Pair(3, 3000, 600).Bytes();
                break;
            case "Image":
                bytes = new Block().Pair(9, 2000, 600).Bytes();
                break;
            default:
                var flags = Usual & ~0x1Bu | various | (kind == "ComboBox" && !Is("list") ? CanType : 0) | (Is("lines") ? HasLines : 0) | (Is("enter") ? TakesEnter : 0) | (Is("tab") ? TakesTab : 0) | (Is("autotab") ? MovesOn : 0) | (Is("match") ? NeedsMatch : 0);
                var b = new Block(longMask: true).Value(0, 4, flags);
                if (Number("max", 0) is > 0 and var max)
                {
                    b.Value(3, 4, max);
                }
                b.Pair(8, 3000, kind == "ListBox" ? 1500 : 600);
                if (Is("password"))
                {
                    b.Value(9, 2, '*');
                }
                if (Of("bound") is { } bound)
                {
                    b.Value(11, 2, int.Parse(bound));
                }
                if (Of("columns") is { } columns)
                {
                    b.Value(13, 2, int.Parse(columns));
                }
                if (kind is "ListBox" or "ComboBox")
                {
                    b.Value(16, 1, kind == "ComboBox" ? 1 : 0);
                }
                if (Is("several") || Is("extended") || Is("three"))
                {
                    b.Value(21, 1, Is("extended") ? 2 : 1);
                }
                b.Text(22, kind is "CheckBox" or "OptionButton" or "ToggleButton" && value.Length == 0 ? "0" : value);
                if (kind is "CheckBox" or "OptionButton" or "ToggleButton")
                {
                    b.Text(23, caption ?? name);
                }
                if (Of("letter") is { } pressed)
                {
                    b.Value(29, 2, pressed[0]);
                }
                if (Of("group") is { } group)
                {
                    b.Text(32, group);
                }
                bytes = [.. b.Bytes(), .. Letters()];
                break;
        }
        _sites.Add(new Site(name, type, ++_last, 200, y, bytes, (Is("nostop") ? 0x32u : 0x33) & (Is("hidden") ? ~2u : ~0u) | (Is("default") ? 4u : 0) | (Is("cancel") ? 8u : 0), Of("source") ?? "", Of("rows") ?? ""));
        return this;
    }

    /// <summary>A picture that fills its place.</summary>
    public FormSample Image(string name, int x, int y, byte[] picture) => Add(name, 12, x, y, [.. new Block().Value(7, 1, 1).Value(10, 2, 0xFFFF).Pair(9, 1200, 1200).Bytes(), .. InFile(picture)]);

    public FormSample Label(string name, int x, int y, string caption) => Add(name, 21, x, y, [.. new Block().Text(3, caption).Pair(5, 3000, 600).Bytes(), .. Letters()]);

    /// <summary>Another window stands on it, as a frame.</summary>
    public FormSample Frame(string name, int x, int y, FormSample inside)
    {
        Add(name, 14, x, y, []);
        Classes[$"i{_last:00}"] = new Guid("6E182020-F460-11CE-9BCD-00AA00608E01");
        foreach (var (folder, of) in inside.Classes)
        {
            Classes[$"i{_last:00}/{folder}"] = of;
        }
        foreach (var (path, bytes) in inside.Streams(""))
        {
            if (!path.StartsWith('\u0003'))
            {
                _inside.Add(($"i{_last:00}/{path}", bytes));
            }
        }
        return this;
    }

    /// <summary>Whose the frames are, by the names of their folders.</summary>
    public Dictionary<string, Guid> Classes { get; } = [];

    /// <param name="name">What the window is called in the macros.</param>
    public List<(string Path, byte[] Bytes)> Streams(string name = "Ablak")
    {
        var form = new Block(4).Value(3, 4, _last + 1);
        if (Picture is not null)
        {
            form.Value(21, 2, 0xFFFF);
        }
        form.Value(27, 4, 32000).Pair(10, Width, Height);
        // How deep and what, one after the other; then what is said of each.
        var kinds = new List<byte>();
        var said = new List<byte>();
        foreach (var s in _sites)
        {
            kinds.AddRange([0, 1]);
            var site = new Block(0).Text(0, s.Name).Value(2, 4, s.Id).Value(4, 4, s.Flags);
            if (s.Bytes.Length > 0)
            {
                site.Value(5, 4, s.Bytes.Length);
            }
            site.Value(6, 2, s.Id - 1).Value(7, 2, s.Type).Pair(8, s.X, s.Y);
            if (s.Source.Length > 0)
            {
                site.Text(13, s.Source);
            }
            if (s.Rows.Length > 0)
            {
                site.Text(14, s.Rows);
            }
            said.AddRange(site.Bytes());
        }
        while (kinds.Count % 4 != 0)
        {
            kinds.Add(0);
        }
        var f = (byte[])[.. form.Bytes(), .. Picture is null ? [] : InFile(Picture), 0, 0, .. BitConverter.GetBytes(_sites.Count), .. BitConverter.GetBytes(kinds.Count + said.Count), .. kinds, .. said];
        var words = $"VERSION 5.00\r\nBegin {{C62A69F0-16DC-11CE-9E98-00AA00574A4F}} {name} \r\n   Caption         =   \"{Caption}\"\r\n   ClientHeight    =   {Height * 1440 / 2540}\r\n   ClientLeft      =   120\r\n   ClientTop       =   465\r\n   ClientWidth     =   {Width * 1440 / 2540}\r\n   StartUpPosition =   1  'CenterOwner\r\n   TypeInfoVer     =   1\r\nEnd\r\n";
        byte[] about = [1, 0, 0xFE, 0xFF, 3, 0x0A, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF, .. (name.Length == 0 ? new Guid("6E182020-F460-11CE-9BCD-00AA00608E01") : default).ToByteArray(), .. Text("Microsoft Forms 2.0 " + (name.Length == 0 ? "Frame" : "Form")), .. Text("Embedded Object"), .. Text(name.Length == 0 ? "Forms.Frame.1" : ""), 0xF4, 0x39, 0xB2, 0x71, .. new byte[12]];
        return [("f", f), ("o", [.. _sites.SelectMany(s => s.Bytes)]), ("\u0003VBFrame", Encoding.Latin1.GetBytes(words)), ("\u0001CompObj", about), .. _inside];

        static byte[] Text(string s) => s.Length == 0 ? [0, 0, 0, 0] : [.. BitConverter.GetBytes(s.Length + 1), .. Encoding.ASCII.GetBytes(s), 0];
    }

    /// <summary>One thing after the other, to find out which of them Excel does not take.</summary>
    public static IEnumerable<(string Name, FormSample Form)> Kinds()
    {
        var red = Bitmap(24, 16, 200, 30, 30);
        yield return ("label", new FormSample().Label("szoveg", 200, 400, "Szöveg"));
        yield return ("window", new FormSample { Picture = red }.Label("szoveg", 200, 400, "Szöveg"));
        yield return ("image", new FormSample().Add("kep", 12, 200, 200, [.. new Block().Value(10, 2, 0xFFFF).Pair(9, 2000, 2000).Bytes(), .. InFile(red)]));
        yield return ("button", new FormSample().Add("gomb", 17, 200, 2500, [.. new Block().Text(3, "Mentés").Value(4, 4, 0x00020000).Value(7, 2, 0xFFFF).Pair(5, 3000, 1000).Bytes(), .. InFile(red), .. Letters(align: 3)]));
        yield return ("frame", new FormSample().Frame("keret", 4000, 2500, new FormSample { First = 20, Width = 3000, Height = 2000 }.Label("bent", 100, 100, "bent")));
        yield return ("pictures", WithPictures());
    }

    /// <summary>Every kind of picture there can be on one window.</summary>
    public static FormSample WithPictures()
    {
        var (red, blue) = (Bitmap(24, 16, 200, 30, 30), Bitmap(10, 30, 20, 60, 220));
        return new FormSample { Picture = Bitmap(8, 8, 250, 240, 200) }
            .Add("kep0", 12, 200, 200, [.. new Block().Value(10, 2, 0xFFFF).Pair(9, 2000, 2000).Bytes(), .. InFile(red)])
            .Add("kep1", 12, 2500, 200, [.. new Block().Value(7, 1, 1).Value(10, 2, 0xFFFF).Pair(9, 2000, 2000).Bytes(), .. InFile(red)])
            .Add("kep3", 12, 4800, 200, [.. new Block().Value(7, 1, 3).Value(10, 2, 0xFFFF).Value(11, 1, 0).Pair(9, 2000, 2000).Bytes(), .. InFile(blue)])
            .Add("gomb", 17, 200, 2500, [.. new Block().Text(3, "Mentés").Value(4, 4, 0x00020000).Value(7, 2, 0xFFFF).Pair(5, 3000, 1000).Bytes(), .. InFile(blue), .. Letters(align: 3)])
            .Label("szoveg", 200, 4000, "Kép nélkül – őű")
            .Frame("keret", 4000, 2500, new FormSample { First = 20, Picture = blue, Width = 3000, Height = 2000 }.Label("bent", 100, 100, "bent"));
    }
}
