// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Panels;

/// <summary>Something on the sheet that can be ticked, or the reason why not.</summary>
public sealed class ShapeTick(int index, string name, string text, string? why, Action changed) : ObservableObject
{
    private bool _isOn;

    public int Index { get; } = index;

    /// <summary>What the file calls it.</summary>
    public string Name { get; } = name;

    public string Text { get; } = text;

    /// <summary>Why it cannot be put together with others.</summary>
    public string? Why { get; } = why;

    public bool CanJoin => Why is null;

    public string Spoken => Why is null ? Text : Text + ". " + Why;

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (CanJoin && Set(ref _isOn, value))
            {
                changed();
            }
        }
    }

    public override string ToString() => Spoken;
}

/// <summary>Several shapes become one: they are ticked in a list, or pressed on the sheet one after the other.</summary>
public sealed class TogetherShapesPanel : PanelViewModel
{
    private readonly Action _changed;
    private readonly Sheet _sheet;
    private bool _busy;

    public TogetherShapesPanel(WorkbookViewModel book, IReadOnlyList<PictureInfo> first)
        : base(book, "Joined_Title")
    {
        _sheet = book.Sheet;
        JoinCommand = new RelayCommand(Join, () => Count >= 2);
        AllCommand = new RelayCommand(on => TickAll((bool)on!));
        _changed = Read;
        book.ContentChanged += _changed;
        book.PictureChosen += Chosen;
        Read();
        foreach (var p in first)
        {
            Tick(p, true);
        }
    }

    public override bool StartsAtTop => true;

    public override bool IsEntered => true;

    public ICommand JoinCommand { get; }

    public ICommand AllCommand { get; }

    public override ICommand? DefaultCommand => JoinCommand;

    public IReadOnlyList<ShapeTick> Items { get; private set; } = [];

    /// <summary>There are not two things here that could be put together.</summary>
    public bool IsTooFew => Items.Count(i => i.CanJoin) < 2;

    public bool HasEnough => !IsTooFew;

    private int Count => Items.Count(i => i.IsOn);

    public string State => Loc.F("Joined_State", Count);

    /// <summary>A line whose other end is tied to something that stays outside lets go of it: said before it happens.</summary>
    public string? Warning { get; private set; }

    private void Read()
    {
        if (_busy)
        {
            return;
        }
        var on = Items.Where(i => i.IsOn).Select(i => (i.Index, i.Name)).ToHashSet();
        var pictures = Book.Sheet == _sheet && Book.IsWorksheet ? Book.PicturesOf(_sheet) : [];
        var why = Book.FindOut(() => Editor.WhyNotGrouped(_sheet, [.. pictures.Select(p => p.Drawing)])) ?? [];
        if (why.Count < pictures.Count)
        {
            return;
        }
        var now = pictures.Zip(why).Select(x => (x.First.Drawing.Index, x.First.Name, Text: Loc.F("Joined_Item", x.First.Label, x.First.KindText), Why: x.Second is { } key ? Loc.Get(key) : null)).ToList();
        // The same boxes stay as long as they stand for the same things, so the keyboard stays where it is.
        if (!Items.Select(i => (i.Index, i.Name, i.Text, i.Why)).SequenceEqual(now))
        {
            Items = [.. now.Select(x => new ShapeTick(x.Index, x.Name, x.Text, x.Why, Told))];
            _busy = true;
            foreach (var i in Items.Where(i => on.Contains((i.Index, i.Name))))
            {
                i.IsOn = true;
            }
            _busy = false;
        }
        Told();
    }

    private void Told()
    {
        if (_busy)
        {
            return;
        }
        var ticked = Items.Where(i => i.IsOn).Select(i => i.Index).ToList();
        Book.Mark(ticked);
        var all = Book.PicturesOf(_sheet);
        var inside = all.Where(p => ticked.Contains(p.Drawing.Index) && p.Shape is not null).SelectMany(p => p.Shape!.Ids).ToHashSet();
        var loose = all.FirstOrDefault(p => ticked.Contains(p.Drawing.Index) && p.Shape?.Part is { IsLine: true } line && new[] { line.Begin, line.End }.Any(t => t is { } tie && !inside.Contains(tie.Shape) && all.Any(o => o.Shape?.Ids.Contains(tie.Shape) == true)));
        Warning = ticked.Count >= 2 && loose is not null ? Loc.F("Joined_Loose", loose.Label) : null;
        RaiseAll();
        CommandManager.InvalidateRequerySuggested();
    }

