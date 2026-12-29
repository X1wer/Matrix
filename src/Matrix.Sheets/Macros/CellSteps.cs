// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Serialization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>Something typed into a cell, or into all the selected ones.</summary>
public sealed record TypeStep(string Text) : MacroStep
{
    /// <summary>For several cells: the one the formula is written for.</summary>
    public CellPos? Active { get; init; }

    /// <summary>It was let in although it does not suit the check of the cell.</summary>
    public bool Accept { get; init; }

    internal override bool Overwrites => true;

    internal override IEnumerable<(string Text, CellPos At)> Formulas() => [(Text, Host)];

    private CellPos Host => Active ?? At[0].TopLeft;

    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        // The cell the formula is written for stays where it is in its area.
        var index = Active is { } a ? Math.Max(0, At.ToList().FindIndex(x => x.Contains(a))) : 0;
        var host = new CellPos(Math.Min(areas[index].Row1 + Host.Row - At[index].Row1, areas[index].Row2), Math.Min(areas[index].Col1 + Host.Col - At[index].Col1, areas[index].Col2));
        var text = p.Formula(this, Text, Host, host);
        if (Active is null)
        {
            p.Editor.SetInput(sheet, host.Row, host.Col, text, Accept);
        }
        else
        {
            p.Editor.SetInputs(sheet, areas, host, text, Accept);
        }
    }

    internal override bool IsSound() => base.IsSound() && Text.Length <= MaxText && (Active is not { } a || At.Any(x => x.Contains(a)));
}

/// <summary>One of the choices of a cell.</summary>
public sealed record ChooseStep(string Text) : MacroStep
{
    internal override bool Overwrites => true;

    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        if (sheet.Checks.ChoicesAt(area.Row1, area.Col1)?.Shown.FirstOrDefault(c => c.Text == Text) is { } choice)
        {
            p.Editor.Choose(sheet, area.Row1, area.Col1, choice);
        }
        else
        {
            p.Editor.SetInput(sheet, area.Row1, area.Col1, Editor.IsFormula(Text) ? "'" + Text : Text);
        }
    }

    internal override bool IsSound() => base.IsSound() && Text.Length <= MaxText;
}

public sealed record ClearStep(bool Contents, bool Formats) : MacroStep
{
    internal override bool Overwrites => Contents;

    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        p.Editor.Clear(sheet, areas, Contents, Formats);
    }
}

public sealed record FormatStep(StyleChange Change) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        p.Editor.SetStyle(sheet, areas, Change);
    }

    internal override bool IsSound() => base.IsSound() && IsSound(Change);

    internal static bool IsSound(StyleChange c) => c.Format is not { Length: 0 or > 255 } && c.FontName is not { Length: 0 or > 100 } && c.FontSize is not (< 1 or > 409 or double.NaN)
        && c.Color is not (< -1 or > 0xFFFFFF) && c.Fill is not (< -1 or > 0xFFFFFF) && c.Indent is not (< 0 or > 250) && c.Rotation is not (< 0 or > 255);
}

public sealed record BorderStep(BorderKind Kind, LineStyle Line, Rgb? Color) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        p.Editor.SetBorders(sheet, areas, Kind, Line, Color);
    }
}

/// <summary>The width of columns in characters; none for the usual one.</summary>
public sealed record WidthStep(double? Width) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        p.Editor.SetWidth(sheet, area.Col1, area.Col2, Width);
    }

    internal override bool IsSound() => base.IsSound() && Width is null or >= 0 and <= 255;
}

/// <summary>Columns as wide as what is in them.</summary>
public sealed record FitWidthStep : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        p.Editor.FitWidth(sheet, area.Col1, area.Col2, c => p.Layout?.BestWidth(sheet, c));
    }
}

/// <summary>The height of rows in points; none lets them follow what is in them.</summary>
public sealed record HeightStep(double? Height) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        p.Editor.SetHeight(sheet, area.Row1, area.Row2, Height);
    }

    internal override bool IsSound() => base.IsSound() && Height is null or >= 0 and <= 409;
}

