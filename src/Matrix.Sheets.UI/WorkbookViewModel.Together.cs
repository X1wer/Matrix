// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>
/// Several sheets that are worked on together. Only one of them can be seen, so the window always says which they are, what is going to change and what stands there on the others; and
/// before anything on one of the others is lost, it asks.
/// </summary>
public sealed partial class WorkbookViewModel
{
    /// <summary>So many sheets are named, one by one; of the others it is said how many there are.</summary>
    private const int MostNamed = 6;

    /// <summary>In larger selections it is not looked for what stands on the other sheets while one goes about.</summary>
    private const long MostLookedAt = 20_000;

    /// <summary>What was said when they were taken apart.</summary>
    private string? _left;

    public ICommand TogetherCommand { get; private set; } = null!;

    /// <summary>Only the sheet in front again.</summary>
    public ICommand ApartCommand { get; private set; } = null!;

    /// <summary>The numbers of several sheets on one.</summary>
    public ICommand GatherCommand { get; private set; } = null!;

    private void MakeTogetherCommands()
    {
        TogetherCommand = new RelayCommand(() => Open(new TogetherPanel(this)), () => IsWorksheet);
        ApartCommand = new RelayCommand(() => Leave(), () => IsTogether);
        GatherCommand = new RelayCommand(() => Open(new GatherPanel(this)));
    }

    public bool IsTogether => Editor.IsTogether;

    /// <summary>"3 sheets together: January, February, March"; null when only one sheet is worked on.</summary>
    public string? TogetherText { get; private set; }

    /// <summary>Which cells change on all of them, and what stands there on the others now.</summary>
    public string? TogetherWhat { get; private set; }

    // ---- Which sheets ----

    /// <summary>These are worked on together from now on, with the one in front.</summary>
    public void Join(IReadOnlyCollection<Sheet> sheets)
    {
        if (!FinishTyping())
        {
            return;
        }
        if (!Editor.MayJoin(_sheet))
        {
            Shell.ShowToast(Loc.F(_sheet.IsProtected ? "Together_NotLocked" : "Together_NotThis", _sheet.Name));
            return;
        }
        if (Panel is { WorksTogether: false, IsEntered: false } form && sheets.Any(s => s != _sheet && Editor.MayJoin(s)))
        {
            // It would have to be closed, and what has been filled in there would be gone without a word.
            Shell.ShowToast(Loc.F("Together_FormOpen", form.Title));
            return;
        }
        // Cut cells can be put into one place only.
        if (_copied is { IsCut: true })
        {
            ForgetCopy();
        }
        Editor.SetTogether([.. sheets, _sheet]);
        if (_left is { } left)
        {
            Shell.TakeBackToast(left);
        }
        if (IsTogether && Panel is { WorksTogether: false })
        {
            ClosePanel();
        }
        ShowTogether();
    }

    /// <summary>Back to one sheet.</summary>
    /// <param name="say">The user is told, because it was not a button of just that name.</param>
    public void Leave(bool say = true)
    {
        if (!IsTogether)
        {
            return;
        }
        Editor.SetTogether([]);
        ShowTogether();
        if (say)
        {
            SayApart(_sheet);
        }
    }

    private void SayApart(Sheet front) => Shell.ShowToast(_left = Loc.F("Together_Left", front.Name));

    /// <summary>A tab was pressed with Ctrl: the sheet joins, or goes.</summary>
    internal void ToggleTogether(Sheet sheet)
    {
        if (sheet == _sheet)
        {
            return;
        }
        if (Editor.Together.Contains(sheet))
        {
            Join([.. Editor.Together.Where(s => s != sheet)]);
            return;
        }
        if (!Editor.MayJoin(sheet))
        {
            Shell.ShowToast(Loc.F(sheet.IsProtected ? "Together_NotLocked" : "Together_NotThis", sheet.Name));
            return;
        }
        Join([.. Editor.Together, sheet]);
    }

    /// <summary>A tab was pressed with Shift: all from the one in front to it.</summary>
    internal void JoinUpTo(Sheet sheet)
    {
        var (i, j) = (Book.Sheets.IndexOf(_sheet), Book.Sheets.IndexOf(sheet));
        Join([.. Book.Sheets.Skip(Math.Min(i, j)).Take(Math.Abs(i - j) + 1).Where(Editor.MayJoin)]);
    }

