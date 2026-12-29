// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>What a sheet that is not to be seen would lose: cells that hold something else than those of the sheet in front.</summary>
/// <param name="Sheet">The sheet.</param>
/// <param name="Cells">How many cells.</param>
/// <param name="First">The first of them.</param>
/// <param name="Shown">What that one shows.</param>
public sealed record OtherContent(Sheet Sheet, long Cells, CellPos First, string Shown)
{
    /// <summary>It is a note, not what the cell holds.</summary>
    public bool IsNote { get; init; }
}

/// <summary>What an edit takes away from the cells it is about.</summary>
[Flags]
public enum Loses
{
    Contents = 1,

    /// <summary>The notes, also those of empty cells.</summary>
    Notes = 2,

    /// <summary>It writes into cells: what is meant for a covered one gets into the first of the merged cells, wherever that is.</summary>
    IntoMerges = 4,

    /// <summary>Rows a filter hides are not left out.</summary>
    HiddenToo = 8,
}

/// <summary>
/// Several sheets that are worked on together. What is done to the one in front is done to all of them, as one step. The user sees only one of them, so nothing is left to
/// chance: an edit that does not go through <see cref="OnEach"/> is refused as long as sheets are together, and an edit that one of them refuses changes none.
/// </summary>
public sealed partial class Editor
{
    private IReadOnlyList<Sheet> _together = [];
    private bool _isOnEach;

    /// <summary>The sheet the user sees while all of them are changed, and whether a formula has filled a column of a table there.</summary>
    private Sheet? _front;
    private bool _hasFilledColumn;

    /// <summary>The edit of the last sheet: references over all of the sheets can follow now, because all of them have the same rows and columns again.</summary>
    private Func<SheetSpec, bool>? _spans;

    /// <summary>How the rows or columns of the sheets before were moved, while it is done to one after the other.</summary>
    private readonly List<(bool Rows, int At, int Count, (int First, int Last)? Within, bool IsPlain)> _shifts = [];

    /// <summary>The sheets that are worked on together, in the order of the workbook; empty when only one is.</summary>
    public IReadOnlyList<Sheet> Together => _together;

    public bool IsTogether => _together.Count > 1;

    /// <summary>A sheet can be worked on with others: it has cells, can be seen, and is not protected.</summary>
    public static bool MayJoin(Sheet sheet) => sheet is { IsWorksheet: true, State: SheetState.Visible, IsProtected: false };

    /// <summary>These sheets are worked on together from now on. Fewer than two are none.</summary>
    public void SetTogether(IReadOnlyCollection<Sheet> sheets)
    {
        List<Sheet> all = [.. Book.Sheets.Where(s => sheets.Contains(s) && MayJoin(s))];
        _together = all.Count > 1 ? all : [];
    }

    /// <summary>After undoing and the like: a sheet that is gone, hidden or protected now is no longer one of them.</summary>
    /// <returns>Whether they are others than before.</returns>
    public bool KeepTogether()
    {
        if (!IsTogether || _together.All(s => Book.Sheets.Contains(s) && MayJoin(s)))
        {
            return false;
        }
        SetTogether([.. _together]);
        return true;
    }

    /// <summary>Changes the sheet in front, or all those that are worked on together, one after the other, as one step.</summary>
    /// <param name="front">The sheet in front.</param>
    /// <param name="where">The cells it is about, for going back to them.</param>
    /// <param name="edit">What is done to each of them.</param>
    public void OnEach(Sheet front, Area where, Action<Sheet> edit)
    {
        if (!IsTogether || _isOnEach)
        {
            edit(front);
            return;
        }
        if (!_together.Contains(front))
        {
            throw NotTogether();
        }
        foreach (var sheet in _together)
        {
            if (!Book.Sheets.Contains(sheet) || !MayJoin(sheet))
            {
                throw new EditRefusedException("refused.togetherShut", sheet.Name);
            }
        }
        List<Sheet> all = [front, .. _together.Where(s => s != front)];
        (_front, _hasFilledColumn) = (front, false);
        _isOnEach = true;
        try
        {
            Book.History.Run("undo.together", () =>
            {
                foreach (var sheet in all)
                {
                    _spans = sheet == all[^1] ? IsAllTogether : null;
                    try
                    {
                        edit(sheet);
                    }
                    catch (EditRefusedException e) when (sheet != front && e.On is null)
                    {
                        // The user does not see that sheet: it has to be named.
                        throw new EditRefusedException(e.Key, e.Args) { On = sheet.Name };
                    }
                }
            }, new Place(front, where));
        }
        finally
        {
            _isOnEach = false;
            (_front, _spans) = (null, null);
            _shifts.Clear();
        }
    }

    /// <summary>A formula fills the column of its table. On a sheet that is not to be seen it only does when it has done so on the one in front.</summary>
    private bool MayFillColumn(Sheet sheet) => !_isOnEach || sheet == _front || _hasFilledColumn;

