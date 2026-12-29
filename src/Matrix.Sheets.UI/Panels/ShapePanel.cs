// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A kind of shape to choose from, with its picture.</summary>
/// <param name="Id">What is done with it; two of them may be the same line with different ends.</param>
/// <param name="Kind">What files call it.</param>
/// <param name="Look">What belongs to it from the beginning.</param>
public sealed record ShapeChoice(string Id, string Kind, ShapeDress Look)
{
    public string Text => Loc.Get("Shape_" + Id);

    public override string ToString() => Text;
}

/// <summary>A colour to be changed: of the filling, of the line or of the letters.</summary>
public sealed record ShapeSize(double Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>
/// Shapes, lines, arrows and boxes with words. When one is chosen on the sheet, everything about it is changed here at once; otherwise a new one is laid on the sheet.
/// </summary>
public sealed class ShapePanel : PanelViewModel
{
    public override bool IsEntered => true;

    private static readonly ShapeDress OneHead = new() { End = "triangle" }, TwoHeads = new() { Begin = "triangle", End = "triangle" }, NoHead = new();

    /// <summary>What people need most often comes first; the rest is there in files of others and is drawn, but would make the list hard to look through.</summary>
    private static readonly ShapeChoice[] All =
    [
        new("textBox", ShapeKinds.TextBox, NoHead), new("arrowLine", "straightConnector1", OneHead), new("line", "line", NoHead), new("doubleLine", "straightConnector1", TwoHeads),
        .. new[]
        {
            "rightArrow", "leftArrow", "upArrow", "downArrow", "leftRightArrow", "bentArrow", "uturnArrow", "curvedRightArrow", "rect", "roundRect", "ellipse", "triangle", "diamond", "hexagon", "wedgeRoundRectCallout", "wedgeEllipseCallout", "cloudCallout", "star5", "heart", "smileyFace", "sun", "lightningBolt",
            "homePlate", "chevron", "mathPlus", "mathMultiply", "noSmoking", "foldedCorner", "frame", "leftBrace", "rightBrace", "can", "cube", "flowChartDocument",
        }.Select(k => new ShapeChoice(k, k, NoHead)),
        new("bentLine", "bentConnector3", OneHead), new("curvedLine", "curvedConnector3", OneHead),
    ];

    internal static ShapeChoice Choice(string id) => All.First(k => k.Id == id);

    /// <summary>The kind chosen last.</summary>
    private static string _last = "textBox";

    private readonly Action _changed;
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private (Sheet Sheet, int Index, string Name)? _of;
    private PictureInfo? _info;
    private string _text = "", _kept = "", _newText = "";
    private long _typed = -1;
    private bool _busy;
    private bool _others;
    private ShapeChoice _new;

    public ShapePanel(WorkbookViewModel book)
        : base(book, "Shape_Title")
    {
        _new = Kinds.FirstOrDefault(k => k.Id == _last) ?? Kinds[0];
        MakeCommand = new RelayCommand(Make, () => Book.IsWorksheet);
        FillCommand = new RelayCommand(c => Change(new ShapeDress { Fill = (int)c! }), _ => IsEditing && CanFill);
        LineCommand = new RelayCommand(c => Change(new ShapeDress { Line = (int)c! }), _ => IsEditing);
        InkCommand = new RelayCommand(c => Change(new ShapeDress { TextColor = Math.Max(0, (int)c!) }), _ => HasWords);
        SideCommand = new RelayCommand(s => Change(new ShapeDress { Side = Enum.Parse<TextSide>((string)s!) }), _ => HasWords);
        OthersCommand = new RelayCommand(() =>
        {
            _others = !_others;
            RaiseAll();
        });
        ShortestCommand = new RelayCommand(() => Tie(_begin is { } a ? LineEnd.On(a.Id) : null, _end is { } b ? LineEnd.On(b.Id) : null), () => IsLine && (_begin is not null || _end is not null));
        _changed = Read;
        _typing.Tick += (_, _) =>
        {
            if (Book.Shell.IsBusy)
            {
                return;
            }
            _typing.Stop();
            CommitText();
        };
        book.ContentChanged += _changed;
        book.PictureChosen += Follow;
        Follow();
    }

    public IReadOnlyList<ShapeChoice> Kinds { get; } = All;

    public ICommand MakeCommand { get; }

    public ICommand FillCommand { get; }

    public ICommand LineCommand { get; }

    public ICommand InkCommand { get; }

    public ICommand SideCommand { get; }

    public ICommand OthersCommand { get; }

    public ICommand NewCommand => Book.NewShapeCommand;

    public ICommand TurnCommand => Book.TurnCommand;

    public ICommand FlipCommand => Book.FlipCommand;

    public ICommand OrderCommand => Book.OrderCommand;

    public ICommand DeleteCommand => Book.DeletePictureCommand;

    public ICommand PicturesCommand => Book.PicturesCommand;

    public ICommand OpenLinkCommand => Book.OpenShapeLinkCommand;

    public ICommand ConnectCommand => Book.ConnectCommand;

    public ICommand JoinShapesCommand => Book.JoinShapesCommand;

    public ICommand TakeApartCommand => Book.TakeApartCommand;

    public ICommand IconCommand => Book.IconCommand;

    public ICommand DiagramCommand => Book.NewDiagramCommand;

    /// <summary>To the list a diagram is made of.</summary>
    public ICommand ListCommand => Book.DiagramCommand;

    /// <summary>Ties the line to the places of the two shapes that are closest to each other.</summary>
    public ICommand ShortestCommand { get; }

    public override ICommand? DefaultCommand => IsEditing ? null : MakeCommand;

    public override string Title => Loc.Get(IsEditing ? _info!.Shape?.Part.IsLine == true ? "Shape_LineTitle" : "Shape_Title" : "Shape_NewTitle");

    // ---- What it is about ----

    public bool IsEditing => _info is not null;

    public bool IsNew => !IsEditing;

    private void Follow()
    {
        if (_busy)
        {
            return;
        }
        var now = Book.ChosenShape;
        var of = now is null ? ((Sheet, int, string)?)null : (Book.Sheet, now.Drawing.Index, now.Name);
        if (of != _of)
        {
            (_of, _typed, _others) = (of, -1, false);
            _text = _kept;
        }
        Read();
    }

    private void Read()
    {
        if (_busy)
        {
            return;
        }
        _info = _of is { } o && Book.Book.Sheets.Contains(o.Sheet) ? Book.PicturesOf(o.Sheet).FirstOrDefault(p => p.IsShape && p.Drawing.Index == o.Index && Editor.IsSameName(p.Name, o.Name)) : null;
        var text = First is { } s ? _info!.Shape!.CellText(s) ?? s.Text?.Plain ?? "" : "";
        if (_text == _kept)
        {
            _text = text;
        }
        _kept = text;
        ReadTies();
        RaiseAll();
    }

    // ---- What a line is tied to ----

    private IReadOnlyList<(TieTarget Target, string Text)> _targets = [];
    private TieTarget? _begin, _end;
    private int _beginSite = -1, _endSite = -1;

    private void ReadTies()
    {
        (_targets, _begin, _end, _beginSite, _endSite) = ([], null, null, -1, -1);
        if (_info is not { Shape.Part.IsLine: true } line || _of is not { } o || Book.Sheet != o.Sheet)
        {
            return;
        }
        _targets = Book.TieTargets();
        (_begin, _beginSite, _end, _endSite) = Book.FindOut(() => Editor.TiesOf(o.Sheet, line.Drawing));
    }

    public bool CanTie => IsEditing && IsLine && !IsGroup;

    public IReadOnlyList<TieChoice> TieShapes => CanTie ? [new TieChoice(0, Loc.Get("Tie_None")), .. _targets.Select(t => new TieChoice(t.Target.Id, t.Text))] : [];

    public TieChoice? BeginShape
    {
        get => TieShapes.FirstOrDefault(s => s.Id == (_begin?.Id ?? 0));
        set
        {
            if (value is not null && value.Id != (_begin?.Id ?? 0))
            {
                Tie(value.Id == 0 ? LineEnd.Loose(0, 0) : LineEnd.On(value.Id), null);
            }
        }
    }

    public TieChoice? EndShape
    {
        get => TieShapes.FirstOrDefault(s => s.Id == (_end?.Id ?? 0));
        set
        {
            if (value is not null && value.Id != (_end?.Id ?? 0))
            {
                Tie(null, value.Id == 0 ? LineEnd.Loose(0, 0) : LineEnd.On(value.Id));
            }
        }
    }

    public bool HasBegin => _begin is not null;

    public bool HasEnd => _end is not null;

    public IReadOnlyList<Option<int>> BeginSites => SitesOf(_begin);

    public IReadOnlyList<Option<int>> EndSites => SitesOf(_end);

    public Option<int>? BeginSite
    {
        get => BeginSites.FirstOrDefault(s => s.Value == _beginSite);
        set
        {
            if (value is not null && value.Value != _beginSite && _begin is { } shape)
            {
                Tie(LineEnd.On(shape.Id, value.Value), null);
            }
        }
    }

    public Option<int>? EndSite
    {
        get => EndSites.FirstOrDefault(s => s.Value == _endSite);
        set
        {
            if (value is not null && value.Value != _endSite && _end is { } shape)
            {
                Tie(null, LineEnd.On(shape.Id, value.Value));
            }
        }
    }

    /// <summary>The places of a shape in words: above, on the left… Several in the same direction are counted.</summary>
    private static IReadOnlyList<Option<int>> SitesOf(TieTarget? shape)
    {
        if (shape is null)
        {
            return [];
        }
        var box = shape.Shape.Seen;
        string Of(Spot s)
        {
            double x = box.Width > 0 ? (s.X - box.Middle.X) / box.Width * 2 : 0, y = box.Height > 0 ? (s.Y - box.Middle.Y) / box.Height * 2 : 0;
            var way = (y < -0.3 ? "Top" : y > 0.3 ? "Bottom" : "") + (x < -0.3 ? "Left" : x > 0.3 ? "Right" : "");
            return Loc.Get("Tie_" + (way.Length == 0 ? "Middle" : way));
        }
        var names = shape.Sites.Select(s => Of(s.At)).ToList();
        var count = names.GroupBy(n => n).ToDictionary(g => g.Key, g => g.Count());
        return [.. names.Select((n, i) => new Option<int>(i, count[n] > 1 ? $"{n} ({names.Take(i + 1).Count(m => m == n)})" : n))];
    }

    /// <summary>Ties one end or both; an end that is not spoken of stays as it is, and a loose one where it is.</summary>
    private void Tie(LineEnd? begin, LineEnd? end)
    {
        if (_busy || _info is not { } line || _of is not { } o || Book.Sheet != o.Sheet)
        {
            return;
        }
        Commit();
        var (from, to) = Book.EndsOf(line);
        var (loose1, loose2) = Book.SpotsOf(line);
        LineEnd Of(LineEnd? asked, LineEnd now, LineEnd spot) => asked is not { } a ? now : a.IsLoose ? spot : a;
        _busy = true;
        try
        {
            Book.TieLine(line, Of(begin, from, loose1), Of(end, to, loose2));
        }
        finally
        {
            _busy = false;
            Read();
        }
    }

    /// <summary>The shape, or the first one of a group: what it looks like is what is shown here.</summary>
    private ShapePart? First => _info?.Shape?.Part is { } p ? p.Children is null ? p : p.In(new ShapeBox(0, 0, 1, 1)).Select(x => x.Part).FirstOrDefault(x => !x.IsLine) ?? p.In(new ShapeBox(0, 0, 1, 1)).First().Part : null;

    public bool IsGroup => _info?.Shape?.Part.Children is not null;

    public bool IsLine => First is { IsLine: true };

    public bool CanFill => IsEditing && !IsLine;

    /// <summary>It can have words of its own.</summary>
    public bool HasWords => _info is { HasWords: true };

    /// <summary>The words come from a cell, and change with it.</summary>
    public string? CellNote => First?.Cell is { } cell && !IsGroup ? Loc.F("Shape_FromCell", cell.TrimStart('=').Replace("$", "", StringComparison.Ordinal)) : null;

    public string? GroupNote => IsGroup ? Loc.Get(IsDiagram ? "Shape_DiagramHint" : "Shape_GroupHint") : null;

    public bool IsDiagram => _info is { IsDiagram: true };

    /// <summary>It can be tied to another one, or be in a group with others.</summary>
    public bool CanConnect => IsEditing && !IsLine;

    public string? LinkNote => _info?.Drawing.Link is { } link ? Loc.F("Shape_Link", LinkTarget.Readable(link.TrimStart('#'), 200)) : null;

    public bool CanTurn => _info is { CanTurn: true } && !IsLine;

    // ---- A new one ----

    public ShapeChoice New
    {
        get => _new;
        set
        {
            if (value is not null && Set(ref _new, value))
            {
                _last = value.Id;
                RaiseAll();
            }
        }
    }

    public bool NewHasWords => !ShapeKinds.IsLine(_new.Kind);

    public string NewText { get => _newText; set => Set(ref _newText, value); }

    private void Make()
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        var look = NewHasWords ? _new.Look with { TextSize = 14 } : _new.Look with { Width = 2.25 };
        var text = NewHasWords ? _newText.TrimEnd() : "";
        if (Book.AddShape(_new.Kind, text, look))
        {
            _newText = "";
            Follow();
            if (Book.SheetView.IsCovered)
            {
                // The panel would hide what has just been made.
                Book.ClosePanel();
            }
        }
    }

    // ---- Changing it ----

    private void Change(ShapeDress look)
    {
        if (_busy || !IsEditing)
        {
            return;
        }
        Commit();
        _busy = true;
        try
        {
            if (Book.DressShape(look) && look.HasSize)
            {
                Book.FitShape();
            }
        }
        finally
        {
            _busy = false;
            Read();
        }
    }

    /// <summary>What stands on it.</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (Set(ref _text, value))
            {
                _typing.Stop();
                _typing.Start();
            }
        }
    }

    /// <summary>Letters typed on the sheet while the shape is chosen; the field gets the keyboard, and one goes on there.</summary>
    internal void Type(string letters)
    {
        Text += letters;
        WantsText = true;
        AsksForText?.Invoke();
    }

    /// <summary>It has been asked for, and not come yet.</summary>
    internal bool WantsText { get; set; }

    /// <summary>The field with the words is to get the keyboard, with the cursor at the end.</summary>
    internal event Action? AsksForText;

    private void CommitText()
    {
        if (_text == _kept || _busy || _of is not { } o || _info is not { HasWords: true } info || !Book.Book.Sheets.Contains(o.Sheet))
        {
            return;
        }
        var history = Book.Book.History;
        void Write() => Editor.SetShapeText(o.Sheet, info.Drawing, _text);
        _busy = true;
        try
        {
            // Going on typing after a pause is still the same step.
            if (_typed == history.Position && history is { UndoName: "undo.shapeText", CanRedo: false, IsDirty: true })
            {
                history.Extend(Write);
            }
            else
            {
                Write();
            }
            if (Book.Sheet == o.Sheet)
            {
                Book.FitShape();
            }
            _typed = history.Position;
            _kept = _text;
        }
        catch (EditRefusedException e)
        {
            _text = _kept;
            Book.Refuse(e);
        }
        finally
        {
            _busy = false;
        }
        Read();
    }

    public override void Commit()
    {
        if (!_busy)
        {
            _typing.Stop();
            CommitText();
        }
    }

    public override void FieldLeft() => Commit();

    // ---- Letters ----

    private ShapeRun? Letters => First?.Text?.Paragraphs is { Count: > 0 } all ? all.SelectMany(p => p.Runs).FirstOrDefault() ?? all[0].End : null;

    private static string Points(double v) => v.ToString("0.##", CultureInfo.CurrentCulture);

    public IReadOnlyList<ShapeSize> Sizes
    {
        get
        {
            double[] usual = [9, 11, 12, 14, 16, 18, 20, 24, 28, 36, 48, 72];
            return [.. (Letters is { } l && !usual.Contains(l.Size) ? usual.Append(l.Size).Order() : usual.AsEnumerable()).Select(s => new ShapeSize(s, Points(s)))];
        }
    }

    public ShapeSize? Size
    {
        get => Letters is { } l ? Sizes.FirstOrDefault(s => s.Value == l.Size) : null;
        set
        {
            if (value is not null && Letters is { } l && l.Size != value.Value)
            {
                Change(new ShapeDress { TextSize = value.Value });
            }
        }
    }

    public bool Bold
    {
        get => Letters?.Bold == true;
        set
        {
            if (value != Bold)
            {
                Change(new ShapeDress { Bold = value });
            }
        }
    }

    public bool Italic
    {
        get => Letters?.Italic == true;
        set
        {
            if (value != Italic)
            {
                Change(new ShapeDress { Italic = value });
            }
        }
    }

    public bool IsAtLeft => First?.Text?.Paragraphs.FirstOrDefault()?.Side == TextSide.Left;

    public bool IsAtCenter => First?.Text?.Paragraphs.FirstOrDefault()?.Side == TextSide.Center;

    public bool IsAtRight => First?.Text?.Paragraphs.FirstOrDefault()?.Side == TextSide.Right;

    // ---- Filling and line ----

    /// <summary>What lies below can be seen a little.</summary>
    public bool Clear
    {
        get => First?.Fill switch { PlainFill f => f.Ink.Alpha < 0.95, GradientFill g => g.Stops.Any(s => s.Ink.Alpha < 0.95), _ => false };
        set
        {
            if (value != Clear)
            {
                Change(new ShapeDress { Clear = value ? 0.5 : 0 });
            }
        }
    }

    public bool CanClear => CanFill && First?.Fill is PlainFill or GradientFill;

    public IReadOnlyList<ShapeSize> Widths
    {
        get
        {
            var usual = new[] { (1.0, "Thin"), (2.25, "Medium"), (4.5, "Thick"), (8, "VeryThick") }.Select(w => new ShapeSize(w.Item1, Loc.Get("ShapeLine_" + w.Item2))).ToList();
            if (First?.Line is { } l && !usual.Exists(u => Math.Abs(u.Value - l.Width) < 0.01))
            {
                usual.Add(new ShapeSize(l.Width, Loc.F("ShapeLine_Points", Points(l.Width))));
            }
            return [.. usual.OrderBy(u => u.Value)];
        }
    }

    public ShapeSize? Width
    {
        get => First?.Line is { } l ? Widths.FirstOrDefault(w => Math.Abs(w.Value - l.Width) < 0.01) : null;
        set
        {
            if (value is not null && value.Value != Width?.Value)
            {
                Change(new ShapeDress { Width = value.Value, Line = First?.Line is null ? 0 : null });
            }
        }
    }

    private static readonly string[] Patterns = ["solid", "dash", "sysDot", "dashDot"];

    public IReadOnlyList<Option<string>> Dashes => [.. Patterns.Concat(First?.Line is { Dash: { Length: > 0 } d } && !Patterns.Contains(d) ? [d] : []).Select(d => new Option<string>(d, Loc.Get(Patterns.Contains(d) ? "ShapeDash_" + d : "ShapeDash_other")))];

    public Option<string>? Dash
    {
        get => First?.Line is { } l ? Dashes.FirstOrDefault(d => d.Value == (l.Dash.Length == 0 ? "solid" : l.Dash)) : null;
        set
        {
            if (value is not null && value.Value != Dash?.Value)
            {
                Change(new ShapeDress { Dash = value.Value });
            }
        }
    }

    public IReadOnlyList<Option<string>> Heads => [.. ((string[])["none", "triangle", "arrow", "stealth", "oval", "diamond"]).Select(h => new Option<string>(h, Loc.Get("ShapeHead_" + h)))];

    public Option<string>? Begin
    {
        get => IsLine ? Heads.FirstOrDefault(h => h.Value == (First?.Line?.Begin?.Kind ?? "none")) : null;
        set
        {
            if (value is not null && value.Value != Begin?.Value)
            {
                Change(new ShapeDress { Begin = value.Value });
            }
        }
    }

    public Option<string>? End
    {
        get => IsLine ? Heads.FirstOrDefault(h => h.Value == (First?.Line?.End?.Kind ?? "none")) : null;
        set
        {
            if (value is not null && value.Value != End?.Value)
            {
                Change(new ShapeDress { End = value.Value });
            }
        }
    }

    // ---- Another kind ----

    public bool CanChangeKind => IsEditing && !IsGroup && _info!.Drawing.CanChange;

    public bool ShowsOthers => _others && CanChangeKind;

    public string OthersText => Loc.Get(_others ? "Shape_OthersHide" : "Shape_Others");

    /// <summary>For a shape the shapes, for a line the lines.</summary>
    public IReadOnlyList<ShapeChoice> Others => [.. All.Where(k => k.Kind != ShapeKinds.TextBox && k.Id != "doubleLine" && ShapeKinds.IsLine(k.Kind) == IsLine)];

    public ShapeChoice? Other
    {
        get => First is { } s ? Others.FirstOrDefault(k => k.Kind == s.Preset) : null;
        set
        {
            if (value is null || value.Kind == Other?.Kind || _busy || _of is not { } o || _info is not { } info)
            {
                return;
            }
            Commit();
            _busy = true;
            try
            {
                Book.Do(() => Editor.SetShapeKind(o.Sheet, info.Drawing, value.Kind));
            }
            finally
            {
                _busy = false;
                Read();
            }
        }
    }

    // ---- How far it is turned ----

    public string TurnText => Loc.F("Shape_TurnNow", Points(_info?.Turn ?? 0));

    public override void SheetChanged() => Follow();

    public override void Closed()
    {
        Commit();
        _typing.Stop();
        Book.ContentChanged -= _changed;
        Book.PictureChosen -= Follow;
    }
}