public sealed record HideStep(bool Rows, bool Hidden) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        if (Rows)
        {
            p.Editor.HideRows(sheet, area.Row1, area.Row2, Hidden);
        }
        else
        {
            p.Editor.HideCols(sheet, area.Col1, area.Col2, Hidden);
        }
    }
}

public sealed record MergeStep(bool Merge, bool Center) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        if (Merge)
        {
            p.Editor.Merge(sheet, area, Center);
        }
        else
        {
            p.Editor.Unmerge(sheet, area);
        }
    }
}

public sealed record FreezeStep(int Rows, int Cols) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.Freeze(p.Sheet(this), Rows, Cols);

    internal override bool IsSound() => base.IsSound() && Rows is >= 0 and <= 1000 && Cols is >= 0 and <= 1000;
}

/// <summary>The window of the sheet is cut into parts; zeros make it whole again.</summary>
public sealed record CutWindowStep(double Down, double Across) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.CutWindow(p.Sheet(this), new WindowCut(Down, Across));

    internal override bool IsSound() => base.IsSound() && Down is >= 0 and <= WindowCut.Most && Across is >= 0 and <= WindowCut.Most;
}

/// <summary>The sheet is looked at in another way.</summary>
public sealed record LookAtStep(ViewKind Kind) : MacroStep
{
    /// <summary>Rows that stay at the top again.</summary>
    public int? Rows { get; init; }

    public int? Cols { get; init; }

    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.LookAt(p.Sheet(this), Kind, Rows ?? 0, Cols ?? 0);

    internal override bool IsSound() => base.IsSound() && Enum.IsDefined(Kind) && Rows is null or (>= 0 and <= 1000) && Cols is null or (>= 0 and <= 1000);
}

public sealed record GridLinesStep(bool Shown) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.ShowGridLines(p.Sheet(this), Shown);
}

public sealed record NameStep(string Name) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        p.Editor.DefineName(Name, sheet, area);
    }

    internal override bool IsSound() => base.IsSound() && Name.Length is > 0 and <= 255;
}

/// <summary>A name for a number or a formula, or one that is called differently or stands for something else from now on.</summary>
/// <param name="Name">What it is called afterwards.</param>
/// <param name="Text">What it stands for, as it was typed; null when that stayed as it was.</param>
public sealed record NameFormulaStep(string Name, string? Text) : MacroStep
{
    /// <summary>What it was called before; null for a new one.</summary>
    public string? Old { get; init; }

    /// <summary>The only sheet that knows it.</summary>
    public string? Scope { get; init; }

    public string? Comment { get; init; }

    // A name says the same wherever it is used: what it stands for does not move along with the cells.
    internal override IEnumerable<(string Text, CellPos At)> Formulas() => Text is null ? [] : [(Text, At[0].TopLeft)];

    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        var scope = Scope is null ? null : p.Book.FindSheet(p.NameNow(Scope) ?? "") ?? throw new EditRefusedException("refused.macroSheet", Scope);
        DefinedName? Find(string name) => p.Book.Names.FirstOrDefault(n => !n.IsBuiltIn && n.Scope == scope && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
        // Played a second time the name is there already, or has got its new one.
        var old = Find(Old ?? Name) ?? Find(Name);
        if (old is null && (Old is not null || Text is null))
        {
            throw new EditRefusedException("refused.macroName", Old ?? Name);
        }
        p.Editor.SetName(old, Name, Text is null ? null : p.Formula(this, Text, At[0].TopLeft, area.TopLeft), sheet, area.TopLeft, scope, Comment);
    }

    internal override bool IsSound() => base.IsSound() && Name.Length is > 0 and <= 255 && Text is not { Length: > MaxText } && Old is not { Length: 0 or > 255 } && Scope is not { Length: 0 or > 31 } && Comment is not { Length: > 255 };
}

public sealed record DeleteNameStep(string Name) : MacroStep
{
    /// <summary>The only sheet that knew it.</summary>
    public string? Scope { get; init; }