    /// <summary>On a sheet that is not to be seen cells may be merged that are not on the one in front: nothing is written under them.</summary>
    private void CheckMerges(Sheet sheet, Area area)
    {
        if (_isOnEach && sheet.Merges.Any(m => m.Overlaps(area) && !area.Contains(m)))
        {
            throw new EditRefusedException("refused.mergeOverlap");
        }
    }

    /// <summary>Such a cell on a sheet that is not to be seen gets nothing: nobody would ever find it there, but sums would count it.</summary>
    private bool IsCovered(Sheet sheet, int row, int col) => _isOnEach && _front is not null && sheet != _front && sheet.Merges.Count > 0 && sheet.MergeAt(row, col) is { } m && m.TopLeft != new CellPos(row, col);

    /// <summary>For what belongs to an edit of all of them and comes after it: a column that grows with its number.</summary>
    internal void WithinTogether(Action act)
    {
        var before = _isOnEach;
        _isOnEach = true;
        try
        {
            act();
        }
        finally
        {
            _isOnEach = before;
        }
    }

    private EditRefusedException NotTogether() => new("refused.together", _together.Count);

    /// <summary>What is kept with the workbook and is on no sheet: it can be kept while sheets are together, or it would be lost.</summary>
    private static bool IsOfTheBook(string step) => step is "undo.recording" or "undo.keepMacro" or "undo.deleteRecording";

    /// <summary>Asked by every edit before it begins.</summary>
    private void CheckTogether(string step)
    {
        if (IsTogether && !_isOnEach && !IsOfTheBook(step))
        {
            throw NotTogether();
        }
    }

    /// <summary>SUM(January:March!B4) means cells of three sheets. When all of them get a new row, the cells it means have moved, as in Excel; when only some do, they have not.</summary>
    private bool IsAllTogether(SheetSpec span)
    {
        if (_shifts.Count != _together.Count || _shifts.Exists(s => !s.IsPlain || s != _shifts[0]) || Book.FindSheet(span.Name) is not { } first || span.Last is null || Book.FindSheet(span.Last) is not { } last)
        {
            return false;
        }
        var (i, j) = (Book.Sheets.IndexOf(first), Book.Sheets.IndexOf(last));
        (i, j) = (Math.Min(i, j), Math.Max(i, j));
        return Book.Sheets.Skip(i).Take(j - i + 1).Where(s => s.IsWorksheet).All(_together.Contains);
    }

    // ---- What would be lost ----

    /// <summary>What the sheets that are not to be seen have in these cells, where it is something else than on the one in front.</summary>
    /// <param name="front">The sheet in front.</param>
    /// <param name="areas">The cells.</param>
    /// <param name="loses">What of them goes.</param>
    public IReadOnlyList<OtherContent> OtherContentIn(Sheet front, IReadOnlyList<Area> areas, Loses loses = Loses.Contents)
    {
        var found = new List<OtherContent>();
        var (contents, all) = (loses.HasFlag(Loses.Contents), loses.HasFlag(Loses.HiddenToo));
        var here = all ? areas : WithoutFiltered(front, areas);
        foreach (var sheet in _together.Where(s => s != front))
        {
            var seen = areas.Count > 1 ? new HashSet<long>() : null;
            var count = 0L;
            CellPos? first = null;
            string? note = null;
            // What a filter hides on that sheet stays there, as it does on the one in front.
            var there = all ? areas : WithoutFiltered(sheet, areas);
            foreach (var a in contents ? there : [])
            {
                foreach (var (row, col, cell) in sheet.Cells.In(a))
                {
                    WorkGuard.Tick();
                    if (cell.IsBlank || seen?.Add(Sheet.Key(row, col)) == false || !IsKept(row, col) && HoldTheSame(front.Cells.Get(row, col), cell, row, col) && (sheet.Links.IsEmpty || sheet.Links.At(row, col) is not { } link || front.Links.At(row, col)?.Target == link.Target))
                    {
                        continue;
                    }
                    count++;
                    first ??= new CellPos(row, col);
                }
            }
            foreach (var n in loses.HasFlag(Loses.Notes) ? sheet.Notes.All : [])
            {
                if (there.Any(a => a.Contains(n.At.Row, n.At.Col)) && front.Notes.At(n.At.Row, n.At.Col)?.AllText != n.AllText)
                {
                    var isCounted = contents && sheet.Cells.Get(n.At.Row, n.At.Col) is { IsBlank: false } cell && !HoldTheSame(front.Cells.Get(n.At.Row, n.At.Col), cell, n.At.Row, n.At.Col);
                    count += isCounted ? 0 : 1;
                    if (first is null)
                    {
                        (first, note) = (n.At, n.AllText);
                    }
                }
            }
            foreach (var m in loses.HasFlag(Loses.IntoMerges) && sheet.Merges.Count > 0 ? sheet.Merges : [])
            {
                if (areas.Any(a => a.Overlaps(m)) && !areas.Any(a => a.Contains(m.Row1, m.Col1)) && sheet.Cells.Get(m.Row1, m.Col1) is { IsBlank: false })
                {
                    count++;
                    first ??= m.TopLeft;
                }
            }
            if (first is { } at)
            {
                found.Add(new OtherContent(sheet, count, at, note ?? Shown(sheet, at.Row, at.Col)) { IsNote = note is not null });
            }
        }
        return found;

        // A row a filter hides on the sheet in front stays there, whatever is done to the rows around it; on the others it would go.
        bool IsKept(int row, int col) => !ReferenceEquals(here, areas) && !here.Any(a => a.Contains(row, col));
    }

