// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Sheets.Macros;

/// <summary>The commands of the language; each is a command of the <see cref="Editor"/>.</summary>
public sealed partial class MacroRunner
{
    /// <summary>More cells than this are not taken one by one.</summary>
    private const long MostCells = 3_000_000;

    /// <summary>What a command changes, with the results up to date before it: some of them look at what is in the cells.</summary>
    private void Do(Sheet sheet, Area area, Action action)
    {
        Refresh();
        action();
        Touch(sheet, area);
    }

    private static Area Bounded(Area area) => area.IsWholeCols || area.IsWholeRows || area.Count <= MostCells ? area : throw new EditRefusedException("refused.tooMany");

    /// <summary>The areas of an expression, by sheet.</summary>
    private void OnEach(MacroExpression x, Action<Sheet, List<Area>> action)
    {
        foreach (var on in Places(x).Areas.GroupBy(a => a.Sheet))
        {
            var areas = on.Select(a => Bounded(a.Area)).ToList();
            Do(on.Key, areas[0], () => action(on.Key, areas));
        }
    }

    internal void Say(MacroExpression x)
    {
        var text = Here.ToText(Here.One(Value(x)) is { IsError: true } e ? ErrorName(e.Error) : Single(x)).Text;
        if (_messages.Count < MostMessages)
        {
            _messages.Add(text.Length > 1000 ? text[..1000] + "…" : text);
        }
    }

    internal void Clear(MacroExpression x, bool contents) => OnEach(x, (sheet, areas) => Editor.Clear(sheet, areas, contents, !contents));

    // ---- Formulas ----

    internal void Formula(MacroExpression target, MacroExpression x)
    {
        foreach (var (sheet, area) in Places(target).Areas)
        {
            var host = area.TopLeft;
            var tree = Written(x, sheet, host);
            if (MacroFence.Find(tree, Book, sheet, _ => false) is { } barrier)
            {
                throw new MacroRefusedException(barrier.Key, barrier.What, barrier.Inner ?? "");
            }
            var text = "=" + Printer.Print(tree, Editor.Syntax, host.Row, host.Col);
            Do(sheet, area, () =>
            {
                if (area.IsSingle)
                {
                    Editor.SetInput(sheet, host.Row, host.Col, text);
                }
                else
                {
                    Editor.SetInputs(sheet, [area], host, text);
                }
            });
        }
    }

    /// <summary>
    /// A formula as it is to stand in a cell: variables have become values, places that were to be worked out are references,
    /// and what is not fixed counts from the cell it is written for.
    /// </summary>
    private Node Written(MacroExpression x, Sheet sheet, CellPos host)
    {
        Node Value(CellValue v) => v.Kind switch
        {
            ValueKind.Number => v.Number < 0 ? new ParenNode(new UnaryNode('-', new NumberNode(-v.Number))) : new NumberNode(v.Number),
            ValueKind.Text => new TextNode(v.Text),
            ValueKind.Bool => new BoolNode(v.Bool),
            ValueKind.Error => new ErrorNode(v.Error),
            _ => new TextNode(""),
        };
        Refresh();
        CheckSheets(x);
        return Rewriter.Rewrite(WithPlaces(x.Node), node =>
        {
            switch (node)
            {
                case AreaNode a:
                    // Without a sheet the one of the macro is meant, even when the formula goes to another one.
                    return a.At(0, 0) is { } area ? AreaNode.From(a.Sheet ?? (sheet == _sheet ? null : new SheetSpec(_sheet.Name)), area, a.Shape, (a.Row1.Abs, a.Col1.Abs, a.Row2.Abs, a.Col2.Abs), host.Row, host.Col) : new ErrorNode(ErrorCode.Ref);
                case NameNode { Sheet: null } n when !x.Bound.Contains(n.Name) && _program.IndexOf(n.Name) is >= 0 and var variable:
                    var v = _variables[variable].Value;
                    if (v.Ref is { IsSimple: true } cells)
                    {
                        return AreaNode.From(cells.Sheet == sheet ? null : new SheetSpec(cells.Sheet.Name), cells.Area, cells.IsSingle ? AreaShape.Cell : cells.Area.IsWholeCols ? AreaShape.Cols : cells.Area.IsWholeRows ? AreaShape.Rows : AreaShape.Range, (true, true, true, true), host.Row, host.Col);
                    }
                    if (v.Array is { Data.Length: <= 1000 } values && !values.Data.Any(i => i.IsEmpty))
                    {
                        var items = new CellValue[values.Rows, values.Cols];
                        for (var i = 0; i < values.Data.Length; i++)
                        {
                            items[i / values.Cols, i % values.Cols] = values.Data[i];
                        }
                        return new ArrayNode(items);
                    }
                    return v.IsSingle ? Value(v.Single) : throw new MacroRefusedException("macro.stop.inFormula", n.Name);
                case CallNode { Function: null } c when !x.Bound.Contains(c.Name) && _program.IndexOf(c.Name) >= 0:
                    throw new MacroRefusedException("macro.stop.inFormula", c.Name);
                default:
                    return node;
            }
        });
    }

