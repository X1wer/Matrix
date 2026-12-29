// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Panels;

/// <summary>What the little picture of a rule shows: a look, colours, a bar or icons.</summary>
public sealed record SampleLook(StyleChange? Look = null, IReadOnlyList<Rgb>? Scale = null, BarLook? Bar = null, IReadOnlyList<CellIcon>? Icons = null)
{
    public static SampleLook Of(FormatRule rule) => rule.Kind switch
    {
        RuleKind.Scale => new(Scale: [.. rule.Scale!.Stops.Select(s => s.Color)]),
        RuleKind.Bar => new(Bar: rule.Bar),
        RuleKind.Icons => new(Icons: [.. rule.Icons!.Own is { } own ? own.Select(i => new CellIcon(i.Set, i.Index)) : IconsOf(rule.Icons.Set, rule.Icons.Reverse)]),
        _ => new(rule.Look ?? new StyleChange()),
    };

    public static SampleLook Of(RuleDraft draft) => draft.Kind switch
    {
        RuleKind.Scale => new(Scale: draft.Colors),
        RuleKind.Bar => new(Bar: new BarLook(new Limit(LimitKind.AutoLowest), new Limit(LimitKind.AutoHighest), draft.Colors[0]) { Gradient = false }),
        RuleKind.Icons => new(Icons: [.. IconsOf(draft.Icons, false)]),
        _ => new(draft.Look ?? new StyleChange()),
    };

    private static IEnumerable<CellIcon> IconsOf(string set, bool reverse)
    {
        var all = Enumerable.Range(0, set.Length > 0 && char.IsAsciiDigit(set[0]) ? set[0] - '0' : 0).Select(i => new CellIcon(set, i));
        return reverse ? all.Reverse() : all;
    }
}

/// <summary>Says in words when a rule colours a cell.</summary>
public static class RuleText
{
    /// <summary>The kinds offered for a new rule, the most useful ones first.</summary>
    public static IReadOnlyList<string> Offered { get; } =
    [
        "When_Greater", "When_Less", "When_Between", "When_AtLeast", "When_AtMost", "When_Equal", "When_NotEqual", "When_Contains", "When_BeginsWith", "When_Date", "When_Largest", "When_Smallest", "When_Above", "When_Below",
        "When_Duplicate", "When_Unique", "When_Blanks", "When_NotBlanks", "When_Errors", "When_Scale", "When_Bar", "When_Icons", "When_Formula",
    ];

    /// <summary>Weeks are not offered: those of these rules begin on Sunday.</summary>
    public static IReadOnlyList<string> Periods { get; } = ["past", "future", "today", "yesterday", "tomorrow", "last7Days", "lastMonth", "thisMonth", "nextMonth"];

    public static string KeyOf(RuleKind kind, Comparison comparison, bool low) => kind switch
    {
        RuleKind.Cell => "When_" + comparison,
        RuleKind.Period => "When_Date",
        RuleKind.Top => low ? "When_Smallest" : "When_Largest",
        RuleKind.Average => low ? "When_Below" : "When_Above",
        _ => "When_" + kind,
    };

    /// <summary>The text with dots where the values go.</summary>
    public static string Pattern(string key) => Loc.F(key, "…", "…");

    /// <summary>"Before today" and "after today" are given as a comparison, but they are dates for the user.</summary>
    public static string? DayOf(Comparison comparison, Node first) => first is CallNode { Name: "TODAY", Args.Count: 0 } ? comparison switch { Comparison.Less => "past", Comparison.Greater => "future", Comparison.Equal => "today", _ => null } : null;

