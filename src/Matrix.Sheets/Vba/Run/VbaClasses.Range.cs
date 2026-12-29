// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>Cells, and what they look like.</summary>
internal static partial class VbaClasses
{
    private static VbaRange Cells(VbaObject o) => (VbaRange)o;

    private static VbaMember OfCells(string name, Func<VbaRunner, VbaRange, object?> get, VbaType type = VbaType.Variant, string? gives = null) => Get(name, (r, o) => get(r, Cells(o)), type, gives);

    private static VbaMember OfCells(string name, Func<VbaRunner, VbaRange, object?> get, Action<VbaRunner, VbaRange, object?> put) => Property(name, (r, o) => get(r, Cells(o)), (r, o, v) => put(r, Cells(o), v));

    /// <summary>A part of how the cells look.</summary>
    private static VbaMember OfLook(string name, Func<CellStyle, object?> get, Func<VbaRunner, object?, StyleChange> put) => OfCells(name, (r, c) => r.Look(c, get), (r, c, v) => r.Dress(c, put(r, v)));

    /// <summary>Something that is recorded with every change of looks, though it hardly ever says anything: only the usual value is taken.</summary>
    private static VbaMember Usual(string name, object? usual, Func<VbaRunner, object?, bool> isUsual) => Property(name, (_, _) => usual, (r, _, v) =>
    {
        if (!isUsual(r, v))
        {
            throw VbaRunner.Unsupported(name);
        }
    });

    private static bool IsNo(VbaRunner r, object? v) => v is VbaNull || !r.Convert.ToBool(v);

    private static int Or(VbaRunner r, object? value, int otherwise) => IsLeft(value) ? otherwise : r.Int(value);

    private static bool OrNo(VbaRunner r, object? value) => !IsLeft(value) && r.Bool(value);

    private static Area Lines(VbaRange c, Area a, bool rows) => (rows ? a.IsWholeRows || c.By == VbaBy.Rows : a.IsWholeCols || c.By == VbaBy.Columns) ? a : throw new VbaError(1004);

    private static readonly (int Vba, HAlign Align)[] Across = [(1, HAlign.General), (-4131, HAlign.Left), (-4108, HAlign.Center), (-4152, HAlign.Right), (5, HAlign.Fill), (-4130, HAlign.Justify), (7, HAlign.CenterAcross), (-4117, HAlign.Distributed)];

    private static readonly (int Vba, VAlign Align)[] Upright = [(-4160, VAlign.Top), (-4108, VAlign.Center), (-4107, VAlign.Bottom), (-4130, VAlign.Justify), (-4117, VAlign.Distributed)];

    private static T Known<T>(IEnumerable<(int Vba, T What)> all, int value)
    {
        foreach (var (vba, what) in all)
        {
            if (vba == value)
            {
                return what;
            }
        }
        throw new VbaError(1004);
    }

    /// <summary>Widths are kept with the room beside the letters; macros count without it.</summary>
    private static double Letters(double width) => Math.Round(width < 12 / 7.0 ? width * 7 / 12 : (width * 7 - 5) / 7, 2);

    /// <summary>A column is so many whole dots wide: 5.5 letters are 5.57.</summary>
    private static double Width(double letters) => Math.Round(letters < 1 ? letters * 12 : letters * 7 + 5, MidpointRounding.AwayFromZero) / 7;

    private static string AddressOf(Area a, bool rows, bool cols)
    {
        string Row(int r) => (rows ? "$" : "") + (r + 1).ToString(CultureInfo.InvariantCulture);
        string Col(int c) => (cols ? "$" : "") + A1.Col(c);
        return a.IsWholeCols && a.IsWholeRows ? Row(a.Row1) + ":" + Row(a.Row2) : a.IsWholeCols ? Col(a.Col1) + ":" + Col(a.Col2) : a.IsWholeRows ? Row(a.Row1) + ":" + Row(a.Row2) : Col(a.Col1) + Row(a.Row1) + (a.IsSingle ? "" : ":" + Col(a.Col2) + Row(a.Row2));
    }

    private static void MergeAll(VbaRunner r, VbaRange c, bool across)
    {
        r.ForgetClip();
        foreach (var a in c.Areas)
        {
            for (var row = a.Row1; row <= (across ? a.Row2 : a.Row1); row++)
            {
                Formulas.WorkGuard.Tick(64);
                var one = across ? a with { Row1 = row, Row2 = row } : a;
                r.Editor.Merge(c.Sheet, one, false);
                r.Touch(c.Sheet, one);
            }
        }
    }

    private static void Unmerge(VbaRunner r, VbaRange c)
    {
        r.ForgetClip();
        foreach (var a in c.Areas)
        {
            r.Editor.Unmerge(c.Sheet, a);
        }
        r.Touch(c.Sheet, c.Area);
    }