    internal override bool NeedsPlace => false;

    internal override void Play(Player p)
    {
        var scope = Scope is null ? null : p.Book.FindSheet(p.NameNow(Scope) ?? "");
        if (p.Book.Names.FirstOrDefault(n => !n.IsBuiltIn && string.Equals(n.Name, Name, StringComparison.OrdinalIgnoreCase) && (Scope is null || n.Scope == scope)) is { } name)
        {
            p.Editor.DeleteName(name, p.Sheet(this));
        }
    }

    internal override bool IsSound() => base.IsSound() && Name.Length is > 0 and <= 255 && Scope is not { Length: 0 or > 31 };
}

/// <summary>The value of another cell looked for with which the formula in this one gives what is wanted; played again it is looked for anew.</summary>
/// <param name="Goal">What the formula is to give.</param>
/// <param name="ChangingOn">The sheet of the cell that is changed.</param>
/// <param name="Changing">The cell.</param>
public sealed record GoalStep(double Goal, string ChangingOn, CellPos Changing) : MacroStep
{
    /// <summary>The user was content with the nearest value.</summary>
    public bool? Nearest { get; init; }

    /// <summary>It was taken although the check of its cell was against it.</summary>
    public bool? Accept { get; init; }

    internal override IEnumerable<(string On, Area Area)> Sources() => [(ChangingOn, Area.Of(Changing.Row, Changing.Col))];

    internal override void Play(Player p)
    {
        var (sheet, target) = p.Place(this);
        var (on, changing) = p.Place(this, ChangingOn, Area.Of(Changing.Row, Changing.Col));
        var search = p.Editor.SeekGoal(sheet, target.TopLeft, Goal, on, changing.TopLeft).Run();
        if (search.End is not (GoalEnd.Found or GoalEnd.Already) && !(Nearest == true && search.Value is not null))
        {
            throw new EditRefusedException("refused.goalNone", target.TopLeft, changing.TopLeft);
        }
        p.Editor.SetGoal(search, Accept == true);
    }

    internal override bool IsSound() => base.IsSound() && double.IsFinite(Goal) && ChangingOn.Length is > 0 and <= 31 && Changing is { Row: >= 0 and < A1.MaxRows, Col: >= 0 and < A1.MaxCols };
}

/// <summary>Cells of the workbook copied or moved to another place; the clipboard has no part in it when it is played.</summary>
public sealed record PasteStep(string FromOn, Area From, bool Cut, PasteWhat What, bool Turned) : MacroStep
{
    // Written only when they are used, so that recordings made before stay as they are.
    public PasteSum? Sum { get; init; }

    public bool? SkipBlanks { get; init; }

    public bool? Linked { get; init; }

    private PasteHow How => new(What) { Turned = Turned, Sum = Sum ?? PasteSum.None, SkipBlanks = SkipBlanks == true, Linked = Linked == true };

    internal override bool Overwrites => How.HasContents || How.Linked;

    internal override IEnumerable<(string On, Area Area)> Sources() => [(FromOn, From)];

    internal override void Play(Player p)
    {
        var (from, source) = p.Place(this, FromOn, From);
        var (sheet, target) = p.Place(this);
        p.Editor.Paste(Cut ? p.Editor.Cut(from, source) : p.Editor.Copy(from, source), sheet, target, How);
    }

    internal override bool IsSound() => base.IsSound() && FromOn.Length is > 0 and <= 31;
}

/// <summary>Cells filled from the ones they were dragged out of; <see cref="MacroStep.At"/> is the whole, the given cells included.</summary>
public sealed record FillStep(Area From, bool CopyOnly) : MacroStep
{
    /// <summary>None for the usual way.</summary>
    public FillHow? How { get; init; }

    /// <summary>The list of the user's own it goes on in, so that it does the same on another computer; null when there is none.</summary>
    public IReadOnlyList<string>? Words { get; init; }

    internal override bool Overwrites => How != FillHow.Formats;