    public static string Of(Editor editor, Sheet sheet, FormatRule rule)
    {
        if (!rule.IsDrawn)
        {
            return Loc.Get("When_Unknown");
        }
        if (rule.Compared is { } c)
        {
            if (DayOf(c.Comparison, c.First) is { } day)
            {
                return Loc.F("When_Date", Loc.Get("Period_" + day));
            }
            return Loc.F("When_" + c.Comparison, editor.RuleValue(sheet, rule, c.First), c.Second is { } second ? editor.RuleValue(sheet, rule, second) : "");
        }
        var key = KeyOf(rule.Kind, rule.Comparison, rule.Low);
        return rule.Kind switch
        {
            RuleKind.Formula => Loc.F(key, editor.RuleValue(sheet, rule, rule.Tree(0)!)),
            RuleKind.Contains or RuleKind.NotContains or RuleKind.BeginsWith or RuleKind.EndsWith => Loc.F(key, rule.Text),
            RuleKind.Period => Loc.F(key, Loc.Get("Period_" + rule.Period)),
            RuleKind.Top => Loc.F(key, Loc.F(rule.Percent ? "Rules_RankPercent" : "Rules_RankCount", rule.Rank)),
            RuleKind.Average when rule.Deviations != 0 => Loc.F(rule.Low ? "When_FarBelow" : "When_FarAbove", rule.Deviations),
            RuleKind.Average when rule.OrAverage => Loc.Get(rule.Low ? "When_BelowOr" : "When_AboveOr"),
            _ => Loc.Get(key),
        };
    }

    /// <summary>A rule as it was asked for, before it is on any cell.</summary>
    public static string Of(RuleDraft rule)
    {
        var key = KeyOf(rule.Kind, rule.Comparison, rule.Low);
        return rule.Kind switch
        {
            RuleKind.Cell => Loc.F(key, rule.First, rule.Second),
            RuleKind.Formula => Loc.F(key, rule.First),
            RuleKind.Contains or RuleKind.NotContains or RuleKind.BeginsWith or RuleKind.EndsWith => Loc.F(key, rule.Text),
            RuleKind.Period => Loc.F(key, Loc.Get("Period_" + rule.Period)),
            RuleKind.Top => Loc.F(key, Loc.F(rule.Percent ? "Rules_RankPercent" : "Rules_RankCount", rule.Rank)),
            _ => Loc.Get(key),
        };
    }

    /// <summary>The cells of a rule in words: "column B" rather than "B:B".</summary>
    public static string Where(IEnumerable<Area> areas) => string.Join(", ", areas.Select(a =>
        a == Area.Whole ? Loc.Get("Rules_WholeSheet")
        : a.IsWholeCols ? Loc.F("Rules_WholeCol", a.Cols == 1 ? A1.Col(a.Col1) : $"{A1.Col(a.Col1)}–{A1.Col(a.Col2)}")
        : a.IsWholeRows ? Loc.F("Rules_WholeRow", a.Rows == 1 ? $"{a.Row1 + 1}" : $"{a.Row1 + 1}–{a.Row2 + 1}")
        : A1.Range(a)));
}

/// <summary>A rule in the list.</summary>
public sealed record RuleItem(FormatRule Rule, string Text, string Where, SampleLook Sample, bool CanChange, bool CanUp, bool CanDown, bool IsSlow = false);

/// <summary>The colouring rules of the sheet ("conditional formatting").</summary>
public sealed class RulesPanel : PanelViewModel
{
    public override bool IsEntered => true;

    private const int Most = 200;

    public RulesPanel(WorkbookViewModel book)
        : base(book, "Rules_Title")
    {
        NewCommand = new RelayCommand(() => book.Open(new RulePanel(book, null)));
        GoCommand = new RelayCommand(r => Select(book, ((RuleItem)r!).Rule.Areas));
        ChangeCommand = new RelayCommand(r => Change(((RuleItem)r!).Rule));
        UpCommand = new RelayCommand(r => book.Do(() => Editor.MoveRule(book.Sheet, ((RuleItem)r!).Rule, -1)));
        DownCommand = new RelayCommand(r => book.Do(() => Editor.MoveRule(book.Sheet, ((RuleItem)r!).Rule, 1)));
        DeleteCommand = new RelayCommand(r => book.Do(() => Editor.RemoveRule(book.Sheet, ((RuleItem)r!).Rule)));
        Read();
    }

    public ICommand NewCommand { get; }

    public ICommand GoCommand { get; }

    public ICommand ChangeCommand { get; }

    public ICommand UpCommand { get; }

    public ICommand DownCommand { get; }

    public ICommand DeleteCommand { get; }

    public IReadOnlyList<RuleItem> Items { get; private set; } = [];

    public bool IsEmpty => Items.Count == 0;

    /// <summary>Said when not every rule is in the list.</summary>
    public string? More { get; private set; }

    /// <summary>The order matters only where there are several.</summary>
    public bool HasOrder => Items.Count > 1;