    private static void Clear(VbaRunner r, VbaRange c, bool contents, bool formats)
    {
        r.ForgetClip();
        if (contents && c.Sheet.Pivots.All.Count > 0)
        {
            r.ClearPivots(c);
        }
        r.Editor.Clear(c.Sheet, c.Areas, contents, formats);
        r.Touch(c.Sheet, c.Area);
        // Also when only their looks were cleared: Excel makes no difference there.
        r.Changed(c.Sheet, c.Areas);
    }

    private static void Fit(VbaRunner r, VbaRange c)
    {
        r.Refresh();
        foreach (var a in c.Areas)
        {
            if (a.IsWholeRows || c.By == VbaBy.Rows)
            {
                r.Editor.SetHeight(c.Sheet, a.Row1, Math.Min(a.Row2, r.UsedArea(c.Sheet).Row2), null);
            }
            else if (a.IsWholeCols || c.By == VbaBy.Columns)
            {
                r.FitWidth(c.Sheet, a.Col1, a.Col2);
            }
            else
            {
                throw new VbaError(1004);
            }
        }
        r.Touch(c.Sheet, c.Area);
    }

    private static VbaRange Whole(VbaRange c, bool rows) => c.With([.. c.Areas.Select(a => rows ? a with { Col1 = 0, Col2 = A1.MaxCols - 1 } : a with { Row1 = 0, Row2 = A1.MaxRows - 1 })], rows ? VbaBy.Rows : VbaBy.Columns);

