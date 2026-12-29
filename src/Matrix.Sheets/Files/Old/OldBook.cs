// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using Matrix.Common.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files.Old;

/// <summary>A sheet as the list of the workbook knows it.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Start">Where its records begin.</param>
/// <param name="Kind">0 for cells; 1: macros from the time before VBA, 2: a chart, 6: a module.</param>
/// <param name="State">0 can be seen, 1 is hidden, 2 is hidden from the list of hidden ones, too.</param>
internal sealed record OldSheetEntry(string Name, int Start, int Kind, int State);

/// <param name="Name">What it is called; the names of Excel's own have their new spelling.</param>
/// <param name="Sheet">The number of the sheet it belongs to, from 0; -1 for the whole workbook.</param>
/// <param name="Flags">What else is said about it.</param>
/// <param name="Tokens">What it means.</param>
/// <param name="More">The values that belong to that.</param>
internal sealed record OldName(string Name, int Sheet, int Flags, byte[] Tokens, byte[] More)
{
    public bool IsHidden => (Flags & 1) != 0;

    /// <summary>A macro, or a function written as one.</summary>
    public bool IsMacro => (Flags & 0x0E) != 0;
}

/// <summary>Where references out of a sheet lead: into this workbook, another one, or to functions of an add-in.</summary>
internal sealed class OldSource
{
    public bool IsOwn { get; init; }

    public bool IsAddIn { get; init; }

    /// <summary>The path of the other workbook as it stands in the file; null when it is no workbook (DDE, an object).</summary>
    public string? Path { get; init; }

    public List<string> Sheets { get; } = [];

    /// <summary>Names of the other workbook, with the formula of each when it is one.</summary>
    public List<(string Name, int Sheet, byte[] Tokens)> Names { get; } = [];

    /// <summary>The cells of the other workbook as they were last seen: sheet, row, column, value.</summary>
    public List<(int Sheet, int Row, int Col, object Value)> Cells { get; } = [];

    /// <summary>Its number among the other workbooks, from 1.</summary>
    public int Number { get; set; }
}

/// <summary>What an old workbook says about itself as a whole, before its sheets.</summary>
internal sealed class OldBook : IOldNames
{
    private const int MostSheets = 5_000;

    private static readonly string[] OwnNames = ["_xlnm.Consolidate_Area", "_xlnm.Auto_Open", "_xlnm.Auto_Close", "_xlnm.Extract", "_xlnm.Database", "_xlnm.Criteria", "_xlnm.Print_Area", "_xlnm.Print_Titles", "_xlnm.Recorder", "_xlnm.Data_Form", "_xlnm.Auto_Activate", "_xlnm.Auto_Deactivate", "_xlnm.Sheet_Title", "_xlnm._FilterDatabase"];

    public List<OldFont> Fonts { get; } = [];

    public Dictionary<int, string> Formats { get; } = [];

    public List<OldLook> Looks { get; } = [];

    public List<OldStyle> Styles { get; } = [];

    /// <summary>The 56 colours of its own; null when they are the usual ones.</summary>
    public int[]? Colors { get; private set; }

    public List<OldText> Texts { get; } = [];

    public List<OldSheetEntry> Sheets { get; } = [];

    public List<OldName> Names { get; } = [];

    /// <summary>It asks to be opened for reading only.</summary>
    public bool IsReadOnlyAdvised { get; private set; }

    /// <summary>The mark of the password asked for before it is changed; 0 for none.</summary>
    public int WriteLock { get; private set; }

    private long _read;

    /// <summary>
    /// Sheets do not lie over each other. Where they do, a small file could have the same cells read thousands of times; one without its ends
    /// is still read, as far as that goes.
    /// </summary>
    public void HaveRead(long bytes, long all) => _read = _read + bytes <= 8 * all ? _read + bytes : throw new FileOpenException(OpenProblem.Damaged, "the sheets lie over each other");

    public List<OldSource> Sources { get; } = [];

    /// <summary>The references of formulas to sheets go through this list: a source, the first and the last sheet there.</summary>
    private readonly List<(int Source, int First, int Last)> _references = [];

