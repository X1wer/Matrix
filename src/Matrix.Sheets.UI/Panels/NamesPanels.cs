// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A name in the list, with what it stands for.</summary>
/// <param name="Name">The name.</param>
/// <param name="What">The cells, the number or the formula.</param>
/// <param name="Value">What a formula gives; empty where <paramref name="What"/> says it already.</param>
/// <param name="Uses">How many formulas use it.</param>
/// <param name="Comment">What the user has noted about it.</param>
public sealed record NameItem(DefinedName Name, string What, string Value, string Uses, string Comment)
{
    public string Text => Name.Name;

    /// <summary>It stands for cells one can go to.</summary>
    public bool CanGo => Name.Tree is AreaNode;

    public string GoText => Loc.F("Names_GoTo", Text);

    public string ChangeText => Loc.F("Names_ChangeIt", Text);

    public string DeleteText => Loc.F("Names_DeleteIt", Text);
}

/// <summary>The names of the workbook: for cells, for numbers and for formulas.</summary>
public sealed class NamesPanel : PanelViewModel
{
    public override bool IsEntered => true;

    private const int MostShown = 100;
    private const int Many = 12;

    private string _newName = "";
    private string _search = "";
    private string? _problem;

    public NamesPanel(WorkbookViewModel book)
        : base(book, "Names_Title")
    {
        AddCommand = new RelayCommand(Add, () => NewName.Trim().Length > 0 && Book.IsWorksheet);
        NewCommand = new RelayCommand(() => Book.Open(new NamePanel(Book, null, NewName.Trim())));
        ChangeCommand = new RelayCommand(n => Book.Open(new NamePanel(Book, ((NameItem)n!).Name)));
        GoCommand = new RelayCommand(n => book.GoTo(((NameItem)n!).Name));
        DeleteCommand = new AsyncCommand(n => DeleteAsync(((NameItem)n!).Name));
        Read();
    }

    /// <summary>Names the selected cells.</summary>
    public ICommand AddCommand { get; }

    /// <summary>Names something else: a number, a formula.</summary>
    public ICommand NewCommand { get; }

    public ICommand ChangeCommand { get; }

    public ICommand GoCommand { get; }

    public ICommand DeleteCommand { get; }

    public override ICommand? DefaultCommand => AddCommand;

    public string NewName
    {
        get => _newName;
        set
        {
            Set(ref _newName, value);
            Problem = null;
        }
    }

    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    public string Selected => Loc.F("Names_For", Book.IsWorksheet ? A1.Range(Book.Place.Area) : Book.Sheet.Name);

    public IReadOnlyList<NameItem> Items { get; private set; } = [];

    public bool IsEmpty { get; private set; }

    /// <summary>So many that one looks for them rather than going through the list.</summary>
    public bool CanSearch { get; private set; }

    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value))
            {
                Read();
            }
        }
    }

    /// <summary>What the list leaves out.</summary>
    public string? More { get; private set; }

    private void Read()
    {
        var all = Book.Book.Names.Where(n => !n.IsBuiltIn && !n.IsHidden && !Editor.IsOfSlicer(n)).ToList();
        var words = Search.Trim();
        var found = (words.Length == 0 ? all : all.Where(n => n.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase) || CommentOf(n).Contains(words, StringComparison.CurrentCultureIgnoreCase))).OrderBy(n => n.Name, StringComparer.CurrentCulture).ToList();
        var uses = all.Count == 0 ? null : Editor.UsesOfNames();
        var at = Book.IsWorksheet ? Book.Place.Active : default;
        Items = [.. found.Take(MostShown).Select(n => Item(n, uses!.GetValueOrDefault(n), at))];
        (IsEmpty, CanSearch) = (all.Count == 0, all.Count > Many);
        More = found.Count > MostShown ? Loc.F("Trace_More", found.Count - MostShown) : found.Count == 0 && all.Count > 0 ? Loc.Get("Names_NotFound") : null;
        if (all.Count > 0 && Editor.HasHiddenFormulas)
        {
            More = More is null ? Loc.Get("Trace_Partial") : More + " " + Loc.Get("Trace_Partial");
        }
        Raise(nameof(Items));
        Raise(nameof(IsEmpty));
        Raise(nameof(CanSearch));
        Raise(nameof(More));
    }

    internal static string CommentOf(DefinedName n) => n.Attributes.FirstOrDefault(a => a.Name.LocalName == "comment")?.Value ?? "";

    private NameItem Item(DefinedName n, int uses, CellPos at)
    {
        var text = Editor.NameText(n, at);
        var what = CellWords.Short(n.Tree is AreaNode ? text.TrimStart('=').Replace("$", "", StringComparison.Ordinal) : text, 200) + (n.Scope is { } s ? "  " + Loc.F("Names_OnlyOn", s.Name) : "");
        var value = "";
        if (text.StartsWith('=') && Book.IsWorksheet && Editor.NameValue(n, Book.Sheet, at) is { } v)
        {
            value = Loc.F("Names_Gives", v.IsError ? Errors.Name(v.Error, Editor.Syntax.Hungarian) : v.IsEmpty ? Loc.Get("Cell_Empty") : CellWords.Short(Formats.NumberFormat.For("General").Format(v, Book.Book.Culture, Book.Book.Date1904).Text, 120));
        }
        return new NameItem(n, what, value, uses == 0 ? Loc.Get("Names_Unused") : Loc.F("Names_Uses", uses), CommentOf(n));
    }

    public override void PlaceChanged() => Raise(nameof(Selected));

    public override void ContentChanged() => Read();

    public override void SheetChanged()
    {
        PlaceChanged();
        Read();
    }

    public override void LanguageChanged()
    {
        Read();
        RaiseAll();
    }

    private void Add()
    {
        var name = NewName.Trim();
        if (!Editor.IsValidName(name))
        {
            Problem = Loc.F("refused.name", name);
            return;
        }
        if (Book.Book.FindName(name, null) is { Scope: null } known && known.Tree is not AreaNode)
        {
            // One press must not make cells of a formula that others are worked out with.
            Problem = Loc.F("refused.nameTaken", name);
            return;
        }
        if (Book.Do(() => Editor.DefineName(name, Book.Sheet, Book.Place.Area)))
        {
            NewName = "";
            Read();
        }
    }

    private async Task DeleteAsync(DefinedName name)
    {
        var uses = Editor.UsesOfNames().GetValueOrDefault(name);
        var said = uses > 0 ? Loc.F("Names_DeleteText", uses) : Editor.HasHiddenFormulas ? Loc.Get("Names_DeleteHidden") : null;
        var position = Book.Book.History.Position;
        if (said is not null && await Book.Shell.AskAsync(Loc.F("Names_DeleteTitle", name.Name), said, [Loc.Get("Names_Delete")]) != 0 || Book.Book.History.Position != position)
        {
            return;
        }
        if (Book.Do(() => Editor.DeleteName(name, Book.Sheet)))
        {
            Read();
            Book.Shell.ShowToast(Loc.F("Names_Deleted", name.Name));
        }
    }
}