    private SheetRules? _read;
    private int _times;

    private void Read()
    {
        var rules = Book.IsWorksheet ? Book.Sheet.Rules : null;
        (_read, _times) = (rules, Book.Book.RuleTimes.Version);
        var all = rules?.All ?? [];
        Items = [.. all.Take(Most).Select((r, i) => new RuleItem(r, RuleText.Of(Editor, Book.Sheet, r), RuleText.Where(r.Areas), SampleLook.Of(r), Editor.Draft(Book.Sheet, r) is not null, i > 0, i < all.Count - 1, rules!.IsSlow(r)))];
        More = all.Count > Most ? Loc.F("Rules_More", all.Count, Most) : null;
        Raise(nameof(Items));
        Raise(nameof(More));
        Raise(nameof(IsEmpty));
        Raise(nameof(HasOrder));
    }

    /// <summary>Moving about in the sheet does not change the list.</summary>
    public override void PlaceChanged()
    {
        if (_read != (Book.IsWorksheet ? Book.Sheet.Rules : null) || _times != Book.Book.RuleTimes.Version)
        {
            Read();
        }
    }

    public override void ContentChanged() => PlaceChanged();

    public override void LanguageChanged()
    {
        Read();
        base.LanguageChanged();
    }

    /// <summary>Shows where a rule applies.</summary>
    internal static void Select(WorkbookViewModel book, IReadOnlyList<Area> areas)
    {
        if (!book.FinishTyping())
        {
            return;
        }
        for (var i = 0; i < areas.Count; i++)
        {
            book.Place.Select(areas[i], add: i > 0);
        }
        book.SheetView.Grid.BringIntoView(areas[^1].Row1, areas[^1].Col1);
    }

    private void Change(FormatRule rule)
    {
        Select(Book, rule.Areas);
        Book.Open(new RulePanel(Book, rule));
    }
}

/// <summary>A look, a set of colours or a set of icons to choose for a rule.</summary>
public sealed record LookOption(string Text, RuleDraft Part)
{
    public SampleLook Sample { get; } = SampleLook.Of(Part);

    public override string ToString() => Text;
}

/// <summary>One rule in three steps: where, when, and how it should look.</summary>
public sealed class RulePanel : CellsFormPanel
{
    private static readonly (string Name, StyleChange Look)[] Looks =
    [
        ("Look_Red", new() { Fill = 0xFFC7CE, Color = 0x9C0006 }), ("Look_Yellow", new() { Fill = 0xFFEB9C, Color = 0x6B4E00 }), ("Look_Green", new() { Fill = 0xC6EFCE, Color = 0x006100 }), ("Look_Blue", new() { Fill = 0xD3E5F7, Color = 0x123F80 }),
        ("Look_Orange", new() { Fill = 0xFBD5B5, Color = 0x7A3600 }), ("Look_Purple", new() { Fill = 0xE4DAF2, Color = 0x4C2374 }), ("Look_StrongRed", new() { Fill = 0xC00000, Color = 0xFFFFFF, Bold = true }), ("Look_StrongGreen", new() { Fill = 0x1F6B2E, Color = 0xFFFFFF, Bold = true }),
        ("Look_RedText", new() { Color = 0xC00000, Bold = true }), ("Look_GreenText", new() { Color = 0x1F6B2E, Bold = true }), ("Look_Faded", new() { Color = 0x6E6E6E }), ("Look_Struck", new() { Color = 0x6E6E6E, Strike = true }),
    ];

    private static readonly (string Name, int[] Colors)[] Scales =
    [
        ("Look_RedToGreen", [0xF8696B, 0xFFEB84, 0x63BE7B]), ("Look_GreenToRed", [0x63BE7B, 0xFFEB84, 0xF8696B]), ("Look_ToGreen", [0xFFFFFF, 0x63BE7B]), ("Look_ToRed", [0xFFFFFF, 0xF8696B]), ("Look_ToBlue", [0xFFFFFF, 0x5A8AC6]), ("Look_BlueToRed", [0x5A8AC6, 0xFFFFFF, 0xF8696B]),
    ];

    private static readonly (string Name, int Color)[] Bars = [("Color_Blue", 0x8DB8E8), ("Color_Green", 0x93D09C), ("Color_Orange", 0xF7B877), ("Color_Red", 0xF3A0A0), ("Color_Purple", 0xC1AAE0), ("Color_Teal", 0x86D0D2)];

