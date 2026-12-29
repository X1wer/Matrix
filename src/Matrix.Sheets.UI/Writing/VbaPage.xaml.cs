// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;

namespace Matrix.Sheets.UI.Writing;

/// <summary>A line of the list: the overview, a module, or one of its procedures.</summary>
public sealed record VbaItem(VbaModule? Module, VbaProcedure? Procedure, string Name, string? About, bool IsSuspicious)
{
    public Thickness Indent => new(Procedure is null ? 0 : 18, 0, 0, 0);

    public FontWeight Weight => Procedure is null ? FontWeights.Bold : FontWeights.Normal;

    /// <summary>What the author has written about it.</summary>
    public string? Hint => Procedure?.About;

    /// <summary>What is read aloud.</summary>
    public override string ToString() => string.Join(", ", new[] { Name, About, IsSuspicious ? Loc.Get("Vba_ItemSuspicious") : null, Hint }.Where(t => !string.IsNullOrEmpty(t)));
}

/// <summary>
/// The macros of Excel in the workbook: what they would do, told in plain words, and their texts to be read, searched and copied.
/// One that stays within the workbook can be run from here; nothing of them can be changed.
/// </summary>
public partial class VbaPage : UserControl, IPage
{
    /// <summary>Room for the list beside the text.</summary>
    private const double Wide = 860;
    private const double Low = 430;

    /// <summary>Room for a window and its macros beside each other, with the list.</summary>
    private const double Widest = 1240;

    /// <summary>So many places are listed for one thing; there may be thousands.</summary>
    private const int MostPlaces = 12;

    private const int MostFound = 10_000;

    private readonly WorkbookViewModel _book;
    private readonly VbaReport _report;
    private readonly DispatcherTimer _search;
    private readonly HashSet<object> _suspicious = new(ReferenceEqualityComparer.Instance);
    private List<(VbaModule Module, int Line, int Column)> _found = [];
    private string _sought = "";
    private int _at = -1;
    private VbaModule? _shown;
    private bool _choosing;
    private readonly AsyncCommand _run;
    private VbaProgram? _program;
    private Action? _start;
    private readonly Dictionary<VbaModule, FormLook> _looks = [];

    /// <summary>What is seen of a window of the macros: how it looks, what is on it, or its macros.</summary>
    private enum Side { Look, Items, Code }

    private Side _side = Side.Code;

    public VbaPage(WorkbookViewModel book, VbaReport report)
    {
        InitializeComponent();
        (_book, _report) = (book, report);
        foreach (var f in report.Findings.Where(f => f.Weight == VbaWeight.Suspicious && f.Module is not null))
        {
            _suspicious.Add(f.Module!);
            _suspicious.Add((object?)f.Procedure ?? f.Module!);
        }
        Code.ReadOnly((line, before) => line.Length > CodeBox.MostShown + 100 ? [] : VbaScanner.Parts(line, before));
        Code.Box.ContextMenu = MakeMenu();
        CommandManager.AddPreviewExecutedHandler(Code.Box, (_, e) =>
        {
            if (e.Command == ApplicationCommands.Copy)
            {
                Copy();
                e.Handled = true;
            }
        });
        Items.SelectionChanged += (_, _) => Chosen();
        Items.PreviewMouseLeftButtonUp += (_, e) => Again(e.OriginalSource as DependencyObject);
        _search = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
        _search.Tick += (_, _) => Seek();
        SearchBox.TextChanged += (_, _) =>
        {
            _search.Stop();
            _search.Start();
        };
        PreviousButton.Click += (_, _) => Go(-1);
        NextButton.Click += (_, _) => Go(1);
        CopyButton.Click += (_, _) => Copy();
        ListButton.Click += (_, _) => Arrange();
        LookButton.Click += (_, _) => Turn(Side.Look);
        PartsButton.Click += (_, _) => Turn(Side.Items);
        CodeButton.Click += (_, _) => Turn(Side.Code);
        _run = new AsyncCommand(RunAsync);
        RunButton.Command = _run;
        WhyButton.Click += async (_, _) => await ShowWhyAsync();
        ForgetButton.Click += (_, _) => Forget();
        StartsButton.Click += async (_, _) => await SwitchStartsAsync();
        StartsGoOn.Click += (_, _) =>
        {
            _book.GoOnWithStarts();
            StartsButton.Focus();
        };
        LentButton.Click += (_, _) =>
        {
            _book.TakeLentBack();
            Items.Focus();
        };
        // Taken off again when the page is left.
        _book.StartsChanged += TellStarts;
        PreviewKeyDown += (_, e) => e.Handled = Press(e.Key, Keyboard.Modifiers);
        SizeChanged += (_, _) => Arrange();
        Loaded += (_, _) =>
        {
            Loc.Instance.PropertyChanged -= OnLanguage;
            Loc.Instance.PropertyChanged += OnLanguage;
            Arrange();
            if (_start is { } start)
            {
                _start = null;
                start();
                Code.Box.Focus();
            }
            else if (!IsKeyboardFocusWithin)
            {
                (ListIsSeen ? (UIElement)Items : OverviewScroll).Focus();
            }
        };
        Fill();
    }