    public static readonly VbaClass Range = new VbaClass("Range").With(
    [
        // ---- What is in them ----
        OfCells("Value", (r, c) => r.Value(c), (r, c, v) => r.Write(c, v)),
        OfCells("Value2", (r, c) => r.Value2(c), (r, c, v) => r.Write(c, v)),
        OfCells("Formula", (r, c) => r.Read(c, r.Formula), (r, c, v) => r.Write(c, v)),
        OfCells("Formula2", (r, c) => r.Read(c, r.Formula), (r, c, v) => r.Write(c, v)),
        OfCells("FormulaLocal", (r, c) => r.Read(c, r.FormulaLocal), (r, c, v) => r.Write(c, v, VbaWay.Local)),
        Make("FormulaR1C1", null, (r, o, _, v) => r.Write(Cells(o), v, VbaWay.Numbered), VbaType.Variant, null),
        Make("Formula2R1C1", null, (r, o, _, v) => r.Write(Cells(o), v, VbaWay.Numbered), VbaType.Variant, null),
        OfCells("Text", (r, c) => c.Area.IsSingle ? r.Shown(c.Sheet, c.Area.Row1, c.Area.Col1) : r.Read(c, (s, y, x) => r.Shown(s, y, x)) is VbaArray a && a.Data.All(t => (t ?? "").Equals(a.Data[0] ?? "")) ? a.Data[0] ?? "" : VbaNull.Value),
        OfCells("HasFormula", (r, c) => r.Read(c, (s, y, x) => s.Cells.Get(y, x)?.Formula is not null) is var v && v is VbaArray a ? a.Data.All(d => d is true) ? true : a.Data.All(d => d is not true) ? false : VbaNull.Value : v),
        Do("Clear", (r, o, _) =>
        {
            r.Editor.DeleteNotes(Cells(o).Sheet, Cells(o).Areas);
            Clear(r, Cells(o), true, true);
        }),
        Do("ClearContents", (r, o, _) => Clear(r, Cells(o), true, false)),
        Do("ClearFormats", (r, o, _) => Clear(r, Cells(o), false, true)),
        Do("ClearComments", (r, o, _) => r.Editor.DeleteNotes(Cells(o).Sheet, Cells(o).Areas)),
        Do("ClearNotes", (r, o, _) => r.Editor.DeleteNotes(Cells(o).Sheet, Cells(o).Areas)),
        Do("Calculate", (r, _, _) => r.Refresh()),

        // ---- Which ones ----
        OfCells("Row", (_, c) => c.Area.Row1 + 1, VbaType.Long),
        OfCells("Column", (_, c) => c.Area.Col1 + 1, VbaType.Long),
        OfCells("Rows", (_, c) => c.With(c.Areas, VbaBy.Rows), gives: "Range"),
        OfCells("Columns", (_, c) => c.With(c.Areas, VbaBy.Columns), gives: "Range"),
        OfCells("Cells", (_, c) => c.With(c.Areas), gives: "Range"),
        OfCells("EntireRow", (_, c) => Whole(c, true), gives: "Range"),
        OfCells("EntireColumn", (_, c) => Whole(c, false), gives: "Range"),
        OfCells("Count", (_, c) => c.Count <= int.MaxValue ? (int)c.Count : throw new VbaError(6), VbaType.Long),
        OfCells("CountLarge", (_, c) => c.Count, VbaType.LongLong),
        Call("Item RowIndex ColumnIndex?", (r, o, a) => r.ItemOf(Cells(o), a[0], a[1]), gives: "Range"),
        Call("Range Cell1 Cell2?", (r, o, a) => r.RangeOf(a[0], a[1], Cells(o).Sheet, Cells(o)), gives: "Range"),
        Call("Offset RowOffset? ColumnOffset?", (r, o, a) => VbaRunner.Shifted(Cells(o), Or(r, a[0], 0), Or(r, a[1], 0)), gives: "Range"),
        Call("Resize RowSize? ColumnSize?", (r, o, a) => Cells(o).Area is var x ? Cells(o).With(VbaRunner.Checked(x.Row1, x.Col1, x.Row1 + (long)Or(r, a[0], x.Rows) - 1, x.Col1 + (long)Or(r, a[1], x.Cols) - 1)) : null, gives: "Range"),
        Call("End Direction", (r, o, a) => r.EndOf(Cells(o), r.Int(a[0])), gives: "Range"),
        OfCells("CurrentRegion", (r, c) =>
        {
            r.Refresh();
            return c.With(r.Editor.Region(c.Sheet, Area.Of(c.Area.Row1, c.Area.Col1)));
        }, gives: "Range"),
        Call("SpecialCells Type Value?", (r, o, a) => r.Special(Cells(o), r.Int(a[0]), Or(r, a[1], 23)), gives: "Range"),
        OfCells("Areas", (_, c) => new VbaPart(Areas!, c), gives: "Areas"),
        OfCells("Worksheet", (_, c) => new VbaSheet(c.Sheet), gives: "Worksheet"),
        OfCells("Parent", (_, c) => new VbaSheet(c.Sheet), gives: "Worksheet"),
        OfCells("Next", (_, c) => VbaRunner.Shifted(c.With(Area.Of(c.Area.Row1, c.Area.Col1)), 0, 1), gives: "Range"),
        OfCells("Previous", (_, c) => VbaRunner.Shifted(c.With(Area.Of(c.Area.Row1, c.Area.Col1)), 0, -1), gives: "Range"),
        Call("Address RowAbsolute? ColumnAbsolute? ReferenceStyle? External? RelativeTo?", (r, o, a) =>
            Or(r, a[2], 1) != 1 || OrNo(r, a[3]) || !IsLeft(a[4]) ? throw VbaRunner.Unsupported("Address") : string.Join(',', Cells(o).Areas.Select(x => AddressOf(x, IsLeft(a[0]) || r.Bool(a[0]), IsLeft(a[1]) || r.Bool(a[1])))), VbaType.String),
        Do("Select", (r, o, _) => r.Select(Cells(o))),
        Do("Activate", (r, o, _) => r.Select(Cells(o), true)),
        Property("Name", (r, o) => r.NameOf(Cells(o)) is { } name ? new VbaPart(Name!, name) { In = r.Book } : throw new VbaError(1004), (r, o, v) => r.DefineName(r.Convert.ToText(v), Cells(o))),

        // ---- Moving ----
        Call("Copy Destination?", (r, o, a) =>
        {
            r.Copy(Cells(o), a[0], false);
            return true;
        }),
        Call("Cut Destination?", (r, o, a) =>
        {
            r.Copy(Cells(o), a[0], true);
            return true;
        }),
        Do("PasteSpecial Paste? Operation? SkipBlanks? Transpose?", (r, o, a) => r.PasteSpecial(Cells(o), Or(r, a[0], -4104), Or(r, a[1], VbaConstants.None), OrNo(r, a[2]), OrNo(r, a[3]))),
        Do("Insert Shift? CopyOrigin?", (r, o, a) => r.Insert(Cells(o), Or(r, a[1], 0) == 0 ? a[0] : throw VbaRunner.Unsupported("CopyOrigin"))),
        Do("Delete Shift?", (r, o, a) => r.Delete(Cells(o), a[0])),
        Do("AutoFill Destination Type?", (r, o, a) => r.Fill(Cells(o), a[0], Or(r, a[1], 0))),
        Do("FlashFill", (r, o, _) => r.FlashFill(Cells(o))),
        Do("FillDown", (r, o, _) => r.FillFrom(Cells(o), a => a with { Row2 = a.Row1 })),
        Do("FillUp", (r, o, _) => r.FillFrom(Cells(o), a => a with { Row1 = a.Row2 })),
        Do("FillRight", (r, o, _) => r.FillFrom(Cells(o), a => a with { Col2 = a.Col1 })),
        Do("FillLeft", (r, o, _) => r.FillFrom(Cells(o), a => a with { Col1 = a.Col2 })),

        // ---- Lists ----
        Do("Sort Key1? Order1? Key2? Type? Order2? Key3? Order3? Header? OrderCustom? MatchCase? Orientation? SortMethod? DataOption1? DataOption2? DataOption3?", (r, o, a) =>
        {
            var c = Cells(o);
            if (!IsLeft(a[3]))
            {
                throw VbaRunner.Unsupported("Sort");
            }
            var sorting = new VbaSorting(c.Sheet);
            var last = r.LastSorted.GetValueOrDefault(c.Sheet, ([false, false, false], 1, false, false));
            var down = new bool[3];
            var given = new[] { (a[0], a[1], a[12]), (a[2], a[4], a[13]), (a[5], a[6], a[14]) };
            for (var i = 0; i < 3; i++)
            {
                var (key, order, data) = given[i];
                down[i] = Or(r, order, last.Item1[i] ? 2 : 1) == 2;
                if (!IsLeft(key))
                {
                    sorting.Keys.Add(new VbaSortField(sorting, key as VbaRange ?? r.RangeOf(r.Text(key), c.Sheet)) { Descending = down[i], TextAsNumbers = Or(r, data, 0) == 1 });
                }
            }
            var list = Or(r, a[8], last.Item2);
            if (sorting.Keys.Count > 0 && list > 1)
            {
                // Only the first key goes by it; 1 is the usual order.
                sorting.Keys[0].CustomOrder = list - 1;
            }
            var (letters, across) = (IsLeft(a[9]) ? last.Item3 : r.Bool(a[9]), Or(r, a[10], last.Item4 ? 2 : 1) == 2);
            r.LastSorted[c.Sheet] = (down, list, letters, across);
            r.Sort(c.Sheet, VbaRunner.OnePiece(c).Area, sorting.Keys.Count > 0 ? sorting.Keys : throw new VbaError(1004), Or(r, a[7], 2), letters, across);
        }),
        Do("AutoFilter Field? Criteria1? Operator? Criteria2? SubField? VisibleDropDown?", (r, o, a) => r.Filter(Cells(o), a[0], a[1], Or(r, a[2], 1), a[3])),
        Call("GoalSeek Goal ChangingCell", (r, o, a) => r.SeekGoal(Cells(o), r.Number(a[0]), a[1] as VbaRange ?? throw new VbaError(1004)), VbaType.Boolean),
        Do("RemoveDuplicates Columns? Header?", (r, o, a) => r.RemoveRepeats(Cells(o), a[0], Or(r, a[1], 2))),
        Call("Find What After? LookIn? LookAt? SearchOrder? SearchDirection? MatchCase? MatchByte? SearchFormat?", (r, o, a) => OrNo(r, a[8]) ? throw VbaRunner.Unsupported("SearchFormat")
            : r.Find(Cells(o), a[0], a[1], IsLeft(a[2]) ? null : r.Int(a[2]), IsLeft(a[3]) ? null : r.Int(a[3]), IsLeft(a[4]) ? null : r.Int(a[4]), IsLeft(a[5]) ? null : r.Int(a[5]), OrNo(r, a[6])), gives: "Range"),
        Call("FindNext After?", (r, o, a) => r.FindNext(Cells(o), a[0], false), gives: "Range"),
        Call("FindPrevious After?", (r, o, a) => r.FindNext(Cells(o), a[0], true), gives: "Range"),
        Call("Replace What Replacement LookAt? SearchOrder? MatchCase? MatchByte? SearchFormat? ReplaceFormat? FormulaVersion?", (r, o, a) =>
        {
            if (OrNo(r, a[6]) || OrNo(r, a[7]))
            {
                throw VbaRunner.Unsupported("ReplaceFormat");
            }
            r.Replace(Cells(o), r.Text(a[0]), r.Text(a[1]), Or(r, a[2], 2) == 1, OrNo(r, a[4]));
            return true;
        }, VbaType.Boolean),

        // ---- Looks ----
        OfCells("Font", (_, c) => new VbaPart(Font!, c), gives: "Font"),
        OfCells("Interior", (_, c) => new VbaPart(Interior!, c), gives: "Interior"),
        OfCells("Borders", (_, c) => new VbaPart(Borders!, c), gives: "Borders"),
        Do("BorderAround LineStyle? Weight? ColorIndex? Color? ThemeColor?", (r, o, a) =>
        {
            var line = VbaRunner.LineFor(Or(r, a[0], 1), Or(r, a[1], 2));
            Rgb? color = !IsLeft(a[3]) ? VbaRunner.ToColor(r.Int(a[3])) : !IsLeft(a[2]) && r.Int(a[2]) > 0 ? r.Numbered(r.Int(a[2])) : null;
            foreach (var side in new[] { 7, 8, 9, 10 })
            {
                r.Border(Cells(o), side, _ => new Edge(line, color));
            }
        }),
        OfCells("NumberFormat", (r, c) => r.Look(c, s => r.Formats.ToMacro(s.Format)), (r, c, v) => r.Dress(c, r.Convert.ToText(v) is { Length: > 0 and < 256 } f && FormatRules.FromMacro(f) is { } taken ? new StyleChange { Format = r.Formats.FromMacro(taken) } : throw new VbaError(1004))),
        OfLook("HorizontalAlignment", s => Across.First(x => x.Align == s.HAlign).Vba, (r, v) => new StyleChange { HAlign = Known(Across, r.Convert.ToInt(v)) }),
        OfLook("VerticalAlignment", s => Upright.First(x => x.Align == s.VAlign).Vba, (r, v) => new StyleChange { VAlign = Known(Upright, r.Convert.ToInt(v)) }),
        OfLook("WrapText", s => s.Wrap, (r, v) => new StyleChange { Wrap = r.Convert.ToBool(v) }),
        OfLook("IndentLevel", s => s.Indent, (r, v) => new StyleChange { Indent = r.Convert.ToInt(v) is >= 0 and <= 250 and var n ? n : throw new VbaError(1004) }),
        OfLook("Orientation", s => s.Rotation switch { 0 => -4128, 255 => -4166, var n => n }, (r, v) => new StyleChange
        {
            Rotation = r.Convert.ToInt(v) switch { -4128 => 0, -4171 => 90, -4170 => -90, -4166 => 255, >= -90 and <= 90 and var n => n, _ => throw new VbaError(1004) },
        }),
        OfLook("Locked", s => s.Locked, (r, v) => new StyleChange { Locked = r.Convert.ToBool(v) }),
        OfLook("FormulaHidden", s => s.HidesFormula, (r, v) => new StyleChange { HidesFormula = r.Convert.ToBool(v) }),
        OfCells("Style", StyleIn, SetStyle),
        Call("Characters Start? Length?", (r, o, a) => new VbaLetters(Cells(o), IsLeft(a[0]) ? null : r.Int(a[0]), IsLeft(a[1]) ? null : r.Int(a[1])), gives: "Characters"),
        Usual("AddIndent", false, IsNo),
        Usual("ShrinkToFit", false, IsNo),
        Usual("ReadingOrder", -5002, (r, v) => r.Convert.ToInt(v) == -5002),
        OfCells("ColumnWidth", (_, c) => Enumerable.Range(c.Area.Col1, Math.Min(c.Area.Cols, 1000)).Select(x => c.Sheet.ColumnAt(x) is { Hidden: true } ? 0 : Letters(c.Sheet.ColumnAt(x)?.Width ?? c.Sheet.DefaultColWidth)).Distinct().Take(2).ToList() is [var one] ? one : VbaNull.Value,
            (r, c, v) =>
            {
                var width = r.Convert.ToDouble(v) is >= 0 and <= 255 and var w ? w : throw new VbaError(1004);
                foreach (var a in c.Areas)
                {
                    r.Editor.SetWidth(c.Sheet, a.Col1, a.Col2, Width(width));
                }
                r.Touch(c.Sheet, c.Area);
            }),
        OfCells("RowHeight", (_, c) => Enumerable.Range(c.Area.Row1, Math.Min(c.Area.Rows, 10_000)).Select(y => c.Sheet.Cells.Props(y) is { Hidden: true } ? 0 : c.Sheet.Cells.Props(y).Height ?? c.Sheet.DefaultRowHeight).Distinct().Take(2).ToList() is [var one] ? one : VbaNull.Value,
            (r, c, v) =>
            {
                var height = r.Convert.ToDouble(v) is >= 0 and <= 409.5 and var h ? h : throw new VbaError(1004);
                foreach (var a in c.Areas)
                {
                    r.Editor.SetHeight(c.Sheet, a.Row1, a.Row2, height);
                }
                r.Touch(c.Sheet, c.Area);
            }),
        OfCells("Hidden", (_, c) => c.By == VbaBy.Rows || c.Area.IsWholeRows
                ? Lines(c, c.Area, true) is var a && Enumerable.Range(a.Row1, Math.Min(a.Rows, 100_000)).All(y => c.Sheet.Cells.Props(y).Hidden)
                : Lines(c, c.Area, false) is var b && Enumerable.Range(b.Col1, b.Cols).All(x => c.Sheet.ColumnAt(x) is { Hidden: true }),
            (r, c, v) =>
            {
                var hidden = r.Convert.ToBool(v);
                foreach (var a in c.Areas)
                {
                    if (a.IsWholeRows || c.By == VbaBy.Rows)
                    {
                        // A million rows below the list: hiding them would fill the memory for nothing.
                        r.Editor.HideRows(c.Sheet, a.Row1, a.Rows <= 200_000 || !hidden ? a.Row2 : throw VbaRunner.Unsupported("Hidden"), hidden);
                    }
                    else
                    {
                        Lines(c, a, false);
                        r.Editor.HideCols(c.Sheet, a.Col1, a.Col2, hidden);
                    }
                }
                r.Touch(c.Sheet, c.Area);
            }),
        Do("AutoFit", (r, o, _) => Fit(r, Cells(o))),
        Do("Merge Across?", (r, o, a) => MergeAll(r, Cells(o), OrNo(r, a[0]))),
        Do("UnMerge", (r, o, _) => Unmerge(r, Cells(o))),
        OfCells("MergeCells", (_, c) => c.Sheet.Merges.Any(m => m.Contains(c.Area)) ? true : c.Sheet.Merges.Any(m => m.Overlaps(c.Area)) ? VbaNull.Value : false, (r, c, v) =>
        {
            if (r.Convert.ToBool(v))
            {
                MergeAll(r, c, false);
            }
            else
            {
                Unmerge(r, c);
            }
        }),
        OfCells("MergeArea", (_, c) => c.With(c.Sheet.MergeAt(c.Area.Row1, c.Area.Col1) ?? Area.Of(c.Area.Row1, c.Area.Col1)), gives: "Range"),
        Do("Group Start? End? By? Periods?", (r, o, _) => Group(r, Cells(o), true)),
        Do("Ungroup", (r, o, _) => Group(r, Cells(o), false)),

        PageBreakOfCells(),
        PivotOfCells(),

        // ---- Notes ----
        OfCells("Comment", (_, c) => c.Sheet.Notes.At(c.Area.Row1, c.Area.Col1) is null ? VbaObject.Nothing : new VbaPart(Comment!, c), gives: "Comment"),
        Call("AddComment Text?", (r, o, a) =>
        {
            var c = Cells(o);
            if (c.Sheet.Notes.At(c.Area.Row1, c.Area.Col1) is not null)
            {
                throw new VbaError(1004);
            }
            r.Editor.SetNote(c.Sheet, c.Area.TopLeft, IsLeft(a[0]) ? " " : r.Text(a[0]));
            return new VbaPart(Comment!, c);
        }, gives: "Comment"),
    ]).With(PlacesOfCells()).Stands("Value");