    private static readonly (string Name, string Set)[] IconSets =
    [
        ("Icons_Lights", "3TrafficLights1"), ("Icons_Arrows3", "3Arrows"), ("Icons_Signs", "3Symbols"), ("Icons_Shapes", "3Signs"), ("Icons_Flags", "3Flags"), ("Icons_Arrows4", "4Arrows"), ("Icons_Arrows5", "5Arrows"), ("Icons_Columns", "5Rating"), ("Icons_Pies", "5Quarters"),
    ];

    private readonly FormatRule? _rule;
    private string _kind = "When_Greater";
    private string _period = "past";
    private string _first = "";
    private string _second = "";
    private string _text = "";
    private string _rank = "10";
    private bool _percent;
    private bool _reverse;
    private bool _hideValue;
    private string? _problem;
    private LookOption? _look;
    private List<LookOption> _looks = [];

    /// <param name="book">The workbook.</param>
    /// <param name="rule">The rule to change; null for a new one.</param>
    public RulePanel(WorkbookViewModel book, FormatRule? rule)
        : base(book, rule is null ? "Rules_NewTitle" : "Rules_ChangeTitle", rule is null ? null : book.Sheet)
    {
        _rule = rule;
        ApplyCommand = new RelayCommand(Apply);
        CancelCommand = new RelayCommand(() => book.Open(new RulesPanel(book)));
        FillCommand = new RelayCommand(c => Own(Convert.ToInt32(c, CultureInfo.InvariantCulture), true));
        InkCommand = new RelayCommand(c => Own(Convert.ToInt32(c, CultureInfo.InvariantCulture), false));
        var draft = rule is null ? null : Editor.Draft(book.Sheet, rule);
        if (draft is not null)
        {
            Take(draft);
        }
        MakeLooks(draft);
    }

    public ICommand ApplyCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand FillCommand { get; }

    public ICommand InkCommand { get; }

    public override ICommand? DefaultCommand => ApplyCommand;

    private void Take(RuleDraft d)
    {
        _kind = RuleText.KeyOf(d.Kind, d.Comparison, d.Low);
        (_first, _second, _text) = (d.First, d.Second, d.Text);
        (_rank, _percent) = (d.Rank.ToString(CultureInfo.InvariantCulture), d.Percent);
        (_reverse, _hideValue) = (d.ReverseIcons, !d.ShowValue);
        if (d.Kind == RuleKind.Period)
        {
            _period = d.Period;
        }
        else if (_rule!.Compared is { } c && RuleText.DayOf(c.Comparison, c.First) is { } day)
        {
            (_kind, _period, _first) = ("When_Date", day, "");
        }
    }

    // ---- 2. When ----

    public IReadOnlyList<Option<string>> Kinds => [.. RuleText.Offered.Append(_kind).Distinct().Select(k => new Option<string>(k, RuleText.Pattern(k)))];

    public Option<string>? Kind
    {
        get => Kinds.First(k => k.Value == _kind);
        set
        {
            if (value is null || value.Value == _kind)
            {
                return;
            }
            var before = KindOf(_kind);
            _kind = value.Value;
            if (Family(before) != Family(KindOf(_kind)))
            {
                MakeLooks(null);
            }
            Problem = null;
            RaiseAll();
        }
    }

    private static RuleKind KindOf(string key) => key switch
    {
        "When_Date" => RuleKind.Period,
        "When_Largest" or "When_Smallest" => RuleKind.Top,
        "When_Above" or "When_Below" => RuleKind.Average,
        _ => Enum.TryParse<RuleKind>(key["When_".Length..], out var kind) ? kind : RuleKind.Cell,
    };

    /// <summary>Kinds with the same looks to choose from.</summary>
    private static RuleKind Family(RuleKind kind) => kind is RuleKind.Scale or RuleKind.Bar or RuleKind.Icons ? kind : RuleKind.Cell;

    private RuleKind Now => KindOf(_kind);

    public bool HasFirst => Now == RuleKind.Cell;

    public bool HasSecond => _kind is "When_Between" or "When_NotBetween";

    public bool HasFormula => Now == RuleKind.Formula;

