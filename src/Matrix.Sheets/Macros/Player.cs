// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.Macros;

/// <summary>What only the screen knows: how much room a text takes, and where on a sheet something lies.</summary>
public interface ILayout
{
    /// <summary>In characters; null when there is nothing in the column.</summary>
    double? BestWidth(Sheet sheet, int col);

    /// <summary>The place that begins in the same cell and is as large as the one given, whatever the rows and columns are like.</summary>
    DrawingPlace Place(Sheet sheet, DrawingPlace place);

    /// <summary>How large something on the sheet is with the rows and columns as they are now, in EMU.</summary>
    (double X, double Y) SizeOf(Sheet sheet, Files.Drawing drawing);

    /// <summary>Where many things on the sheet lie, in the same order; in EMU, counted from the corner of the sheet.</summary>
    IReadOnlyList<Shapes.ShapeBox> BoxesOf(Sheet sheet, IReadOnlyList<Files.Drawing> drawings);

    /// <summary>Where a cell begins, counted from the corner of the sheet, in EMU.</summary>
    (double X, double Y) CornerOf(Sheet sheet, int row, int col);

    /// <summary>How high rows are now, in EMU: one without a height of its own is as high as what stands in it.</summary>
    IReadOnlyList<double> HeightsOf(Sheet sheet, IReadOnlyList<int> rows);

    /// <summary>The places of many boxes, by the cells they lie on; everything in EMU.</summary>
    IReadOnlyList<DrawingPlace> PlacesOf(Sheet sheet, IReadOnlyList<Shapes.ShapeBox> boxes);

    /// <summary>The place of a box on the sheet, by the cells it lies on; everything in EMU.</summary>
    DrawingPlace PlaceOf(Sheet sheet, (double X, double Y) corner, (double X, double Y) size);
}

/// <summary>A step could not be done; everything before it has been taken back.</summary>
/// <param name="index">Which one, from 0.</param>
/// <param name="cause">Why.</param>
public sealed class PlayStoppedException(int index, Exception cause) : Exception(cause.Message, cause)
{
    public int Index { get; } = index;
}

/// <summary>
/// Does the steps of a recording again, one after the other, as a single step of the history. It works with the
/// <see cref="Editor"/> of one workbook and has no way to anything else.
/// </summary>
public sealed class Player
{
    /// <summary>Each of them takes some memory until it can no longer be undone; this many take about half a gigabyte.</summary>
    internal const int MostChanges = 10_000_000;

    private readonly Recording _recording;
    private readonly Dictionary<string, Sheet> _sheets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(Sheet Sheet, string Name), string> _objects = [];
    private readonly Dictionary<KnownList, (int Longer, int Wider)> _growth = [];
    private readonly FreshCells _fresh = new();
    private readonly CultureInfo _culture;
    private readonly (int Down, int Right) _offset;
    private readonly Sheet? _home;
    private readonly List<(Sheet Sheet, Area Area)> _touched = [];
    private readonly bool _inside;
    private bool _isOver;

    /// <summary>Begins to play; <see cref="Finish"/> or <see cref="Cancel"/> has to follow.</summary>
    /// <param name="editor">The workbook.</param>
    /// <param name="recording">What is played.</param>
    /// <param name="sheet">The sheet in front.</param>
    /// <param name="cell">The selected cell.</param>
    /// <param name="layout">The screen, if there is one.</param>
    /// <param name="inside">It is a part of something larger, which also takes everything back if need be.</param>
    public Player(Editor editor, Recording recording, Sheet sheet, CellPos cell, ILayout? layout = null, bool inside = false)
    {
        _inside = inside;
        if (editor.Recorder is not null)
        {
            throw new InvalidOperationException("Recording is still going on.");
        }
        (Editor, _recording, Layout, _culture) = (editor, recording, layout, editor.Book.Culture);
        if (recording.Where != PlayWhere.SamePlace)
        {
            if (!sheet.IsWorksheet)
            {
                throw new EditRefusedException("refused.notWorksheet");
            }
            _home = _sheets[recording.Home] = sheet;
            if (recording.Where == PlayWhere.FromCell)
            {
                _offset = (cell.Row - recording.Start.Row, cell.Col - recording.Start.Col);
            }
        }
        if (!inside)
        {
            Book.History.StartGroup("undo.play", new Editor.Place(sheet, Area.Of(cell.Row, cell.Col)));
        }
        Book.Fresh = _fresh;
    }

