// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>The protection of sheets and of the workbook, named styles, single letters of a cell.</summary>
internal static partial class VbaClasses
{
    // ---- Protection ----

    private static bool OrYes(VbaRunner r, object? value) => IsLeft(value) || r.Bool(value);

    private static string? PasswordOf(VbaRunner r, object? value) => IsLeft(value) || r.Text(value) is not { Length: > 0 } text ? null : text;

    /// <summary>What is allowed on a sheet; of one that is open, what was allowed last.</summary>
    private static Permissions MayOn(Sheet s) => s.IsProtected ? s.Lock.May : s.LastLock is { } last ? new SheetLock(last, null).May : Permissions.None;

    // Not a field: the fields of the other files may be filled before those of this one.
    private static (string Name, Permissions May)[] Allowed =>
    [
        ("AllowFormattingCells", Permissions.Cells), ("AllowFormattingColumns", Permissions.Columns), ("AllowFormattingRows", Permissions.Rows), ("AllowInsertingColumns", Permissions.InsertColumns),
        ("AllowInsertingRows", Permissions.InsertRows), ("AllowInsertingHyperlinks", Permissions.Links), ("AllowDeletingColumns", Permissions.DeleteColumns), ("AllowDeletingRows", Permissions.DeleteRows),
        ("AllowSorting", Permissions.Sort), ("AllowFiltering", Permissions.Filter), ("AllowUsingPivotTables", Permissions.Pivots),
    ];

    /// <summary>
    /// Puts the protection on. On a sheet that is protected already Excel takes no notice, unless there is a password or something else is protected than before; then
    /// all of it holds anew. It even lets a macro put another password in place of one it does not know; here the old one has to be the same.
    /// </summary>
    private static void Protect(VbaRunner r, Sheet s, object?[] a)
    {
        r.ForgetClip();
        var password = PasswordOf(r, a[0]);
        var may = OrYes(r, a[1]) ? Permissions.None : Permissions.Objects;
        may |= OrYes(r, a[3]) ? Permissions.None : Permissions.Scenarios;
        if (!OrYes(r, a[2]))
        {
            // Pictures alone, without the cells: there is no such thing here. Nothing at all means that the sheet is open.
            if (may != (Permissions.Objects | Permissions.Scenarios))
            {
                throw VbaRunner.Unsupported("Protect Contents:=False");
            }
            r.Editor.Unprotect(s, password);
            r.Touch(s, Area.Of(0, 0));
            return;
        }
        foreach (var (i, (_, one)) in Allowed.Index())
        {
            may |= OrNo(r, a[5 + i]) ? one : Permissions.None;
        }
        var open = IsLeft(a[4]) ? s.IsOpenToMacros : r.Bool(a[4]);
        if (s.IsProtected)
        {
            if (password is null && open == s.IsOpenToMacros && (may & (Permissions.Objects | Permissions.Scenarios)) == (s.Lock.May & (Permissions.Objects | Permissions.Scenarios)))
            {
                return;
            }
            r.Editor.Unprotect(s, password);
        }
        r.Editor.Protect(s, may, password, open);
        r.Touch(s, Area.Of(0, 0));
    }

    private static IEnumerable<VbaMember> OfGuard() =>
    [
        Do("Protect Password? DrawingObjects? Contents? Scenarios? UserInterfaceOnly? " + string.Join(' ', Allowed.Select(x => x.Name + "?")), (r, o, a) => Protect(r, On(o), a)),
        Do("Unprotect Password?", (r, o, a) =>
        {
            r.Editor.Unprotect(On(o), PasswordOf(r, a[0]));
            r.Touch(On(o), Area.Of(0, 0));
        }),
        Get("ProtectContents", (_, o) => On(o).IsProtected, VbaType.Boolean),
        Get("ProtectDrawingObjects", (_, o) => On(o).IsProtected && !On(o).Lock.May.HasFlag(Permissions.Objects), VbaType.Boolean),
        Get("ProtectScenarios", (_, o) => On(o).IsProtected && !On(o).Lock.May.HasFlag(Permissions.Scenarios), VbaType.Boolean),
        Get("ProtectionMode", (_, o) => On(o).IsOpenToMacros, VbaType.Boolean),
        Get("Protection", (_, o) => new VbaPart(Protection!, o), gives: "Protection"),
        // Whether locked cells can be selected at all: here they always can.
        Usual("EnableSelection", 0, (r, v) => r.Convert.ToInt(v) == 0),
    ];

