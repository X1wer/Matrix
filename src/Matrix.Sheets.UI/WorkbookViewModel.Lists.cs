// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Common.Files;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>A text file that was read into a sheet. It can be read in another way as long as nothing else has been done.</summary>
internal sealed class TextSource(TextImport import, Sheet sheet, bool isNew, long start, long position)
{
    public TextImport Import { get; } = import;

    public Sheet Sheet { get; } = sheet;

    /// <summary>The sheet was added to a workbook; otherwise the workbook is the text file.</summary>
    public bool IsNew { get; } = isNew;

    /// <summary>The state of the workbook when the file was opened, or before the sheet was added.</summary>
    public long Start { get; } = start;

    /// <summary>The state after the last reading.</summary>
    public long Position { get; set; } = position;

    public ImportPlan Plan { get; set; } = import.Guess;
}

/// <summary>Lists: groups that fold up, subtotals, repeated rows, texts taken apart, sums by category, text files.</summary>
public sealed partial class WorkbookViewModel
{
    public ICommand SummaryCommand { get; private set; } = null!;

    public ICommand SubtotalCommand { get; private set; } = null!;

    public ICommand RepeatsCommand { get; private set; } = null!;

    public ICommand SplitCommand { get; private set; } = null!;

    public ICommand ImportCommand { get; private set; } = null!;

    /// <summary>Opens the panel that says how the text file was read; only until something has been done with it.</summary>
    public ICommand ImportSettingsCommand { get; private set; } = null!;

    /// <summary>With "rows" or "cols"; without it, what is selected decides.</summary>
    public ICommand GroupCommand { get; private set; } = null!;

    public ICommand UngroupCommand { get; private set; } = null!;

    /// <summary>With true the group around the active cell folds up, with false it folds out.</summary>
    public ICommand FoldCommand { get; private set; } = null!;

    /// <summary>The same for all groups of the sheet.</summary>
    public ICommand FoldAllCommand { get; private set; } = null!;

    /// <summary>The text file the workbook was made of, as long as it can be read in another way.</summary>
    private TextSource? _text;

    /// <summary>The text file this workbook has just been made of.</summary>
    internal TextImport Text
    {
        init
        {
            _text = new TextSource(value, Book.Sheets[0], isNew: false, Book.History.Position, Book.History.Position);
            _notice = NoticeText();
        }
    }

    private void MakeListCommands()
    {
        RelayCommand On(Action a) => new(a, () => IsWorksheet);
        RelayCommand With(Action<object?> a) => new(a, _ => IsWorksheet);

        SummaryCommand = On(() => Open(new SummaryPanel(this)));
        SubtotalCommand = On(() => Open(new SubtotalPanel(this)));
        RepeatsCommand = On(() => Open(new RepeatsPanel(this)));
        SplitCommand = On(() => Open(new SplitPanel(this)));
        ImportCommand = new AsyncCommand(ImportAsync);
        ImportSettingsCommand = new RelayCommand(OpenImportSettings, () => CanReadAgain);
        GroupCommand = With(w => Group(w as string));
        UngroupCommand = With(w => Ungroup(w as string));
        FoldCommand = new RelayCommand(on => FoldHere((bool)on!), on => IsWorksheet && on is bool up && (GroupHere(up) is not null || PivotFoldAt(Place.Active.Row, Place.Active.Col) is { } group && group.Folded != up));
        FoldAllCommand = new RelayCommand(on => FoldAll((bool)on!), _ => IsWorksheet && (_sheet.RowOutline.Depth > 0 || _sheet.ColumnOutline.Depth > 0));
    }

    // ---- Groups ----

    private void Group(string? what)
    {
        var a = Place.Area;
        var rows = what is null ? !a.IsWholeCols : what == "rows";
        if (rows ? a.IsWholeCols : a.IsWholeRows)
        {
            Shell.ShowToast(Loc.Get(rows ? "Group_SelectRows" : "Group_SelectCols"));
            return;
        }
        if (Do(() => Editor.Group(_sheet, rows, rows ? a.Row1 : a.Col1, rows ? a.Row2 : a.Col2)))
        {
            Shell.ShowToast(Loc.Get("Group_Done"));
        }
    }

    private void Ungroup(string? what)
    {
        var a = Place.Area;
        bool Any(bool rows) => (rows ? _sheet.RowOutline : _sheet.ColumnOutline).Groups.Any(g => g.Last >= (rows ? a.Row1 : a.Col1) && g.First <= (rows ? a.Row2 : a.Col2));
        var rows = what is null ? !a.IsWholeCols && (a.IsWholeRows || Any(true) || !Any(false)) : what == "rows";
        Do(() => Editor.Ungroup(_sheet, rows, rows ? a.Row1 : a.Col1, rows ? a.Row2 : a.Col2));
    }