    private void Tick(PictureInfo picture, bool on)
    {
        if (Items.FirstOrDefault(i => i.Index == picture.Drawing.Index) is not { } item)
        {
            return;
        }
        if (!item.CanJoin && on)
        {
            Book.Shell.ShowToast(item.Why!);
            return;
        }
        item.IsOn = on;
    }

    /// <summary>Pressed on the sheet with Ctrl or Shift.</summary>
    internal void Toggle(PictureInfo picture) => Tick(picture, Items.FirstOrDefault(i => i.Index == picture.Drawing.Index) is not { IsOn: true });

    /// <summary>Pressed on the sheet: it is meant as well.</summary>
    private void Chosen()
    {
        if (!_busy && Book.Sheet == _sheet && Book.ChosenPicture is { } p)
        {
            Tick(p, true);
        }
    }

    private void TickAll(bool on)
    {
        _busy = true;
        foreach (var i in Items)
        {
            i.IsOn = on;
        }
        _busy = false;
        Told();
    }

    private void Join()
    {
        var ticked = Items.Where(i => i.IsOn).Select(i => i.Index).ToHashSet();
        _busy = true;
        var done = Book.GroupShapes([.. Book.PicturesOf(_sheet).Where(p => ticked.Contains(p.Drawing.Index)).Select(p => p.Drawing)]);
        _busy = false;
        if (done)
        {
            // Now it is one thing, and its colours and its place are what comes next.
            Book.ShapeCommand.Execute(null);
            return;
        }
        Read();
    }

    public override void SheetChanged()
    {
        if (Book.Sheet != _sheet)
        {
            Book.ClosePanel();
        }
    }

    public override void LanguageChanged() => Read();

    public override void Closed()
    {
        Book.ContentChanged -= _changed;
        Book.PictureChosen -= Chosen;
        Book.Mark([]);
    }
}

/// <summary>A shape to choose from a list: by its number in the file.</summary>
public sealed record TieChoice(int Id, string Text)
{
    public override string ToString() => Text;
}

/// <summary>A line between two shapes: from which one, to which one, what kind. Both can be pressed on the sheet as well.</summary>
public sealed class ConnectPanel : PanelViewModel
{
    private static readonly string[] Lines = ["arrowLine", "line", "doubleLine", "bentLine", "curvedLine"];

    private static string _last = "arrowLine";

    private readonly Action _changed;
    private readonly Sheet _sheet;
    private TieChoice? _from, _to;
    private ShapeChoice _kind;
    private bool _busy, _isListing;

    public ConnectPanel(WorkbookViewModel book)
        : base(book, "Connect_Title")
    {
        _sheet = book.Sheet;
        _kind = Kinds.First(k => k.Id == _last);
        MakeCommand = new RelayCommand(Make, () => _from is not null && _to is not null && _from.Id != _to.Id);
        SwapCommand = new RelayCommand(() =>
        {
            (_from, _to) = (_to, _from);
            Told();
        }, () => _from is not null && _to is not null);
        _changed = Read;
        book.ContentChanged += _changed;
        book.PictureChosen += Chosen;
        Read();
        Chosen();
    }

    public override bool StartsAtTop => true;

    public override bool IsEntered => true;

    public ICommand MakeCommand { get; }

    public ICommand SwapCommand { get; }

    public override ICommand? DefaultCommand => MakeCommand;

    public IReadOnlyList<ShapeChoice> Kinds { get; } = [.. Lines.Select(id => ShapePanel.Choice(id))];