    // ---- Moving cells about ----

    internal void Copy(MacroExpression from, MacroExpression to, bool move, PasteWhat what, bool turned)
    {
        var ((sheet, source), (on, target)) = (Place(from), Place(to));
        Do(on, target, () => Editor.Paste(move ? Editor.Cut(sheet, source) : Editor.Copy(sheet, source), on, target, what, turned));
    }

    internal void Fill(MacroExpression from, MacroExpression until)
    {
        var ((sheet, source), (on, end)) = (Place(from), Place(until));
        if (on != sheet)
        {
            throw new MacroRefusedException("macro.stop.sameSheet");
        }
        var whole = Bounded(source.Union(end));
        if (whole.Rows > source.Rows && whole.Cols > source.Cols)
        {
            // First to the side, then down, as it is done with the mouse.
            var wide = whole with { Row1 = source.Row1, Row2 = source.Row2 };
            Do(sheet, whole, () => Editor.Fill(sheet, source, wide));
            source = wide;
        }
        Do(sheet, whole, () => Editor.Fill(sheet, source, whole));
    }

    internal void Lines(MacroExpression x, bool rows, bool insert)
    {
        var (sheet, area) = LinesOf(x, rows);
        var (first, count) = rows ? (area.Row1, area.Rows) : (area.Col1, area.Cols);
        Do(sheet, area, () =>
        {
            switch (rows, insert)
            {
                case (true, true):
                    Editor.InsertRows(sheet, first, count);
                    break;
                case (true, false):
                    Editor.DeleteRows(sheet, first, count);
                    break;
                case (false, true):
                    Editor.InsertCols(sheet, first, count);
                    break;
                default:
                    Editor.DeleteCols(sheet, first, count);
                    break;
            }
        });
    }

    /// <summary>Rows (or columns): given as such, by cells in them, or by a number.</summary>
    private (Sheet Sheet, Area Area) LinesOf(MacroExpression x, bool rows)
    {
        if (Run(x).Ref is { } r)
        {
            var (sheet, area) = r.IsSimple ? (r.Sheet, r.Area) : throw new MacroRefusedException("macro.stop.oneArea");
            return (sheet, rows ? new Area(area.Row1, 0, area.Row2, A1.MaxCols - 1) : new Area(0, area.Col1, A1.MaxRows - 1, area.Col2));
        }
        var n = Math.Floor(Number(x));
        if (n < 1 || n > (rows ? A1.MaxRows : A1.MaxCols))
        {
            throw new MacroRefusedException("macro.stop.place");
        }
        var i = (int)n - 1;
        return (_sheet, rows ? new Area(i, 0, i, A1.MaxCols - 1) : new Area(0, i, A1.MaxRows - 1, i));
    }

    internal void Hide(MacroExpression x, bool hidden)
    {
        var (sheet, area) = Run(x).Ref is { IsSimple: true } r ? (r.Sheet, r.Area) : LinesOf(x, true);
        if (!area.IsWholeCols && !area.IsWholeRows)
        {
            throw new MacroRefusedException("macro.stop.lines");
        }
        Do(sheet, area, () =>
        {
            if (area.IsWholeRows)
            {
                Editor.HideRows(sheet, area.Row1, area.Row2, hidden);
            }
            else
            {
                Editor.HideCols(sheet, area.Col1, area.Col2, hidden);
            }
        });
    }

    internal void Size(MacroExpression x, MacroExpression? size, bool rows)
    {
        var (sheet, area) = LinesOf(x, rows);
        double? to = size is null ? null : Number(size);
        if (to is < 0 or > 409 || to > 255 && !rows)
        {
            throw new MacroRefusedException("macro.stop.number", to.Value);
        }
        Do(sheet, area, () =>
        {
            if (rows)
            {
                Editor.SetHeight(sheet, area.Row1, area.Row2, to);
            }
            else if (to is null)
            {
                Editor.FitWidth(sheet, area.Col1, Math.Min(area.Col2, Math.Max(area.Col1, sheet.UsedArea.Col2)), c => _layout?.BestWidth(sheet, c));
            }
            else
            {
                Editor.SetWidth(sheet, area.Col1, area.Col2, to);
            }
        });
    }

