// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>What is said about a cell that looks like a slip.</summary>
internal static class SuspectWords
{
    public static string Title(Suspect s) => Loc.Get("Suspect_" + s.Kind);

    /// <summary>For the card under the mouse: in one or two sentences.</summary>
    public static string Short(Suspect s) => Loc.Get("Suspect_" + s.Kind + "_Short");
}

/// <summary>Another cell of the sheet that looks like a slip.</summary>
public sealed record SuspectItem(CellPos At, string Where, string What)
{
    public string Spoken => Loc.F("Trace_GoTo", Where, What);
}

/// <summary>
/// "Why is there a mark?" About the active cell: what looks wrong, why it matters, and what can be done. Below it the others of the sheet, one after the other. Nothing is changed but by a button
/// that says what it is going to do.
/// </summary>
public sealed class SuspectPanel : FollowPanel
{
    /// <summary>So many are listed.</summary>
    private const int MostShown = 40;

    /// <summary>So many are looked for.</summary>
    private const int MostFound = 1000;

    private IReadOnlyList<Suspect> _all = [];
    private (Sheet? Sheet, long Position) _known;

    public SuspectPanel(WorkbookViewModel book)
        : base(book, "Suspect_Title", null)
    {
        MendCommand = new RelayCommand(Mend, () => MendText is not null);
        MendAllCommand = new RelayCommand(MendAll, () => MendAllText is not null);
        QuietCommand = new RelayCommand(() => Go(() => Book.Quieten(Book.Sheet, Suspect!, true)), () => CanQuieten);
        LoudCommand = new RelayCommand(() => Go(() => Book.Quieten(Book.Sheet, Quiet!, false)), () => IsQuiet);
        TraceCommand = new RelayCommand(() => Book.Open(new TracePanel(Book, this)), () => Suspect?.Kind == SuspectKind.Error);
        NextCommand = new RelayCommand(Next, () => HasOthers);
        GoToCommand = new RelayCommand(i => GoTo(((SuspectItem)i!).At));
        Look();
    }

    /// <summary>Opened from a cell with which nothing is wrong: the next one that has something is what one wants to see.</summary>
    internal void Begin()
    {
        if (Suspect is null && Quiet is null && _all.Count > 0)
        {
            Next();
        }
    }

    /// <summary>What is changed from here would only reach the sheet in front.</summary>
    public override bool WorksTogether => false;

    public override bool IsEntered => true;

    /// <summary>What is wrong with the active cell; null when nothing is.</summary>
    internal Suspect? Suspect { get; private set; }

    /// <summary>The same, when somebody has said that it is all right.</summary>
    internal Suspect? Quiet { get; private set; }

    public bool HasSuspect => Suspect is not null;

    public bool IsQuiet => Quiet is not null;

    public string What => Suspect is { } s ? SuspectWords.Title(s) : "";

    /// <summary>Why, with the cells it is about.</summary>
    public string Why { get; private set; } = "";

    /// <summary>The formula it could have instead, as it would be typed; null when there is none.</summary>
    public string? Proposal { get; private set; }

    /// <summary>What stands there now, and what would.</summary>
    public string? Effect { get; private set; }

    /// <summary>For a text that is a number: which one. A button must not turn it into something nobody has thought of.</summary>
    public string? Becomes { get; private set; }

    public string? MendText { get; private set; }

    public string? MendAllText { get; private set; }

    public bool CanTrace => Suspect?.Kind == SuspectKind.Error;

    /// <summary>Numbers from before the last change are never all right.</summary>
    public bool CanQuieten => Suspect is { } s && !s.Kind.IsOld();

    /// <summary>Said of a cell with which nothing is wrong.</summary>
    public string? State { get; private set; }

    public ICommand MendCommand { get; }

    public ICommand MendAllCommand { get; }

    public ICommand QuietCommand { get; }

    public ICommand LoudCommand { get; }

    public ICommand TraceCommand { get; }

    public ICommand NextCommand { get; }

    public ICommand GoToCommand { get; }

    // ---- The others ----

    public IReadOnlyList<SuspectItem> Others { get; private set; } = [];

    public bool HasOthers => _all.Any(s => s.At != Suspect?.At);

    /// <summary>How many there are on the sheet.</summary>
    public string Count { get; private set; } = "";

    /// <summary>The marks are shown on the sheets.</summary>
    public bool IsOn
    {
        get => Book.MarksSuspects;
        set
        {
            Book.MarkSuspects(value);
            Look();
        }
    }