    public ShapeChoice Kind
    {
        get => _kind;
        set
        {
            if (value is not null && Set(ref _kind, value))
            {
                _last = value.Id;
            }
        }
    }

    public IReadOnlyList<TieChoice> Shapes { get; private set; } = [];

    public bool IsTooFew => Shapes.Count < 2;

    public bool HasEnough => !IsTooFew;

    public TieChoice? From
    {
        get => _isListing ? null : _from;
        set
        {
            if (value is not null && value != _from)
            {
                (_from, _to) = (value, _to?.Id == value.Id ? null : _to);
                Told();
            }
        }
    }

    public TieChoice? To
    {
        get => _isListing ? null : _to;
        set
        {
            if (value is not null && value != _to)
            {
                (_to, _from) = (value, _from?.Id == value.Id ? null : _from);
                Told();
            }
        }
    }

    /// <summary>What is to be done next, in words.</summary>
    public string Next => Loc.Get(_from is null ? "Connect_NextFrom" : _to is null ? "Connect_NextTo" : "Connect_NextMake");

    private readonly Dictionary<int, int> _drawings = [];

    private void Read()
    {
        if (_busy || Book.Sheet != _sheet)
        {
            return;
        }
        var targets = Book.TieTargets();
        _drawings.Clear();
        foreach (var (t, _) in targets)
        {
            _drawings[t.Id] = t.Drawing.Index;
        }
        Shapes = [.. targets.Select(t => new TieChoice(t.Target.Id, t.Text))];
        (_from, _to) = (Shapes.FirstOrDefault(s => s.Id == _from?.Id), Shapes.FirstOrDefault(s => s.Id == _to?.Id));
        // A box that gets another list forgets what was chosen in it; asked for in between, it would not take the same answer again.
        _isListing = true;
        Raise(nameof(Shapes));
        Raise(nameof(From));
        Raise(nameof(To));
        _isListing = false;
        Told();
    }

    private void Told()
    {
        Book.Mark([.. new[] { _from, _to }.Where(x => x is not null && _drawings.ContainsKey(x.Id)).Select(x => _drawings[x!.Id])]);
        RaiseAll();
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>A shape was pressed on the sheet: first the one it begins at, then the other.</summary>
    private void Chosen()
    {
        if (_busy || Book.Sheet != _sheet || Book.ChosenPicture is not { } p || Shapes.FirstOrDefault(s => _drawings.GetValueOrDefault(s.Id, -1) == p.Drawing.Index) is not { } shape)
        {
            return;
        }
        if (_from is null || _from.Id == shape.Id)
        {
            _from = shape;
        }
        else
        {
            _to = shape;
        }
        Told();
    }

    private void Make()
    {
        if (_from is not { } from || _to is not { } to || !Book.FinishTyping())
        {
            return;
        }
        _busy = true;
        var done = Book.Connect(_kind.Kind, _kind.Look with { Width = 2.25 }, from.Id, to.Id);
        _busy = false;
        if (done)
        {
            Book.Shell.ShowToast(Loc.F("Connect_Done", from.Text, to.Text));
            // The next line often goes on from here.
            (_from, _to) = (to, null);
        }
        Read();
    }

    public override void SheetChanged()
    {
        if (Book.Sheet != _sheet)
        {
            Book.ClosePanel();
        }
    }

    public override void LanguageChanged() => Read();

    public override void Closed()
    {
        Book.ContentChanged -= _changed;
        Book.PictureChosen -= Chosen;
        Book.Mark([]);
    }
}

/// <summary>An icon to choose from, with its picture and its names.</summary>
public sealed record IconChoice(string Id)
{
    /// <summary>The first word is its name, the others are found as well.</summary>
    private string[] Words => Loc.Get("Icon_" + Id).Split('|');

    public string Text => Words[0];