    public string Title => Loc.Get("Vba_Title");

    public CodeBox Editor => Code;

    public TextBox SearchField => SearchBox;

    public ListBox List => Items;

    /// <summary>The module whose text is seen; null when it is the overview.</summary>
    public VbaModule? Shown => _shown;

    /// <summary>How the window looks whose macros are chosen; null when it is an ordinary module, or its look cannot be read.</summary>
    public FormLook? Look => _shown is { Form: not null } m ? LookOf(m) : null;

    /// <summary>What the overview says, line by line; also what is copied of it.</summary>
    public IReadOnlyList<string> Said { get; private set; } = [];

    public string Counted => SearchCount.Text;

    public void Leave()
    {
        _search.Stop();
        Loc.Instance.PropertyChanged -= OnLanguage;
        _book.StartsChanged -= TellStarts;
    }

    /// <summary>Begins with a place in the texts instead of the overview.</summary>
    internal void StartAt(VbaModule module, int line, int column, int length)
    {
        void Start() => GoTo(module, line, column, length);
        if (IsLoaded)
        {
            Start();
        }
        else
        {
            _start = Start;
        }
    }

    private void OnLanguage(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "Item[]")
        {
            Fill();
        }
    }

    // ---- The list ----

    private void Fill()
    {
        TellVerdict();
        MakeOverview();
        foreach (var look in _looks.Values)
        {
            look.Tell();
        }
        var items = new List<VbaItem> { new(null, null, Loc.Get("Vba_Overview"), null, false) };
        var starts = _report.Starts.ToLookup(s => s.Procedure, ReferenceEqualityComparer.Instance);
        foreach (var m in _report.Project?.Modules ?? [])
        {
            // Every sheet has a module, most of them with nothing in it.
            if (m.Text.Length == 0 && m.IsWhole && m.Form is null)
            {
                continue;
            }
            items.Add(new VbaItem(m, null, m.Name, KindOf(m), _suspicious.Contains(m)));
            foreach (var p in m.Procedures)
            {
                var how = starts[p].Select(StartText).Distinct().Take(4).ToList();
                // A property has a procedure for each of what it does.
                items.Add(new VbaItem(m, p, p.Access == VbaAccess.None ? p.Name : $"{p.Name} ({p.Access})", how.Count == 0 ? null : string.Join("; ", how), _suspicious.Contains(p)));
            }
        }
        var before = Items.SelectedItem as VbaItem;
        _choosing = true;
        Items.ItemsSource = items;
        Items.SelectedItem = items.Find(i => ReferenceEquals(i.Module, before?.Module) && ReferenceEquals(i.Procedure, before?.Procedure)) ?? items[0];
        _choosing = false;
        TellRun();
    }

    private string KindOf(VbaModule m)
    {
        if (!m.IsWhole && m.Text.Length == 0)
        {
            return Loc.Get("Vba_CannotRead");
        }
        if (m.Kind != VbaModuleKind.Document)
        {
            return Loc.Get("VbaKind_" + m.Kind);
        }
        bool Is(System.Xml.Linq.XElement? e) => string.Equals((string?)e?.Attribute("codeName"), m.Name, StringComparison.OrdinalIgnoreCase);
        return _book.Book.Sheets.FirstOrDefault(s => Is(s.Element("sheetPr"))) is { } sheet ? Loc.F("Vba_OfSheet", sheet.Name) : Loc.Get(m.IsOfBook ? "Vba_OfBook" : "VbaKind_Document");
    }

    private string StartText(VbaStart s) => s.Kind switch
    {
        VbaStartKind.Shortcut => Loc.F("VbaStart_Shortcut", s.Keys),
        VbaStartKind.Button when s.Sheet is { } sheet && _book.Book.Sheets.Contains(sheet) => Loc.F("VbaStart_ButtonOn", sheet.Name),
        _ => Loc.Get("VbaStart_" + s.Kind),
    };

    private void Chosen()
    {
        if (_choosing || Items.SelectedItem is not VbaItem item)
        {
            return;
        }
        // Of a window first how it looks, of one of its macros the text.
        _side = item is { Module.Form: not null, Procedure: null } ? Side.Look : Side.Code;
        Open(item.Module);
        ShowParts();
        TellRun();
        if (item.Module is not null)
        {
            Code.Find(item.Procedure?.Line ?? 0, 0, 0);
        }
        CloseList();
    }

    /// <summary>What is chosen already is pressed once more: its beginning is shown again.</summary>
    private void Again(DependencyObject? pressed)
    {
        if (pressed is not null && ItemsControl.ContainerFromElement(Items, pressed) is ListBoxItem { IsSelected: true })
        {
            Chosen();
        }
    }

    private void Open(VbaModule? module)
    {
        if (ReferenceEquals(_shown, module) && (module is null) == (Overview.Visibility == Visibility.Visible))
        {
            return;
        }
        _shown = module;
        LookPlace.Content = Look;
        if (module is not null)
        {
            var flagged = _report.Findings.Where(f => ReferenceEquals(f.Module, module) && f.Weight == VbaWeight.Suspicious).Select(f => f.Line).ToHashSet();
            Code.Show(module.Text, flagged, " " + Loc.Get("Vba_LineGoesOn"));
        }
        ShowParts();
    }

    private FormLook LookOf(VbaModule module)
    {
        if (!_looks.TryGetValue(module, out var look))
        {
            _looks[module] = look = new FormLook(module);
            look.Wanted += p =>
            {
                GoTo(module, p.Line);
                Code.Box.Focus();
            };
        }
        return look;
    }

    private void Turn(Side side)
    {
        _side = side;
        ShowParts();
        ((UIElement?)(side switch { Side.Look => Look?.Frame, Side.Items => Look?.List, _ => Code.Box }))?.Focus();
    }

    /// <summary>What there is room for: the overview, a text, or a window beside its macros or in place of them.</summary>
    private void ShowParts()
    {
        static Visibility When(bool seen) => seen ? Visibility.Visible : Visibility.Collapsed;
        var (covered, look) = (ListCovers, Look);
        var both = look is not null && ActualWidth >= Widest;
        var low = ActualHeight is > 0 and < Low;
        Overview.Visibility = When(!covered && _shown is null);
        Code.Visibility = When(!covered && _shown is not null && (look is null || both || _side == Side.Code));
        LookPlace.Visibility = When(!covered && look is not null && (both || _side != Side.Code));
        LookPlace.Margin = new Thickness(0, 0, both ? 12 : 0, 0);
        Beside.Width = both ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        System.Windows.Controls.Grid.SetColumn(Code, both ? 2 : 1);
        if (look is not null)
        {
            look.Part = !low ? FormPart.Both : _side == Side.Items ? FormPart.Items : FormPart.Picture;
        }
        // Searching goes through the texts: with little room it waits there.
        SearchPart.Visibility = When(!low || look is null || _side == Side.Code || covered);
        LookButton.Visibility = When(!covered && look is not null && (!both || low));
        PartsButton.Visibility = When(!covered && look is not null && low);
        CodeButton.Visibility = When(!covered && look is not null && !both);
        (LookButton.IsChecked, PartsButton.IsChecked, CodeButton.IsChecked) = (_side == Side.Look || _side == Side.Items && !low || both && _side == Side.Code, _side == Side.Items && low, _side == Side.Code && !both);
    }

    /// <summary>Goes to a place in the texts.</summary>
    internal void GoTo(VbaModule module, int line, int column = 0, int length = 0)
    {
        _side = Side.Code;
        Open(module);
        ShowParts();
        var procedure = module.Procedures.LastOrDefault(p => p.Line <= line && line < p.Line + p.Lines);
        _choosing = true;
        Items.SelectedItem = Items.Items.Cast<VbaItem>().FirstOrDefault(i => ReferenceEquals(i.Module, module) && ReferenceEquals(i.Procedure, procedure));
        _choosing = false;
        if (Items.SelectedItem is { } item && ListIsSeen)
        {
            Items.ScrollIntoView(item);
        }
        TellRun();
        CloseList();
        Code.Find(line, column, length);
    }

    // ---- Running one of them ----

    /// <summary>What is said about running the macro that is chosen; null when none is.</summary>
    public string? RunSays => RunBar.Visibility == Visibility.Visible ? RunText.Text : null;

    public Button RunIt => RunButton;

    public Button Why => WhyButton;

    public Button TakeBack => ForgetButton;

    private void TellRun()
    {
        _program = Items.SelectedItem is VbaItem { Module: { } m, Procedure: { } p } ? VbaProgram.Read(_book.Book, m, p) : null;
        RunBar.Visibility = _program is null || ListCovers ? Visibility.Collapsed : Visibility.Visible;
        TellStarts();
        if (_program is not { } program)
        {
            return;
        }
        var isKnown = program.CanRun && _book.SheetsModule.Trusts(program.Digest);
        RunButton.Visibility = program.CanRun ? Visibility.Visible : Visibility.Collapsed;
        RunSign.Visibility = program.CanRun ? Visibility.Collapsed : Visibility.Visible;
        ForgetButton.Visibility = isKnown ? Visibility.Visible : Visibility.Collapsed;
        WhyButton.Visibility = program.Problems is [{ Line: >= 0, Key: not "macro.vba.notMacro" }, ..] ? Visibility.Visible : Visibility.Collapsed;
        RunText.Text = program.Problems switch
        {
            [] => Loc.Get(isKnown ? "Vba_Allowed" : "Vba_CanRun"),
            [{ Key: "macro.vba.notMacro" }, ..] => Loc.Get("Vba_OnlyUsed"),
            [var first, ..] => Loc.F("Vba_Barred", _book.Explain(first, program)),
        };
        RunText.ToolTip = RunText.Text;
    }

    // ---- What starts by itself, and other workbooks ----

    /// <summary>What is said about the macros that start by themselves; null when there are none, or another macro is chosen.</summary>
    public string? StartsSay => StartsBar.Visibility == Visibility.Visible && StartsPart.Visibility == Visibility.Visible ? StartsText.Text : null;

    public string? LentSays => StartsBar.Visibility == Visibility.Visible && LentPart.Visibility == Visibility.Visible ? LentText.Text : null;

    public Button SwitchStarts => StartsButton;

    public Button StartAgain => StartsGoOn;

    public Button TakeLent => LentButton;

    private void TellStarts()
    {
        var (starts, lent) = (_book.SelfStarts, _book.LentNames);
        StartsBar.Visibility = _program is not null || ListCovers || starts is null && lent.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        StartsPart.Visibility = starts is null ? Visibility.Collapsed : Visibility.Visible;
        LentPart.Visibility = lent.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        StartsGoOn.Visibility = _book.AreStartsPaused ? Visibility.Visible : Visibility.Collapsed;
        StartsText.Text = Loc.Get(_book.AreStartsPaused ? "VbaSelf_BarPaused" : _book.AreStartsOn ? "VbaSelf_BarOn" : starts?.CanRun == true ? "VbaSelf_BarOff" : "VbaSelf_BarNever");
        StartsButtonText.Text = Loc.Get(_book.AreStartsOn ? "VbaSelf_SwitchOff" : starts?.CanRun == true ? "VbaSelf_SwitchOn" : "VbaSelf_Which");
        // Read aloud, the button says what it is about.
        AutomationProperties.SetName(StartsButton, StartsButtonText.Text + " " + Loc.Get("VbaSelf_Button"));
        LentText.Text = Loc.F("VbaOther_Bar", string.Join(", ", lent));
    }

    private async Task SwitchStartsAsync()
    {
        if (_book.AreStartsOn)
        {
            _book.StopStarts();
        }
        else
        {
            await _book.AskStartsAsync();
        }
    }

    private async Task RunAsync()
    {
        if (_program is { CanRun: true } program)
        {
            await _book.RunVbaAsync(program.Module, program.Procedure);
            TellRun();
        }
    }

    /// <summary>Goes to the line because of which it cannot run; where there is no room for the reason, it is told in full first.</summary>
    private async Task ShowWhyAsync()
    {
        if (ActualHeight < Low && _program is { CanRun: false } barred)
        {
            await _book.RunVbaAsync(barred.Module, barred.Procedure);
            return;
        }
        if (_program is { Problems: [var first, ..] } && _report.Project?.Modules.FirstOrDefault(m => m.Name == first.Module) is { } module)
        {
            // The macro stays chosen: it is the one in question, wherever the line is.
            _side = Side.Code;
            Open(module);
            ShowParts();
            Code.Find(first.Line, first.Start, first.Length);
            Code.Box.Focus();
        }
    }

    private void Forget()
    {
        if (_program is { } program)
        {
            _book.SheetsModule.Distrust(program.Digest);
            _book.Shell.ShowToast(Loc.Get("Vba_Forgotten"));
            TellRun();
            RunButton.Focus();
        }
    }

    // ---- What it says ----

    private void TellVerdict()
    {
        var (sign, front, back) = _report.Verdict switch
        {
            VbaVerdict.Alarm => (0xE7BA, "MxCriticalBrush", "MxCriticalBackBrush"),
            VbaVerdict.Calm => (0xE946, "MxBorderBrush", "MxCardBrush"),
            _ => (0xE7BA, "MxCautionBrush", "MxCautionBackBrush"),
        };
        VerdictSign.Glyph = char.ConvertFromUtf32(sign);
        VerdictSign.SetResourceReference(Symbol.ForegroundProperty, _report.Verdict == VbaVerdict.Calm ? "MxTextBrush" : front);
        Verdict.SetResourceReference(Border.BorderBrushProperty, front);
        Verdict.SetResourceReference(Border.BackgroundProperty, back);
        VerdictTitle.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        VerdictText.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        VerdictTitle.Text = Loc.Get("VbaVerdict_" + _report.Verdict);
        VerdictText.Text = Loc.Get("VbaVerdict_" + _report.Verdict + "_Text") + " " + Loc.Get(_report.Verdict == VbaVerdict.Unreadable ? "Vba_NotRun" : "Vba_NeverRun");
    }

    private void MakeOverview()
    {
        var said = new List<string> { VerdictTitle.Text, VerdictText.Text };
        OverviewList.Children.Clear();
        void Heading(string key)
        {
            var t = Words(Loc.Get(key), 20, new Thickness(0, OverviewList.Children.Count == 0 ? 0 : 20, 0, 6));
            t.SetResourceReference(TextBlock.FontWeightProperty, "MxHeadingWeight");
            AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level2);
            OverviewList.Children.Add(t);
            said.AddRange(["", t.Text]);
        }
        void Plain(string text)
        {
            OverviewList.Children.Add(Words(text, 17, new Thickness(0, 0, 0, 8)));
            said.Add(text);
        }
        void Places(Panel into, IReadOnlyList<VbaFinding> places)
        {
            foreach (var f in places.Take(MostPlaces))
            {
                var text = PlaceText(f);
                said.Add("  – " + text);
                into.Children.Add(f.Module is { } m ? Place(text, m, f.Line) : Words(text, 17, new Thickness(12, 4, 0, 4)));
            }
            if (places.Count > MostPlaces)
            {
                var more = Loc.F("Vba_More", places.Count - MostPlaces);
                said.Add("  – " + more);
                into.Children.Add(Words(more, 17, new Thickness(12, 4, 0, 4)));
            }
        }

        var project = _report.Project;
        if (_report.Reasons.Count > 0)
        {
            Heading("Vba_Suspicious");
            foreach (var reason in _report.Reasons)
            {
                var title = Words(Loc.Get("VbaReason_" + reason), 18, new Thickness(0, 4, 0, 2));
                title.FontWeight = FontWeights.Bold;
                title.SetResourceReference(TextBlock.ForegroundProperty, "MxCriticalBrush");
                OverviewList.Children.Add(title);
                said.Add("! " + title.Text);
                Plain(Loc.Get("VbaReason_" + reason + "_Text"));
                Places(OverviewList, [.. _report.Findings.Where(f => f.Reason == reason)]);
            }
        }
        var acts = _report.Findings.GroupBy(f => f.Act).Where(g => g.Key != VbaAct.Hidden).Select(g => (Act: g.Key, Most: g.Max(f => f.Weight), All: g.Where(f => f.Reason != VbaReason.StartsItself).ToList())).OrderByDescending(g => g.Most).ThenByDescending(g => g.Act).ToList();
        if (acts.Count > 0)
        {
            Heading("Vba_WouldDo");
            foreach (var (act, _, all) in acts.Where(a => a.All.Count > 0))
            {
                var text = Loc.Get("VbaAct_" + act);
                said.Add(text);
                var body = new StackPanel { Margin = new Thickness(6, 0, 6, 10), Visibility = Visibility.Collapsed };
                Places(body, all);
                OverviewList.Children.Add(Opener(text, body));
                OverviewList.Children.Add(body);
            }
        }
        else if (project is { IsUnreadable: false } && _report.OldSheets == 0)
        {
            Heading("Vba_WouldDo");
            Plain(Loc.Get("Vba_DoNothing"));
        }
        if (_report.Starts.Count > 0)
        {
            Heading("Vba_StartedBy");
            foreach (var s in _report.Starts.OrderBy(s => s.Kind).Take(40))
            {
                var text = $"{StartText(s)}: {s.Procedure.Name} ({s.Module.Name})";
                said.Add(text);
                OverviewList.Children.Add(Place(text, s.Module, s.Procedure.Line));
            }
            if (_report.Starts.Count > 40)
            {
                Plain(Loc.F("Vba_More", _report.Starts.Count - 40));
            }
        }
        var windows = project?.Modules.Where(m => m.Form is not null).ToList() ?? [];
        if (windows.Count > 0)
        {
            Heading("Vba_Windows");
            foreach (var m in windows.Take(40))
            {
                var text = Loc.F("Vba_Window", m.Name, m.Form!.Window.Caption, m.Form.Window.All.Count() - 1);
                said.Add(text);
                OverviewList.Children.Add(Place(text, () => Items.SelectedItem = Items.Items.Cast<VbaItem>().FirstOrDefault(i => ReferenceEquals(i.Module, m))));
            }
            if (windows.Count > 40)
            {
                Plain(Loc.F("Vba_More", windows.Count - 40));
            }
        }
        Heading("Vba_GoodToKnow");
        if (project is not null && _report.Statements.All > 0)
        {
            var count = project.Modules.Sum(m => m.Procedures.Count);
            // Never more than there is: 100 % only when it is all.
            var known = (int)(100L * _report.Statements.Known / _report.Statements.All);
            Plain(Loc.F("Vba_Known", count, known));
            if (_report.Unknown.Count > 0)
            {
                Plain(Loc.F("Vba_Unknown", string.Join(", ", _report.Unknown.Take(30).Select(u => u.TrimStart('.'))) + (_report.Unknown.Count > 30 ? "…" : "")));
            }
        }
        if (project is { IsWhole: false })
        {
            Plain(Loc.Get(project.IsUnreadable ? "Vba_NothingRead" : "Vba_PartlyRead"));
        }
        if (project is { IsLocked: true })
        {
            Plain(Loc.Get("Vba_Locked"));
        }
        Plain(Loc.Get("Vba_Kept"));
        Plain(Loc.Get("Vba_NotAScanner"));
        Said = said;
    }

    private static string PlaceText(VbaFinding f) => f switch
    {
        { Reason: VbaReason.OldSheets } => Loc.F("Vba_OldSheets", f.What),
        { Module: null } => f.What,
        { Reason: VbaReason.StartsItself } => Loc.F("Vba_ByItself", f.What, f.Module.Name),
        _ => Loc.F("Vba_Place", f.Module.Name, f.Line + 1, f.What),
    };

    private static TextBlock Words(string text, double size, Thickness margin)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = margin };
        t.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        return t;
    }

    private static ToggleButton Opener(string text, StackPanel body)
    {
        var title = Words(text, 18, default);
        title.ClearValue(TextBlock.ForegroundProperty);
        var open = new OpenButton { Content = title, MinHeight = 44, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 0, 6), FontSize = 18 };
        open.SetResourceReference(StyleProperty, "OpenButton");
        AutomationProperties.SetName(open, text);
        open.Click += (_, _) => body.Visibility = open.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        return open;
    }

    /// <summary>A place in the texts. Pressing it goes there.</summary>
    private Button Place(string text, VbaModule module, int line) => Place(text, () =>
    {
        GoTo(module, line, 0, int.MaxValue);
        Code.Box.Focus();
    });

    private static Button Place(string text, Action go)
    {
        var what = new TextBlock { Text = text, FontSize = 17, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var symbol = Ui.Glyph(0xE76C);
        (symbol.Size, symbol.Margin) = (14, new Thickness(0, 0, 10, 0));
        DockPanel.SetDock(symbol, Dock.Left);
        var row = new Button { Content = new DockPanel { Children = { symbol, what } }, MinHeight = 38, Padding = new Thickness(6, 3, 8, 3), HorizontalAlignment = HorizontalAlignment.Left };
        row.SetResourceReference(StyleProperty, "Tool");
        row.Focusable = true;
        AutomationProperties.SetName(row, text);
        row.Click += (_, _) => go();
        return row;
    }

    // ---- Searching ----

    private void Seek()
    {
        _search.Stop();
        var text = SearchBox.Text;
        if (text == _sought)
        {
            return;
        }
        (_sought, _at) = (text, -1);
        _found = [];
        if (text.Length > 0)
        {
            foreach (var m in _report.Project?.Modules ?? [])
            {
                var (line, start) = (0, 0);
                for (var at = 0; _found.Count < MostFound && (at = m.Text.IndexOf(text, at, StringComparison.OrdinalIgnoreCase)) >= 0; at += text.Length)
                {
                    for (int end; (end = m.Text.IndexOf('\n', start, at - start)) >= 0; start = end + 1)
                    {
                        line++;
                    }
                    _found.Add((m, line, at - start));
                }
            }
        }
        if (_found.Count > 0)
        {
            // From the text that is seen, when there is one in it.
            var here = _shown is null ? -1 : _found.FindIndex(f => ReferenceEquals(f.Module, _shown));
            _at = here < 0 ? -1 : here - 1;
            Go(1);
        }
        TellFound();
    }

    private void Go(int by)
    {
        if (SearchBox.Text != _sought)
        {
            Seek();
            return;
        }
        if (_found.Count == 0)
        {
            SearchBox.Focus();
            return;
        }
        _at = _at < 0 && by < 0 ? _found.Count - 1 : (_at + by + _found.Count) % _found.Count;
        var (module, line, column) = _found[_at];
        GoTo(module, line, column, _sought.Length);
        TellFound();
    }

    private void TellFound() => SearchCount.Text = _sought.Length == 0 ? "" : _found.Count == 0 ? Loc.Get("Vba_NotFound") : Loc.F("Vba_Found", _at + 1, _found.Count + (_found.Count == MostFound ? "+" : ""));

    // ---- Copying ----

    /// <summary>What is marked; otherwise the macro chosen in the list, the whole module, or what the overview says.</summary>
    internal void Copy()
    {
        string text, what;
        if (_shown is not { } m)
        {
            (text, what) = (string.Join('\n', Said), Loc.Get("Vba_CopiedOverview"));
        }
        else if (!Code.IsVisible && Look is { } look)
        {
            (text, what) = (string.Join('\n', look.Said), Loc.F("VbaLook_Copied", m.Name));
        }
        else if (Code.Box.SelectionLength > 0)
        {
            (text, what) = (Code.Marked(m.Text), Loc.Get("Vba_CopiedPart"));
        }
        else if (Items.SelectedItem is VbaItem { Procedure: { } p })
        {
            (text, what) = (string.Join('\n', m.Text.Split('\n').Skip(p.Line).Take(p.Lines)), Loc.F("Vba_CopiedMacro", p.Name));
        }
        else
        {
            (text, what) = (m.Text, Loc.F("Vba_CopiedModule", m.Name));
        }
        if (text.Length > 0)
        {
            _book.Shell.ShowToast(_book.Shell.Host.Clipboard.Set(text.Replace("\n", "\r\n", StringComparison.Ordinal)) ? what : Loc.Get("Vba_CopyFailed"));
        }
    }

    private static ContextMenu MakeMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.Item("Tool_Copy", ApplicationCommands.Copy, keys: "Ctrl+C", icon: Ui.Glyph(0xE8C8)));
        return menu;
    }

    // ---- Keys and room ----

    /// <summary>The keys that mean something on the whole page.</summary>
    internal bool Press(Key key, ModifierKeys keys)
    {
        switch (key, keys)
        {
            case (Key.F, ModifierKeys.Control):
                if (!SearchPart.IsVisible)
                {
                    Turn(Side.Code);
                    UpdateLayout();
                }
                SearchBox.Focus();
                SearchBox.SelectAll();
                return true;
            case (Key.F5, ModifierKeys.None):
                if (RunBar.Visibility == Visibility.Visible && _run.CanExecute(null))
                {
                    _run.Execute(null);
                }
                return true;
            case (Key.F3, ModifierKeys.None):
            case (Key.Enter, ModifierKeys.None) when SearchBox.IsKeyboardFocused:
                Go(1);
                return true;
            case (Key.F3, ModifierKeys.Shift):
            case (Key.Enter, ModifierKeys.Shift) when SearchBox.IsKeyboardFocused:
                Go(-1);
                return true;
            case (Key.C, ModifierKeys.Control) when !SearchBox.IsKeyboardFocused && !Code.Box.IsKeyboardFocused:
                Copy();
                return true;
            default:
                return false;
        }
    }

    /// <summary>The list has the room of the text at the moment.</summary>
    private bool ListCovers => ActualWidth > 0 && ActualWidth < Wide && ListButton.IsChecked == true;

    private bool ListIsSeen => Items.Visibility == Visibility.Visible;

    /// <summary>In a narrow window the list makes room for what was chosen in it.</summary>
    private void CloseList()
    {
        if (ActualWidth < Wide && ListButton.IsChecked == true)
        {
            ListButton.IsChecked = false;
            Arrange();
        }
    }

    internal void Arrange()
    {
        if (ActualWidth <= 0)
        {
            return;
        }
        var wide = ActualWidth >= Wide;
        var list = wide || ListButton.IsChecked == true;
        ListButton.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
        Items.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
        Items.Width = wide ? 330 : double.NaN;
        Items.Margin = new Thickness(0, 0, wide ? 12 : 0, 0);
        System.Windows.Controls.Grid.SetColumnSpan(Items, wide ? 1 : 2);
        var covered = list && !wide;
        ShowParts();
        var low = ActualHeight < Low;
        RunBar.Visibility = _program is null || covered ? Visibility.Collapsed : Visibility.Visible;
        RunBar.Padding = low ? new Thickness(6, 2, 6, 2) : new Thickness(10, 8, 10, 8);
        RunBar.Margin = new Thickness(0, 0, 0, low ? 6 : 10);
        RunText.MaxHeight = low ? 46 : 120;
        RunText.FontSize = low ? 16 : 17;
        RunButton.MinWidth = low ? 0 : 200;
        WhyText.Text = Loc.Get(low ? "Vba_Why" : "Macro_FailedLook");
        SearchLabel.Visibility = CopyText.Visibility = VerdictText.Visibility = low ? Visibility.Collapsed : Visibility.Visible;
        // Beside the buttons for a window there is less room.
        SearchBox.Width = low ? 150 : 230;
        Verdict.Padding = low ? new Thickness(10, 3, 10, 3) : new Thickness(14, 8, 14, 8);
        VerdictTitle.FontSize = low ? 17 : 20;
        VerdictSign.Size = low ? 20 : 30;
        Verdict.Margin = new Thickness(0, 0, 0, low ? 6 : 10);
        All.Margin = low ? new Thickness(8, 6, 8, 4) : new Thickness(14, 10, 14, 10);
    }
}