    /// <summary>The innermost group at the active cell that can be folded up (or out); one of rows first.</summary>
    private OutlineGroup? GroupHere(bool open)
    {
        foreach (var outline in (Outline[])[_sheet.RowOutline, _sheet.ColumnOutline])
        {
            var index = outline == _sheet.RowOutline ? Place.Active.Row : Place.Active.Col;
            var around = outline.Groups.Where(g => g.IsFolded != open && index >= g.First && index <= g.Last).MaxBy(g => g.Level);
            if ((around ?? outline.Groups.Where(g => g.IsFolded != open && g.Summary == index).MinBy(g => g.Level)) is { } group)
            {
                return group;
            }
        }
        return null;
    }

    private void FoldHere(bool fold)
    {
        if (PivotFoldAt(Place.Active.Row, Place.Active.Col) is { } pivot)
        {
            if (pivot.Folded != fold)
            {
                FoldPivot(Place.Active.Row, Place.Active.Col);
            }
            return;
        }
        if (GroupHere(fold) is { } group)
        {
            Fold(group, fold);
        }
    }

    internal void Fold(OutlineGroup group, bool fold)
    {
        if (Do(() => Editor.Fold(_sheet, group, fold)))
        {
            LeaveFolded();
        }
    }

    internal void ShowLevel(bool rows, int level)
    {
        if (Do(() => Editor.ShowLevel(_sheet, rows, level)))
        {
            LeaveFolded();
        }
    }

    private void FoldAll(bool fold)
    {
        if (Do(() => Book.History.Run(fold ? "undo.fold" : "undo.unfold", () =>
        {
            foreach (var rows in (bool[])[true, false])
            {
                if ((rows ? _sheet.RowOutline : _sheet.ColumnOutline).Depth is > 0 and var depth)
                {
                    Editor.ShowLevel(_sheet, rows, fold ? 1 : depth + 1);
                }
            }
        }, new Sheets.Editing.Editor.Place(_sheet, Place.Area))))
        {
            LeaveFolded();
        }
    }

    /// <summary>The active cell does not stay in rows or columns that have been folded away: it goes to what sums them up.</summary>
    private void LeaveFolded()
    {
        var (row, col) = (Place.Active.Row, Place.Active.Col);
        int Seen(Outline outline, int index) => outline.Groups.Where(g => g.IsFolded && index >= g.First && index <= g.Last).MinBy(g => g.Level) is { Summary: >= 0 } g ? g.Summary : index;
        var to = (Seen(_sheet.RowOutline, row), Seen(_sheet.ColumnOutline, col));
        if (to != (row, col))
        {
            Place.Go(to.Item1, to.Item2);
        }
        Reveal?.Invoke();
    }

    // ---- Text files ----

    private bool CanReadAgain => _text is { } t && _sheet == t.Sheet && (Book.History.Position == t.Position || !t.IsNew && Book.History.Position == t.Start);

    /// <summary>The notice about the text file has a button for reading it in another way.</summary>
    public bool HasImportSettings => Notice is not null && _text is { IsNew: false } && CanReadAgain;

    private void OpenImportSettings()
    {
        if (!FinishTyping() || _text is not { } text || !CanReadAgain)
        {
            return;
        }
        if (Book.History.Position == text.Start)
        {
            // What was changed before has been undone.
            (text.Position, text.Plan) = (text.Start, text.Import.Guess);
        }
        Open(new ImportPanel(this, text));
    }

    /// <summary>Something else has been done since the text file was read: reading it again would undo that.</summary>
    private void ForgetText()
    {
        if (_text is not null && Panel is not ImportPanel && !CanReadAgain)
        {
            Notice = HasTextNotice ? null : Notice;
            _text = null;
        }
        Raise(nameof(HasImportSettings));
    }

    private bool HasTextNotice => _text is { IsNew: false } && Notice == TextNotice();

    /// <summary>Reads a text file into a new sheet of this workbook.</summary>
    private async Task ImportAsync()
    {
        if (!FinishTyping() || IsOnlyForOne() || Shell.Host.Picker.Open($"{Loc.Get("Import_Files")}|*.csv;*.txt;*.tsv|{Loc.Get("Files_Any")}|*.*", Shell.FilePath is { } own ? Path.GetDirectoryName(own) : null) is not { } path)
        {
            return;
        }
        var name = Path.GetFileName(path);
        TextImport import;
        try
        {
            var culture = Book.Culture;
            import = await Shell.WhileBusyAsync(Loc.F("Open_Busy", name), () => new TextImport(SafeFile.ReadAll(path), culture));
            if (import.Rows(import.Guess).Count == 0)
            {
                throw new FileOpenException(OpenProblem.Damaged, "empty");
            }
        }
        catch (FileOpenException e)
        {
            await Shell.TellAsync(Loc.Get("Import_Failed"), Loc.F(e.Problem == OpenProblem.TooLarge ? "Open_TooLarge" : "Import_NoText", name));
            return;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await Shell.TellAsync(Loc.Get("Import_Failed"), Loc.F("Open_NoAccess", name));
            return;
        }
        var start = Book.History.Position;
        Sheet? sheet = null;
        if (Do(() => sheet = Editor.Import(import, import.Guess, SheetsModule.SheetNameFor(path)), cells: long.MaxValue))
        {
            Show(sheet!);
            _text = new TextSource(import, sheet!, isNew: true, start, Book.History.Position);
            Open(new ImportPanel(this, _text));
        }
    }
}