    public bool Matches(string search, CultureInfo culture) => Words.Any(w => culture.CompareInfo.IndexOf(w, search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

    public override string ToString() => Text;
}

/// <summary>The program's own icons.</summary>
public sealed class IconPanel : PanelViewModel
{
    private static readonly IconChoice[] All = [.. ShapeIcons.Groups.SelectMany(g => g.Names).Select(n => new IconChoice(n))];

    private string _search = "";
    private IconChoice? _icon = All[0];

    public IconPanel(WorkbookViewModel book)
        : base(book, "Icon_Title") => MakeCommand = new RelayCommand(Make, () => Book.IsWorksheet && _icon is not null);

    public override bool IsEntered => true;

    public ICommand MakeCommand { get; }

    public ICommand LookCommand => Book.ShapeLookCommand;

    public override ICommand? DefaultCommand => MakeCommand;

    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value))
            {
                _icon = Icons.Contains(_icon) ? _icon : Icons.FirstOrDefault();
                RaiseAll();
            }
        }
    }

    public IReadOnlyList<IconChoice> Icons => _search.Trim() is { Length: > 0 } words ? [.. All.Where(i => i.Matches(words, Loc.Instance.Texts.Culture))] : All;

    public string? NothingFound => Icons.Count == 0 ? Loc.Get("Icon_NothingFound") : null;

    public IconChoice? Icon { get => _icon; set => Set(ref _icon, value ?? _icon); }

    private void Make()
    {
        if (_icon is { } icon && Book.FinishTyping() && Book.AddIcon(icon.Id, icon.Text))
        {
            Book.Shell.ShowToast(Loc.F("Icon_Done", icon.Text));
            if (Book.SheetView.IsCovered)
            {
                Book.ClosePanel();
            }
        }
    }
}

/// <summary>A kind of diagram with its picture.</summary>
public sealed record DiagramChoice(DiagramKind Kind)
{
    public string Text => Loc.Get("Diagram_" + Kind);

    public override string ToString() => Text;
}

/// <summary>
/// A diagram made of a list of words: a kind, a line for each item, and the diagram is there. When one is chosen on the sheet, its list stands here and can be changed; the diagram follows at once.
/// </summary>
public sealed class DiagramPanel : PanelViewModel
{
    private static DiagramForm _last = new(DiagramKind.Process);

    private readonly Action _changed;
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private (Sheet Sheet, int Index)? _of;
    private PictureInfo? _info;
    private DiagramForm _form = _last;
    private string _text = "", _kept = "";
    private string _foreign = "";
    private bool _isCut;
    private long _typed = -1;
    private bool _busy, _isBroken;

    public DiagramPanel(WorkbookViewModel book)
        : base(book, "Diagram_Title")
    {
        MakeCommand = new RelayCommand(Make, () => Book.IsWorksheet && !IsEditing);
        DeeperCommand = new RelayCommand(() => AsksToShift?.Invoke(1));
        HigherCommand = new RelayCommand(() => AsksToShift?.Invoke(-1));
        TakeOverCommand = new RelayCommand(TakeOver, () => _foreign.Length > 0);
        _changed = Read;
        _typing.Tick += (_, _) =>
        {
            if (Book.Shell.IsBusy)
            {
                return;
            }
            _typing.Stop();
            Commit();
        };
        book.ContentChanged += _changed;
        book.PictureChosen += Follow;
        Follow();
    }

    public override bool ShowsTop => true;

    public override bool IsEntered => true;

    public ICommand MakeCommand { get; }

    /// <summary>The line with the cursor belongs to the one above it.</summary>
    public ICommand DeeperCommand { get; }

    public ICommand HigherCommand { get; }

    /// <summary>Makes a diagram of this program with the words of one Excel has made.</summary>
    public ICommand TakeOverCommand { get; }

    public ICommand NewCommand => Book.NewDiagramCommand;

    public ICommand LookCommand => Book.ShapeLookCommand;

    public ICommand PicturesCommand => Book.PicturesCommand;

    public ICommand TakeApartCommand => Book.TakeApartCommand;

    public ICommand DeleteCommand => Book.DeletePictureCommand;

    /// <summary>The field is to shift the lines that are selected in it.</summary>
    internal event Action<int>? AsksToShift;

    public override ICommand? DefaultCommand => null;