    // ---- Lists ----

    private ListPlace List(MacroExpression x)
    {
        Refresh();
        var (sheet, area) = Place(x);
        return sheet.IsWorksheet ? Editor.ListAt(sheet, area) : throw new EditRefusedException("refused.notWorksheet");
    }

    /// <summary>The number of a column in a list, from 0: by what is written above it, by its letters or by its number.</summary>
    private int Column(ref ListPlace list, MacroExpression x)
    {
        var area = list.Area;
        if (x.Node is AreaNode { Shape: AreaShape.Cols } letters && letters.At(0, 0) is { } column)
        {
            return column.Col1 >= area.Col1 && column.Col1 <= area.Col2 ? column.Col1 - area.Col1 : throw new EditRefusedException("refused.macroColumn", A1.Col(column.Col1));
        }
        var v = Single(x);
        if (v.IsNumber)
        {
            return v.Number >= 1 && v.Number <= area.Cols ? (int)v.Number - 1 : throw new EditRefusedException("refused.macroColumn", Here.ToText(v).Text);
        }
        var sheet = list.Sheet;
        var name = Here.ToText(v).Text.Trim();
        for (var i = 0; i < area.Cols; i++)
        {
            if (string.Equals(Editor.Shown(sheet, area.Row1, area.Col1 + i).Trim(), name, StringComparison.CurrentCultureIgnoreCase))
            {
                // Whoever names a column by its header has one.
                list = list with { Header = true };
                return i;
            }
        }
        throw new EditRefusedException("refused.macroColumn", name);
    }

    internal void Sort(MacroExpression x, List<(MacroExpression Column, bool Descending)> by)
    {
        var list = List(x);
        var keys = new List<SortKey>();
        foreach (var (column, descending) in by)
        {
            keys.Add(new SortKey(Column(ref list, column), descending));
        }
        Do(list.Sheet, list.Area, () => Editor.Sort(list.Sheet, list.Area, keys, list.Header));
    }

    internal void Filter(MacroExpression x, List<(MacroExpression Column, string Operator, MacroExpression Value)> rules)
    {
        var list = List(x);
        var sheet = list.Sheet;
        var chosen = rules.Select(r => (At: Column(ref list, r.Column), Rule: new FilterRule(r.Operator, Text(r.Value)))).GroupBy(r => r.At).ToList();
        if (chosen.Any(c => c.Count() > 2))
        {
            throw new MacroRefusedException("macro.stop.rules");
        }
        Do(sheet, list.Area, () =>
        {
            // Every filter command begins with all rows, so it means the same whatever was filtered before.
            var table = Book.TableAt(sheet, list.Area.Row1, list.Area.Col1);
            if (sheet.Filters.FirstOrDefault(f => f.Table?.Part == table?.Part) is { Filter: not null })
            {
                Editor.ToggleFilter(sheet, list.Area);
            }
            Editor.ToggleFilter(sheet, list.Area);
            foreach (var column in chosen)
            {
                var filter = sheet.Filters.First(f => f.Table?.Part == table?.Part);
                Editor.SetFilter(sheet, filter.Area, filter.Table, column.Key, new FilterChoice { Rules = [.. column.Select(c => c.Rule)] });
            }
        });
    }

    internal void ShowAll()
    {
        if (_sheet.Filters.Any())
        {
            Do(_sheet, Area.Of(0, 0), () => Editor.ShowAll(_sheet));
        }
    }

    internal void FilterOff()
    {
        foreach (var f in _sheet.Filters.ToList())
        {
            Do(_sheet, f.Area, () => Editor.ToggleFilter(_sheet, f.Area));
        }
    }

    // ---- Looks ----

    internal void Look(MacroExpression x, MacroLook look) => OnEach(x, (sheet, areas) =>
    {
        if (look.Change != new StyleChange())
        {
            Editor.SetStyle(sheet, areas, look.Change);
        }
        if (look.Border is { } border)
        {
            Editor.SetBorders(sheet, areas, border);
        }
    });

    internal void NumberFormat(MacroExpression x, MacroExpression format)
    {
        var text = Text(format);
        var code = MacroWords.FormatCode(text, Book.Culture) ?? throw new MacroRefusedException("macro.stop.format", text);
        OnEach(x, (sheet, areas) => Editor.SetStyle(sheet, areas, new StyleChange { Format = code }));
    }

