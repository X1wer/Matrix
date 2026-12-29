// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>A macro has named another open workbook: whether it may have it is up to the user.</summary>
/// <param name="Name">The name as the macro has said it.</param>
public sealed record VbaWish(string Name);

/// <summary>A workbook a macro may use: its own one, or another open one the user has given it.</summary>
internal sealed class VbaBook
{
    public VbaBook(Editor editor, string? name, Sheet active, Area selected)
    {
        (Editor, Name, First, Active, Began) = (editor, name, active, active, new Editor.Place(active, selected));
        (Thing, Sheets, Names, Window, Caches) = (new VbaPlain(VbaClasses.Workbook, this), new VbaPlain(VbaClasses.Sheets, this), new VbaPlain(VbaClasses.Names, this), new VbaPlain(VbaClasses.Window, this), new VbaPlain(VbaClasses.PivotCaches, this));
    }

    public Editor Editor { get; }

    public Workbook Book => Editor.Book;

    /// <summary>The name of its file, without where it is; null when nobody has told it.</summary>
    public string? Name { get; }

    /// <summary>The user has only let it be read.</summary>
    public bool IsReadOnly { get; init; }

    public Sheet First { get; }

    /// <summary>The sheet in front in it.</summary>
    public Sheet Active { get; set; }

    /// <summary>What undoing shows again.</summary>
    public Editor.Place Began { get; }

    /// <summary>Something has changed since the results were worked out.</summary>
    public bool IsStale { get; set; }

    /// <summary>Formulas were written since: a plain look at the cells is not enough.</summary>
    public bool IsUnsettled { get; set; }

    public VbaPlain Thing { get; }

    public VbaPlain Sheets { get; }

    public VbaPlain Names { get; }

    public VbaPlain Window { get; }

    public VbaPlain Caches { get; }
}

/// <summary>
/// Several workbooks. A macro has its own one, and another one only when it is open already, the macro calls it by its name, and the user has said yes to that very workbook
/// (<see cref="Wish"/>, <see cref="Give"/>). There is no way to open, to list or to close one. Each is changed through its own editor, as a single step of its own history.
/// </summary>
public sealed partial class VbaRunner
{
    /// <summary>One macro cannot ask for more than these.</summary>
    private const int MostBooks = 20;

    private readonly VbaBook _home;
    private readonly List<VbaBook> _books = [];

    /// <summary>The one in front, and the one that is worked with just now: that of the thing whose member is asked for.</summary>
    private VbaBook _front, _hand;

    private bool _isInMember;
    private VbaError? _late;

    /// <summary>The workbook whose members are being used.</summary>
    internal VbaBook Hand => _hand;

    internal VbaBook Home => _home;

    internal VbaBook InFront => _front;

    public Editor Editor => _hand.Editor;

    public Workbook Book => _hand.Editor.Book;

    /// <summary>The other workbooks it has changed.</summary>
    public IReadOnlyList<Editor> ChangedOthers => [.. _changedOthers];

    private readonly List<Editor> _changedOthers = [];

    /// <summary>The workbook it wants to have; the user has to be asked, and <see cref="Give"/> or <see cref="HasNone"/> has to follow. Null otherwise.</summary>
    public VbaWish? Wish { get; private set; }

    /// <summary>It cannot go on before the user has said something: a question of the macro, or whether it may have another workbook.</summary>
    public bool IsAsking => Question is not null || Wish is not null;

    // ---- Whose turn it is ----

    /// <summary>
    /// Everything a member does, it does in the workbook its thing belongs to. What belongs to no workbook (the application, a list) works with the one in front.
    /// </summary>
    /// <returns>What <see cref="Leave"/> needs to know.</returns>
    private (VbaBook Hand, bool IsInside) Enter(VbaObject thing)
    {
        var was = (_hand, _isInMember);
        if (_books.Count > 1)
        {
            _hand = thing.On is { } book ? Of(book) : _isInMember ? _hand : _front;
        }
        _isInMember = true;
        return was;
    }

    private void Leave((VbaBook Hand, bool IsInside) was)
    {
        _isInMember = was.IsInside;
        _hand = was.IsInside ? was.Hand : _front;
    }

    /// <summary>Does something in the workbook of a sheet.</summary>
    internal void InBook(Sheet sheet, Action work)
    {
        var hand = _hand;
        _hand = Of(sheet.Book);
        try
        {
            work();
        }
        finally
        {
            _hand = hand;
        }
    }

    private VbaBook Of(Workbook book)
    {
        if (_hand.Book == book)
        {
            return _hand;
        }
        foreach (var b in _books)
        {
            if (b.Book == book)
            {
                return b;
            }
        }
        // Nobody has given it: there is no way it could have come here.
        throw new MacroRefusedException("macro.vba.outside", "Workbook");
    }

    /// <summary>Brings a workbook to the front, as far as the macro is concerned.</summary>
    internal void BringToFront(Workbook book)
    {
        _front = Of(book);
        if (!_isInMember)
        {
            _hand = _front;
        }
    }

    // ---- Asking for another one ----