    public override string Title => Loc.Get(IsForeign ? "Diagram_ForeignTitle" : IsNew ? "Diagram_NewTitle" : "Diagram_Title");

    // ---- What it is about ----

    public bool IsEditing => _info is not null && !_isBroken && !IsForeign;

    /// <summary>A diagram Excel has made: it is only shown here.</summary>
    public bool IsForeign => _info is { IsSmartArt: true };

    /// <summary>It was a diagram of this program, and something has been put into it by hand since.</summary>
    public bool IsBroken => _info is not null && _isBroken;

    public bool IsNew => _info is null;

    public bool HasList => IsNew || IsEditing;

    public bool CanTakeOver => IsForeign && _foreign.Length > 0;

    private void Follow()
    {
        if (_busy)
        {
            return;
        }
        var now = Book.ChosenPicture is { } p && (p.IsDiagram || p.IsSmartArt) ? p : null;
        var of = now is null ? ((Sheet, int)?)null : (Book.Sheet, now.Drawing.Index);
        if (of != _of)
        {
            (_of, _typed) = (of, -1);
            _text = _kept = "";
        }
        Read();
    }

    private void Read()
    {
        if (_busy)
        {
            return;
        }
        _info = _of is { } o && Book.Book.Sheets.Contains(o.Sheet) ? Book.PicturesOf(o.Sheet).FirstOrDefault(p => p.Drawing.Index == o.Index && (p.IsDiagram || p.IsSmartArt)) : null;
        _foreign = "";
        _isBroken = false;
        if (_info is { IsSmartArt: true } foreign)
        {
            (_foreign, _isCut) = Book.FindOut(() => (Editor.WordsOfDiagram(_of!.Value.Sheet, foreign.Drawing, out var isCut), isCut));
            _foreign ??= "";
        }
        else if (_info is { } own)
        {
            if (Book.FindOut(() => Editor.DiagramOf(_of!.Value.Sheet, own.Drawing)) is var (form, list))
            {
                _form = form;
                if (_text == _kept)
                {
                    _text = list;
                }
                _kept = list;
            }
            else
            {
                _isBroken = true;
            }
        }
        RaiseAll();
        CommandManager.InvalidateRequerySuggested();
    }

    // ---- The form ----

    public IReadOnlyList<DiagramChoice> Kinds { get; } = [.. Enum.GetValues<DiagramKind>().Select(k => new DiagramChoice(k))];

    public DiagramChoice Kind
    {
        get => Kinds.First(k => k.Kind == _form.Kind);
        set
        {
            if (value is not null)
            {
                Set(_form with { Kind = value.Kind });
            }
        }
    }

    /// <summary>What the kind is good for.</summary>
    public string Use => Loc.Get("DiagramUse_" + _form.Kind);

    public IReadOnlyList<Option<DiagramColors>> Colors => [.. Enum.GetValues<DiagramColors>().Select(c => new Option<DiagramColors>(c, Loc.Get("DiagramColors_" + c)))];

    public Option<DiagramColors>? Color
    {
        get => Colors.First(c => c.Value == _form.Colors);
        set
        {
            if (value is not null)
            {
                Set(_form with { Colors = value.Value });
            }
        }
    }

    public IReadOnlyList<Option<int>> Sizes => [new(0, Loc.Get("Diagram_AutoSize")), .. new[] { 12, 14, 16, 18, 20, 24, 28, 36 }.Append(_form.Size).Where(s => s > 0).Distinct().Order().Select(s => new Option<int>(s, s.ToString(CultureInfo.CurrentCulture)))];

    public Option<int>? Size
    {
        get => Sizes.First(s => s.Value == _form.Size);
        set
        {
            if (value is not null)
            {
                Set(_form with { Size = value.Value });
            }
        }
    }

    private void Set(DiagramForm form)
    {
        if (form == _form || _busy)
        {
            return;
        }
        Commit();
        (_form, _last) = (form, form);
        if (IsEditing)
        {
            Change(form, null);
        }
        RaiseAll();
    }