    public bool HasText => Now is RuleKind.Contains or RuleKind.NotContains or RuleKind.BeginsWith or RuleKind.EndsWith;

    public bool HasPeriod => Now == RuleKind.Period;

    public bool HasRank => Now == RuleKind.Top;

    public string First
    {
        get => _first;
        set
        {
            Set(ref _first, value);
            Problem = null;
        }
    }

    public string Second
    {
        get => _second;
        set
        {
            Set(ref _second, value);
            Problem = null;
        }
    }

    public string Text
    {
        get => _text;
        set
        {
            Set(ref _text, value);
            Problem = null;
        }
    }

    public string Rank
    {
        get => _rank;
        set
        {
            Set(ref _rank, value);
            Problem = null;
        }
    }

    public bool Percent
    {
        get => _percent;
        set => Set(ref _percent, value);
    }

    public IReadOnlyList<Option<string>> Periods => [.. RuleText.Periods.Append(_period).Distinct().Select(p => new Option<string>(p, Loc.Get("Period_" + p)))];

    public Option<string>? Period
    {
        get => Periods.First(p => p.Value == _period);
        set
        {
            if (value is not null)
            {
                Set(ref _period, value.Value);
            }
        }
    }

    // ---- 3. How it looks ----

    public bool HasLook => Family(Now) == RuleKind.Cell;

    public bool HasIcons => Now == RuleKind.Icons;

    public bool CanHide => Now is RuleKind.Bar or RuleKind.Icons;

    public IReadOnlyList<LookOption> LookOptions => _looks;

    public LookOption? Look
    {
        get => _look;
        set
        {
            if (value is not null)
            {
                Set(ref _look, value);
                Raise(nameof(IsBold));
            }
        }
    }

    public bool ReverseIcons
    {
        get => _reverse;
        set => Set(ref _reverse, value);
    }

    public bool HideValue
    {
        get => _hideValue;
        set => Set(ref _hideValue, value);
    }

    public bool IsBold
    {
        get => _look?.Part.Look?.Bold == true;
        set => Change(new StyleChange(), l => l with { Bold = value ? true : null });
    }

    /// <summary>The looks to choose from; one that is in the rule but not among them comes first.</summary>
    private void MakeLooks(RuleDraft? now)
    {
        var kind = Family(Now);
        _looks = kind switch
        {
            RuleKind.Scale => [.. Scales.Select(s => new LookOption(Loc.Get(s.Name), new RuleDraft(kind) { Colors = [.. s.Colors.Select(c => new Rgb(c))] }))],
            RuleKind.Bar => [.. Bars.Select(b => new LookOption(Loc.Get(b.Name), new RuleDraft(kind) { Colors = [new Rgb(b.Color)] }))],
            RuleKind.Icons => [.. IconSets.Select(i => new LookOption(Loc.Get(i.Name), new RuleDraft(kind) { Icons = i.Set }))],
            _ => [.. Looks.Select(l => new LookOption(Loc.Get(l.Name), new RuleDraft(kind) { Look = l.Look }))],
        };
        if (now is not null)
        {
            _look = _looks.FirstOrDefault(o => kind switch
            {
                RuleKind.Scale or RuleKind.Bar => o.Part.Colors.SequenceEqual(now.Colors),
                RuleKind.Icons => o.Part.Icons == now.Icons,
                _ => o.Part.Look == (now.Look ?? new StyleChange()),
            });
            if (_look is null)
            {
                _looks.Insert(0, _look = new LookOption(Loc.Get("Look_Now"), new RuleDraft(kind) { Look = now.Look ?? new StyleChange(), Colors = now.Colors, Icons = now.Icons }));
            }
            return;
        }
        _look = _looks[0];
    }

    /// <summary>A colour of the user's own; -1 takes it away.</summary>
    private void Own(int color, bool fill)
    {
        int? wanted = color < 0 ? null : color;
        Change(new StyleChange(), l =>
        {
            if (!fill)
            {
                return l with { Color = wanted };
            }
            // The text must stay readable on the new background.
            return wanted is { } back && !(l.Color is >= 0 and var ink && CellPainter.Contrast(CellPainter.ToColor(new Rgb(ink)), CellPainter.ToColor(new Rgb(back))) >= 4.5)
                ? l with { Fill = back, Color = CellPainter.Contrast(CellPainter.ToColor(Rgb.Black), CellPainter.ToColor(new Rgb(back))) >= 4.5 ? 0 : 0xFFFFFF }
                : l with { Fill = wanted };
        });
    }