    /// <summary>The cells the active one is compared with, or leaves out.</summary>
    public override IReadOnlyList<TraceMark> MarksOn(Sheet sheet) => Suspect is not { } s || sheet != Book.Sheet ? []
        : s.Left is { } left ? [new TraceMark(s.Range!.Value, true), new TraceMark(left, false)] : s.Like is { } like ? [new TraceMark(Area.Of(like.Row, like.Col), true)] : [];

    protected override void Read()
    {
        (Suspect, Quiet, Why, Proposal, Effect, Becomes, MendText, MendAllText, State) = (null, null, "", null, null, null, null, null, null);
        if (Cell is not var (sheet, at))
        {
            (_all, Others, Count) = ([], [], "");
            return;
        }
        Suspect = sheet.Suspects.At(at.Row, at.Col);
        Quiet = sheet.Suspects.QuietAt(at.Row, at.Col);
        if (Suspect is { } s)
        {
            Tell(sheet, s);
        }
        else
        {
            State = Loc.Get(Quiet is null ? "Suspect_Fine" : "Suspect_IsQuiet");
        }
        var now = (sheet, Editor.Book.History.Position);
        if (_known != now)
        {
            // In a long list nobody waits for all of it after every number he types: what was found before is looked at once more, and the rest when the panel is opened anew.
            _all = _known.Sheet == sheet && Editor.Book.IsLarge ? [.. _all.Where(x => sheet.Suspects.At(x.At.Row, x.At.Col)?.Kind == x.Kind)] : Book.FindOut(() => sheet.Suspects.All(MostFound)) ?? [];
            _known = now;
        }
        // From the active one on: that is the order in which "next" goes.
        var order = _all.Where(x => x.At != at).OrderBy(x => After(x.At, at) ? 0 : 1).ToList();
        Others = [.. order.Take(MostShown).Select(x => new SuspectItem(x.At, CellWords.Label(sheet, x.At) is { Length: > 0 } label ? $"{x.At} – {label}" : x.At.ToString(), SuspectWords.Title(x)))];
        Count = _all.Count >= MostFound ? Loc.F("Suspect_CountMany", MostFound) : _all.Count == 0 ? Loc.Get("Suspect_None") : Loc.F("Suspect_Count", _all.Count);
    }

    private static bool After(CellPos a, CellPos b) => a.Row > b.Row || a.Row == b.Row && a.Col > b.Col;

    private void Tell(Sheet sheet, Suspect s)
    {
        string Value(CellValue v) => v.IsNumber ? CellWords.Value(sheet, s.At, v.Number) : v.IsError ? Errors.Name(v.Error, Editor.Syntax.Hungarian) : v.IsText ? CellWords.Short(v.Text, 60) : Loc.Get(v.IsBool && v.Bool ? "Suspect_True" : "Suspect_False");
        var may = Editor.MayWrite(sheet, s.At);
        switch (s.Kind)
        {
            case SuspectKind.Error:
                var error = sheet.ValueAt(s.At.Row, s.At.Col).Error;
                var others = error == ErrorCode.Ref ? Editor.OthersOf(sheet, s.At.Row, s.At.Col) : [];
                Why = others.Count == 0 ? Loc.Get(TracePanel.FaultOf(error))
                    : Loc.F(others.All(o => Editor.Book.Others.All.Any(b => b?.Name == o)) ? "Suspect_Unread" : "Suspect_Unknown", string.Join(", ", others.Take(3).Select(o => LinkTarget.Readable(o.Trim('[', ']'), 60))));
                return;
            case SuspectKind.Behind or SuspectKind.Slow:
                Why = Loc.Get("Suspect_" + s.Kind + "_Why");
                MendText = Loc.Get("Suspect_Behind_Mend");
                return;
            case SuspectKind.Kept:
                Why = Loc.Get("Suspect_Kept_Why");
                MendText = may ? Loc.Get("Suspect_Kept_Mend") : null;
                return;
            case SuspectKind.TextNumber or SuspectKind.TextDate:
                var text = CellWords.Short(sheet.ValueAt(s.At.Row, s.At.Col).Text.Trim(), 40);
                Why = Loc.F("Suspect_" + s.Kind + "_Why", text);
                Becomes = Editor.NumberFor(sheet, s.At) is { } number ? Loc.F("Suspect_Becomes", text, number) : null;
                MendText = may ? Loc.Get("Suspect_" + s.Kind + "_Mend") : null;
                // How many there are is looked up once for each state of the workbook, and where there may be very many of them, on the side.
                var together = may ? Together(sheet, s).Count : 0;
                MendAllText = together > 1 ? Loc.F("Suspect_" + s.Kind + "_MendAll", together, A1.Col(s.At.Col)) : null;
                return;
            case SuspectKind.Omits:
                Why = Loc.F("Suspect_Omits_Why", A1.Range(s.Range!.Value), s.Left!.Value.IsSingle ? A1.Range(s.Left.Value) : Loc.F("Suspect_Cells", A1.Range(s.Left.Value)));
                break;
            default:
                Why = Loc.F("Suspect_" + s.Kind + "_Why", s.Like!.Value);
                break;
        }
        if (Editor.ProposalFor(sheet, s) is var (formula, result))
        {
            Proposal = CellWords.Short(formula, 400);
            Effect = Loc.F("Suspect_Effect", CellWords.Value(sheet, s.At), Value(result));
            MendText = may ? Loc.Get("Suspect_Mend") : null;
        }
    }