    private bool Change(DiagramForm? form, string? list)
    {
        if (_of is not { } o || _info is not { } info)
        {
            return false;
        }
        _busy = true;
        try
        {
            return Book.Do(() => Editor.ChangeDiagram(o.Sheet, info.Drawing, form, list));
        }
        finally
        {
            _busy = false;
            Read();
        }
    }

    // ---- The list ----

    public string Text
    {
        get => _text;
        set
        {
            if (Set(ref _text, value))
            {
                Raise(nameof(Problem));
                Raise(nameof(State));
                if (IsEditing)
                {
                    _typing.Stop();
                    _typing.Start();
                }
            }
        }
    }

    private List<DiagramItem> Items => DiagramText.Read(_text);

    /// <summary>Why the list cannot be drawn as it is; the diagram stays as it was so long.</summary>
    public string? Problem => Items is var items && items.Count > DiagramText.MostItems ? Loc.F("refused.diagramLong", DiagramText.MostItems) : items.Count == 0 && IsEditing ? Loc.Get("Diagram_Empty") : null;

    public string State => Items.Count is > 0 and var n ? Loc.F("Diagram_Count", n) : "";

    private void Make()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        if (Items.Count == 0)
        {
            Book.Shell.ShowToast(Loc.Get("Diagram_Empty"));
            return;
        }
        var list = _text;
        _last = _form;
        if (Book.AddDiagram(_form, list))
        {
            Follow();
            Book.Shell.ShowToast(Loc.Get("Diagram_Done"));
            if (Book.SheetView.IsCovered)
            {
                Book.ClosePanel();
            }
        }
    }

    private void TakeOver()
    {
        var (list, isCut) = (_foreign, _isCut);
        if (Book.FinishTyping() && Book.AddDiagram(_form with { Kind = list.Contains("\n- ", StringComparison.Ordinal) ? DiagramKind.Tree : _form.Kind }, list))
        {
            Follow();
            Book.Shell.ShowToast(isCut ? Loc.F("Diagram_TakenPart", DiagramText.MostItems) : Loc.Get("Diagram_TakenOver"));
        }
    }

    public override void Commit()
    {
        _typing.Stop();
        if (_busy || !IsEditing || _text == _kept || Problem is not null || _of is not { } o || _info is not { } info || !Book.Book.Sheets.Contains(o.Sheet))
        {
            return;
        }
        var history = Book.Book.History;
        var list = _text;
        // What is typed and what comes out differ in blanks and empty lines only: the field keeps what was typed.
        if (DiagramText.Write(DiagramText.Read(list)) == _kept)
        {
            return;
        }
        _busy = true;
        var done = false;
        try
        {
            void Write() => Editor.ChangeDiagram(o.Sheet, info.Drawing, null, list);
            // Going on typing after a pause is still the same step.
            if (_typed == history.Position && history is { UndoName: "undo.changeDiagram", CanRedo: false, IsDirty: true })
            {
                history.Extend(Write);
            }
            else
            {
                Write();
            }
            (_typed, done) = (history.Position, true);
        }
        catch (EditRefusedException e)
        {
            Book.Refuse(e);
        }
        finally
        {
            _busy = false;
        }
        var typed = _text;
        Read();
        if (done && _text != typed && DiagramText.Write(DiagramText.Read(typed)) == _kept)
        {
            // The cursor would jump if the blank at the end of a line went away while somebody types.
            _text = typed;
            Raise(nameof(Text));
        }
    }

    public override void FieldLeft() => Commit();

    public override void SheetChanged() => Follow();

    public override void Closed()
    {
        Commit();
        _typing.Stop();
        Book.ContentChanged -= _changed;
        Book.PictureChosen -= Follow;
    }
}

/// <summary>The field with the list of a diagram: the lines that are selected can be shifted, with the buttons beside it or with Alt+Shift and an arrow.</summary>
public sealed class ListTextBox : TextBox
{
    private DiagramPanel? _panel;

