// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Windows.Input;
using Matrix.Common.Files;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A column of a text file, and how it is understood.</summary>
public sealed class ImportColumnItem(ImportPanel panel, int index, string name, ImportColumn kind) : ObservableObject
{
    private ImportColumn _kind = kind.Kind == ImportKind.Auto ? new ImportColumn(ImportKind.Auto) : kind;

    public int Index { get; } = index;

    public string Name { get; } = name;

    public IReadOnlyList<Option<ImportColumn>> Kinds => panel.Kinds;

    public Option<ImportColumn>? Kind
    {
        get => Kinds.FirstOrDefault(k => k.Value == _kind);
        set
        {
            if (value is not null && value.Value != _kind)
            {
                _kind = value.Value;
                panel.SetColumn(Index, _kind);
                Raise();
            }
        }
    }
}

/// <summary>
/// How a text file is read. The sheet beside the panel is the preview: every choice shows at once what comes of it.
/// All of it together is one step to undo.
/// </summary>
public sealed class ImportPanel : PanelViewModel
{
    private const int MostColumns = 100;

    private readonly TextSource _source;
    private readonly TextImport _import;
    private ImportPlan _plan;
    private bool _busy;

    internal ImportPanel(WorkbookViewModel book, TextSource source)
        : base(book, source.Import.IsPage ? "Import_PageTitle" : "Import_Title")
    {
        (_source, _import, _plan) = (source, source.Import, source.Plan);
        DoneCommand = new RelayCommand(book.ClosePanel);
        CancelCommand = new RelayCommand(Cancel);
        ShowColumns();
    }

    /// <summary>One reads from the top what there is to set.</summary>
    public override bool StartsAtTop => true;

    public ICommand DoneCommand { get; }

    public ICommand CancelCommand { get; }

    public string CancelText => Loc.Get(_source.IsNew ? "Import_Cancel" : "Import_Back");

    // ---- Choices ----

    /// <summary>What is packed into a web archive says itself how its letters are written.</summary>
    public bool HasEncodings => _import.Encodings.Count > 1;

    /// <summary>The columns of a page are given.</summary>
    public bool HasSeparator => !_import.IsPage;

    public IReadOnlyList<Option<int>> Encodings => [.. _import.Encodings.Select(e => new Option<int>(e.CodePage, NameOf(e)))];

    private static string NameOf(Encoding e) => e.CodePage switch
    {
        65001 => Loc.Get("Import_Utf8"),
        1250 => Loc.Get("Import_1250"),
        1252 => Loc.Get("Import_1252"),
        852 => Loc.Get("Import_852"),
        28592 => Loc.Get("Import_28592"),
        1200 => Loc.Get("Import_Utf16"),
        _ => e.WebName,
    };

    public Option<int>? Encoding
    {
        get => Encodings.FirstOrDefault(e => e.Value == _plan.Encoding.CodePage);
        set
        {
            if (value is not null && value.Value != _plan.Encoding.CodePage)
            {
                // The names of the columns are different then, but what they hold is not.
                Read(_plan with { Encoding = _import.Encodings.First(e => e.CodePage == value.Value) }, columns: true);
            }
        }
    }

    public IReadOnlyList<Option<char>> Separators
    {
        get
        {
            List<Option<char>> all = [new(';', Loc.Get("Import_Semicolon")), new(',', Loc.Get("Import_Comma")), new('\t', Loc.Get("Import_Tab")), new('|', Loc.Get("Import_Bar")), new(' ', Loc.Get("Import_Space"))];
            if (!all.Exists(o => o.Value == _plan.Separator))
            {
                all.Add(new Option<char>(_plan.Separator, _plan.Separator.ToString()));
            }
            return all;
        }
    }

    public Option<char>? Separator
    {
        get => Separators.FirstOrDefault(s => s.Value == _plan.Separator);
        set
        {
            if (value is not null && value.Value != _plan.Separator)
            {
                // Other columns: everything about them is guessed again.
                var lines = _import.Preface;
                Read(_import.Guessed(new ImportPlan { Encoding = _plan.Encoding, Separator = value.Value }), columns: true);
                if (_plan.Separator != value.Value)
                {
                    // It was called off, or there are too many columns: the lines above the list are those of the old one again.
                    _import.Preface = lines;
                    RaiseAll();
                }
            }
        }
    }

    public IReadOnlyList<Option<char>> Decimals => [new(',', Loc.Get("Import_DecimalComma")), new('.', Loc.Get("Import_DecimalPoint"))];

    public Option<char>? Decimal
    {
        get => Decimals.FirstOrDefault(d => d.Value == _plan.Decimal);
        set
        {
            if (value is not null && value.Value != _plan.Decimal)
            {
                Read(_plan with { Decimal = value.Value });
            }
        }
    }