    public static readonly VbaClass Protection = new VbaClass("Protection").With(Allowed.Select(x => Get(x.Name, (_, o) => MayOn(((VbaPart)o).Sheet).HasFlag(x.May), VbaType.Boolean)));

    private static IEnumerable<VbaMember> OfBookGuard() =>
    [
        Do("Protect Password? Structure? Windows?", (r, _, a) =>
        {
            // There is nothing to protect about the windows, neither here nor in Excel any more.
            if (OrYes(r, a[1]) && !r.Book.IsStructureLocked)
            {
                r.Editor.ProtectBook(PasswordOf(r, a[0]));
                r.Touch(r.Active, Area.Of(0, 0));
            }
        }),
        Do("Unprotect Password?", (r, _, a) =>
        {
            r.Editor.UnprotectBook(PasswordOf(r, a[0]));
            r.Touch(r.Active, Area.Of(0, 0));
        }),
        Get("ProtectStructure", (r, _) => r.Book.IsStructureLocked, VbaType.Boolean),
        Get("ProtectWindows", (_, _) => false, VbaType.Boolean),
    ];

    // ---- Named styles ----

    /// <summary>The ordinary style and those of numbers have the same name for macros in every language.</summary>
    private static string NameForMacros(NamedStyle s) => s.BuiltIn is 0 or (>= 3 and <= 7) ? BuiltInCellStyles.Find(s.BuiltIn.Value)?.English ?? s.Name : s.Name;

    private static NamedStyle StyleOf(VbaRunner r, VbaObject o) => r.Editor.CellStyles.FirstOrDefault(s => s.Name == ((VbaPart)o).Name) ?? throw new VbaError(1004);

    /// <summary>The style some cells have; Nothing when they do not have the same one.</summary>
    private static VbaObject StyleIn(VbaRunner r, VbaRange c)
    {
        string? name = null;
        foreach (var style in r.StylesIn(c))
        {
            Formulas.WorkGuard.Tick(64);
            var one = r.Editor.StyleNameOf(style);
            if (name is not null && name != one)
            {
                return VbaObject.Nothing;
            }
            name = one;
        }
        return new VbaPart(Style!, name!) { In = c.On };
    }

    private static void SetStyle(VbaRunner r, VbaRange c, object? value)
    {
        var name = r.Convert.ToText(value);
        var all = r.Editor.CellStyles;
        // A macro may come from an Excel of another language than the workbook.
        var style = all.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? (BuiltInCellStyles.Find(name) is { } known ? all.FirstOrDefault(s => s.BuiltIn == known.Id) : null) ?? throw new VbaError(450);
        r.ForgetClip();
        r.Editor.ApplyStyle(c.Sheet, c.Areas, style);
        r.Touch(c.Sheet, c.Area);
    }

    public static readonly VbaClass Style = new VbaClass("Style").With(
        Get("Name", (r, o) => NameForMacros(StyleOf(r, o)), VbaType.String),
        Get("NameLocal", (r, o) => StyleOf(r, o).Name, VbaType.String),
        Get("BuiltIn", (r, o) => !StyleOf(r, o).IsOwn, VbaType.Boolean)).Stands("Name");

    // ---- Letters ----

    /// <summary>What the font of cells, or of some of the letters in them, is like.</summary>
    private static object? Seen(VbaRunner r, VbaObject o, Func<CellStyle, object?> get) => ((VbaPart)o).Letters is { } letters ? letters.Look(r, get) : r.LookOfLetters(((VbaPart)o).Range, get);

    private static void Write(VbaRunner r, VbaObject o, StyleChange change)
    {
        if (((VbaPart)o).Letters is { } letters)
        {
            letters.Dress(r, change);
        }
        else
        {
            r.Dress(((VbaPart)o).Range, change);
        }
    }