    internal override void Play(Player p)
    {
        var (sheet, whole) = p.Place(this);
        var lists = p.Editor.OwnLists;
        // Only the list it was recorded with counts, not those of whoever plays it.
        p.Editor.OwnLists = Words is null ? [] : [[.. Words]];
        try
        {
            p.Editor.Fill(sheet, p.Place(this, On, From).Area, whole, How ?? (CopyOnly ? FillHow.Copy : FillHow.Usual));
        }
        finally
        {
            p.Editor.OwnLists = lists;
        }
    }

    internal override bool IsSound() => base.IsSound() && At[0].Contains(From) && Words is not ({ Count: < 2 or > SortStep.MostWords }) && (Words is null || Words.All(w => w is { Length: > 0 and <= 255 }));
}

/// <summary>Fills the empty cells of a column after the examples in it, whatever they are when it is played.</summary>
public sealed record ExampleFillStep : MacroStep
{
    internal override bool Overwrites => true;

    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        p.Editor.FillByExample(sheet, area.TopLeft);
    }
}

/// <summary>Replaces a text in one cell, or (without a cell) everywhere on the sheet.</summary>
public sealed record ReplaceStep(FindOptions Find, string With) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p)
    {
        if (At.Count == 0)
        {
            p.Editor.ReplaceAll(p.Sheet(this), Find, With);
            return;
        }
        var (sheet, area) = p.Place(this);
        p.Editor.Replace(sheet, area.Row1, area.Col1, Find, With);
    }

    internal override bool IsSound() => base.IsSound() && Find.Text.Length is > 0 and <= MaxText && With.Length <= MaxText;
}

/// <summary>A link on a cell: to an address outside, or to a place in the workbook.</summary>
/// <param name="Address">Only what the program is willing to open.</param>
/// <param name="Target">Or a place in the workbook.</param>
/// <param name="Text">What the cell shows; none leaves it alone.</param>
public sealed record LinkStep(string? Address, string? Target, string? Text) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        if (Address is not null)
        {
            if (p.IsInside)
            {
                // A macro itself cannot make a link, either.
                throw new EditRefusedException("refused.outside", Address);
            }
            p.Editor.SetLink(sheet, area.TopLeft, LinkTarget.From(Address) ?? throw new EditRefusedException("refused.macroLink"), Text);
            return;
        }
        var place = Target!;
        if (place.LastIndexOf('!') is > 0 and var mark && p.NameNow(place[..mark].Trim('\'').Replace("''", "'")) is { } now)
        {
            place = Printer.SheetPrefix(new SheetSpec(now)) + place[(mark + 1)..];
        }
        p.Editor.SetLink(sheet, area.TopLeft, place, Text);
    }

    internal override bool IsSound() => base.IsSound() && (Address is null) != (Target is null) && Address is not { Length: 0 or > LinkTarget.MaxLength } && Target is not { Length: 0 or > 1000 } && Text is not { Length: > MaxText };
}

public sealed record DeleteLinksStep : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        p.Editor.DeleteLinks(sheet, areas);
    }
}

public sealed record NoteStep(string Text) : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        p.Editor.SetNote(sheet, area.TopLeft, Text);
    }

    internal override bool IsSound() => base.IsSound() && Text.Length <= MaxText;
}

public sealed record DeleteNotesStep : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        p.Editor.DeleteNotes(sheet, areas);
    }
}

/// <summary>What may be typed into cells.</summary>
/// <param name="Check">The check.</param>
/// <param name="Was">The cells of the check it takes the place of.</param>
public sealed record CheckStep(CheckDraft Check, Area? Was) : MacroStep
{
    private CellPos Origin => FormatRule.OriginOf(At);

    internal override IEnumerable<(string Text, CellPos At)> Formulas() => [(Source, Origin), (Check.Second, Origin)];