    public bool Header
    {
        get => _plan.Header;
        set
        {
            if (value != _plan.Header)
            {
                Read(_plan with { Header = value }, columns: true);
            }
        }
    }

    public bool HasPreface => _import.Preface > 0;

    public string PrefaceText => Loc.F("Import_Preface", _import.Preface);

    /// <summary>The lines above the list are left out.</summary>
    public bool SkipsPreface
    {
        get => _plan.Skip > 0;
        set
        {
            if (value != SkipsPreface)
            {
                Read(_plan with { Skip = value ? _import.Preface : 0 });
            }
        }
    }

    public IReadOnlyList<ImportColumnItem> Columns { get; private set; } = [];

    public string? MoreColumns { get; private set; }

    public IReadOnlyList<Option<ImportColumn>> Kinds =>
    [
        new(new ImportColumn(ImportKind.Auto), Loc.Get("Import_Auto")),
        new(new ImportColumn(ImportKind.Text), Loc.Get("Import_Text")),
        new(new ImportColumn(ImportKind.Number), Loc.Get("Import_Number")),
        new(new ImportColumn(ImportKind.Date), Loc.Get("Import_DateYmd")),
        new(new ImportColumn(ImportKind.Date, DateOrder.DayFirst), Loc.Get("Import_DateDmy")),
        new(new ImportColumn(ImportKind.Date, DateOrder.MonthFirst), Loc.Get("Import_DateMdy")),
        new(new ImportColumn(ImportKind.Skip), Loc.Get("Import_Skip")),
    ];

    private void ShowColumns()
    {
        var rows = _import.Rows(_plan);
        var names = _plan.Header && _import.Preface < rows.Count ? rows[_import.Preface] : null;
        var count = Math.Max(_plan.Columns.Count, rows.Skip(_import.Preface).Take(200).Select(r => r.Count).DefaultIfEmpty(0).Max());
        Columns = [.. Enumerable.Range(0, Math.Min(MostColumns, count)).Select(i => new ImportColumnItem(this, i, names is not null && i < names.Count && names[i].Trim() is { Length: > 0 } n ? n : Loc.F("Import_ColumnName", i + 1), _plan.Column(i)))];
        MoreColumns = count > MostColumns ? Loc.F("Import_MoreColumns", MostColumns) : null;
    }

    internal void SetColumn(int index, ImportColumn kind)
    {
        // "As it seems" is what it seemed at first, with the order of the days that was found out then.
        var seemed = _plan.Separator == _import.Guess.Separator ? _import.Guess.Column(index) : default;
        Read(_plan.With(index, kind.Kind == ImportKind.Auto && seemed.Kind == ImportKind.Auto ? seemed : kind));
    }

    // ---- Reading ----

    /// <summary>Whether the last step is still ours; after any other one there would be work to lose.</summary>
    private bool IsOurs => Book.Book.History.Position == _source.Position;

    /// <summary>Reading the file was a step that can be undone.</summary>
    private bool HasStep => _source.Position != _source.Start;

    private void Read(ImportPlan plan, bool columns = false)
    {
        if (!Book.FinishTyping() || !IsOurs)
        {
            Book.ClosePanel();
            return;
        }
        var (sheet, history) = (_source.Sheet, Book.Book.History);
        _busy = true;
        try
        {
            var done = Book.Do(() =>
            {
                if (HasStep)
                {
                    history.Extend(() => Editor.ImportAgain(sheet, _import, plan));
                }
                else
                {
                    Editor.ImportAgain(sheet, _import, plan);
                }
            }, cells: long.MaxValue);
            if (done)
            {
                _plan = _source.Plan = plan;
                _source.Position = history.Position;
                if (columns)
                {
                    ShowColumns();
                }
            }
        }
        catch (FileOpenException)
        {
            // With this separator there would be more columns than a sheet has.
            Book.Shell.ShowToast(Loc.Get("Import_TooMany"));
        }
        finally
        {
            _busy = false;
        }
        RaiseAll();
    }

    /// <summary>Everything is as it was before the file was read, or before the panel was opened.</summary>
    private void Cancel()
    {
        if (Book.FinishTyping() && HasStep && IsOurs)
        {
            _busy = true;
            Book.Shell.UndoCommand.Execute(null);
        }
        Book.ClosePanel();
    }

    public override void ContentChanged()
    {
        if (!_busy && !IsOurs)
        {
            Book.ClosePanel();
        }
    }

    public override void LanguageChanged()
    {
        ShowColumns();
        RaiseAll();
    }

    public override void SheetChanged()
    {
        if (!_busy)
        {
            Book.ClosePanel();
        }
    }
}