    /// <summary>Deleting rows leaves those that a filter hides. Where that are others than on the sheet in front, the sheets would no longer fit together afterwards.</summary>
    public void CheckRowsAlike(Sheet front, Area rows)
    {
        var hidden = _together.Count > 1 ? HiddenOn(front) : [];
        foreach (var sheet in _together.Where(s => s != front))
        {
            if (!HiddenOn(sheet).SequenceEqual(hidden))
            {
                throw new EditRefusedException("refused.togetherFilter", sheet.Name);
            }
        }

        List<int> HiddenOn(Sheet s) => [.. s.Cells.Rows(rows.Row1, rows.Row2).Where(r => r.Data.Props.Hidden && s.IsFilteredRow(r.Row)).Select(r => r.Row)];
    }

    /// <summary>The same for a text that is typed into one cell. A sheet where just that stands already loses nothing.</summary>
    public IReadOnlyList<OtherContent> OtherContentUnder(Sheet front, int row, int col, string text)
    {
        var here = OwnerOf(front, row, col);
        var found = new List<OtherContent>();
        // A formula that fills its column does so on the others, too.
        var fills = IsFormula(text) && FillsColumn(front, here.Row, here.Col) is not null;
        foreach (var sheet in _together.Where(s => s != front))
        {
            var at = OwnerOf(sheet, row, col);
            if (fills && FillsColumn(sheet, at.Row, at.Col) is var (table, _) && table.DataArea is var data)
            {
                var others = sheet.Cells.In(data with { Col1 = at.Col, Col2 = at.Col }).Where(c => !c.Cell.IsBlank && !HoldTheSame(front.Cells.Get(c.Row, c.Col), c.Cell, c.Row, c.Col)).ToList();
                if (others.Count > 0)
                {
                    found.Add(new OtherContent(sheet, others.Count, new CellPos(others[0].Row, others[0].Col), Shown(sheet, others[0].Row, others[0].Col)));
                }
                continue;
            }
            if (sheet.Cells.Get(at.Row, at.Col) is { IsBlank: false } cell && !HoldTheSame(front.Cells.Get(here.Row, here.Col), cell, at.Row, at.Col) && EditText(sheet, at.Row, at.Col) != text)
            {
                found.Add(new OtherContent(sheet, 1, at, Shown(sheet, at.Row, at.Col)));
            }
        }
        return found;
    }

    private static CellPos OwnerOf(Sheet sheet, int row, int col) => sheet.MergeAt(row, col)?.TopLeft ?? new CellPos(row, col);

    private static bool HoldTheSame(Cell? a, Cell b, int row, int col) => a is not null && (a.Formula, b.Formula) switch
    {
        (null, null) => a.Constant.Equals(b.Constant),
        ({ } f, { } g) => ReferenceEquals(f, g) || f.FileText(row, col) == g.FileText(row, col),
        _ => false,
    };

    /// <summary>Throws what would be wrong with a typed text, before anything else is asked about it.</summary>
    public void CheckTyped(Sheet sheet, int row, int col, string text)
    {
        if (IsFormula(text))
        {
            Read(sheet, row, col, text, true);
        }
    }

    /// <summary>The cells that would get new content by pasting; it may be a little more than that.</summary>
    public static Area PasteTarget(Clip clip, Area selection, PasteHow how)
    {
        var turned = how.Turned && !how.Linked;
        var rows = clip.IsCut || how.Linked ? clip.Area.Rows : clip.Area.Rows - clip.Hidden.Count(r => r >= clip.Area.Row1 && r <= clip.Area.Row2);
        var (down, across) = turned ? (clip.Area.Cols, Math.Max(1, rows)) : (Math.Max(1, rows), clip.Area.Cols);
        int height = !clip.IsCut && selection.Rows > down && selection.Rows % down == 0 ? selection.Rows : down, width = !clip.IsCut && selection.Cols > across && selection.Cols % across == 0 ? selection.Cols : across;
        return new Area(selection.Row1, selection.Col1, Math.Min(A1.MaxRows - 1, selection.Row1 + height - 1), Math.Min(A1.MaxCols - 1, selection.Col1 + width - 1));
    }

    /// <summary>Gives the other sheets the same cells as the one in front has there, with everything that belongs to them.</summary>
    public void CopyToOthers(Sheet front, Area area)
    {
        var clip = Copy(front, area);
        // Rows a filter hides go along: left out, all that is below them would come into the wrong rows.
        clip.Hidden.Clear();
        OnEach(front, area, sheet =>
        {
            if (sheet != front)
            {
                Paste(clip, sheet, area, new PasteHow());
            }
        });
    }
}