    /// <summary>With the keyboard: the next sheet after the last of them (or before the first) joins as well.</summary>
    internal void JoinNext(int by)
    {
        var all = Book.Sheets.Where(Editor.MayJoin).ToList();
        var edge = by > 0 ? all.IndexOf(Editor.Together.LastOrDefault() ?? _sheet) : all.IndexOf(Editor.Together.FirstOrDefault() ?? _sheet);
        if (edge >= 0 && edge + by >= 0 && edge + by < all.Count)
        {
            Join([.. Editor.Together, all[edge + by]]);
        }
    }

    /// <summary>They are others than before.</summary>
    private void ShowTogether()
    {
        if (IsTogether && !_wasTogether && AreStartsOn && SelfStarts?.HearsChanges == true)
        {
            Shell.ShowToast(Loc.Get("VbaSelf_Together"));
        }
        _wasTogether = IsTogether;
        RefreshTabs();
        TellTogether();
        Raise(nameof(IsTogether));
        (Panel as TogetherPanel)?.Read();
        PlaceChanged?.Invoke();
    }

    // ---- What the window says ----

    /// <summary>What is said about them is put together anew: another cell is chosen, or something has changed.</summary>
    private void TellTogether()
    {
        if (!IsTogether)
        {
            if (TogetherText is not null)
            {
                (TogetherText, TogetherWhat) = (null, null);
                Raise(nameof(TogetherText));
                Raise(nameof(TogetherWhat));
            }
            return;
        }
        if (Shell.IsAway)
        {
            Shell.WhenBack(TellTogether);
            return;
        }
        var all = Editor.Together;
        var text = all.Count <= MostNamed ? Loc.F("Together_Now", all.Count, string.Join(", ", all.Select(s => s.Name))) : Loc.F("Together_NowMany", all.Count, string.Join(", ", all.Take(MostNamed - 1).Select(s => s.Name)), all.Count - MostNamed + 1);
        var what = IsWorksheet && all.Contains(_sheet) ? WhatChanges(all) : null;
        if (text != TogetherText)
        {
            TogetherText = text;
            Raise(nameof(TogetherText));
        }
        if (what != TogetherWhat)
        {
            TogetherWhat = what;
            Raise(nameof(TogetherWhat));
        }
    }

    private string WhatChanges(IReadOnlyList<Sheet> all)
    {
        var areas = Place.Areas;
        if (areas.Count == 1 && !IsAreaSelected)
        {
            var (row, col) = (Place.Active.Row, Place.Active.Col);
            var others = all.Where(s => s != _sheet).Select(s => (s.Name, Text: ShownShort(s, OwnCellOf(s, row, col)))).ToList();
            var here = ShownShort(_sheet, OwnCellOf(_sheet, row, col));
            var now = others.TrueForAll(o => o.Text.Length == 0) ? Loc.Get("Together_OthersEmpty")
                : others.TrueForAll(o => o.Text == here) ? Loc.Get("Together_OthersSame")
                : Loc.F("Together_Others", string.Join("; ", others.OrderBy(o => o.Text.Length == 0).Take(3).Select(o => o.Name + ": " + (o.Text.Length > 0 ? o.Text : Loc.Get("Together_Empty")))) + (others.Count > 3 ? "; …" : ""));
            return Loc.F("Together_Cell", all.Count, A1.Cell(row, col)) + " " + now;
        }
        var said = Loc.F("Together_Area", all.Count, string.Join(", ", areas.Take(3).Select(a => A1.Range(a))) + (areas.Count > 3 ? ", …" : ""));
        if (areas.Sum(a => a.Intersect(_sheet.UsedArea)?.Count ?? 0) * all.Count > MostLookedAt || areas.Count > 100)
        {
            return said;
        }
        var different = Editor.OtherContentIn(_sheet, areas).Sum(o => o.Cells);
        return different == 0 ? said : said + " " + Loc.F("Together_OthersArea", different);
    }

    private static CellPos OwnCellOf(Sheet sheet, int row, int col) => sheet.MergeAt(row, col)?.TopLeft ?? new CellPos(row, col);