    private static void Group(VbaRunner r, VbaRange c, bool group)
    {
        r.ForgetClip();
        var rows = c.By == VbaBy.Rows || c.Area.IsWholeRows;
        var a = Lines(c, c.Area, rows);
        var (first, last) = rows ? (a.Row1, a.Row2) : (a.Col1, a.Col2);
        if (group)
        {
            r.Editor.Group(c.Sheet, rows, first, last);
        }
        else
        {
            r.Editor.Ungroup(c.Sheet, rows, first, last);
        }
        r.Touch(c.Sheet, a);
    }

    public static readonly VbaClass Areas = new VbaClass("Areas").With(
        Get("Count", (_, o) => ((VbaPart)o).Range.Areas.Count, VbaType.Long),
        Call("Item Index", (r, o, a) => ((VbaPart)o).Range is var c && r.Int(a[0]) is >= 1 and var n && n <= c.Areas.Count ? c.With(c.Areas[n - 1]) : throw new VbaError(9), gives: "Range"));

    // ---- Font, background, borders ----

    private static VbaMember OfPart(string name, Func<CellStyle, object?> get, Func<VbaRunner, object?, StyleChange> put) =>
        Property(name, (r, o) => Seen(r, o, get), (r, o, v) => Write(r, o, put(r, v)));

