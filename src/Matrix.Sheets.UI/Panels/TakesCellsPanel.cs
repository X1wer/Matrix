// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Panels;

/// <summary>Cells in words, for the panels that tell of other cells than the one the user is in.</summary>
internal static class CellWords
{
    /// <summary>The address, with the name of the sheet where it is another one.</summary>
    public static string Place(Sheet home, Sheet sheet, Area area) => (sheet == home ? "" : Printer.SheetPrefix(new SheetSpec(sheet.Name))) + A1.Range(area);

    public static string Place(Sheet home, Sheet sheet, CellPos at) => Place(home, sheet, Area.Of(at.Row, at.Col));

    /// <summary>What the cell shows when there is room enough.</summary>
    public static string Value(Sheet sheet, CellPos at) => CellPainter.TextOf(sheet, at.Row, at.Col, sheet.LookAt(at.Row, at.Col), 255).Text.Trim() is { Length: > 0 } text ? Short(text, 120) : sheet.ValueAt(at.Row, at.Col).IsNumber ? Plain(sheet, sheet.ValueAt(at.Row, at.Col).Number) : Loc.Get("Cell_Empty");

    /// <summary>A number as the cell would show it, and all of its digits where the format leaves some of them out.</summary>
    public static string Value(Sheet sheet, CellPos at, double value)
    {
        var shown = NumberFormat.For(sheet.Book.Styles[sheet.StyleAt(at.Row, at.Col)].Format).Format(value, sheet.Book.Culture, sheet.Book.Date1904).Text.Trim();
        var plain = Plain(sheet, value);
        return shown.Length == 0 ? plain : shown == plain || InputParser.TryNumber(shown, sheet.Book.Culture, sheet.Book.Date1904, out var read) && Math.Abs(read - value) <= 1e-9 * Math.Max(1e-3, Math.Abs(value)) ? shown : Loc.F("Value_Exactly", shown, plain);
    }

    /// <summary>Two values of a cell, to be compared: as it would show them, and with all of their digits only when they would look the same otherwise.</summary>
    public static (string First, string Second) Both(Sheet sheet, CellPos at, CellValue first, CellValue second)
    {
        var (a, b) = (Shown(first), Shown(second));
        return a != b || first == second || !first.IsNumber || !second.IsNumber ? (a, b) : (Value(sheet, at, first.Number), Value(sheet, at, second.Number));

        string Shown(CellValue v) => v.IsEmpty ? Loc.Get("Cell_Empty") : v.IsError ? Errors.Name(v.Error, sheet.Book.Culture.TwoLetterISOLanguageName == "hu") : v.IsText ? Short(v.Text, 60) : v.IsBool ? Loc.Get(v.Bool ? "Suspect_True" : "Suspect_False")
            : NumberFormat.For(sheet.Book.Styles[sheet.StyleAt(at.Row, at.Col)].Format).Format(v, sheet.Book.Culture, sheet.Book.Date1904).Text.Trim() is { Length: > 0 } text ? text : Plain(sheet, v.Number);
    }

    private static string Plain(Sheet sheet, double value) => NumberFormat.For("General").Format(value, sheet.Book.Culture, sheet.Book.Date1904).Text;