/// <summary>A new name for anything, or one that is changed: how it is called, what it stands for, what it is for.</summary>
public sealed class NamePanel : TakesCellsPanel
{
    private const string Cells = "cells";

    private readonly DefinedName? _old;
    private readonly CellPos _at;
    private readonly string _was;
    private string _name;
    private string _what;
    private string _comment;
    private string? _problem;

    public NamePanel(WorkbookViewModel book, DefinedName? old, string name = "")
        : base(book, old is null ? "Name_NewTitle" : "Name_Title")
    {
        _old = old;
        _at = book.IsWorksheet ? book.Place.Active : default;
        _name = old?.Name ?? name;
        _was = _what = old is null ? "" : Editor.NameText(old, _at);
        _comment = old is null ? "" : NamesPanel.CommentOf(old);
        SaveCommand = new RelayCommand(Save, () => Name.Trim().Length > 0 && What.Trim().Length > 0);
        CancelCommand = new RelayCommand(() => Book.Open(new NamesPanel(Book)));
    }

    public ICommand SaveCommand { get; }

    public ICommand CancelCommand { get; }

    public override ICommand? DefaultCommand => SaveCommand;

    public bool IsNew => _old is null;

    public string Name
    {
        get => _name;
        set
        {
            Set(ref _name, value);
            Problem = null;
        }
    }

    /// <summary>As it is typed: "=B2:B9", "27%", "=B2*1.27".</summary>
    public string What
    {
        get => _what;
        set
        {
            Set(ref _what, value);
            Problem = null;
        }
    }

    public string Comment { get => _comment; set => Set(ref _comment, value); }

    /// <summary>A new one that only the sheet in front knows.</summary>
    public bool IsHere { get; set; }

    public string HereText => Loc.F("Name_Here", Book.Sheet.Name);

    /// <summary>Where one that is there already applies; empty when everywhere.</summary>
    public string? Scope => _old?.Scope is { } s ? Loc.F("Names_OnlyOn", s.Name) : null;

    /// <summary>Addresses in it are counted from the cell it is used in.</summary>
    public string? MovingNote => _old?.Tree is { } t && Editor.IsMoving(t) ? Loc.F("Name_Moving", _at) : null;

    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    public string TakeText => IsOverSheet ? Loc.Get("Check_Pick") : Loc.F("Name_Take", Picked);

    protected override string HintFor(string what) => Loc.Get("Name_Pick");

    protected override void Take(string what) => What = "=" + Printer.SheetPrefix(new SheetSpec(Book.Sheet.Name)) + A1.Range(Book.Place.Area);

    private void Save()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        if (_old is not null && !Book.Book.Names.Any(n => ReferenceEquals(n, _old)))
        {
            // Undone meanwhile, or changed by something else.
            Problem = Loc.Get("Name_Gone");
            return;
        }
        try
        {
            Editor.SetName(_old, Name, What == _was ? null : What, Book.Sheet, _at, IsNew && IsHere ? Book.Sheet : null, Comment.Trim() == (_old is null ? "" : NamesPanel.CommentOf(_old)) ? null : Comment.Trim());
        }
        catch (EditRefusedException e)
        {
            Problem = Loc.F(e.Key, e.Args);
            return;
        }
        catch (FormulaException e)
        {
            Problem = Book.Explain(e);
            return;
        }
        catch (FormulaLimitException)
        {
            Problem = Loc.Get("Typing_Wrong");
            return;
        }
        Book.Shell.ShowToast(Loc.F("Name_Saved", Name.Trim()));
        Book.Open(new NamesPanel(Book));
    }
}
