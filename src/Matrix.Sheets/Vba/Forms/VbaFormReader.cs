// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Matrix.Sheets.Vba.Forms;

/// <summary>
/// Reads the look of a window out of a project of macros (Microsoft's MS-OFORMS). Nothing of it is run or made; other programs' controls are
/// only named. Every number is taken for a lie until it is checked: what does not fit is left out, and the window is not whole then.
/// </summary>
internal sealed partial class VbaFormReader(Func<string, byte[]?> stream)
{
    /// <summary>On one window; nobody could use so many.</summary>
    public const int MostControls = 5_000;

    /// <summary>Frames in frames, or pages.</summary>
    public const int MostDeep = 16;

    private const int MostText = 100_000;

    private bool _isWhole = true;
    private int _count;

    /// <summary>Never throws; null when there is nothing to be seen.</summary>
    /// <param name="name">What the window is called in the macros.</param>
    /// <param name="stream">Gives the bytes of a stream in the storage of the window: "f", "i05/o".</param>
    /// <param name="letters">How the project writes its letters.</param>
    public static VbaForm? Read(string name, Func<string, byte[]?> stream, Encoding letters)
    {
        if (stream("f") is not { Length: > 0 })
        {
            return null;
        }
        using var mark = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        byte[]? Marked(string path)
        {
            var bytes = stream(path);
            mark.AppendData(Encoding.UTF8.GetBytes(path + ":" + (bytes?.Length ?? -1) + ";"));
            mark.AppendData(bytes ?? []);
            return bytes;
        }
        var reader = new VbaFormReader(Marked);
        var window = new VbaControl { Kind = VbaControlKind.Form, Name = name };
        reader.Holder(window, "", 0);
        // The window itself is written down in words, as it was in Visual Basic; the sizes there are twentieths of a point.
        var frame = Marked("\u0003VBFrame") is { } words ? Settings(letters.GetString(words, 0, Math.Min(words.Length, 20_000))) : [];
        if (frame.GetValueOrDefault("Caption") is { } caption)
        {
            window.Caption = caption;
        }
        double? Size(string key) => frame.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var twips) && twips is >= 0 and < 200_000 ? twips / 20 : null;
        if (window.Width <= 0 || window.Height <= 0)
        {
            (window.Width, window.Height) = (Size("ClientWidth") ?? 240, Size("ClientHeight") ?? 180);
        }
        window.Tag = frame.GetValueOrDefault("Tag") ?? "";
        return new VbaForm
        {
            // Something without a name could not be spoken of.
            Window = window, IsWhole = reader._isWhole && window.All.Skip(1).All(c => c.Kind == VbaControlKind.Page || c.Name.Length > 0), StartPosition = int.TryParse(frame.GetValueOrDefault("StartUpPosition"), out var at) ? at : 0,
            IsModal = frame.GetValueOrDefault("ShowModal") is null or not "0", IsRightToLeft = frame.GetValueOrDefault("RightToLeft") is "-1",
            Mark = Convert.ToHexString(mark.GetHashAndReset()),
        };
    }

    [GeneratedRegex("""^\s*(?<name>\w+)\s*=\s*(?:"(?<text>(?:[^"]|"")*)"|(?<number>-?[\d.]+))""", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex Setting();

    private static Dictionary<string, string> Settings(string words)
    {
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in words.Split('\n').Take(200))
        {
            if (Setting().Match(line) is { Success: true } m)
            {
                all.TryAdd(m.Groups["name"].Value, m.Groups["text"].Success ? m.Groups["text"].Value.Replace("\"\"", "\"", StringComparison.Ordinal) : m.Groups["number"].Value);
            }
        }
        return all;
    }

    // ---- The pieces everything is made of ----

    /// <summary>A block: which of its values are there, then these, each at a place its size divides, then what is longer.</summary>
    private sealed class Block
    {
        private readonly byte[] _bytes;
        private readonly int _start;
        private readonly ulong _mask;
        private int _at;

        /// <param name="bytes">The stream.</param>
        /// <param name="at">Where it begins.</param>
        /// <param name="version">The higher part of its version: 4 for what has others on it, 2 for everything else.</param>
        /// <param name="longMask">There are more than 32 values.</param>
        public Block(byte[] bytes, int at, int version, bool longMask = false)
        {
            (_bytes, _start, _at) = (bytes, at, at);
            End = at;
            if (at < 0 || at > bytes.Length - (longMask ? 12 : 8) || bytes[at] != 0 || bytes[at + 1] != version)
            {
                return;
            }
            var length = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + 2));
            _mask = longMask ? BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(at + 4)) : BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 4));
            _at = at + (longMask ? 12 : 8);
            End = Math.Min(at + 4 + length, bytes.Length);
            IsWhole = End >= _at && at + 4 + length <= bytes.Length;
        }

        /// <summary>What comes behind it begins here.</summary>
        public int End { get; }

        public bool IsWhole { get; private set; }

        /// <summary>It begins here at all.</summary>
        public bool IsThere => End > _start;

        public bool Has(int bit) => IsWhole && (_mask >> bit & 1) != 0;

        private uint Number(int size)
        {
            _at += (size - (_at - _start) % size) % size;
            if (_at + size > End)
            {
                IsWhole = false;
                return 0;
            }
            var value = size switch { 1 => _bytes[_at], 2 => BinaryPrimitives.ReadUInt16LittleEndian(_bytes.AsSpan(_at)), _ => BinaryPrimitives.ReadUInt32LittleEndian(_bytes.AsSpan(_at)) };
            _at += size;
            return value;
        }

        /// <summary>One, two or four bytes, when this value is there.</summary>
        public uint? Value(int bit, int size) => Has(bit) ? Number(size) is var n && IsWhole ? n : null : null;

        /// <summary>The longer values begin: at a whole number of four bytes.</summary>
        public void Longer() => _at += (4 - (_at - _start) % 4) % 4;

        /// <summary>How long a text is stands among the values; the highest bit says that each letter has only one byte.</summary>
        public string? Text(uint? length)
        {
            if (length is not { } n || !IsWhole)
            {
                return null;
            }
            var count = n & 0x7FFFFFFF;
            if (count > End - _at)
            {
                IsWhole = false;
                return null;
            }
            var bytes = _bytes.AsSpan(_at, (int)count);
            _at += (int)count;
            Longer();
            var text = (n & 0x80000000) != 0 ? Encoding.Latin1.GetString(bytes) : Encoding.Unicode.GetString(bytes[..(bytes.Length & ~1)]);
            return Clean(text);
        }

        /// <summary>Several texts, each with its length before it, in so many bytes.</summary>
        public List<string> Texts(uint? length)
        {
            var all = new List<string>();
            if (length is not { } n || !IsWhole)
            {
                return all;
            }
            var end = n <= End - _at ? _at + (int)n : -1;
            while (IsWhole && end >= 0 && _at + 4 <= end && all.Count < 1_000)
            {
                // Here it is the number of letters, not of bytes.
                var letters = Number(4);
                all.Add(Text((letters & 0x80000000) != 0 ? letters : Math.Min(letters, 0x3FFFFFFF) * 2) ?? "");
            }
            IsWhole &= end >= 0;
            _at = Math.Max(_at, end);
            return all;
        }

        /// <summary>Two sizes, or two places.</summary>
        public (double X, double Y) Pair() => (Points((int)Number(4)), Points((int)Number(4)));
    }

    /// <summary>Hundredths of a millimetre into points. As in Excel, a quarter of a point is the smallest step.</summary>
    private static double Points(int himetric) => Math.Round(Math.Clamp(himetric, -2_000_000, 2_000_000) * 72 / 2540.0 * 4, MidpointRounding.AwayFromZero) / 4;

    private static string Clean(string text) => Macros.Macro.Clean(text.Length > MostText ? text[..MostText] : text).TrimEnd('\0');

    private static string Letter(uint? code) => code is > 32 and <= 0xFFFF and var c && !char.IsSurrogate((char)c) ? ((char)c).ToString() : "";

    private static int Small(uint? value, int otherwise) => value is { } v ? (int)Math.Min(v, 1_000_000) : otherwise;

    /// <summary>A picture behind a block: who made it, a sign, its length, its bytes.</summary>
    private byte[]? Picture(byte[] bytes, ref int at)
    {
        if (at > bytes.Length - 24 || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 16)) != 0x0000746C)
        {
            _isWhole = false;
            return null;
        }
        var length = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 20));
        at += 24;
        if (length > bytes.Length - at)
        {
            _isWhole = false;
            at = bytes.Length;
            return null;
        }
        var picture = bytes.AsSpan(at, (int)length).ToArray();
        at += (int)length;
        return picture.Length > 0 ? picture : null;
    }

    /// <summary>The letters behind a block, and where the text stands.</summary>
    private void Letters(VbaControl c, byte[] bytes, ref int at)
    {
        var b = new Block(bytes, at, 2);
        if (!b.IsThere)
        {
            _isWhole = false;
            return;
        }
        var name = b.Value(0, 4);
        var effects = b.Value(1, 4) ?? 0;
        var height = b.Value(2, 4);
        b.Value(4, 1);
        b.Value(5, 1);
        var align = b.Value(6, 1);
        var weight = b.Value(7, 2);
        b.Longer();
        var called = b.Text(name);
        c.Font = new VbaFont(called is { Length: > 0 and < 100 } ? called : VbaFont.Usual.Name, height is >= 20 and <= 40_000 and var h ? h / 20.0 : VbaFont.Usual.Size, (effects & 1) != 0 || weight >= 600, (effects & 2) != 0, (effects & 4) != 0, (effects & 8) != 0);
        c.TextAlign = align switch { 2 => 3, 3 => 2, _ => 1 };
        _isWhole &= b.IsWhole;
        at = b.End;
    }

    // ---- What has others on it ----

    /// <summary>The window, a frame, a page, or the pages together: what it is like itself, and then what stands on it.</summary>
    private void Holder(VbaControl c, string folder, int depth)
    {
        if (stream(folder + "f") is not { } f)
        {
            _isWhole = false;
            return;
        }
        var b = new Block(f, 0, 4);
        c.BackColor = b.Value(1, 4) ?? VbaControl.ButtonFace;
        c.ForeColor = b.Value(2, 4) ?? VbaControl.ButtonText;
        b.Value(3, 4);
        var flags = b.Value(6, 4) ?? 4;
        c.HasBorder = b.Value(7, 1) == 1;
        b.Value(8, 1);
        var bars = b.Value(9, 1) ?? 0;
        b.Value(13, 4);
        b.Value(15, 2);
        b.Value(16, 1);
        c.SpecialEffect = Small(b.Value(17, 1), 0);
        c.BorderColor = b.Value(18, 4) ?? VbaControl.ButtonText;
        var caption = b.Value(19, 4);
        b.Value(20, 2);
        b.Value(21, 2);
        c.Zoom = Math.Clamp(Small(b.Value(22, 4), 100), 10, 400);
        c.PictureAlignment = Small(b.Value(23, 1), 2);
        c.TilesPicture = b.Has(24);
        c.PictureSizeMode = Small(b.Value(25, 1), 0);
        b.Value(26, 4);
        b.Value(27, 4);
        b.Longer();
        if (b.Has(10))
        {
            (c.Width, c.Height) = b.Pair();
        }
        // What is not said there is 4 by 3 centimetres.
        (c.ScrollWidth, c.ScrollHeight) = b.Has(11) ? b.Pair() : (Points(4000), Points(3000));
        if (b.Has(12))
        {
            (c.ScrollLeft, c.ScrollTop) = b.Pair();
        }
        if (b.Text(caption) is { } said)
        {
            c.Caption = said;
        }
        c.ScrollBars = (int)(bars & 3);
        c.IsEnabled &= (flags & 4) != 0;
        _isWhole &= b.IsWhole;
        var at = b.End;
        if (b.Has(15))
        {
            Picture(f, ref at);
        }
        if (b.Has(20))
        {
            Font(c, f, ref at);
        }
        if (b.Has(21))
        {
            c.Picture = Picture(f, ref at);
        }
        Sites(c, folder, f, at, (flags & 0x8000) != 0, depth);
    }

    /// <summary>The letters of what has others on it: they are kept in another way.</summary>
    private void Font(VbaControl c, byte[] f, ref int at)
    {
        if (at > f.Length - 16)
        {
            _isWhole = false;
            return;
        }
        var isWords = f[at] == 0x20 && f[at + 1] == 0x09;
        at += 16;
        if (isWords)
        {
            Letters(c, f, ref at);
            return;
        }
        // Version, letters of which language, how they look, how thick, how high in ten thousandths of a point, and the name.
        if (at > f.Length - 11 || at + 11 + f[at + 10] > f.Length)
        {
            _isWhole = false;
            at = f.Length;
            return;
        }
        var (flags, weight, height, length) = (f[at + 3], BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(at + 4)), BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(at + 6)), f[at + 10]);
        var name = Clean(Encoding.Latin1.GetString(f, at + 11, length));
        c.Font = new VbaFont(name.Length > 0 ? name : VbaFont.Usual.Name, height is >= 10_000 and <= 20_000_000 ? height / 10_000.0 : VbaFont.Usual.Size, weight >= 600, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0);
        at += 11 + length;
    }

    /// <summary>Where something stands, and what is said about it besides its own kind.</summary>
    private sealed record Site(VbaControl Control, int Id, int Length, int Type);

    private void Sites(VbaControl on, string folder, byte[] f, int at, bool withoutClasses, int depth)
    {
        ushort Short(int i) => BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(i));
        uint Int(int i) => BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(i));
        if (!withoutClasses)
        {
            // Controls of other programs: only how many there are matters.
            if (at > f.Length - 2)
            {
                _isWhole = false;
                return;
            }
            var classes = Short(at);
            at += 2;
            for (; classes > 0 && at <= f.Length - 4; classes--)
            {
                at += 4 + Short(at + 2);
            }
        }
        if (at > f.Length - 8)
        {
            _isWhole = false;
            return;
        }
        var (count, end) = (Int(at), (int)Math.Min(at + 8L + Int(at + 4), f.Length));
        at += 8;
        if (count > MostControls)
        {
            (count, _isWhole) = (MostControls, false);
        }
        // First how deep each of them is and what it is, often several at once; all of them are on this one here.
        var start = at;
        for (uint known = 0; known < count && at <= end - 2;)
        {
            var many = (f[at + 1] & 0x80) != 0;
            known += many ? (uint)Math.Max(1, f[at + 1] & 0x7F) : 1;
            at += many ? 3 : 2;
        }
        at += (4 - (at - start) % 4) % 4;
        var sites = new List<Site>();
        for (; count > 0; count--)
        {
            if (at > end - 8 || ++_count > MostControls)
            {
                _isWhole = false;
                break;
            }
            if (Read(f, ref at, end) is { } site)
            {
                sites.Add(site);
            }
        }
        // What each of them is like: one after the other in one stream; only what has others on it has a storage of its own.
        var o = sites.Exists(s => s.Length > 0) ? stream(folder + "o") ?? [] : [];
        var from = 0;
        foreach (var s in sites)
        {
            if (s.Control.Kind is VbaControlKind.Frame or VbaControlKind.MultiPage or VbaControlKind.Page)
            {
                if (depth >= MostDeep)
                {
                    _isWhole = false;
                    continue;
                }
                var inside = folder + "i" + s.Id.ToString("00", CultureInfo.InvariantCulture) + "/";
                Holder(s.Control, inside, depth + 1);
                if (s.Control.Kind == VbaControlKind.MultiPage)
                {
                    Pages(s.Control, stream(inside + "x"));
                }
                continue;
            }
            if (s.Length > o.Length - from)
            {
                _isWhole = false;
                break;
            }
            Itself(s.Control, o.AsSpan(from, s.Length).ToArray());
            from += s.Length;
        }
        _ids[on] = [.. sites.Select(s => s.Id)];
        on.Children = [.. sites.Select(s => s.Control)];
    }

    private readonly Dictionary<VbaControl, int[]> _ids = [];

    private Site? Read(byte[] f, ref int at, int end)
    {
        // Its version is 0, so it is a block like the others but for the first bytes.
        var start = at;
        var length = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(at + 2));
        if (f[at] != 0 || f[at + 1] != 0 || at + 4 + length > end)
        {
            _isWhole = false;
            at = end;
            return null;
        }
        at += 4 + length;
        var b = new Block(f, start, 0);
        var (name, tag, id) = (b.Value(0, 4), b.Value(1, 4), b.Value(2, 4) ?? 0);
        b.Value(3, 4);
        var flags = b.Value(4, 4) ?? 0x33;
        var size = b.Value(5, 4) ?? 0;
        var (index, type) = (b.Value(6, 2), b.Value(7, 2));
        b.Value(9, 2);
        var (tip, licence, source, rows) = (b.Value(11, 4), b.Value(12, 4), b.Value(13, 4), b.Value(14, 4));
        b.Longer();
        var called = b.Text(name) ?? "";
        var tagged = b.Text(tag) ?? "";
        var (left, top) = b.Has(8) ? b.Pair() : default;
        var kind = type switch
        {
            7 => VbaControlKind.Page, 12 => VbaControlKind.Image, 14 => VbaControlKind.Frame, 16 => VbaControlKind.SpinButton, 17 => VbaControlKind.CommandButton, 18 => VbaControlKind.TabStrip, 21 => VbaControlKind.Label,
            23 => VbaControlKind.TextBox, 24 => VbaControlKind.ListBox, 25 => VbaControlKind.ComboBox, 26 => VbaControlKind.CheckBox, 27 => VbaControlKind.OptionButton, 28 => VbaControlKind.ToggleButton, 47 => VbaControlKind.ScrollBar, 57 => VbaControlKind.MultiPage,
            _ => VbaControlKind.Other,
        };
        var c = new VbaControl { Kind = kind, Name = called, Tag = tagged, Left = left, Top = top, Tip = b.Text(tip) ?? "" };
        b.Text(licence);
        (c.ControlSource, c.RowSource) = (b.Text(source) ?? "", b.Text(rows) ?? "");
        (c.TabIndex, c.IsTabStop, c.IsVisible, c.IsDefault, c.IsCancel) = (index is { } i and < 0xFFFF ? (int)i : -1, (flags & 1) != 0 && kind is not (VbaControlKind.Label or VbaControlKind.Image), (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0);
        _isWhole &= b.IsWhole;
        return new Site(c, (int)Math.Min(id, int.MaxValue), (int)Math.Min(size, int.MaxValue), (int)(type ?? 0));
    }

    /// <summary>The pages in the order of their tabs; the first of what stands there is the row of tabs itself.</summary>
    private void Pages(VbaControl c, byte[]? x)
    {
        var ids = _ids.GetValueOrDefault(c, []);
        var strip = c.Children.FirstOrDefault(p => p.Kind == VbaControlKind.TabStrip);
        var pages = c.Children.Zip(ids).Where(p => p.First.Kind == VbaControlKind.Page).ToList();
        if (x is not null && pages.Count > 0 && x.Length >= pages.Count * 4)
        {
            // The last thing there are their numbers, in this order. Before them it says how many there are, and whether they can be used at all.
            c.IsEnabled = !new Block(x, x.Length - pages.Count * 4 - 16, 2).Has(3);
            var order = Enumerable.Range(0, pages.Count).Select(i => (int)BinaryPrimitives.ReadUInt32LittleEndian(x.AsSpan(x.Length - (pages.Count - i) * 4))).ToList();
            if (order.TrueForAll(id => pages.Exists(p => p.Second == id)) && order.Distinct().Count() == order.Count)
            {
                pages = [.. pages.OrderBy(p => order.IndexOf(p.Second))];
            }
            else
            {
                _isWhole = false;
            }
        }
        if (strip is not null)
        {
            (c.SelectedTab, c.TabOrientation, c.TabStyle, c.HasRowsOfTabs, c.TabWidth, c.TabHeight, c.Font, c.Width, c.Height, c.BackColor, c.ForeColor) =
                (strip.SelectedTab, strip.TabOrientation, strip.TabStyle, strip.HasRowsOfTabs, strip.TabWidth, strip.TabHeight, strip.Font, c.Width > 0 ? c.Width : strip.Width, c.Height > 0 ? c.Height : strip.Height, strip.BackColor, strip.ForeColor);
            c.IsEnabled &= strip.IsEnabled;
            for (var i = 0; i < pages.Count; i++)
            {
                pages[i].First.Caption = i < strip.Tabs.Count ? strip.Tabs[i].Caption : pages[i].First.Name;
                pages[i].First.Accelerator = i < strip.Tabs.Count ? strip.Tabs[i].Accelerator : "";
                // The page itself is only marked as seen when it is in front.
                pages[i].First.IsVisible = strip.Tabs.ElementAtOrDefault(i)?.IsVisible ?? true;
                pages[i].First.IsEnabled = strip.Tabs.ElementAtOrDefault(i)?.IsEnabled ?? true;
            }
        }
        c.Children = [.. pages.Select(p => p.First)];
        c.Tabs = [.. pages.Select((p, i) => new VbaTab(p.First.Name, p.First.Caption, strip?.Tabs.ElementAtOrDefault(i)?.Tip ?? "", p.First.Accelerator) { IsVisible = p.First.IsVisible, IsEnabled = p.First.IsEnabled })];
        c.Value = c.SelectedTab.ToString(CultureInfo.InvariantCulture);
    }

    // ---- What stands on it ----

    /// <summary>What a control is like, from its own bytes.</summary>
    private void Itself(VbaControl c, byte[] o)
    {
        switch (c.Kind)
        {
            case VbaControlKind.Label:
                Label(c, o);
                break;
            case VbaControlKind.CommandButton:
                Command(c, o);
                break;
            case VbaControlKind.Image:
                Image(c, o);
                break;
            case VbaControlKind.ScrollBar:
            case VbaControlKind.SpinButton:
                Bar(c, o);
                break;
            case VbaControlKind.TabStrip:
                Strip(c, o);
                break;
            case VbaControlKind.Other:
                break;
            default:
                Morph(c, o);
                break;
        }
    }

    /// <summary>Yes or no, many of them in one number; which bit is which is the same for all of them.</summary>
    private static void Flags(VbaControl c, uint flags)
    {
        bool Is(int bit) => (flags >> bit & 1) != 0;
        c.IsEnabled = Is(1);
        c.IsLocked = Is(2);
        c.IsTransparent = !Is(3);
        c.HasColumnHeads = Is(10);
        c.NeedsMatch = Is(12);
        c.TextComesFirst = Is(13);
        c.OnlyChooses = c.Kind == VbaControlKind.ComboBox && !Is(14);
        c.TakesEnter = Is(20);
        c.TakesTab = Is(22);
        c.WrapsWords = Is(23);
        c.SizesItself = Is(28);
        c.MovesOnWhenFull = Is(30);
        c.HasLines = Is(31);
    }

    private void Label(VbaControl c, byte[] o)
    {
        var b = new Block(o, 0, 2);
        c.ForeColor = b.Value(0, 4) ?? VbaControl.ButtonText;
        c.BackColor = b.Value(1, 4) ?? VbaControl.ButtonFace;
        Flags(c, b.Value(2, 4) ?? 0x0080001B);
        var caption = b.Value(3, 4);
        c.PicturePosition = Position(b.Value(4, 4));
        b.Value(6, 1);
        c.BorderColor = b.Value(7, 4) ?? VbaControl.FrameColor;
        c.HasBorder = b.Value(8, 2) == 1;
        c.SpecialEffect = Small(b.Value(9, 2), 0);
        b.Value(10, 2);
        c.Accelerator = Letter(b.Value(11, 2));
        b.Value(12, 2);
        Rest(c, b, caption, hasSize: 5, o, picture: 10, icon: 12);
    }

    private void Command(VbaControl c, byte[] o)
    {
        var b = new Block(o, 0, 2);
        c.ForeColor = b.Value(0, 4) ?? VbaControl.ButtonText;
        c.BackColor = b.Value(1, 4) ?? VbaControl.ButtonFace;
        Flags(c, b.Value(2, 4) ?? 0x0000001B);
        var caption = b.Value(3, 4);
        c.PicturePosition = Position(b.Value(4, 4));
        b.Value(6, 1);
        b.Value(7, 2);
        c.Accelerator = Letter(b.Value(8, 2));
        c.TakesFocus = !b.Has(9);
        b.Value(10, 2);
        Rest(c, b, caption, hasSize: 5, o, picture: 7, icon: 10);
    }

    /// <summary>What comes behind the values of a label or a button: its words, its size, its pictures, its letters.</summary>
    private void Rest(VbaControl c, Block b, uint? caption, int hasSize, byte[] o, int picture, int icon)
    {
        b.Longer();
        c.Caption = b.Text(caption) ?? "";
        if (b.Has(hasSize))
        {
            (c.Width, c.Height) = b.Pair();
        }
        _isWhole &= b.IsWhole;
        var at = b.End;
        if (b.Has(picture))
        {
            c.Picture = Picture(o, ref at);
        }
        if (b.Has(icon))
        {
            Picture(o, ref at);
        }
        Letters(c, o, ref at);
    }

    /// <summary>Where the picture stands: the file has the two sides of it in two halves, the macros have one number for each way.</summary>
    private static int Position(uint? value) => value switch
    {
        null => 7,
        0x00020000 => 0, 0x00050003 => 1, 0x00080006 => 2, 0x00000002 => 3, 0x00030005 => 4, 0x00060008 => 5, 0x00060000 => 6, 0x00070001 => 7, 0x00080002 => 8, 0x00000006 => 9, 0x00010007 => 10, 0x00020008 => 11, 0x00040004 => 12,
        _ => 7,
    };

    private void Image(VbaControl c, byte[] o)
    {
        var b = new Block(o, 0, 2);
        c.BorderColor = b.Value(3, 4) ?? VbaControl.FrameColor;
        c.BackColor = b.Value(4, 4) ?? VbaControl.ButtonFace;
        c.HasBorder = (b.Value(5, 1) ?? 1) == 1;
        b.Value(6, 1);
        c.PictureSizeMode = Small(b.Value(7, 1), 0);
        c.SpecialEffect = Small(b.Value(8, 1), 0);
        b.Value(10, 2);
        c.PictureAlignment = Small(b.Value(11, 1), 2);
        c.TilesPicture = b.Has(12);
        Flags(c, b.Value(13, 4) ?? 0x0000001B);
        c.SizesItself = b.Has(2);
        b.Value(14, 2);
        b.Longer();
        if (b.Has(9))
        {
            (c.Width, c.Height) = b.Pair();
        }
        _isWhole &= b.IsWhole;
        var at = b.End;
        if (b.Has(10))
        {
            c.Picture = Picture(o, ref at);
        }
    }

    private void Bar(VbaControl c, byte[] o)
    {
        var isSpin = c.Kind == VbaControlKind.SpinButton;
        var b = new Block(o, 0, 2);
        int Whole(int bit, int otherwise) => b.Value(bit, 4) is { } v ? (int)v : otherwise;
        c.ForeColor = b.Value(0, 4) ?? VbaControl.ButtonText;
        c.BackColor = b.Value(1, 4) ?? VbaControl.ButtonFace;
        Flags(c, b.Value(2, 4) ?? 0x0000001B);
        if (!isSpin)
        {
            b.Value(4, 1);
        }
        (c.Min, c.Max, c.Position) = (Whole(5, 0), Whole(6, isSpin ? 100 : 32767), Whole(7, 0));
        b.Value(isSpin ? 8 : 9, 4);
        b.Value(isSpin ? 9 : 10, 4);
        c.SmallChange = Whole(isSpin ? 10 : 11, 1);
        c.LargeChange = isSpin ? 1 : Whole(12, 1);
        c.Orientation = Whole(isSpin ? 11 : 13, -1);
        b.Longer();
        // Of the values between there and here nothing is needed; the size is the last thing in the block.
        if (b.Has(3))
        {
            var end = b.End;
            if (end >= 8 && b.IsWhole)
            {
                (c.Width, c.Height) = (Points(BinaryPrimitives.ReadInt32LittleEndian(o.AsSpan(end - 8))), Points(BinaryPrimitives.ReadInt32LittleEndian(o.AsSpan(end - 4))));
            }
        }
        c.Value = c.Position.ToString(CultureInfo.InvariantCulture);
        _isWhole &= b.IsWhole;
    }

    private void Strip(VbaControl c, byte[] o)
    {
        var b = new Block(o, 0, 2);
        c.SelectedTab = b.Value(0, 4) is { } index ? (int)Math.Clamp((int)index, -1, 10_000) : 0;
        c.BackColor = b.Value(1, 4) ?? VbaControl.ButtonFace;
        c.ForeColor = b.Value(2, 4) ?? VbaControl.ButtonText;
        var items = b.Value(5, 4);
        b.Value(6, 1);
        c.TabOrientation = Small(b.Value(8, 4), 0);
        c.TabStyle = Small(b.Value(9, 4), 0);
        c.HasRowsOfTabs = b.Has(10);
        c.TabWidth = Points(Small(b.Value(11, 4), 0));
        c.TabHeight = Points(Small(b.Value(12, 4), 0));
        var (tips, names) = (b.Value(15, 4), b.Value(17, 4));
        Flags(c, b.Value(18, 4) ?? 0x0000001B);
        b.Value(20, 4);
        var tags = b.Value(21, 4);
        var states = Small(b.Value(22, 4), 0);
        var letters = b.Value(23, 4);
        b.Value(24, 2);
        b.Longer();
        if (b.Has(4))
        {
            (c.Width, c.Height) = b.Pair();
        }
        var (said, tipped, called) = (b.Texts(items), b.Texts(tips), b.Texts(names));
        b.Texts(tags);
        var pressed = b.Texts(letters);
        // Each of them counts like something of its own: nobody could use thousands.
        if ((_count += said.Count) > MostControls)
        {
            (said, _isWhole) = ([], false);
        }
        c.Tabs = [.. said.Select((t, i) => new VbaTab(called.ElementAtOrDefault(i) ?? "", t, tipped.ElementAtOrDefault(i) ?? "", pressed.ElementAtOrDefault(i) ?? ""))];
        c.Value = c.SelectedTab.ToString(CultureInfo.InvariantCulture);
        _isWhole &= b.IsWhole;
        var at = b.End;
        if (b.Has(24))
        {
            Picture(o, ref at);
        }
        Letters(c, o, ref at);
        // Last of all, which of them can be seen and used.
        if (states > 0 && at <= o.Length - 4L * Math.Min(states, c.Tabs.Count))
        {
            c.Tabs = [.. c.Tabs.Select((t, i) => i < states ? BinaryPrimitives.ReadUInt32LittleEndian(o.AsSpan(at + i * 4)) is var how ? t with { IsVisible = (how & 1) != 0, IsEnabled = (how & 2) != 0 } : t : t)];
        }
    }

    /// <summary>Boxes for texts, lists and yes or no: they are all the same thing in the file, only shown differently.</summary>
    private void Morph(VbaControl c, byte[] o)
    {
        var isBox = c.Kind is VbaControlKind.TextBox or VbaControlKind.ListBox or VbaControlKind.ComboBox;
        var b = new Block(o, 0, 2, longMask: true);
        Flags(c, b.Value(0, 4) ?? 0x2C80081B);
        c.BackColor = b.Value(1, 4) ?? (isBox ? VbaControl.WindowColor : VbaControl.ButtonFace);
        c.ForeColor = b.Value(2, 4) ?? (isBox ? VbaControl.WindowText : VbaControl.ButtonText);
        c.MaxLength = Small(b.Value(3, 4), 0);
        c.HasBorder = b.Value(4, 1) == 1;
        c.ScrollBars = Small(b.Value(5, 1), 0) & 3;
        b.Value(6, 1);
        b.Value(7, 1);
        c.PasswordChar = Letter(b.Value(9, 2));
        c.ListWidth = Points(Small(b.Value(10, 4), 0));
        c.BoundColumn = Small(b.Value(11, 2), 1);
        c.TextColumn = b.Value(12, 2) is { } text ? (short)text : -1;
        c.ColumnCount = b.Value(13, 2) is { } columns ? (short)columns : 1;
        c.ListRows = Small(b.Value(14, 2), 8);
        var widths = b.Value(15, 2);
        c.MatchEntry = Small(b.Value(16, 1), 2);
        c.ShowsOptions = b.Value(17, 1) == 1;
        c.ShowDropButton = Small(b.Value(18, 1), 0);
        b.Value(20, 1);
        c.MultiSelect = Small(b.Value(21, 1), 0);
        var (value, caption) = (b.Value(22, 4), b.Value(23, 4));
        c.PicturePosition = Position(b.Value(24, 4));
        c.BorderColor = b.Value(25, 4) ?? VbaControl.FrameColor;
        c.SpecialEffect = Small(b.Value(26, 4), 2);
        b.Value(27, 2);
        b.Value(28, 2);
        c.Accelerator = Letter(b.Value(29, 2));
        var group = b.Value(32, 4);
        b.Longer();
        if (b.Has(8))
        {
            (c.Width, c.Height) = b.Pair();
        }
        c.Value = b.Text(value) ?? "";
        c.Caption = b.Text(caption) ?? "";
        c.GroupName = b.Text(group) ?? "";
        c.HasThreeStates = c.MultiSelect == 1 && !isBox;
        _isWhole &= b.IsWhole;
        var at = b.End;
        if (b.Has(27))
        {
            Picture(o, ref at);
        }
        if (b.Has(28))
        {
            c.Picture = Picture(o, ref at);
        }
        Letters(c, o, ref at);
        var all = new List<double>();
        for (var i = 0; i < Small(widths, 0) && at < o.Length && i < 1_000; i++)
        {
            var column = new Block(o, at, 2);
            all.Add(column.Value(0, 4) is { } w ? Points((int)w) : -1);
            at = Math.Max(at + 4, column.End);
        }
        // The last column is the first one here.
        all.Reverse();
        c.ColumnWidths = all;
    }
}