    /// <summary>What the sheets of the old file are called in the new one; null for those that are left out.</summary>
    public string?[] NewNames { get; private set; } = [];

    /// <summary>The numbers of the sheets in the new file; -1 for those that are left out.</summary>
    public int[] NewNumbers { get; private set; } = [];

    public bool Date1904 { get; private set; }

    public bool AsShown { get; private set; }

    public string? CodeName { get; private set; }

    public int ActiveSheet { get; private set; }

    public int FirstTab { get; private set; }

    public int TabRatio { get; private set; } = 600;

    public bool HidesTabs { get; private set; }

    public bool LocksStructure { get; private set; }

    public bool LocksWindows { get; private set; }

    public int Password { get; private set; }

    /// <summary>The pictures of the workbook, as they lie in the records.</summary>
    public byte[] Pictures { get; private set; } = [];

    /// <summary>The same, one by one; null for one that cannot be read.</summary>
    public IReadOnlyList<OldPicture?> PictureList => field ??= OldPictures.Read(Pictures);

    /// <summary>Which of them have a file in the new workbook already.</summary>
    public Dictionary<int, string> PictureFiles { get; } = [];

    /// <summary>The theme, a package of its own; null when there is none.</summary>
    public byte[]? Theme { get; private set; }

    /// <summary>The colours of Excel 2007 and later beside the old ones still fit to the formats: no older program has changed them since.</summary>
    public bool HasNewColors { get; private set; }

    /// <summary>The end of the first part was there.</summary>
    public bool IsWhole { get; private set; }

    /// <summary>What does not go into the new file.</summary>
    public HashSet<string> Lost { get; } = [];

    /// <summary>How many formulas could not be taken along; their last results are there instead.</summary>
    public int LostFormulas { get; set; }

    private long _letters;

    /// <summary>All formulas together must not grow without end: a small file can make a very large text.</summary>
    public string? Room(string? formula)
    {
        const long Most = 400_000_000;
        _letters += formula?.Length ?? 0;
        return _letters <= Most ? formula : throw new FileOpenException(OpenProblem.TooLarge, "too many formulas");
    }