    private static bool ToBool(VbaRunner r, object? v) => v is not VbaNull && r.Convert.ToBool(v);

    public static readonly VbaClass Font = new VbaClass("Font").With(
        OfPart("Name", s => s.FontName, (r, v) => new StyleChange { FontName = r.Convert.ToText(v) is { Length: > 0 and < 32 } n && Matrix.Common.Ooxml.OoxmlPackage.Proper(n) == n ? n : throw new VbaError(1004) }),
        OfPart("Size", s => s.FontSize, (r, v) => new StyleChange { FontSize = r.Convert.ToDouble(v) is >= 1 and <= 409 and var n ? n : throw new VbaError(1004) }),
        OfPart("Bold", s => s.Bold, (r, v) => new StyleChange { Bold = ToBool(r, v) }),
        OfPart("Italic", s => s.Italic, (r, v) => new StyleChange { Italic = ToBool(r, v) }),
        OfPart("Strikethrough", s => s.Strike, (r, v) => new StyleChange { Strike = ToBool(r, v) }),
        OfPart("Underline", s => s.Underline switch { Underline.None => VbaConstants.None, Underline.Double => -4119, _ => 2 }, (r, v) => new StyleChange
        {
            Underline = v is bool b ? b ? Underline.Single : Underline.None : r.Convert.ToInt(v) switch { VbaConstants.None => Underline.None, 2 or 4 => Underline.Single, -4119 or 5 => Underline.Double, _ => throw new VbaError(1004) },
        }),
        OfPart("Color", s => (double)VbaRunner.FromColor(s.Color ?? Rgb.Black), (r, v) => new StyleChange { Color = VbaRunner.ToColor(r.Convert.ToInt(v)).Value }),
        Property("ColorIndex", (r, o) => Seen(r, o, s => s.Color is { } c ? r.NumberOf(c) : VbaConstants.Automatic),
            (r, o, v) => Write(r, o, new StyleChange { Color = r.Convert.ToInt(v) is var n && n is VbaConstants.Automatic or 0 ? -1 : r.Numbered(n).Value })),
        // The second one is the usual colour of letters.
        Make("ThemeColor", null, (r, o, _, v) => Write(r, o, new StyleChange { Color = r.Convert.ToInt(v) == 2 ? -1 : r.Themed(r.Convert.ToInt(v)).Value }), VbaType.Variant, null),
        Make("TintAndShade", null, (r, o, _, v) => VbaRunner.Tint(r.Convert.ToDouble(v), () => Seen(r, o, s => s.Color), c => Write(r, o, new StyleChange { Color = c.Value })), VbaType.Variant, null),
        Usual("ThemeFont", 0, (_, _) => true),
        Raised("Superscript", Raise.Super, Raise.Sub),
        Raised("Subscript", Raise.Sub, Raise.Super),
        Usual("OutlineFont", false, IsNo),
        Usual("Shadow", false, IsNo));