    public ListTextBox()
    {
        AcceptsReturn = true;
        DataContextChanged += (_, e) => Hear(e.NewValue as DiagramPanel);
        Loaded += (_, _) => Hear(DataContext as DiagramPanel);
        Unloaded += (_, _) => Hear(null);
    }

    private void Hear(DiagramPanel? panel)
    {
        if (_panel is not null)
        {
            _panel.AsksToShift -= Shift;
        }
        _panel = panel;
        if (panel is not null)
        {
            panel.AsksToShift += Shift;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Left or Key.Right && Keyboard.Modifiers == (ModifierKeys.Alt | ModifierKeys.Shift))
        {
            Shift(key == Key.Right ? 1 : -1);
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    /// <summary>Puts a hyphen more before every selected line, or takes one away.</summary>
    internal void Shift(int by)
    {
        var text = Text.ReplaceLineEndings("\n");
        // What is selected is counted in the letters of the field, whose lines may end in two signs.
        int from = Text[..SelectionStart].ReplaceLineEndings("\n").Length, to = Text[..(SelectionStart + SelectionLength)].ReplaceLineEndings("\n").Length;
        var first = from == 0 ? 0 : text.LastIndexOf('\n', from - 1) + 1;
        var last = text.IndexOf('\n', Math.Max(first, to > from && to > 0 && text[to - 1] == '\n' ? to - 1 : to));
        last = last < 0 ? text.Length : last;
        var lines = text[first..last].Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimStart();
            var hyphens = line.TakeWhile(c => c == '-').Count();
            var isLevel = hyphens > 0 && hyphens < line.Length && line[hyphens] == ' ';
            lines[i] = by > 0 ? isLevel ? "-" + line : "- " + line : !isLevel ? line : hyphens == 1 ? line[2..] : line[1..];
        }
        var now = string.Join("\n", lines);
        SetCurrentValue(TextProperty, text[..first] + now + text[last..]);
        // One line: the cursor stays at its end, where one goes on typing. Several stay selected.
        if (lines.Length == 1)
        {
            Select(first + now.Length, 0);
        }
        else
        {
            Select(first, now.Length);
        }
        Focus();
    }
}

/// <summary>The picture of an icon in a list.</summary>
public sealed class IconSample : FrameworkElement
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(IconChoice), typeof(IconSample), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Dictionary<string, Geometry> Known = [];

    public IconSample()
    {
        (Width, Height) = (52, 52);
        Loaded += (_, _) => Appearance.Changed += InvalidateVisual;
        Unloaded += (_, _) => Appearance.Changed -= InvalidateVisual;
    }

    public IconChoice? Icon { get => (IconChoice?)GetValue(IconProperty); set => SetValue(IconProperty, value); }

    /// <summary>The outline of an icon in a box of 100 by 100.</summary>
    internal static Geometry Of(string icon)
    {
        if (Known.TryGetValue(icon, out var known))
        {
            return known;
        }
        var all = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var way in ShapeIcons.WaysOf(icon) ?? [])
        {
            all.Children.Add(ShapePainter.Geometry(way.Strokes, s => new Point(s.X, s.Y), true));
        }
        all.Freeze();
        return Known[icon] = all;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Icon is not { } icon || ActualWidth < 8)
        {
            return;
        }
        var by = (Math.Min(ActualWidth, ActualHeight) - 6) / 100;
        dc.PushTransform(new MatrixTransform(by, 0, 0, by, (ActualWidth - (100 * by)) / 2, (ActualHeight - (100 * by)) / 2));
        foreach (var part in ((GeometryGroup)Of(icon.Id)).Children)
        {
            dc.DrawGeometry(Appearance.Brush("MxAccentBrush"), null, part);
        }
        dc.Pop();
    }
}

