// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Common.Forms;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Forms;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;
using Matrix.Shell.Forms;

namespace Matrix.Sheets.UI;

/// <summary>The form of a table: its rows one by one in big letters, and a page that searches all of them.</summary>
public sealed partial class WorkbookViewModel
{
    private RecordPage? _formPage;

    public ICommand FormCommand { get; private set; } = null!;

    public ICommand FormSearchCommand { get; private set; } = null!;

    /// <summary>The tables the current one belongs together with, and the rules of its columns.</summary>
    public ICommand RelationsCommand { get; private set; } = null!;

    /// <summary>"Show those where…"</summary>
    public ICommand QueryCommand { get; private set; } = null!;

    /// <summary>The form that is open: the last one, when others of other tables were opened from it.</summary>
    public RecordPage? FormPage
    {
        get
        {
            var page = _formPage;
            while (page?.Next is { } next)
            {
                page = next;
            }
            return page;
        }
    }

    private void MakeFormCommands()
    {
        FormCommand = new AsyncCommand(() => OpenFormAsync(false), () => IsWorksheet);
        FormSearchCommand = new AsyncCommand(() => OpenFormAsync(true), () => IsWorksheet);
        RelationsCommand = new RelayCommand(() => Open(new RelationsPanel(this)), () => IsWorksheet);
        QueryCommand = new RelayCommand(() => Open(new QueryPanel(this)), () => IsWorksheet);
    }

    private async Task OpenFormAsync(bool search)
    {
        if (Shell.HasDialog || Shell.IsBusy || _isPlaying || IsOnlyForOne() || !FinishTyping() || await FormTableAsync() is not { } table)
        {
            return;
        }
        ForgetTrial();
        var records = new TableRecords(Editor, table, Explained)
        {
            // A long number must not become ##### on the sheet only because it was typed on the form.
            Written = (t, row) =>
            {
                if (t.Sheet == _sheet)
                {
                    GrowColumns([t.Area with { Row1 = row, Row2 = row }, t.Area with { Row1 = t.Area.Row2 }]);
                }
            },
            Around = edit => Work(() =>
            {
                edit();
                return true;
            }, canStop: false),
        };
        if (!search)
        {
            ShowForm(records, records.RecordAt(Place.Active.Row), null);
            return;
        }
        var page = new SearchPage(Shell, records);
        page.Chosen += record => ShowForm(records, record, page);
        Shell.Show(page);
    }

    private void ShowForm(TableRecords records, int record, SearchPage? from)
    {
        _formPage = new RecordPage(Shell, records, record, from);
        _formPage.Left += page =>
        {
            if (_formPage == page)
            {
                _formPage = null;
            }
            GoToRecord(records, page.Session.Record);
        };
        Shell.Show(_formPage);
    }

    /// <summary>Back on the sheet, one is in the row of the record one has just seen.</summary>
    private void GoToRecord(TableRecords records, int record)
    {
        var (t, row) = (records.Table, records.RowOf(Math.Min(record, Math.Max(0, records.Count - 1))));
        if (t.Sheet == _sheet && (row != Place.Active.Row || !t.Area.Contains(row, Place.Active.Col)))
        {
            Place.Go(row, Math.Clamp(Place.Active.Col, t.Area.Col1, t.Area.Col2));
            Reveal?.Invoke();
        }
    }

    /// <summary>The table a form is wanted of: the one the active cell is in, the only one on the sheet, or one made of the list around the cell.</summary>
    private async Task<TableInfo?> FormTableAsync()
    {
        if (CurrentTable is { } current)
        {
            return current;
        }
        if (Editor.TableAreaFor(_sheet, Place.Area) is { Rows: > 1 } area && Editor.LooksLikeHeader(_sheet, area))
        {
            var (sheet, position) = (_sheet, Book.History.Position);
            if (await Shell.AskAsync(Loc.Get("Form_MakeTitle"), Loc.F("Form_MakeText", area), [Loc.Get("Form_Make")]) != 0 || (_sheet, Book.History.Position) != (sheet, position))
            {
                return null;
            }
            return DoInTable(() => Editor.MakeTable(_sheet, area, true)) ? Book.TableAt(_sheet, area.Row1, area.Col1) : null;
        }
        var tables = Book.Tables.Where(t => t.Sheet == _sheet).Take(2).ToList();
        if (tables.Count == 1)
        {
            return tables[0];
        }
        Shell.ShowToast(Loc.Get(tables.Count == 0 ? "Form_NoTable" : "Form_WhichTable"));
        return null;
    }

    /// <summary>Why something typed on a form was not taken.</summary>
    private (string Title, string Text) Explained(Exception e) => e is CheckFailedException check
        ? (check.Check.ProblemTitle, CheckText.Problem(Editor, check.Sheet, check.Check, check.At, titled: true))
        : ("", e is FormulaException or FormulaLimitException ? Loc.Get("Typing_Wrong") : Reason(e));

    /// <summary>What is typed on a form gets into the table; false when something there is not right.</summary>
    private bool FinishForm()
    {
        (Shell.Page as FieldsPage)?.Finish();
        return FormPage?.Finish() != false;
    }
}