    public static readonly VbaClass Interior = new VbaClass("Interior").With(
        // Of several colours it says 0, where everything else says Null.
        Property("Color", (r, o) => r.Look(((VbaPart)o).Range, s => (double)VbaRunner.FromColor(s.Fill ?? Rgb.White)) is double one ? one : 0.0, (r, o, v) => r.Dress(((VbaPart)o).Range, new StyleChange { Fill = VbaRunner.ToColor(r.Convert.ToInt(v)).Value })),
        Property("ColorIndex", (r, o) => r.Look(((VbaPart)o).Range, s => s.Fill is { } c ? r.NumberOf(c) : VbaConstants.None),
            (r, o, v) => r.Dress(((VbaPart)o).Range, new StyleChange { Fill = r.Convert.ToInt(v) is var n && n is VbaConstants.None or VbaConstants.Automatic or 0 ? -1 : r.Numbered(n).Value })),
        Make("ThemeColor", null, (r, o, _, v) => r.Dress(((VbaPart)o).Range, new StyleChange { Fill = r.Themed(r.Convert.ToInt(v)).Value }), VbaType.Variant, null),
        Make("TintAndShade", null, (r, o, _, v) => VbaRunner.Tint(r.Convert.ToDouble(v), () => r.Look(((VbaPart)o).Range, s => s.Fill), c => r.Dress(((VbaPart)o).Range, new StyleChange { Fill = c.Value })), VbaType.Variant, null),
        Property("Pattern", (r, o) => r.Look(((VbaPart)o).Range, s => s.Fill is null ? VbaConstants.None : 1), (r, o, v) =>
        {
            switch (r.Convert.ToInt(v))
            {
                case VbaConstants.None or VbaConstants.Automatic:
                    r.Dress(((VbaPart)o).Range, new StyleChange { Fill = -1 });
                    break;
                case 1:
                    // The colour comes in the next line.
                    break;
                default:
                    throw VbaRunner.Unsupported("Pattern");
            }
        }),
        Usual("PatternColorIndex", VbaConstants.Automatic, (r, v) => r.Convert.ToInt(v) is VbaConstants.Automatic or VbaConstants.None),
        Usual("PatternTintAndShade", 0, (r, v) => r.Convert.ToDouble(v) == 0));