    /// <summary>The cells a list comes from may be given without the "=".</summary>
    private string Source => Check.Kind is CheckKind.List or CheckKind.Formula && Check.First.Trim() is { Length: > 0 } s && s[0] != '=' ? "=" + s : Check.First;

    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        var origin = FormatRule.OriginOf(areas);
        var old = Was is { } was ? sheet.Checks.At(p.Place(this, On, was).Area.Row1, p.Place(this, On, was).Area.Col1) : null;
        p.Editor.SetCheck(sheet, old, areas, Check with { First = p.Formula(this, Source, Origin, origin), Second = p.Formula(this, Check.Second, Origin, origin) });
    }

    internal override bool IsSound() => base.IsSound() && Check.Items.Count <= 1000 && Check.Items.All(i => i is { Length: <= MaxText }) && Check.First.Length <= MaxText && Check.Second.Length <= MaxText
        && Check.PromptTitle.Length <= MaxText && Check.Prompt.Length <= MaxText && Check.ProblemTitle.Length <= MaxText && Check.Problem.Length <= MaxText;
}

public sealed record DeleteCheckStep : MacroStep
{
    internal override void Play(Player p)
    {
        var (sheet, area) = p.Place(this);
        if (sheet.Checks.At(area.Row1, area.Col1) is { } check)
        {
            p.Editor.RemoveCheck(sheet, check);
        }
    }
}

/// <summary>One of the colouring rules of a sheet: which one it was, and of what kind.</summary>
public readonly record struct RuleRef(int Number, RuleKind Kind, Area Area)
{
    internal FormatRule Find(Player p, MacroStep step)
    {
        var (sheet, area) = p.Place(step, step.On, Area);
        var (number, kind) = (Number, Kind);
        var all = sheet.Rules.All;
        bool Is(FormatRule r) => r.Kind == kind && r.Areas.Any(a => a.Overlaps(area));
        return (number >= 0 && number < all.Count && Is(all[number]) ? all[number] : all.FirstOrDefault(Is)) ?? throw new EditRefusedException("refused.macroRule", A1.Range(area));
    }
}

/// <summary>A new colouring rule, or another one in the place of one.</summary>
public sealed record RuleStep(RuleDraft Rule, RuleRef? Was) : MacroStep
{
    private CellPos Origin => FormatRule.OriginOf(At);

    internal override IEnumerable<(string Text, CellPos At)> Formulas() => [(Rule.First, Origin), (Rule.Second, Origin)];

    internal override void Play(Player p)
    {
        var (sheet, areas) = p.Places(this);
        var origin = FormatRule.OriginOf(areas);
        var rule = Rule with { First = p.Formula(this, Rule.First, Origin, origin), Second = p.Formula(this, Rule.Second, Origin, origin) };
        if (Was is { } was)
        {
            p.Editor.ChangeRule(sheet, was.Find(p, this), areas, rule);
        }
        else
        {
            p.Editor.AddRule(sheet, areas, rule);
        }
    }

    internal override bool IsSound() => base.IsSound() && Rule.First.Length <= MaxText && Rule.Second.Length <= MaxText && Rule.Text.Length <= MaxText && Rule.Period.Length <= 50 && Rule.Icons.Length <= 50
        && Rule.Rank is >= 1 and <= 1000 && Rule.Colors.Count <= 3 && (Rule.Look is null || FormatStep.IsSound(Rule.Look));
}

public sealed record DeleteRuleStep(RuleRef Rule) : MacroStep
{
    internal override void Play(Player p) => p.Editor.RemoveRule(p.Sheet(this), Rule.Find(p, this));
}

public sealed record MoveRuleStep(RuleRef Rule, int By) : MacroStep
{
    internal override void Play(Player p) => p.Editor.MoveRule(p.Sheet(this), Rule.Find(p, this), By);

    internal override bool IsSound() => base.IsSound() && By is >= -1000 and <= 1000;
}

/// <summary>What the program could not record: it is only said, so that nobody wonders later.</summary>
/// <param name="What">The name of the step in the texts of the program.</param>
public sealed record SkippedStep(string What) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p)
    {
    }

    internal override bool IsSound() => base.IsSound() && What.Length <= 100;
}