    internal void Merge(MacroExpression x, bool merge)
    {
        var (sheet, area) = Place(x);
        Do(sheet, Bounded(area), () =>
        {
            if (merge)
            {
                Editor.Merge(sheet, area, true);
            }
            else
            {
                Editor.Unmerge(sheet, area);
            }
        });
    }

    internal void Note(MacroExpression x, MacroExpression text)
    {
        var (sheet, area) = Place(x);
        var note = Text(text);
        Do(sheet, area, () =>
        {
            if (note.Length == 0)
            {
                Editor.DeleteNotes(sheet, [area]);
            }
            else
            {
                Editor.SetNote(sheet, area.TopLeft, note);
            }
        });
    }

    internal void Freeze(MacroExpression x)
    {
        var (sheet, area) = Place(x);
        if (area.Row1 > 1000 || area.Col1 > 1000)
        {
            throw new MacroRefusedException("macro.stop.place");
        }
        Do(sheet, area, () => Editor.Freeze(sheet, area.Row1, area.IsWholeRows ? 0 : area.Col1));
    }

    // ---- Sheets ----

    private Sheet SheetOf(MacroExpression x)
    {
        var name = Text(x);
        return Book.FindSheet(name) is { IsWorksheet: true } sheet ? sheet : throw new EditRefusedException("refused.macroSheet", name);
    }

    internal void GoTo(MacroExpression x) => _sheet = SheetOf(x);

    private string NameFor(MacroExpression x, Sheet? own)
    {
        var name = Text(x);
        return Editor.SheetNameProblem(Book, name, own) is { } problem ? throw new EditRefusedException(problem) : name;
    }

    internal void NewSheet(MacroExpression x)
    {
        var name = NameFor(x, null);
        if (Book.Sheets.Count >= 1000)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        Refresh();
        _sheet = Editor.AddSheet(Book.Sheets.IndexOf(_sheet) + 1, name);
        Touch(_sheet, Area.Of(0, 0));
    }

    internal void RenameSheet(MacroExpression x, MacroExpression to)
    {
        var sheet = SheetOf(x);
        var name = NameFor(to, sheet);
        Do(sheet, Area.Of(0, 0), () => Editor.RenameSheet(sheet, name));
    }

    internal void DeleteSheet(MacroExpression x)
    {
        var sheet = SheetOf(x);
        var at = Book.Sheets.IndexOf(sheet);
        Do(sheet, Area.Of(0, 0), () => Editor.DeleteSheet(sheet));
        _touched.RemoveAll(t => t.Sheet == sheet);
        // What stood for cells on it stands for nothing now.
        for (var i = 0; i < _variables.Length; i++)
        {
            if (_variables[i].Value.Ref is { } r && r.Areas.Any(a => a.Sheet == sheet))
            {
                _variables[i].Value = ErrorCode.Ref;
            }
        }
        if (_sheet == sheet)
        {
            _sheet = Book.Sheets.Skip(at).Concat(Book.Sheets.Take(at).Reverse()).First(s => s.IsWorksheet);
        }
    }

    internal void HideSheet(MacroExpression x, bool hidden)
    {
        var sheet = SheetOf(x);
        Do(sheet, Area.Of(0, 0), () => Editor.SetSheetHidden(sheet, hidden));
    }

    // ---- Recordings ----

    /// <summary>Begins to play a recording; <see cref="Work"/> then does its steps one after the other.</summary>
    internal void Play(string name)
    {
        var recording = Book.Recordings.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.CurrentCultureIgnoreCase))?.Recording ?? throw new MacroRefusedException("macro.stop.noRecording", name);
        foreach (var (text, at) in recording.Steps.SelectMany(s => s.Formulas()))
        {
            // The same fence as for the formulas of the macro itself.
            if (Editor.IsFormula(text) && (Parser.TryParse(text[1..], FormulaSyntax.Magyar, at.Row, at.Col, out var tree) || Parser.TryParse(text[1..], FormulaSyntax.English, at.Row, at.Col, out tree))
                && MacroFence.Find(tree!, Book, null, _ => false) is { } barrier)
            {
                throw new MacroRefusedException(barrier.Key, barrier.What, barrier.Inner ?? "");
            }
        }
        Refresh();
        _playing = new Player(Editor, recording, _sheet, _start, _layout, inside: true);
    }

    private void GoOnPlaying()
    {
        if (_playing!.Next())
        {
            _stale = true;
            Refresh();
            return;
        }
        if (_playing.LastSheet is { IsWorksheet: true } last)
        {
            _sheet = last;
        }
        foreach (var (sheet, area) in _playing.Touched)
        {
            Touch(sheet, area);
        }
        _stale = true;
        _playing.Finish();
        _playing = null;
        _at++;
    }
}