    private static readonly Func<object, int, VbaPart> OneSide = (range, side) => new VbaPart(Border!, range, side);

    private static IEnumerable<VbaMember> LinesOn() =>
    [
        Property("LineStyle", (r, o) => OfLines(r, o, e => VbaRunner.LineOf(e.Style).Line), (r, o, v) =>
        {
            var line = v is bool b ? b ? 1 : VbaConstants.None : r.Convert.ToInt(v);
            r.Border(((VbaPart)o).Range, ((VbaPart)o).Number, e => VbaRunner.LineFor(line, e.Visible ? VbaRunner.LineOf(e.Style).Weight : 2) is var style && style == LineStyle.None ? default : new Edge(style, e.Color));
        }),
        Property("Weight", (r, o) => OfLines(r, o, e => VbaRunner.LineOf(e.Style).Weight), (r, o, v) =>
        {
            var weight = r.Convert.ToInt(v);
            if (weight is not (1 or 2 or 4 or -4138))
            {
                throw new VbaError(1004);
            }
            r.Border(((VbaPart)o).Range, ((VbaPart)o).Number, e => new Edge(VbaRunner.LineFor(e.Visible ? VbaRunner.LineOf(e.Style).Line : 1, weight), e.Color));
        }),
        Property("Color", (r, o) => OfLines(r, o, e => (double)VbaRunner.FromColor(e.Color ?? Rgb.Black)), (r, o, v) =>
        {
            var color = VbaRunner.ToColor(r.Convert.ToInt(v));
            r.Border(((VbaPart)o).Range, ((VbaPart)o).Number, e => new Edge(e.Visible ? e.Style : LineStyle.Thin, color), onlyColor: true);
        }),
        Property("ColorIndex", (r, o) => OfLines(r, o, e => e.Visible ? e.Color is { } c ? r.NumberOf(c) : VbaConstants.Automatic : VbaConstants.None), (r, o, v) =>
        {
            var n = r.Convert.ToInt(v);
            Rgb? color = n is VbaConstants.Automatic or 0 or VbaConstants.None ? null : r.Numbered(n);
            r.Border(((VbaPart)o).Range, ((VbaPart)o).Number, e => n == VbaConstants.None ? default : new Edge(e.Visible ? e.Style : LineStyle.Thin, color), onlyColor: true);
        }),
        Make("ThemeColor", null, (r, o, _, v) =>
        {
            var color = r.Themed(r.Convert.ToInt(v));
            r.Border(((VbaPart)o).Range, ((VbaPart)o).Number, e => new Edge(e.Visible ? e.Style : LineStyle.Thin, color), onlyColor: true);
        }, VbaType.Variant, null),
        Make("TintAndShade", null, (r, o, _, v) =>
        {
            var tint = r.Convert.ToDouble(v) is >= -1 and <= 1 and var t ? t : throw new VbaError(1004);
            r.Border(((VbaPart)o).Range, ((VbaPart)o).Number, e => tint == 0 || e.Color is null ? e : e with { Color = e.Color.Value.Tint(tint) }, onlyColor: true);
        }, VbaType.Variant, null),
    ];