    /// <summary>A workbook by its name. Its own one it always has; for another one the user is asked, and what comes of it takes the place of what is returned here.</summary>
    internal VbaObject? BookNamed(object? index, bool window)
    {
        var plain = Plain(index);
        if (plain is not string name)
        {
            // Which one is the first depends on what the user has opened before: it could be any.
            throw Unsupported(window ? "Windows(1)" : "Workbooks(1)");
        }
        if (_home.Name is null)
        {
            throw Unsupported(window ? "Windows" : "Workbooks");
        }
        name = name.Trim();
        if (name.Length is 0 or > 260 || name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0)
        {
            // No open workbook is called like this. A path least of all.
            throw new VbaError(9);
        }
        if (_books.Find(b => IsCalled(b, name)) is { } there)
        {
            return window ? there.Window : there.Thing;
        }
        if (_books.Count > MostBooks)
        {
            throw new VbaError(7);
        }
        (Wish, _wantsWindow) = (new VbaWish(name), window);
        return null;
    }

    private bool _wantsWindow;

    private static bool IsCalled(VbaBook book, string name) => book.Name is { } own && own.Equals(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>The user lets the macro have the workbook it has asked for.</summary>
    /// <param name="editor">That of the workbook: it is open, and nobody else works with it until the macro is over.</param>
    /// <param name="name">What it is called.</param>
    /// <param name="sheet">The sheet in front there.</param>
    /// <param name="selected">What is selected there.</param>
    /// <param name="mayWrite">False: it may only be read, and the macro is stopped when it wants to change something.</param>
    public void Give(Editor editor, string name, Sheet sheet, IReadOnlyList<Area> selected, bool mayWrite)
    {
        if (Wish is not { } wish || !name.Equals(wish.Name, StringComparison.OrdinalIgnoreCase) || _books.Exists(b => b.Book == editor.Book))
        {
            throw new InvalidOperationException("Nobody has asked for this workbook.");
        }
        if (editor.Recorder is not null || editor.Book.History.IsRunning)
        {
            throw new InvalidOperationException("The workbook is not free.");
        }
        Wish = null;
        sheet = sheet.IsWorksheet ? sheet : editor.Book.Sheets.First(s => s.IsWorksheet);
        var book = new VbaBook(editor, name, sheet, selected[0]) { IsReadOnly = !mayWrite };
        _books.Add(book);
        _selections[sheet] = (new VbaRange(this, sheet, selected), new VbaRange(this, sheet, [Area.Of(selected[0].Row1, selected[0].Col1)]));
        if (mayWrite && !_isResting)
        {
            editor.Book.History.StartGroup("undo.macro", book.Began);
        }
        _stack[_top - 1] = _wantsWindow ? book.Window : book.Thing;
    }

    /// <summary>There is no such open workbook. For the macro this is the same error as in Excel, and it may deal with it.</summary>
    public void HasNone()
    {
        if (Wish is null)
        {
            throw new InvalidOperationException("Nobody has asked for a workbook.");
        }
        Wish = null;
        _late = new VbaError(9);
    }

    // ---- All of them together ----

    /// <summary>Those that may be changed.</summary>
    private IEnumerable<VbaBook> Open => _books.Where(b => !b.IsReadOnly);

    private void StartGroups()
    {
        foreach (var b in Open)
        {
            b.Book.History.StartGroup("undo.macro", b.Began);
        }
    }

    /// <summary>Makes one step in each of them; whether anything has changed in any.</summary>
    private bool EndGroups()
    {
        var any = false;
        foreach (var b in Open)
        {
            if (!b.Book.History.EndGroup())
            {
                continue;
            }
            any = true;
            if (b != _home && !_changedOthers.Contains(b.Editor))
            {
                _changedOthers.Add(b.Editor);
            }
        }
        return any;
    }

    /// <summary>Takes back what was done in each of them since the last step: all of them, whatever one of them says.</summary>
    private void CancelGroups()
    {
        List<Exception>? failed = null;
        foreach (var b in Open)
        {
            try
            {
                b.Book.History.CancelGroup();
            }
            catch (Exception e)
            {
                (failed ??= []).Add(e);
            }
        }
        if (failed is not null)
        {
            throw new AggregateException(failed);
        }
    }

    /// <summary>A round of work is a run of the history of each workbook: when it fails, each takes back its own part.</summary>
    private void RunIn(int at, Action work)
    {
        while (at < _books.Count && _books[at].IsReadOnly)
        {
            at++;
        }
        if (at == _books.Count)
        {
            work();
            return;
        }
        _books[at].Book.History.Run("undo.macro", () => RunIn(at + 1, work));
    }

    /// <summary>While it works nothing else may use the editors, and what is only to be read cannot be changed.</summary>
    private void Fence(bool on)
    {
        foreach (var b in _books)
        {
            b.Editor.IsFenced = on;
            b.Editor.IsOnlyRead = on && b.IsReadOnly;
        }
    }

    private int ChangesSoFar
    {
        get
        {
            var n = 0;
            foreach (var b in _books)
            {
                n += b.Book.History.GroupSize;
            }
            return n;
        }
    }

    /// <summary>Brings the results in all of them up to date.</summary>
    private void RefreshAll()
    {
        foreach (var b in _books)
        {
            if (b.IsStale)
            {
                InBook(b.Active.Book == b.Book ? b.Active : b.First, Refresh);
            }
        }
    }
}