    private string ShownShort(Sheet sheet, CellPos at) => Editor.Shown(sheet, at.Row, at.Col).ReplaceLineEndings(" ").Trim() is var text && text.Length > 24 ? text[..24] + "…" : text;

    /// <summary>What a refusal says, with the sheet it came from when that is not the one in front.</summary>
    internal static string Said(EditRefusedException e) => e.On is { } sheet ? Loc.F("Together_On", sheet, Loc.F(e.Key, e.Args)) : Loc.F(e.Key, e.Args);

    // ---- Changing all of them ----

    /// <summary>Changes the sheet in front, or all that are worked on together.</summary>
    /// <param name="edit">What is done to a sheet. It must not touch the window.</param>
    /// <param name="cells">So many cells are about to be written on each.</param>
    /// <param name="keepsCopy">What was copied can be pasted once more afterwards.</param>
    /// <returns>False when it was refused or called off; nothing has changed then.</returns>
    internal bool DoEach(Action<Sheet> edit, long cells = 0, bool keepsCopy = false)
    {
        var (front, where) = (_sheet, IsWorksheet ? Place.Area : Area.Of(0, 0));
        _keepCopy = keepsCopy;
        try
        {
            return Do(() => Editor.OnEach(front, where, edit), cells: cells * Math.Max(1, Editor.Together.Count));
        }
        finally
        {
            _keepCopy = false;
        }
    }

    /// <summary>
    /// The same for what takes something away or writes over it. When there is something else on one of the sheets that are not to be seen, the user is asked first: change all of
    /// them, only the one in front, or nothing.
    /// </summary>
    /// <param name="lost">The cells whose content goes.</param>
    /// <param name="edit">What is done to a sheet.</param>
    /// <param name="then">What comes after it, when it was done.</param>
    /// <param name="cells">So many cells are about to be written on each.</param>
    /// <param name="keepsCopy">What was copied can be pasted once more afterwards.</param>
    /// <param name="loses">What of the cells goes.</param>
    internal void ReplaceOnEach(IReadOnlyList<Area> lost, Action<Sheet> edit, Action? then = null, long cells = 0, bool keepsCopy = false, Loses loses = Loses.Contents)
    {
        if (!IsTogether)
        {
            if (DoEach(edit, cells, keepsCopy))
            {
                then?.Invoke();
            }
            return;
        }
        ShellHost.Watch(AskAndReplaceAsync(lost, edit, then, cells, keepsCopy, loses));
    }

    private async Task AskAndReplaceAsync(IReadOnlyList<Area> lost, Action<Sheet> edit, Action? then, long cells, bool keepsCopy, Loses loses)
    {
        if (!FinishTyping())
        {
            return;
        }
        var front = _sheet;
        if (FindOut(() => Editor.OtherContentIn(front, lost, loses)) is not { } others)
        {
            return;
        }
        var alone = false;
        if (others.Count > 0)
        {
            switch (await AskAboutOthersAsync(others, front, mayBeAlone: true))
            {
                case Wanted.All:
                    break;
                case Wanted.OnlyThis:
                    Leave(say: false);
                    alone = true;
                    break;
                default:
                    return;
            }
        }
        if (_sheet == front && DoEach(edit, cells, keepsCopy))
        {
            then?.Invoke();
        }
        if (alone)
        {
            // Last, because an edit that takes long clears what was said before it.
            SayApart(front);
        }
    }

    private enum Wanted { Nothing, OnlyThis, All }