    private void Change(StyleChange none, Func<StyleChange, StyleChange> change)
    {
        var own = Loc.Get("Look_Own");
        var look = new LookOption(own, new RuleDraft(RuleKind.Cell) { Look = change(_look?.Part.Look ?? none) });
        // A new list: the box shows its choice anew.
        _looks = [look, .. _looks.Where(l => l.Text != own)];
        _look = look;
        Problem = null;
        Raise(nameof(LookOptions));
        Raise(nameof(Look));
        Raise(nameof(IsBold));
    }

    // ---- Done ----

    public string? Problem
    {
        get => _problem;
        private set => Set(ref _problem, value);
    }

    private RuleDraft Draft()
    {
        var kind = Now;
        var part = _look!.Part;
        var draft = new RuleDraft(kind)
        {
            First = _first, Second = _second, Text = _text.Trim(), Percent = _percent, Low = _kind is "When_Smallest" or "When_Below", Rank = int.TryParse(_rank.Trim().TrimEnd('%'), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0,
            Comparison = kind == RuleKind.Cell ? Enum.Parse<Comparison>(_kind["When_".Length..]) : default,
            Look = HasLook ? part.Look : null, Colors = part.Colors, Icons = part.Icons, ReverseIcons = _reverse, ShowValue = !(CanHide && _hideValue),
        };
        if (kind == RuleKind.Formula && draft.First.Trim() is { Length: > 0 } formula)
        {
            return draft with { First = formula[0] == '=' ? formula : "=" + formula };
        }
        return kind != RuleKind.Period ? draft
            : _period is "past" or "future" ? draft with { Kind = RuleKind.Cell, Comparison = _period == "past" ? Comparison.Less : Comparison.Greater, First = Editor.Syntax.Hungarian ? "=MA()" : "=TODAY()" }
            : draft with { Period = _period };
    }

    private void Apply()
    {
        if (!Home.IsWorksheet)
        {
            return;
        }
        var draft = Draft();
        if (HasLook && draft.Look == new StyleChange())
        {
            Problem = Loc.Get("Rules_NoLook");
            return;
        }
        string? problem = null;
        var (sheet, areas) = Target;
        var done = Book.Do(() =>
        {
            // A closing bracket forgotten at the end is put there, as when typing into a cell.
            FormulaException? wrong = null;
            foreach (var end in (string[])["", ")", "))", ")))"])
            {
                try
                {
                    var given = draft with { First = draft.First + (Editor.IsFormula(draft.First) ? end : ""), Second = draft.Second + (Editor.IsFormula(draft.Second) ? end : "") };
                    if (_rule is null)
                    {
                        Editor.AddRule(sheet, areas, given);
                    }
                    else
                    {
                        Editor.ChangeRule(sheet, _rule, areas, given);
                    }
                    return;
                }
                catch (FormulaException e)
                {
                    wrong ??= e;
                }
                catch (EditRefusedException e) when (e.Key is "refused.ruleValue" or "refused.ruleNumber" or "refused.ruleText" or "refused.ruleRank" or "refused.ruleFormula")
                {
                    problem = Loc.F(e.Key, e.Args);
                    return;
                }
            }
            problem = Book.Explain(wrong!);
        });
        if (problem is not null)
        {
            Problem = problem;
        }
        else if (done)
        {
            Book.Show(sheet);
            Book.Open(new RulesPanel(Book));
        }
    }

    // ---- The sheet changes under the panel ----

    /// <summary>The rule may be gone, for example by undoing.</summary>
    public override void ContentChanged()
    {
        if (_rule is not null && !(Book.Book.Sheets.Contains(Home) && Home.Rules.All.Any(r => _rule.IsSame(r))))
        {
            Book.Open(new RulesPanel(Book));
        }
    }

    public override void LanguageChanged()
    {
        MakeLooks(new RuleDraft(Now) { Look = _look?.Part.Look, Colors = _look?.Part.Colors ?? [], Icons = _look?.Part.Icons ?? "" });
        base.LanguageChanged();
    }
}