    /// <summary>Above the line or below it: "no" to one of them leaves the other.</summary>
    private static VbaMember Raised(string name, Raise raise, Raise other) => Property(name, (r, o) => Seen(r, o, s => s.Raise) is Raise one ? one == raise : VbaNull.Value, (r, o, v) =>
    {
        if (ToBool(r, v))
        {
            Write(r, o, new StyleChange { Raise = raise });
            return;
        }
        switch (Seen(r, o, s => s.Raise == other))
        {
            case false:
                Write(r, o, new StyleChange { Raise = Raise.None });
                break;
            case VbaNull:
                throw VbaRunner.Unsupported(name);
        }
    });

    public static readonly VbaClass Characters = new VbaClass("Characters").With(
        Get("Font", (_, o) => new VbaPart(Font!, o), gives: "Font"),
        Get("Text", (_, o) => ((VbaLetters)o).Text, VbaType.String),
        Get("Caption", (_, o) => ((VbaLetters)o).Text, VbaType.String),
        Get("Count", (_, o) => ((VbaLetters)o).Count, VbaType.Long));
}

/// <summary>Some of the letters in a cell.</summary>
/// <param name="range">The cells.</param>
/// <param name="start">The first letter, from 1; null for all of them.</param>
/// <param name="length">How many; null for all that follow.</param>
internal sealed class VbaLetters(VbaRange range, int? start, int? length) : VbaObject
{
    private const int MostCells = 100_000;

    public override VbaClass Class => VbaClasses.Characters;

    public override Workbook On => range.On;

    public VbaRange Range => range;

    private int First => Math.Max(0, (start ?? 1) - 1);

    private static string? TextAt(Sheet s, int row, int col) => s.Cells.Get(row, col) is { Formula: null, Constant.IsText: true } cell ? cell.Constant.Text : null;

    private (int Row, int Col) One => range.Area.IsSingle || range.Sheet.Merges.Contains(range.Area) ? (range.Area.Row1, range.Area.Col1) : throw VbaRunner.Unsupported("Characters");

    /// <summary>Only a text that somebody has typed has letters; a number and what a formula says have none.</summary>
    public string Text => TextAt(range.Sheet, One.Row, One.Col) is { } text ? text[Math.Min(First, text.Length)..][..Math.Clamp(length ?? int.MaxValue, 0, Math.Max(0, text.Length - First))] : throw new VbaError(1004);

    /// <summary>Of some letters Excel says a number that has nothing to do with how many they are.</summary>
    public int Count => length is null or 0 ? (TextAt(range.Sheet, One.Row, One.Col) ?? throw new VbaError(1004)).Length : throw VbaRunner.Unsupported("Characters.Count");

    public object? Look(VbaRunner r, Func<CellStyle, object?> get)
    {
        var (row, col) = One;
        var cell = r.Book.Styles[range.Sheet.StyleAt(row, col)];
        if (r.Editor.LettersOf(range.Sheet, row, col) is not { Text.Length: > 0 } rich)
        {
            return get(cell);
        }
        var end = length is > 0 and var n ? Math.Min(rich.Text.Length, First + (long)n) : rich.Text.Length;
        var all = rich.Parts(cell).Where(p => p.Start < end && p.Start + p.Length > First).Select(p => get(p.Look)).Distinct().Take(2).ToList();
        return all switch { [] => get(rich.LookAt(rich.Text.Length - 1)), [var one] => one, _ => VbaNull.Value };
    }

    /// <summary>Changes them; what has no letters of its own changes as a whole.</summary>
    public void Dress(VbaRunner r, StyleChange change)
    {
        if (range.Areas.Sum(a => a.Count) > MostCells)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        r.ForgetClip(change);
        foreach (var a in range.Areas)
        {
            for (var row = a.Row1; row <= a.Row2; row++)
            {
                for (var col = a.Col1; col <= a.Col2; col++)
                {
                    Formulas.WorkGuard.Tick(16);
                    if (TextAt(range.Sheet, row, col) is { Length: > 0 } text)
                    {
                        r.Editor.SetLetters(range.Sheet, row, col, First, length is > 0 and var n ? n : text.Length, change);
                    }
                    else
                    {
                        r.Editor.SetStyle(range.Sheet, [Area.Of(row, col)], change);
                    }
                }
            }
        }
        r.Touch(range.Sheet, range.Area);
    }
}