    /// <summary>Shows what the other sheets would lose. The way in which nothing is lost comes first: that is what Enter does.</summary>
    /// <param name="others">What they hold.</param>
    /// <param name="front">The sheet it is done on first. While a formula is typed, another one may be seen.</param>
    /// <param name="mayBeAlone">It can be done on that sheet only.</param>
    private async Task<Wanted> AskAboutOthersAsync(IReadOnlyList<OtherContent> others, Sheet front, bool mayBeAlone)
    {
        var lines = others.Take(MostNamed).Select(o => o.Cells == 1 ? Loc.F("Together_AskOne", o.Sheet.Name, o.First, What(o)) : Loc.F("Together_AskMany", o.Sheet.Name, o.Cells, o.First, What(o))).ToList();
        if (others.Count > MostNamed)
        {
            lines.Add(Loc.F("Together_AskMore", others.Count - MostNamed));
        }
        var (here, all) = (Loc.F("Together_AskHere", front.Name), Loc.F("Together_AskAll", Editor.Together.Count));
        var answer = await Shell.AskAsync(Loc.Get("Together_AskTitle"), string.Join("\n", lines) + "\n\n" + Loc.Get("Together_AskText"), mayBeAlone ? [here, all] : [all]);
        return answer == (mayBeAlone ? 1 : 0) ? Wanted.All : answer == 0 ? Wanted.OnlyThis : Wanted.Nothing;

        static string What(OtherContent o) => o.IsNote ? Loc.F("Cell_Note", Short(o.Shown)) : Short(o.Shown);

        static string Short(string text) => text.ReplaceLineEndings(" ") is var one && one.Length > 40 ? one[..40] + "…" : one;
    }

    /// <summary>What is being typed would write over something on another sheet.</summary>
    private async Task AskAboutTypingAsync(EditSession s, IReadOnlyList<OtherContent> others, bool everywhere)
    {
        if (_view is not { Grid.Editor: var editor } || Shell.HasDialog)
        {
            return;
        }
        var typed = editor.Typed;
        var answer = await AskAboutOthersAsync(others, s.Sheet, mayBeAlone: true);
        if (editor.Session != s)
        {
            return;
        }
        if (answer == Wanted.OnlyThis)
        {
            Leave(say: false);
        }
        s.ForAll = answer == Wanted.All ? (typed, everywhere) : null;
        editor.GoOnTyping(finish: answer != Wanted.Nothing);
        if (answer == Wanted.OnlyThis)
        {
            SayApart(s.Sheet);
        }
    }

    private bool _wasTogether;

    /// <summary>For what can only be done on one sheet, and would ask or open something first: says so. True when sheets are together.</summary>
    private bool IsOnlyForOne()
    {
        if (!IsTogether)
        {
            return false;
        }
        Shell.ShowToast(Loc.F("refused.together", Editor.Together.Count));
        return true;
    }

    /// <summary>What has come onto the other sheets has to fit into their columns, too.</summary>
    private void GrowOthers(IReadOnlyList<Area> areas)
    {
        if (!IsTogether || _view is null || !Book.History.CanUndo)
        {
            return;
        }
        var wider = Editor.Together.Where(s => s != _sheet).Select(s => (Sheet: s, Columns: WiderOn(s, new Metrics(s, 1, 1, _view.Grid.Texts), areas, null))).Where(x => x.Columns.Count > 0).ToList();
        if (wider.Count > 0)
        {
            Book.History.Extend(() => Editor.WithinTogether(() =>
            {
                foreach (var (sheet, columns) in wider)
                {
                    foreach (var (c, w) in columns)
                    {
                        Editor.SetWidth(sheet, c, c, w, custom: false);
                    }
                }
            }));
        }
    }

    /// <summary>What has been put onto the sheet in front by a panel has to fit into its columns, as part of the same step.</summary>
    internal void FitNumbers(Area area) => GrowColumns([area]);

    /// <summary>The selected cells of the sheet in front, as they are, onto the others.</summary>
    internal void CopyToOthers()
    {
        var (front, area) = (_sheet, Place.Area);
        if (Place.Areas.Count > 1)
        {
            Shell.ShowToast(Loc.Get("Copy_OneArea"));
            return;
        }
        if (IsTogether)
        {
            var count = Editor.Together.Count - 1;
            ShellHost.Watch(CopyAsync());

            async Task CopyAsync()
            {
                if (!FinishTyping() || FindOut(() => Editor.OtherContentIn(front, [area], Loses.Contents | Loses.Notes | Loses.HiddenToo)) is not { } others)
                {
                    return;
                }
                if (others.Count > 0 && await AskAboutOthersAsync(others, front, mayBeAlone: false) != Wanted.All)
                {
                    return;
                }
                if (Do(() => Editor.CopyToOthers(front, area), cells: area.Count * count))
                {
                    Shell.ShowToast(Loc.F("Together_Copied", A1.Range(area), count));
                }
            }
        }
    }
}