    /// <summary>The names tables have so far; no two may have the same.</summary>
    public HashSet<string> Tables { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The cells a name of Excel's own stands for on a sheet; null when there is none.</summary>
    public Area? OwnArea(string name, int sheet)
    {
        var t = Names.Find(n => n.Sheet == sheet && n.Name == name)?.Tokens;
        // A reference to one area on a sheet, and nothing else.
        return t is { Length: 11 } && t[0] is 0x3B or 0x5B or 0x7B && Grown(t[3] | (t[4] << 8), t[5] | (t[6] << 8), t[7], t[9]) is var a ? a : null;
    }

    /// <summary>An area of the old sheet; one that reaches from end to end does so in the new one, too.</summary>
    public static Area Grown(int row1, int row2, int col1, int col2)
    {
        (row1, row2, col1, col2) = (Math.Min(row1, row2), Math.Max(row1, row2), Math.Min(col1 & 0xFF, col2 & 0xFF), Math.Max(col1 & 0xFF, col2 & 0xFF));
        return new Area(row1, col1, row1 == 0 && row2 == OldFormula.Rows - 1 ? A1.MaxRows - 1 : row2, col1 == 0 && col2 == OldFormula.Cols - 1 ? A1.MaxCols - 1 : col2);
    }

    /// <summary>Reads everything up to the first sheet.</summary>
    public static OldBook Read(byte[] stream)
    {
        var book = new OldBook();
        var r = new RecordReader(stream);
        r.Next();
        var pictures = new MemoryStream();
        uint sum = 0, expected = 0;
        var counted = -1;
        while (r.Next())
        {
            if (r.Kind == 0x0A)
            {
                book.IsWhole = true;
                break;
            }
            if (r.Kind == 0xE0)
            {
                sum = OldLook.Sum(stream.AsSpan(r.Start + 4, r.Left), sum);
            }
            try
            {
                switch (r.Kind)
                {
                    case 0x87C:
                        r.Skip(14);
                        (counted, expected) = (r.Short(), r.Int());
                        break;
                    case 0xEB:
                        pictures.Write(r.Rest());
                        break;
                    default:
                        book.Take(r);
                        break;
                }
            }
            catch (ShortRecordException)
            {
                book.Lost.Add("damaged");
            }
        }
        book.HasNewColors = counted == book.Looks.Count && expected == sum;
        book.Pictures = pictures.ToArray();
        return book;
    }

    private void Take(RecordReader r)
    {
        switch (r.Kind)
        {
            case 0x31: Fonts.Add(OldFont.Read(r)); break;
            case 0x41E:
                var number = r.Short();
                Formats[number] = Matrix.Sheets.Formats.FormatRules.Healed(r.Text());
                break;
            case 0xE0: Looks.Add(OldLook.Read(r)); break;
            case 0x87D: OldLook.ReadMore(r, Looks); break;
            case 0x293: Styles.Add(OldStyle.Read(r)); break;
            case 0x892 when Styles.Count > 0: Styles[^1].ReadMore(r); break;
            case 0x92:
                Colors = new int[56];
                for (int i = 0, n = Math.Min((int)r.Short(), 56); i < n; i++)
                {
                    Colors[i] = (r.Byte() << 16) | (r.Byte() << 8) | r.Byte();
                    r.Byte();
                }
                break;
            case 0xFC: ReadTexts(r); break;
            case 0x85 when Sheets.Count == MostSheets:
                throw new FileOpenException(OpenProblem.TooLarge, "too many sheets");
            case 0x85:
                var start = r.Int();
                var state = r.Byte() & 3;
                var kind = r.Byte();
                Sheets.Add(new OldSheetEntry(r.Text(r.Byte()), (int)Math.Min(start, int.MaxValue), kind, state));
                break;
            case 0x1AE: Sources.Add(ReadSource(r)); break;
            case 0x23 when Sources.Count > 0: ReadExternalName(r, Sources[^1]); break;
            case 0x59:
                r.Short();
                _seenSheet = r.Left >= 2 ? r.Short() : 0;
                break;
            case 0x5A when Sources.Count > 0: ReadSeenCells(r, Sources[^1]); break;
            case 0x17:
                for (int i = 0, n = r.Short(); i < n; i++)
                {
                    _references.Add((r.Short(), (short)r.Short(), (short)r.Short()));
                }
                break;
            case 0x18: Names.Add(ReadName(r)); break;
            case 0x22: Date1904 = r.Short() == 1; break;
            case 0x0E: AsShown = r.Short() == 0; break;
            case 0x1BA: CodeName = r.Text(); break;
            case 0x3D:
                r.Skip(8);
                HidesTabs = (r.Short() & 0x20) == 0;
                (ActiveSheet, FirstTab) = (r.Short(), r.Short());
                r.Short();
                TabRatio = r.Short();
                break;
            case 0x12: LocksStructure = r.Short() != 0; break;
            case 0x19: LocksWindows = r.Short() != 0; break;
            case 0x13: Password = r.Short(); break;
            case 0x5B: (IsReadOnlyAdvised, WriteLock) = (r.Short() != 0, r.Short()); break; // FILESHARING
            case 0x896:
                r.Skip(12);
                Theme = r.Int() == 0 || r.Left > 100 ? r.Rest() : null;
                break;
            case 0x812 when Theme is { Length: < 20_000_000 }:
                // A large theme goes on in records of its own.
                r.Skip(12);
                Theme = [.. Theme, .. r.Rest()];
                break;
        }
    }

    private int _seenSheet;

    private void ReadTexts(RecordReader r)
    {
        r.Int();
        var count = r.Int();
        for (uint i = 0; i < count && r.Left >= 3; i++)
        {
            Texts.Add(r.Rich(r.Short()));
        }
        if (Texts.Count < count)
        {
            Lost.Add("damaged");
        }
    }

    // ---- Names and other workbooks ----

    private static OldName ReadName(RecordReader r)
    {
        int flags = r.Short();
        r.Byte();
        int length = r.Byte(), size = r.Short();
        r.Short();
        var sheet = r.Short() - 1;
        r.Int();
        var name = r.Text(length);
        var tokens = r.Bytes(Math.Min(size, r.Left));
        if ((flags & 0x20) != 0 && name.Length == 1)
        {
            name = name[0] < OwnNames.Length ? OwnNames[name[0]] : "_xlnm.Unknown";
        }
        return new OldName(name, sheet, flags, tokens, r.Rest());
    }

    private static OldSource ReadSource(RecordReader r)
    {
        int sheets = r.Short(), length = r.Short();
        if (length is 0x0401 or 0x3A01)
        {
            return new OldSource { IsOwn = length == 0x0401, IsAddIn = length == 0x3A01 };
        }
        var path = r.Text(length);
        var source = new OldSource { Path = PathOf(path) };
        for (var i = 0; i < sheets && r.Left >= 3; i++)
        {
            source.Sheets.Add(r.Text());
        }
        return source;
    }

    /// <summary>
    /// A path in an old file is written with signs for "another drive", "one folder deeper" and the like. Null when it leads to something
    /// other than a workbook: another program (DDE) or an object.
    /// </summary>
    internal static string? PathOf(string path)
    {
        if (path.Length == 0 || path[0] != '\x1')
        {
            return path is "" or " " or "\0" || path.Contains('\x3') ? null : path;
        }
        var sb = new StringBuilder();
        for (var i = 1; i < path.Length; i++)
        {
            switch (path[i])
            {
                case '\x1' when i + 1 < path.Length:
                    // A drive follows, or the "@" of a share.
                    sb.Append(path[++i] == '@' ? "\\\\" : path[i] + ":\\");
                    break;
                case '\x2': sb.Append('\\'); break;
                case '\x3': sb.Append('\\'); break;
                case '\x4': sb.Append("..\\"); break;
                case '\x5' when i + 1 < path.Length:
                    // A web address, written out, with its length in front.
                    i++;
                    break;
                case '\x6' or '\x7' or '\x8': break;
                default: sb.Append(path[i]); break;
            }
        }
        return sb.Length == 0 ? null : sb.ToString();
    }

    private static void ReadExternalName(RecordReader r, OldSource source)
    {
        var flags = r.Short();
        var sheet = r.Short();
        r.Short();
        var name = r.Text(r.Byte());
        var tokens = Array.Empty<byte>();
        if ((flags & 0xFFFE) == 0 && r.Left >= 2)
        {
            var size = r.Short();
            tokens = r.Bytes(Math.Min(size, r.Left));
        }
        if ((flags & 0x20) != 0 && name.Length == 1 && name[0] < OwnNames.Length)
        {
            name = OwnNames[name[0]];
        }
        source.Names.Add((name, sheet, tokens));
    }

    private void ReadSeenCells(RecordReader r, OldSource source)
    {
        int last = r.Byte(), first = r.Byte(), row = r.Short();
        for (var c = first; c <= last; c++)
        {
            switch (r.Byte())
            {
                case 1: source.Cells.Add((_seenSheet, row, c, r.Double())); break;
                case 2: source.Cells.Add((_seenSheet, row, c, r.Text())); break;
                case 4:
                    source.Cells.Add((_seenSheet, row, c, r.Byte() != 0));
                    r.Skip(7);
                    break;
                case 0x10:
                    source.Cells.Add((_seenSheet, row, c, OldFormula.ErrorText(r.Byte()) is { } e && Errors.TryParse(e, out var code) ? code : ErrorCode.NA));
                    r.Skip(7);
                    break;
                default: r.Skip(8); break;
            }
        }
    }

    /// <summary>Decides which sheets go into the new file, and gives the other workbooks their numbers.</summary>
    /// <param name="isTaken">For each sheet, whether it goes there.</param>
    /// <param name="names">What the sheets are called.</param>
    public void Settle(bool[] isTaken, string[] names)
    {
        Rename(Names, n => n.Name, (n, name) => n with { Name = name });
        foreach (var s in Sources)
        {
            Rename(s.Names, n => n.Name, (n, name) => (name, n.Sheet, n.Tokens));
        }
        NewNumbers = new int[Sheets.Count];
        NewNames = new string?[Sheets.Count];
        var n = 0;
        for (var i = 0; i < Sheets.Count; i++)
        {
            NewNumbers[i] = isTaken[i] ? n++ : -1;
            NewNames[i] = isTaken[i] ? names[i] : null;
        }
        n = 0;
        foreach (var s in Sources.Where(s => s.Path is not null))
        {
            s.Number = ++n;
        }
    }

    /// <summary>
    /// The old sheet ended with column IV, so TAX2010 could be a name; now it is a cell, and a formula with it would silently mean that one.
    /// Excel puts a "_" in front when it converts such a file, or more of them until the name is a new one.
    /// </summary>
    private static void Rename<T>(List<T> names, Func<T, string> nameOf, Func<T, string, T> with)
    {
        HashSet<string>? used = null;
        for (var i = 0; i < names.Count; i++)
        {
            if (!A1.TryCell(nameOf(names[i]), out _, out _))
            {
                continue;
            }
            used ??= names.Select(nameOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var name = "_" + nameOf(names[i]);
            while (used.Contains(name))
            {
                name = "_" + name;
            }
            var old = nameOf(names[i]);
            // The same name may be there again for a sheet of its own.
            for (var k = i; k < names.Count; k++)
            {
                names[k] = string.Equals(nameOf(names[k]), old, StringComparison.OrdinalIgnoreCase) ? with(names[k], name) : names[k];
            }
            used.Add(name);
        }
    }

    /// <summary>The sheet whose formulas are being read; -1 for none.</summary>
    public int At { get; set; } = -1;

    private HashSet<(string, int)>? _ofSheets;

    /// <summary>The sheet has a name of its own that is spelled the same: there the one of the workbook could not be told from it.</summary>
    private bool IsHidden(string name) => At >= 0 && (_ofSheets ??= [.. Names.Where(n => n.Sheet >= 0).Select(n => (n.Name.ToUpperInvariant(), n.Sheet))]).Contains((name.ToUpperInvariant(), At));

    string? IOldNames.Name(int number) => number >= 1 && number <= Names.Count && Names[number - 1] is var n && !(n.Sheet < 0 && IsHidden(n.Name)) ? n.Name : null;

    private (OldSource Source, int First, int Last)? Reference(int number) =>
        number < _references.Count && _references[number] is var (s, first, last) && s < Sources.Count ? (Sources[s], first, last) : null;

    string? IOldNames.Sheets(int number)
    {
        if (Reference(number) is not { } r)
        {
            return null;
        }
        IReadOnlyList<string?> names = r.Source.IsOwn ? NewNames : r.Source.Path is not null ? r.Source.Sheets : [];
        if (r.First < 0 || r.Last < r.First || r.Last >= names.Count || names[r.First] is not { } first || names[r.Last] is not { } last)
        {
            return null;
        }
        return Printer.SheetPrefix(new SheetSpec(first) { Last = r.First == r.Last ? null : last, Book = r.Source.IsOwn ? null : Bracket(r.Source) });
    }

    private static string Bracket(OldSource s) => "[" + s.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";

    string? IOldNames.NameElsewhere(int sheets, int number)
    {
        if (Reference(sheets) is not { } r)
        {
            return null;
        }
        if (r.Source.IsOwn)
        {
            return number >= 1 && number <= Names.Count && Names[number - 1] is var own
                ? own.Sheet < 0 ? IsHidden(own.Name) ? null : own.Name : own.Sheet < NewNames.Length && NewNames[own.Sheet] is { } home ? Printer.SheetPrefix(new SheetSpec(home)) + own.Name : null : null;
        }
        if (number < 1 || number > r.Source.Names.Count)
        {
            return null;
        }
        var name = r.Source.Names[number - 1].Name;
        return r.Source.IsAddIn ? OldFunctions.AddInName(name) : r.Source.Path is null ? null : Bracket(r.Source) + "!" + name;
    }
}