    private (object Version, CellPos At, IReadOnlyList<CellPos> All)? _together;

    /// <summary>Those above and below that are the same; none when the user has called it off.</summary>
    private IReadOnlyList<CellPos> Together(Sheet sheet, Suspect s)
    {
        var now = (sheet, Editor.Book.Calculator.Version, s.Kind);
        if (_together is var (version, _, known) && version.Equals(now) && known.Contains(s.At))
        {
            return known;
        }
        var all = Book.FindOut(() => sheet.Suspects.Together(s)) ?? [];
        _together = all.Count == 0 ? null : (now, s.At, all);
        return all;
    }

    // ---- What the buttons do ----

    private void Go(Func<bool> edit)
    {
        var had = Book.SheetView.IsInPanel;
        if (edit())
        {
            var said = Book.Shell.Toast;
            Look();
            Book.SheetView.PanelAnew(had);
            if (said is not null && Book.Shell.Toast is null)
            {
                // Looking through a long sheet has taken it away before anybody could read it.
                Book.Shell.ShowToast(said);
            }
        }
    }

    private void Mend()
    {
        if (Suspect is not { } s || Cell is not var (sheet, _))
        {
            return;
        }
        if (s.Kind is SuspectKind.Behind or SuspectKind.Slow)
        {
            Go(Book.CatchUpTables);
            return;
        }
        if (s.Kind == SuspectKind.Kept)
        {
            Go(() => Book.Do(() => Editor.WorkOutHere(sheet, s.At)));
            return;
        }
        Go(() =>
        {
            var formula = s.Kind is SuspectKind.TextNumber or SuspectKind.TextDate ? null : Editor.ProposalFor(sheet, s)?.Formula;
            if (!(formula is null ? Book.Do(() => Editor.MakeNumbers(sheet, [Area.Of(s.At.Row, s.At.Col)])) : Book.Do(() => Editor.SetInput(sheet, s.At.Row, s.At.Col, formula, accept: true))))
            {
                return false;
            }
            Book.Widen(sheet, s.At);
            Book.Shell.ShowToast(Loc.F("Suspect_Mended", s.At));
            return true;
        });
    }

    private void MendAll()
    {
        if (Suspect is not { } s || Cell is not var (sheet, _))
        {
            return;
        }
        Go(() =>
        {
            var all = Together(sheet, s);
            if (all.Count == 0)
            {
                return false;
            }
            // Neighbours as one area: thousands of single cells would be a long list in a recording.
            var areas = new List<Area>();
            foreach (var at in all)
            {
                if (areas.Count > 0 && areas[^1].Row2 == at.Row - 1)
                {
                    areas[^1] = areas[^1] with { Row2 = at.Row };
                }
                else
                {
                    areas.Add(Area.Of(at.Row, at.Col));
                }
            }
            if (!Book.Do(() => Editor.MakeNumbers(sheet, areas), cells: all.Count))
            {
                return false;
            }
            Book.Shell.ShowToast(Loc.F("Suspect_MendedAll", all.Count));
            return true;
        });
    }

    private void Next()
    {
        if (Cell is var (_, at) && _all.Count > 0)
        {
            GoTo((_all.FirstOrDefault(s => After(s.At, at)) ?? _all[0]).At);
        }
    }

    private void GoTo(CellPos at)
    {
        if (Cell is var (sheet, _))
        {
            Follow(sheet, sheet.MergeAt(at.Row, at.Col) ?? Area.Of(at.Row, at.Col));
        }
    }
}