/// <summary>The field with the words of a shape. Letters typed on the sheet go on here: it takes the keyboard, with the cursor behind the last letter.</summary>
public sealed class EndTextBox : System.Windows.Controls.TextBox
{
    private ShapePanel? _panel;

    public EndTextBox()
    {
        DataContextChanged += (_, e) => Hear(e.NewValue as ShapePanel);
        Loaded += (_, _) =>
        {
            Hear(DataContext as ShapePanel);
            if (_panel is { WantsText: true })
            {
                Take();
            }
        };
        Unloaded += (_, _) => Hear(null);
    }

    private void Hear(ShapePanel? panel)
    {
        if (_panel is not null)
        {
            _panel.AsksForText -= Take;
        }
        _panel = panel;
        if (panel is not null)
        {
            panel.AsksForText += Take;
        }
    }

    private void Take() => Dispatcher.BeginInvoke(() =>
    {
        if (IsVisible)
        {
            if (_panel is not null)
            {
                _panel.WantsText = false;
            }
            Focus();
            CaretIndex = Text.Length;
        }
    }, DispatcherPriority.Input);
}

/// <summary>The picture of a kind of shape in a list.</summary>
public sealed class ShapeSample : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(ShapeChoice), typeof(ShapeSample), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public ShapeSample()
    {
        (Width, Height) = (72, 48);
        Loaded += (_, _) => Appearance.Changed += InvalidateVisual;
        Unloaded += (_, _) => Appearance.Changed -= InvalidateVisual;
    }

    public ShapeChoice? Kind { get => (ShapeChoice?)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (Kind is not { } kind || ActualWidth < 12 || ActualHeight < 12)
        {
            return;
        }
        var size = WorkbookViewModel.SizeOfNew(kind.Kind);
        double wide = ActualWidth - 14, high = ActualHeight - 12, by = Math.Min(wide / Math.Max(1, size.Width), high / Math.Max(1, size.Height));
        var at = new Rect((ActualWidth - (size.Width * by)) / 2, (ActualHeight - (size.Height * by)) / 2, size.Width * by, size.Height * by);
        var accent = Appearance.ColorOf("MxAccentBrush");
        var ink = new Ink(new Rgb((accent.R << 16) | (accent.G << 8) | accent.B));
        var isLine = ShapeKinds.IsLine(kind.Kind);
        var part = new ShapePart
        {
            Preset = kind.Kind == ShapeKinds.TextBox ? "rect" : kind.Kind, Fill = isLine ? null : new PlainFill(ink with { Alpha = 0.25 }),
            Line = new ShapeLine(ink, isLine ? 1.8 : 1.2) { Begin = kind.Look.Begin is { } b ? new LineHead(b) : null, End = kind.Look.End is { } e ? new LineHead(e) : null, Join = "miter" },
            Text = kind.Kind == ShapeKinds.TextBox ? new ShapeText([new ShapeParagraph([new ShapeRun("Abc", 12, false, false, Underline.None, false, ink, "Segoe UI", Raise.None)], TextSide.Center) { End = new ShapeRun("", 12, false, false, Underline.None, false, ink, "Segoe UI", Raise.None) }]) { Anchor = VAlign.Center, Left = 0, Right = 0, Top = 0, Bottom = 0 } : null,
        };
        new ShapePainter(new TextMaker(VisualTreeHelper.GetDpi(this).PixelsPerDip, FontWeights.Normal), Appearance.ColorOf("MxCardBrush"), false).Draw(dc, new ShapeInfo(part, null!), at, 1);
    }
}