/// <summary>The picture of a kind of diagram in a list: a small one of a few boxes.</summary>
public sealed class DiagramSample : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(DiagramChoice), typeof(DiagramSample), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public DiagramSample()
    {
        (Width, Height) = (104, 64);
        Loaded += (_, _) => Appearance.Changed += InvalidateVisual;
        Unloaded += (_, _) => Appearance.Changed -= InvalidateVisual;
    }

    public DiagramChoice? Kind { get => (DiagramChoice?)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    /// <summary>Boxes, arrows and lines, in shares of the picture.</summary>
    private static (Rect[] Boxes, Point[][] Arrows, Point[][] Lines, Point[][] Layers) Parts(DiagramKind kind)
    {
        static Point P(double x, double y) => new(x, y);
        Rect B(double x, double y, double w, double h) => new(x, y, w, h);
        return kind switch
        {
            DiagramKind.List => ([B(0.1, 0.04, 0.8, 0.26), B(0.1, 0.37, 0.8, 0.26), B(0.1, 0.7, 0.8, 0.26)], [], [], []),
            DiagramKind.Process => ([B(0.01, 0.3, 0.24, 0.4), B(0.38, 0.3, 0.24, 0.4), B(0.75, 0.3, 0.24, 0.4)], [[P(0.27, 0.5), P(0.36, 0.5)], [P(0.64, 0.5), P(0.73, 0.5)]], [], []),
            DiagramKind.Tree => ([B(0.36, 0.02, 0.28, 0.28), B(0.02, 0.68, 0.28, 0.28), B(0.36, 0.68, 0.28, 0.28), B(0.7, 0.68, 0.28, 0.28)], [], [[P(0.5, 0.3), P(0.5, 0.68)], [P(0.16, 0.68), P(0.16, 0.49), P(0.84, 0.49), P(0.84, 0.68)]], []),
            DiagramKind.Cycle => ([B(0.36, 0.02, 0.28, 0.26), B(0.68, 0.68, 0.28, 0.26), B(0.04, 0.68, 0.28, 0.26)], [[P(0.68, 0.32), P(0.8, 0.6)], [P(0.64, 0.82), P(0.36, 0.82)], [P(0.2, 0.6), P(0.32, 0.32)]], [], []),
            _ => ([B(0.46, 0.08, 0.5, 0.2), B(0.46, 0.4, 0.5, 0.2), B(0.46, 0.72, 0.5, 0.2)], [], [], [[P(0.32, 0.02), P(0.42, 0.32), P(0.22, 0.32)], [P(0.21, 0.35), P(0.43, 0.35), P(0.53, 0.65), P(0.11, 0.65)], [P(0.1, 0.68), P(0.54, 0.68), P(0.64, 0.98), P(0, 0.98)]]),
        };
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Kind is not { } kind || ActualWidth < 12)
        {
            return;
        }
        var (boxes, arrows, lines, layers) = Parts(kind.Kind);
        double w = ActualWidth - 8, h = ActualHeight - 8;
        Point To(Point p) => new(4 + (p.X * w), 4 + (p.Y * h));
        var accent = Appearance.Brush("MxAccentBrush");
        var text = Appearance.Brush("MxTextBrush");
        var pen = new Pen(text, 1.6);
        foreach (var layer in layers)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(To(layer[0]), true, true);
                c.PolyLineTo([.. layer.Skip(1).Select(To)], false, false);
            }
            dc.PushOpacity(0.45);
            dc.DrawGeometry(accent, null, g);
            dc.Pop();
        }
        foreach (var line in lines)
        {
            for (var i = 1; i < line.Length; i++)
            {
                dc.DrawLine(pen, To(line[i - 1]), To(line[i]));
            }
        }
        foreach (var arrow in arrows)
        {
            Point a = To(arrow[0]), b = To(arrow[1]);
            var d = b - a;
            d.Normalize();
            var side = new Vector(-d.Y, d.X) * 3.6;
            dc.DrawLine(pen, a, b);
            dc.DrawLine(pen, b, b - (d * 5) + side);
            dc.DrawLine(pen, b, b - (d * 5) - side);
        }
        foreach (var box in boxes)
        {
            dc.DrawRoundedRectangle(accent, new Pen(Appearance.Brush("MxCardBrush"), 1), new Rect(To(box.TopLeft), To(box.BottomRight)), 3, 3);
        }
    }
}