    /// <summary>What a line on one side is like. Without a side it is about all of them, and Null when they are not the same.</summary>
    private static object? OfLines(VbaRunner r, VbaObject o, Func<Edge, object> what)
    {
        var part = (VbaPart)o;
        if (part.Number > 0)
        {
            return what(r.EdgeOf(part.Range, part.Number));
        }
        var all = new[] { 7, 8, 9, 10 }.Concat(part.Range.Area.Cols > 1 ? [11] : Array.Empty<int>()).Concat(part.Range.Area.Rows > 1 ? [12] : Array.Empty<int>()).Select(side => r.EdgeOf(part.Range, side)).Distinct().ToList();
        return all is [var one] ? what(one) : VbaNull.Value;
    }

    public static readonly VbaClass Border = new VbaClass("Border").With(LinesOn());

    public static readonly VbaClass Borders = new VbaClass("Borders").With(LinesOn().Append(Call("Item Index", (r, o, a) => r.Int(a[0]) is >= 1 and <= 12 and var side ? OneSide(((VbaPart)o).Range, side) : throw new VbaError(1004), gives: "Border")));

    public static readonly VbaClass Comment = new VbaClass("Comment").With(
        Call("Text Text? Start? Overwrite?", (r, o, a) =>
        {
            var c = ((VbaPart)o).Range;
            if (!IsLeft(a[1]) || !IsLeft(a[2]))
            {
                throw VbaRunner.Unsupported("Comment.Text");
            }
            if (!IsLeft(a[0]))
            {
                r.Editor.SetNote(c.Sheet, c.Area.TopLeft, r.Text(a[0]));
            }
            return c.Sheet.Notes.At(c.Area.Row1, c.Area.Col1)?.AllText ?? throw new VbaError(424);
        }, VbaType.String),
        Do("Delete", (r, o, _) => r.Editor.DeleteNotes(((VbaPart)o).Range.Sheet, [Area.Of(((VbaPart)o).Range.Area.Row1, ((VbaPart)o).Range.Area.Col1)])),
        Usual("Visible", false, IsNo));
}