    /// <summary>
    /// What the user calls the cell: the words beside it, and those above it. "Interest", or "Bread – Price" in a list; empty where there are none.
    /// </summary>
    public static string Label(Sheet sheet, CellPos at)
    {
        const int Beside = 20, Above = 5000;
        string? beside = null, above = null;
        if (DataTables.At(sheet, at.Row, at.Col) is { ArrayArea: { } results })
        {
            // In a "what if" table the numbers are called what stands above their column; those of a second number have their name at the beginning of the row.
            var title = results.Row1 - 2;
            return title < 0 ? "" : Words(title, at.Col) ?? (at.Col >= results.Col1 ? Words(title, results.Col1) : null) ?? "";
        }
        for (var c = at.Col - 1; c >= Math.Max(0, at.Col - Beside) && beside is null; c--)
        {
            // A word above numbers is what those are called.
            beside = at.Row + 1 < A1.MaxRows && sheet.ValueAt(at.Row + 1, c).IsNumber ? null : Words(at.Row, c);
        }
        if (sheet.Book.TableAt(sheet, at.Row, at.Col) is { HeaderRows: > 0 } table)
        {
            above = at.Row > table.Area.Row1 ? Words(table.Area.Row1, at.Col) : null;
        }
        else
        {
            // The first word of the column: further down there may be one in place of a number. Where the column ends there may be something of another kind above it.
            for (var r = at.Row - 1; r >= Math.Max(0, at.Row - Above) && !sheet.ValueAt(r, at.Col).IsEmpty; r--)
            {
                above = Words(r, at.Col) ?? above;
            }
        }
        return beside is not null && above is not null ? beside + " – " + above : beside ?? above ?? "";

        string? Words(int r, int c) => sheet.ValueAt(r, c) is { IsText: true, Text: var t } && t.Trim() is { Length: > 0 } said ? Short(said, 40) : null;
    }

    /// <summary>"B3 – Interest: 5%": to choose one of several.</summary>
    public static string Choice(Sheet home, Sheet sheet, CellPos at) => Label(sheet, at) is { Length: > 0 } label ? $"{Place(home, sheet, at)} – {label}: {Value(sheet, at)}" : $"{Place(home, sheet, at)}: {Value(sheet, at)}";

    public static string Short(string text, int most)
    {
        text = text.ReplaceLineEndings(" ");
        return text.Length <= most ? text : text[..(char.IsHighSurrogate(text[most - 1]) ? most - 1 : most)] + "…";
    }
}

/// <summary>
/// A panel with places to be filled with cells of the sheet: one press takes those that are selected. Where the panel covers the sheet, the sheet comes to the front first.
/// </summary>
public abstract class TakesCellsPanel : PanelViewModel, IPicksCells
{
    private string? _taking;
    private (Sheet Sheet, IReadOnlyList<Area> Areas)? _before;

    protected TakesCellsPanel(WorkbookViewModel book, string titleKey)
        : base(book, titleKey)
    {
        TakeCommand = new RelayCommand(what => Begin((string)what!));
        PickCommand = new RelayCommand(() => EndPicking(true));
    }

    /// <summary>Takes the selected cells for the place that is told, or goes to select them.</summary>
    public ICommand TakeCommand { get; }

    public ICommand PickCommand { get; }

    public bool IsPicking => _taking is not null;

    public string PickHint => _taking is { } what ? HintFor(what) : "";

    public string PickText => Loc.Get("Take_Done");

    public string Picked => Book.IsWorksheet ? A1.Range(Book.Place.Area) : "";

    protected abstract string HintFor(string what);

    /// <summary>The selected cells are to stand there from now on.</summary>
    protected abstract void Take(string what);

    private void Begin(string what)
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        if (!IsOverSheet)
        {
            if (Book.IsWorksheet)
            {
                Take(what);
                RaiseAll();
            }
            return;
        }
        _taking = what;
        _before = Book.IsWorksheet ? (Book.Sheet, [.. Book.Place.Areas]) : null;
        RaiseAll();
        Book.ChoosePicture(null);
        Book.SheetView.Arrange();
        Book.SheetView.UpdateLayout();
        if (Book.IsWorksheet)
        {
            Book.SheetView.Grid.BringIntoView(Book.Place.Active.Row, Book.Place.Active.Col);
        }
        Book.SheetView.FocusSheet();
    }

    public void EndPicking(bool keep)
    {
        if (_taking is not { } what)
        {
            return;
        }
        _taking = null;
        if (keep && Book.IsWorksheet)
        {
            Take(what);
        }
        else if (!keep && _before is var (sheet, areas) && Book.Book.Sheets.Contains(sheet))
        {
            Book.Show(sheet);
            RulesPanel.Select(Book, areas);
        }
        _before = null;
        RaiseAll();
        Book.SheetView.Arrange();
    }

    protected override void RoomChanged()
    {
        if (!IsOverSheet && _taking is not null)
        {
            EndPicking(true);
        }
        RaiseAll();
    }

    public override void PlaceChanged() => RaiseAll();
}