    public Editor Editor { get; }

    public Workbook Book => Editor.Book;

    public ILayout? Layout { get; }

    public int Count => _recording.Steps.Count;

    /// <summary>More changes than this are not made at once (tests set it lower).</summary>
    internal int Limit { get; init; } = MostChanges;

    /// <summary>For one step: a list of a million rows is sorted in a fraction of it.</summary>
    internal TimeSpan StepTime { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>It is a part of a macro.</summary>
    internal bool IsInside => _inside;

    /// <summary>How many steps are done.</summary>
    public int Done { get; private set; }

    /// <summary>The sheet the last step was done on, or the one it has made: there the user sees what has come of it.</summary>
    public Sheet? LastSheet { get; private set; }

    /// <summary>The cells something was put into, as far as the steps say; not more than a few hundred places.</summary>
    public IReadOnlyList<(Sheet Sheet, Area Area)> Touched => _touched;

    /// <summary>How many cells that held something hold something else now.</summary>
    public int Overwritten => _fresh.Overwritten;

    /// <summary>Does the next step; false when there is none left. When it cannot be done, all of them are taken back.</summary>
    public bool Next()
    {
        if (_isOver || Done >= Count)
        {
            return false;
        }
        var step = _recording.Steps[Done];
        _growth.Clear();
        _fresh.Counts = step.Overwrites;
        // Inside of a macro there is a guard already.
        var guard = _inside ? null : new WorkGuard { MostStepTime = StepTime, MostTime = StepTime, MostBytes = 3_000_000_000 };
        var fenced = Editor.IsFenced;
        Editor.IsFenced = true;
        guard?.Enter();
        try
        {
            Book.Culture = CultureInfo.GetCultureInfo(step.Language == "hu" ? "hu-HU" : "en-US");
            _made = null;
            step.Play(this);
            if (guard is not null)
            {
                // What the new formulas give is worked out while the guard is on watch, not when all is done.
                Book.Settle();
                if (guard.Over is { } limit)
                {
                    throw new WorkStoppedException(limit);
                }
            }
            if (Book.History.GroupSize > Limit)
            {
                throw new EditRefusedException("refused.macroLarge");
            }
            LastSheet = _made ?? (step is SkippedStep ? null : Find(step.On)) ?? LastSheet;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Of a recording changed by hand anything may come; it must not leave anything half done.
            var index = Done;
            Book.Culture = _culture;
            guard?.Leave();
            if (guard?.Over is not null)
            {
                // Some results were broken off as well: all of them are worked out anew once everything is taken back.
                Book.Calculator.StructureChanged();
            }
            Cancel();
            throw new PlayStoppedException(index, e);
        }
        finally
        {
            Book.Culture = _culture;
            Editor.IsFenced = fenced;
            guard?.Leave();
        }
        Done++;
        return true;
    }

    /// <summary>Makes one step of all that was done; false when nothing has changed.</summary>
    public bool Finish()
    {
        if (_isOver)
        {
            return false;
        }
        End();
        return _inside || Book.History.EndGroup();
    }

    /// <summary>Takes everything back.</summary>
    public void Cancel()
    {
        if (!_isOver)
        {
            End();
            if (!_inside)
            {
                Book.History.CancelGroup();
            }
        }
    }

    private void End()
    {
        _isOver = true;
        Book.Fresh = null;
    }

    /// <summary>Plays everything at once.</summary>
    public bool PlayAll()
    {
        while (Next())
        {
        }
        return Finish();
    }

    // ---- Where the places of the recording are now ----

    internal Sheet Sheet(MacroStep step) => SheetOf(step.On);

    internal Sheet SheetOf(string name) => Find(name) ?? throw new EditRefusedException("refused.macroSheet", name);

    /// <summary>What a sheet of the recording is called now; null when there is none.</summary>
    internal string? NameNow(string name) => Find(name)?.Name;

    private Sheet? Find(string name) => _sheets.TryGetValue(name, out var known) && Book.Sheets.Contains(known) ? known : _recording.FindSheet(Book, name);

    internal (Sheet Sheet, IReadOnlyList<Area> Areas) Places(MacroStep step) => (Sheet(step), [.. step.At.Select(a => Place(step, step.On, a).Area)]);

    /// <summary>The first of the places.</summary>
    internal (Sheet Sheet, Area Area) Place(MacroStep step) => Place(step, step.On, step.At[0]);

    /// <param name="step">The step.</param>
    /// <param name="on">The sheet at that time.</param>
    /// <param name="area">The cells at that time.</param>
    /// <param name="wider">They become wider with their list.</param>
    internal (Sheet Sheet, Area Area) Place(MacroStep step, string on, Area area, bool wider = true)
    {
        var sheet = SheetOf(on);
        var now = Now(step, on, sheet, area, default, wider) ?? throw new EditRefusedException("refused.macroEdge");
        if (step.Overwrites && on == step.On && _touched.Count < 300)
        {
            _touched.Add((sheet, now));
        }
        return (sheet, now);
    }

    private (int Down, int Right) OffsetOn(Sheet sheet) => sheet == _home ? _offset : default;

    /// <summary>The cells meant now: moved, when the steps begin somewhere else, and along with their list. Null beyond the edge of the sheet.</summary>
    private Area? Now(MacroStep step, string on, Sheet sheet, Area a, (bool R1, bool C1, bool R2, bool C2) stays, bool wider = true)
    {
        var (down, right) = OffsetOn(sheet);
        int top = stays.R1 ? 0 : down, bottom = stays.R2 ? 0 : down, left = stays.C1 ? 0 : right, end = stays.C2 ? 0 : right;
        if (step.Follows && !((stays.R1 || stays.R2 || stays.C1 || stays.C2) && (down != 0 || right != 0)))
        {
            foreach (var list in step.Lists.Where(l => string.Equals(l.On, on, StringComparison.OrdinalIgnoreCase)))
            {
                if (FreshCells.Concerns(a, list.Area))
                {
                    var (longer, broader) = GrowthOf(list, sheet);
                    var by = FreshCells.Follow(a, list.Area, longer, broader);
                    (top, bottom, end) = (top + by.Top, bottom + by.Bottom, end + (wider ? by.Right : 0));
                    break;
                }
            }
        }
        if (!a.IsWholeCols)
        {
            a = a with { Row1 = a.Row1 + top, Row2 = Math.Max(a.Row1 + top, a.Row2 + bottom) };
        }
        if (!a.IsWholeRows)
        {
            a = a with { Col1 = a.Col1 + left, Col2 = Math.Max(a.Col1 + left, a.Col2 + end) };
        }
        return a.Row1 >= 0 && a.Col1 >= 0 && a.Row2 < A1.MaxRows && a.Col2 < A1.MaxCols ? a : null;
    }

    /// <summary>How much longer and wider a list is than it was at that time; nothing when it is not there.</summary>
    private (int Longer, int Wider) GrowthOf(KnownList list, Sheet sheet)
    {
        if (!_growth.TryGetValue(list, out var growth))
        {
            var (down, right) = OffsetOn(sheet);
            var then = list.Area.Move(down, right);
            growth = then.Row1 >= 0 && then.Col1 >= 0 && _fresh.ListAt(Editor, sheet, then.Row1, then.Col1) is { } now && now.TopLeft == then.TopLeft ? (now.Row2 - then.Row2, now.Col2 - then.Col2) : default;
            _growth[list] = growth;
        }
        return growth;
    }

    internal ListPlace List(MacroStep step, bool header)
    {
        var (sheet, area) = Place(step);
        return new ListPlace(sheet, area, header);
    }

    /// <summary>The column of that name; without a name the one in the same place.</summary>
    internal int Column(ListPlace list, ColumnRef c)
    {
        if (c.Name is not { } name || !list.Header)
        {
            return c.At < list.Area.Cols ? c.At : throw new EditRefusedException("refused.macroColumn", c.Name ?? A1.Col(list.Area.Col1 + c.At));
        }
        bool Is(int i) => i < list.Area.Cols && string.Equals(Editor.Shown(list.Sheet, list.Area.Row1, list.Area.Col1 + i).Trim(), name, StringComparison.CurrentCultureIgnoreCase);
        return Is(c.At) ? c.At : Enumerable.Range(0, list.Area.Cols).Where(Is).Cast<int?>().FirstOrDefault() ?? throw new EditRefusedException("refused.macroColumn", name);
    }

    internal TableInfo Table(MacroStep step)
    {
        var (sheet, area) = Place(step);
        return Book.TableAt(sheet, area.Row1, area.Col1) ?? throw new EditRefusedException("refused.macroTable", A1.Range(area));
    }

    /// <summary>The pivot table in that place; where there is only one on the sheet, that one.</summary>
    internal PivotTable Pivot(MacroStep step)
    {
        var (sheet, area) = Place(step);
        return sheet.Pivots.All.FirstOrDefault(p => p.Overlaps(area)) ?? (sheet.Pivots.All is [var only] ? only : throw new EditRefusedException("refused.macroPivot", A1.Range(area)));
    }

    internal Drawing Object(ObjectStep step)
    {
        var sheet = Sheet(step);
        return Find(sheet, step.Name) ?? throw new EditRefusedException("refused.macroObject", step.Name);
    }

    /// <summary>Something on another sheet of the recording than the one the step is about.</summary>
    internal (Sheet Sheet, Drawing Drawing) Object(string on, string called)
    {
        var sheet = SheetOf(on);
        return (sheet, Find(sheet, called) ?? throw new EditRefusedException("refused.macroObject", called));
    }

    /// <summary>Many of them at once: the drawings of the sheet are gone through only once.</summary>
    internal IReadOnlyList<Drawing> Objects(string on, IReadOnlyList<string> called)
    {
        var sheet = SheetOf(on);
        var all = Drawing.Of(sheet);
        var known = all.DistinctBy(d => d.Name).ToDictionary(d => d.Name);
        return [.. called.Select(name => ObjectNow(sheet, name) is var now && known.TryGetValue(now, out var d) ? d : all.Find(x => Editor.IsSameName(x.Name, now)) ?? throw new EditRefusedException("refused.macroObject", name))];
    }

    /// <summary>What something is called now that had this name when the steps were recorded.</summary>
    private string ObjectNow(Sheet sheet, string called) => _objects.TryGetValue((sheet, called), out var now) ? now
        : _objects.Where(o => o.Key.Item1 == sheet && Editor.IsSameName(o.Key.Item2, called)).Select(o => o.Value).FirstOrDefault() ?? called;

    /// <summary>What is meant by a name; a diagram of words changes its name with its form.</summary>
    internal Drawing? Find(Sheet sheet, string called) => ObjectNow(sheet, called) is var name && Drawing.Of(sheet) is var all ? all.Find(d => d.Name == name) ?? all.Find(d => Editor.IsSameName(d.Name, name)) : null;

    internal string Axis(ObjectStep step, int axis) => Chart.Of(Sheet(step), Object(step))?.Axes.ElementAtOrDefault(axis)?.Id ?? throw new EditRefusedException("refused.macroObject", step.Name);

    /// <summary>Where something is laid: from the same cell on, and as large as it was.</summary>
    internal DrawingPlace PlaceNow(MacroStep step, DrawingPlace place, bool sized)
    {
        var sheet = Sheet(step);
        var (down, right) = OffsetOn(sheet);
        CellPos Moved(CellPos p) => new(Math.Clamp(p.Row + down, 0, A1.MaxRows - 1), Math.Clamp(p.Col + right, 0, A1.MaxCols - 1));
        place = place with { From = Moved(place.From), To = Moved(place.To) };
        return Layout?.Place(sheet, place) ?? place;
    }

    // ---- What was made on the way ----

    /// <summary>A sheet a step has made, by the name it got when the step was recorded.</summary>
    internal void Made(string name, Sheet sheet) => _sheets[name] = _made = sheet;

    private Sheet? _made;

    internal void MadeTable(string name, TableInfo table) => _tables[name] = table.Name;

    internal void MadeObject(Sheet sheet, string name, string? now)
    {
        if (now is not null)
        {
            _objects[(sheet, name)] = now;
        }
    }

    // ---- Formulas ----

    /// <summary>
    /// A formula as it has to be written now. References that are not fixed go along with the cell as in a copied one,
    /// those to the end of a list go to its new end, and sheets and tables made on the way get the names they have now.
    /// </summary>
    /// <param name="step">The step it belongs to.</param>
    /// <param name="text">As it was typed; anything but a formula stays as it is.</param>
    /// <param name="from">The cell it was typed for.</param>
    /// <param name="to">The cell it is written for now.</param>
    internal string Formula(MacroStep step, string text, CellPos from, CellPos to)
    {
        if (text.Length < 2 || text[0] is not ('=' or '+' or '-') || !Parser.TryParse(text[0] == '-' ? text : text[1..], Editor.Syntax, from.Row, from.Col, out var tree) || tree is null
            || text[0] != '=' && !Rewriter.Any(tree, n => n is AreaNode or CallNode or TableNode))
        {
            return text;
        }
        SheetSpec? Spec(SheetSpec? s) => s is not { Book: null, IsDeleted: false } ? s : new SheetSpec(NameNow(s.Name) ?? s.Name, s.Last is { } last ? NameNow(last) ?? last : null);
        var now = Rewriter.Rewrite(tree, node =>
        {
            switch (node)
            {
                case AreaNode { Sheet: null or { Book: null, Last: null, IsDeleted: false } } a:
                    var on = a.Sheet?.Name ?? step.On;
                    var stays = (a.Row1.Abs, a.Col1.Abs, a.Row2.Abs, a.Col2.Abs);
                    if (a.At(from.Row, from.Col) is not { } area || NameNow(on) is not { } name)
                    {
                        return a;
                    }
                    return Now(step, on, Book.FindSheet(name)!, area, stays) is { } there ? AreaNode.From(Spec(a.Sheet), there, a.Shape, stays, to.Row, to.Col) : new ErrorNode(ErrorCode.Ref);
                case AreaNode a when Spec(a.Sheet) != a.Sheet:
                    return a with { Sheet = Spec(a.Sheet) };
                case NameNode n when Spec(n.Sheet) != n.Sheet:
                    return n with { Sheet = Spec(n.Sheet) };
                case TableNode { Table.Length: > 0 } t:
                    return t with { Table = TableNow(step, t.Table) };
                default:
                    return node;
            }
        });
        return "=" + Printer.Print(now, Editor.Syntax, to.Row, to.Col);
    }

    private string TableNow(MacroStep step, string name)
    {
        if (_tables.TryGetValue(name, out var made))
        {
            return made;
        }
        // On another sheet the table in the same place is meant.
        if (step.Tables.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) is { } known && _sheets.TryGetValue(known.On, out var sheet) && Book.Sheets.Contains(sheet))
        {
            var (down, right) = OffsetOn(sheet);
            if (Book.TableAt(sheet, known.At.Row + down, known.At.Col + right) is { } table)
            {
                return table.Name;
            }
        }
        return name;
    }
}
