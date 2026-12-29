// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Common.Localization;
using Matrix.Sheets.Model;
using Matrix.Sheets.Slicers;

namespace Matrix.Sheets.UI.Grid;

/// <summary>
/// The sheet for screen readers (UI Automation). The cells are only drawn, there is nothing on the screen that stands for one: here each
/// visible one is given a name, a role, a value and a place in the table, and the one the user is in has the keyboard.
/// </summary>
public sealed partial class SheetGrid
{
    protected override AutomationPeer OnCreateAutomationPeer() => new GridPeer(this);

    /// <summary>Lets a screen reader say the cell the user has come to, or how the selection has changed.</summary>
    public void Announce()
    {
        if (_vm is null || !AutomationPeer.ListenerExists(AutomationEvents.AutomationFocusChanged) && !AutomationPeer.ListenerExists(AutomationEvents.Notification) && !AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged)
            || UIElementAutomationPeer.CreatePeerForElement(this) is not GridPeer peer)
        {
            if (_vm is not null)
            {
                SayPage();
            }
            return;
        }
        peer.Follow();
        SayPage();
    }

    /// <summary>
    /// What a screen reader has been told of last: the cell that has the keyboard, or its new value. (Windows passes the first on for the
    /// window in front only, and on a machine that is very busy it loses the second, so tests look here.)
    /// </summary>
    public string LastTold { get; private set; } = "";

    /// <summary>Something said once, without going anywhere.</summary>
    private static void Say(AutomationPeer peer, string text) =>
        peer.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text, "Matrix.Sheet");

    /// <summary>Something about where one is that is not in the cell itself: the part of the window, the page.</summary>
    private void SayOnce(string text)
    {
        LastTold = text;
        if (AutomationPeer.ListenerExists(AutomationEvents.Notification) && UIElementAutomationPeer.CreatePeerForElement(this) is { } peer)
        {
            Say(peer, text);
        }
    }

    /// <summary>The page the last cell was on, on sheets of paper.</summary>
    private int? _saidPage;

    /// <summary>On sheets of paper: another page than before is said, as its name above the paper is seen.</summary>
    private void SayPage()
    {
        var at = Place.Active;
        var page = _plan is { } plan && plan.Rows.Of(at.Row) is >= 0 and var r && plan.Cols.Of(at.Col) is >= 0 and var c ? plan.NumberOf(r, c) ?? -1 : (int?)null;
        if (page != _saidPage && page is { } number && _saidPage is not null)
        {
            SayOnce(number < 0 ? Loc.Get("Paper_Empty") : Loc.F("Paper_Page", number + 1));
        }
        _saidPage = page;
    }

    private enum PartKind
    {
        Corner,
        ColumnHead,
        RowHead,
        Cell,
        Picture,
        Slice,
        Lever,
    }

    /// <summary>What a part stands for; pictures have their number in Row. In a slicer Col is the item, or below zero one of its buttons (<see cref="SlicePart"/>); under a chart it is the button.</summary>
    private readonly record struct PartKey(PartKind Kind, int Row, int Col);

    /// <summary>The part of the sheet at a point of this element.</summary>
    private PartKey? PartAt(Point p)
    {
        if (_vm is null || !Sheet.IsWorksheet || !new Rect(RenderSize).Contains(p) || CutBarOf(true)?.Contains(p) == true || CutBarOf(false)?.Contains(p) == true)
        {
            return null;
        }
        if (SliceAt(p) is var (slicer, box, _, _))
        {
            return SliceKey(slicer, box);
        }
        if (LeverAt(p) is var (chart, lever))
        {
            return new PartKey(PartKind.Lever, chart.Drawing.Index, lever.Index);
        }
        if (PictureAt(p) is { } hit)
        {
            return new PartKey(PartKind.Picture, hit.Picture.Drawing.Index, 0);
        }
        var row = _down.At(p.Y);
        var col = _over.At(p.X);
        if (p.Y < _colHead)
        {
            return p.X < _rowHead ? new PartKey(PartKind.Corner, 0, 0) : col < 0 ? null : new PartKey(PartKind.ColumnHead, 0, _cols[col].Index);
        }
        if (row < 0)
        {
            return null;
        }
        return p.X < _rowHead ? new PartKey(PartKind.RowHead, _rows[row].Index, 0) : col < 0 ? null : CellKey(_rows[row].Index, _cols[col].Index);
    }

    private static PartKey SliceKey(PictureInfo slicer, SliceBox box) => new(PartKind.Slice, slicer.Drawing.Index, box.Part == SlicePart.Item ? box.Index : -(int)box.Part);

    /// <summary>What can be pressed in a slicer, as a part; null when it is not seen at the moment.</summary>
    private (PictureInfo Info, SliceBox Box)? SliceOf(PartKey key) => PictureOf(key) is { Slicer: not null } info && SlicerOf(info) is var (picture, _) && picture.Boxes.FirstOrDefault(b => SliceKey(info, b) == key) is { Part: not SlicePart.None } box ? (info, box) : null;

    /// <summary>A button under a chart, as a part; null when it is not seen at the moment.</summary>
    private (PictureInfo Info, LeverBox Box)? LeverOf(PartKey key) => PictureOf(key) is { Chart: not null } info && LeversOf(info).FirstOrDefault(b => b.Index == key.Col) is { } box ? (info, box) : null;

    /// <summary>Tells a screen reader what is chosen in a slicer now.</summary>
    internal void SaySlicer(SlicerView slicer)
    {
        LastTold = SpokenSlicer(slicer);
        if (AutomationPeer.ListenerExists(AutomationEvents.Notification) && UIElementAutomationPeer.CreatePeerForElement(this) is { } peer)
        {
            Say(peer, LastTold);
        }
    }

    private string SpokenSlicer(SlicerView slicer) => slicer.Slicer.Caption + ": " + slicer.Info.Said(Sheet.Book.Culture);

    /// <summary>Of cells merged into one the upper left stands for all.</summary>
    private PartKey CellKey(int row, int col) => Sheet.MergeAt(row, col) is { } m ? new PartKey(PartKind.Cell, m.Row1, m.Col1) : new PartKey(PartKind.Cell, row, col);

    /// <summary>Where a part is on this element, as much of it as can be seen; null when nothing can.</summary>
    private Rect? RectOf(PartKey key)
    {
        switch (key.Kind)
        {
            case PartKind.Corner:
                return new Rect(0, 0, _rowHead, _colHead);
            case PartKind.ColumnHead:
                return _cols.FindIndex(c => c.Index == key.Col) is >= 0 and var i ? new Rect(_cols[i].At, _colStrip, _cols[i].Size, _colHead - _colStrip) : null;
            case PartKind.RowHead:
                return _rows.FindIndex(r => r.Index == key.Row) is >= 0 and var j ? new Rect(_rowStrip, _rows[j].At, _rowHead - _rowStrip, _rows[j].Size) : null;
            case PartKind.Picture:
                return PictureOf(key) is { } picture && RectOf(picture) is { } at ? Rect.Intersect(at, new Rect(RenderSize)) : null;
            case PartKind.Slice:
                return SliceOf(key) is var (info, box) && RectOf(info, box) is { } inside ? Rect.Intersect(inside, new Rect(RenderSize)) : null;
            case PartKind.Lever:
                return LeverOf(key) is var (_, lever) ? Rect.Intersect(lever.Place, new Rect(RenderSize)) : null;
            default:
                return RectOf(key.Row, key.Col) is { } r ? Rect.Intersect(r, new Rect(RenderSize)) : null;
        }
    }

    private PictureInfo? PictureOf(PartKey key) => Pictures.FirstOrDefault(p => p.Drawing.Index == key.Row);

    /// <summary>The table: it knows its parts, and makes one only when it is asked for.</summary>
    private sealed class GridPeer(SheetGrid grid) : FrameworkElementAutomationPeer(grid), IGridProvider, ITableProvider, ISelectionProvider
    {
        /// <summary>So many cells are given back as selected; a whole column has a million.</summary>
        private const int MostSelected = 200;

        /// <summary>So many parts out of sight are kept for whoever has asked for them.</summary>
        private const int MostKept = 200;

        private readonly Dictionary<PartKey, PartPeer> _parts = [];
        private readonly Queue<PartKey> _asked = [];
        private Sheet? _sheet;
        private PartKey? _saidAt;
        private string _saidArea = "";
        private string? _saidValue;

        public SheetGrid Grid => grid;

        private bool HasCells => grid._vm is { IsWorksheet: true };

        private PartKey ActiveKey => grid.CellKey(grid.Place.Active.Row, grid.Place.Active.Col);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataGrid;

        protected override string GetClassNameCore() => nameof(SheetGrid);

        protected override string GetNameCore() => grid._vm is { } vm ? Loc.F("Speech_Sheet", vm.Sheet.Name) : "";

        /// <summary>The keyboard is in a cell, not in the table as a whole.</summary>
        protected override bool HasKeyboardFocusCore() => !HasCells && base.HasKeyboardFocusCore();

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface is PatternInterface.Grid or PatternInterface.Table or PatternInterface.Selection && HasCells ? this : base.GetPattern(patternInterface);

        /// <summary>The parts as they were given last.</summary>
        private List<AutomationPeer> _given = [];

        protected override List<AutomationPeer> GetChildrenCore()
        {
            if (grid._vm is { Shell.IsAway: true })
            {
                // The workbook must not be looked at while another thread is changing it.
                return _given;
            }
            var all = new List<AutomationPeer>();
            if (HasCells)
            {
                if (_sheet != grid.Sheet)
                {
                    _parts.Clear();
                    _asked.Clear();
                    _sheet = grid.Sheet;
                }
                var seen = new HashSet<PartKey>();
                void Add(PartKey key)
                {
                    if (seen.Add(key))
                    {
                        all.Add(Part(key));
                    }
                }
                Add(new PartKey(PartKind.Corner, 0, 0));
                foreach (var c in grid._cols)
                {
                    Add(new PartKey(PartKind.ColumnHead, 0, c.Index));
                }
                foreach (var r in grid._rows)
                {
                    Add(new PartKey(PartKind.RowHead, r.Index, 0));
                    foreach (var c in grid._cols)
                    {
                        Add(grid.CellKey(r.Index, c.Index));
                    }
                }
                foreach (var p in grid.Pictures)
                {
                    Add(new PartKey(PartKind.Picture, p.Drawing.Index, 0));
                    foreach (var box in grid.SlicerOf(p)?.Picture.Boxes ?? [])
                    {
                        Add(SliceKey(p, box));
                    }
                    foreach (var box in grid.LeversOf(p))
                    {
                        Add(new PartKey(PartKind.Lever, p.Drawing.Index, box.Index));
                    }
                }
                Add(ActiveKey);
                foreach (var key in _asked)
                {
                    Add(key);
                }
                foreach (var key in _parts.Keys.Where(k => !seen.Contains(k)).ToList())
                {
                    _parts.Remove(key);
                }
            }
            // The box for typing, the offered functions: real elements on top.
            all.AddRange(base.GetChildrenCore() ?? []);
            return _given = all;
        }

        private PartPeer Part(PartKey key)
        {
            if (!_parts.TryGetValue(key, out var part))
            {
                _parts[key] = part = new PartPeer(this, key);
            }
            return part;
        }

        /// <summary>A part as others can hold it: it has to be among the children first.</summary>
        private PartPeer Known(PartKey key)
        {
            if (_sheet != grid.Sheet || !_parts.TryGetValue(key, out var part))
            {
                if (grid.RectOf(key) is null && !_asked.Contains(key))
                {
                    _asked.Enqueue(key);
                    if (_asked.Count > MostKept)
                    {
                        _asked.Dequeue();
                    }
                }
                ResetChildrenCache();
                part = Part(key);
            }
            return part;
        }

        internal IRawElementProviderSimple Give(PartKey key) => ProviderFromPeer(Known(key));

        internal IRawElementProviderSimple[] Give(IEnumerable<PartKey> keys)
        {
            var wanted = keys.ToList();
            return [.. wanted.Select(Give)];
        }

        protected override AutomationPeer? GetPeerFromPointCore(Point point)
        {
            if (grid._editor.Session is not null && base.GetPeerFromPointCore(point) is { } real and not (PartPeer or GridPeer))
            {
                return real;
            }
            return HasCells && PresentationSource.FromVisual(grid) is not null && grid.PartAt(grid.PointFromScreen(point)) is { } key ? Known(key) : base.GetPeerFromPointCore(point);
        }

        // ---- The user moves about ----

        /// <summary>Tells where the user has come to: another cell has the keyboard, or more of them are selected.</summary>
        public void Follow()
        {
            if (!HasCells)
            {
                EventsSource = null;
                return;
            }
            var (at, area, value) = (ActiveKey, grid._vm!.IsAreaSelected ? grid._vm.PlaceName : "", grid._vm.ShownIn(ActiveKey.Row, ActiveKey.Col));
            var part = Known(at);
            // What Windows asks this element about the keyboard, the cell answers.
            EventsSource = part;
            if (at != _saidAt)
            {
                if (grid.IsKeyboardFocused)
                {
                    part.RaiseAutomationEvent(AutomationEvents.AutomationFocusChanged);
                    grid.LastTold = part.GetName();
                }
            }
            else
            {
                if (value != _saidValue && _saidValue is not null)
                {
                    part.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, _saidValue, value);
                    grid.LastTold = value;
                }
                if (area != _saidArea)
                {
                    Say(this, area.Length > 0 ? Loc.F("Cell_Selected", area) : grid._vm.SpokenPlace);
                }
            }
            (_saidAt, _saidArea, _saidValue) = (at, area, value);
        }

        // ---- What is asked about the table ----

        int IGridProvider.RowCount => A1.MaxRows;

        int IGridProvider.ColumnCount => A1.MaxCols;

        IRawElementProviderSimple IGridProvider.GetItem(int row, int column) =>
            row is < 0 or >= A1.MaxRows || column is < 0 or >= A1.MaxCols ? throw new ArgumentOutOfRangeException(row is < 0 or >= A1.MaxRows ? nameof(row) : nameof(column)) : Give(grid.CellKey(row, column));

        RowOrColumnMajor ITableProvider.RowOrColumnMajor => RowOrColumnMajor.RowMajor;

        IRawElementProviderSimple[] ITableProvider.GetColumnHeaders() => Give(grid._cols.Select(c => new PartKey(PartKind.ColumnHead, 0, c.Index)));

        IRawElementProviderSimple[] ITableProvider.GetRowHeaders() => Give(grid._rows.Select(r => new PartKey(PartKind.RowHead, r.Index, 0)));

        bool ISelectionProvider.CanSelectMultiple => true;

        bool ISelectionProvider.IsSelectionRequired => true;

        IRawElementProviderSimple[] ISelectionProvider.GetSelection()
        {
            // The active one first, then those that can be seen.
            var keys = new List<PartKey> { ActiveKey };
            foreach (var r in grid._rows)
            {
                foreach (var c in grid._cols)
                {
                    if (keys.Count < MostSelected && grid.CellKey(r.Index, c.Index) is var key && !keys.Contains(key) && grid.Place.Areas.Any(a => a.Contains(key.Row, key.Col)))
                    {
                        keys.Add(key);
                    }
                }
            }
            return Give(keys);
        }
    }

    /// <summary>One cell, head, picture or button of the sheet.</summary>
    private sealed class PartPeer(GridPeer owner, PartKey key)
        : AutomationPeer, IValueProvider, IGridItemProvider, ITableItemProvider, ISelectionItemProvider, IScrollItemProvider, IInvokeProvider, IExpandCollapseProvider, IToggleProvider
    {
        private readonly Sheet _sheet = owner.Grid.Sheet;

        private SheetGrid Grid => owner.Grid;

        private WorkbookViewModel Vm => owner.Grid._vm!;

        private bool IsCell => key.Kind == PartKind.Cell;

        /// <summary>The sheet it belongs to is still the one that is shown; what is asked after that has no answer.</summary>
        /// <summary>It is still a part of what is shown, and may be asked: not while another thread is changing the workbook.</summary>
        private bool IsThere => Grid._vm is { Shell.IsAway: false } && Grid.Sheet == _sheet;

        private PictureInfo? Picture => IsThere && key.Kind == PartKind.Picture ? Grid.PictureOf(key) : null;

        private bool IsActive => IsThere && IsCell && Grid.CellKey(Grid.Place.Active.Row, Grid.Place.Active.Col) == key && Vm.ChosenPicture is null;

        private void MustBeThere()
        {
            if (!IsThere || !Grid.IsVisible)
            {
                throw new ElementNotAvailableException();
            }
            if (Vm.Shell.HasDialog || Vm.Shell.IsBusy)
            {
                throw new ElementNotEnabledException();
            }
        }

        // ---- Name, role ----

        protected override AutomationControlType GetAutomationControlTypeCore() => key.Kind switch
        {
            PartKind.Cell => AutomationControlType.DataItem,
            PartKind.Picture => Picture is { IsButton: true } ? AutomationControlType.Button : AutomationControlType.Image,
            PartKind.Corner or PartKind.Slice or PartKind.Lever => AutomationControlType.Button,
            _ => AutomationControlType.HeaderItem,
        };

        protected override string GetLocalizedControlTypeCore() => key.Kind switch
        {
            PartKind.Cell => Loc.Get("Speech_Cell"),
            PartKind.Picture when Picture is { } p => p.KindText,
            _ => base.GetLocalizedControlTypeCore(),
        };

        protected override string GetClassNameCore() => "Sheet" + key.Kind;

        protected override string GetAutomationIdCore() => key.Kind switch
        {
            PartKind.Cell => A1.Cell(key.Row, key.Col),
            PartKind.ColumnHead => A1.Col(key.Col),
            PartKind.RowHead => (key.Row + 1).ToString(CultureInfo.InvariantCulture),
            PartKind.Slice => $"Slice{key.Row}.{key.Col}",
            PartKind.Lever => $"Lever{key.Row}.{key.Col}",
            _ => key.Kind + key.Row.ToString(CultureInfo.InvariantCulture),
        };

        /// <summary>The content is in the name as well: not every reader says the value of a cell by itself.</summary>
        protected override string GetNameCore()
        {
            if (!IsThere)
            {
                return "";
            }
            return key.Kind switch
            {
                PartKind.Cell => IsActive ? Vm.SpokenPlace : Vm.SpokenCell(key.Row, key.Col),
                PartKind.ColumnHead => ColumnName(),
                PartKind.RowHead => Loc.F("Speech_Row", key.Row + 1),
                PartKind.Picture => Picture is { Slicer: { } slicer } ? Grid.SpokenSlicer(slicer) : Picture is { } p ? p.Label : "",
                PartKind.Slice => SliceName(),
                PartKind.Lever => Grid.LeverOf(key) is var (info, box) ? box.Index < 0 ? box.Text : LeverBar.Say(info.Chart!.Levers[box.Index]) : "",
                _ => Loc.Get("Speech_All"),
            };
        }

        /// <summary>An item of a slicer with whether it is chosen, or what a button of it does.</summary>
        private string SliceName()
        {
            if (Grid.SliceOf(key) is not var (picture, box))
            {
                return "";
            }
            var info = picture.Slicer!.Info;
            if (box.Part != SlicePart.Item)
            {
                return box.Part == SlicePart.Level ? Loc.F("Slicer_LevelNow", Loc.Get("Slicer_" + info.Slicer.Level)) : box.Part == SlicePart.Several && info.Several ? Loc.Get("Slicer_SeveralOn") : Loc.Get(box.Part == SlicePart.On ? "Slicer_Forward" : "Slicer_" + box.Part);
            }
            var (name, on, data) = info.IsTimeline ? (info.Time[box.Index].Above + " " + info.Time[box.Index].Name, info.Time[box.Index].IsOn, true) : (SlicerInfo.NameOf(info.Items[box.Index]), info.Items[box.Index].IsOn, info.Items[box.Index].HasData);
            return name.Trim() + ", " + Loc.Get(on ? "Slicer_On" : "Slicer_Off") + (data ? "" : ", " + Loc.Get("Slicer_NoData"));
        }

        /// <summary>The column with the name it has in the list the user is in.</summary>
        private string ColumnName()
        {
            var text = Loc.F("Speech_Column", A1.Col(key.Col));
            var active = Grid.Place.Active;
            foreach (var f in _sheet.Filters)
            {
                if (f.Area.Contains(active.Row, key.Col) && f.Area.Contains(active.Row, active.Col) && Vm.ShownIn(f.Area.Row1, key.Col) is { Length: > 0 } name)
                {
                    return $"{name}, {text}";
                }
            }
            return Vm.Book.TableAt(_sheet, active.Row, active.Col) is { HeaderRows: > 0 } t && key.Col >= t.Area.Col1 && key.Col <= t.Area.Col2 && Vm.ShownIn(t.Area.Row1, key.Col) is { Length: > 0 } head ? $"{head}, {text}" : text;
        }

        protected override string GetHelpTextCore() => "";

        protected override string GetItemStatusCore() => "";

        protected override string GetItemTypeCore() => "";

        protected override string GetAcceleratorKeyCore() => "";

        protected override string GetAccessKeyCore() => "";

        protected override AutomationPeer? GetLabeledByCore() => null;

        protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.None;

        protected override List<AutomationPeer>? GetChildrenCore() => null;

        // ---- Place, state ----

        protected override Rect GetBoundingRectangleCore() =>
            IsThere && Grid.IsVisible && PresentationSource.FromVisual(Grid) is not null && Grid.RectOf(key) is { IsEmpty: false } r ? new Rect(Grid.PointToScreen(r.TopLeft), Grid.PointToScreen(r.BottomRight)) : Rect.Empty;

        protected override Point GetClickablePointCore() => GetBoundingRectangleCore() is { IsEmpty: false } r ? new Point(r.Left + (r.Width / 2), r.Top + (r.Height / 2)) : new Point(double.NaN, double.NaN);

        protected override bool IsOffscreenCore() => !IsThere || !Grid.IsVisible || Grid.RectOf(key) is not { IsEmpty: false };

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => key.Kind is PartKind.Cell or PartKind.Picture or PartKind.Slice or PartKind.Lever;

        protected override bool IsEnabledCore() => Grid.IsEnabled;

        protected override bool IsKeyboardFocusableCore() => IsCell || key.Kind == PartKind.Picture;

        protected override bool HasKeyboardFocusCore() => Grid.IsKeyboardFocused && (IsActive || Picture is { } p && Vm.ChosenPicture?.Drawing.Index == p.Drawing.Index);

        protected override bool IsPasswordCore() => false;

        protected override bool IsRequiredForFormCore() => false;

        protected override void SetFocusCore()
        {
            Choose(add: false);
            Grid.Focus();
        }

        // ---- What can be done with it ----

        public override object? GetPattern(PatternInterface patternInterface) => patternInterface switch
        {
            PatternInterface.Value or PatternInterface.GridItem or PatternInterface.TableItem => IsCell ? this : null,
            PatternInterface.SelectionItem => IsCell || key.Kind == PartKind.Picture ? this : null,
            PatternInterface.ScrollItem => IsCell || key.Kind == PartKind.Picture ? this : null,
            PatternInterface.Invoke => IsCell ? null : this,
            PatternInterface.Toggle => IsCell && IsThere && _sheet.BoxAt(key.Row, key.Col) is not null ? this : null,
            PatternInterface.ExpandCollapse => IsCell && IsThere && (Matrix.Sheets.Editing.Editor.FilterAt(_sheet, key.Row, key.Col) is not null || _sheet.Checks.At(key.Row, key.Col) is { HasArrow: true } || Vm.PivotFoldAt(key.Row, key.Col) is not null) ? this : null,
            _ => null,
        };

        /// <summary>Something lies over the sheet, a question or a window of a macro, or work is going on: as with the mouse, nothing can be done with it then.</summary>
        private bool IsShut => Vm.Shell.HasDialog || Vm.Shell.IsBusy || Vm.Shell.IsCovered;

        /// <summary>What is being typed is finished first; when that cannot be, nothing happens.</summary>
        private bool Choose(bool add)
        {
            MustBeThere();
            if (IsShut || !Vm.FinishTyping())
            {
                return false;
            }
            if (Picture is { } p)
            {
                Vm.ChoosePicture(p);
                Vm.RevealPicture();
                return true;
            }
            if (IsCell)
            {
                Vm.ChoosePicture(null);
                Grid.Place.Go(key.Row, key.Col, add);
                Grid.BringIntoView(key.Row, key.Col);
                Grid.Announce();
            }
            return true;
        }

        ToggleState IToggleProvider.ToggleState => IsThere && _sheet.BoxAt(key.Row, key.Col) == true ? ToggleState.On : ToggleState.Off;

        /// <summary>Ticks the check box of the cell, or takes the tick away.</summary>
        void IToggleProvider.Toggle()
        {
            if (!Choose(add: false) || _sheet.BoxAt(key.Row, key.Col) is not { } on)
            {
                throw new InvalidOperationException();
            }
            Vm.Tick([Area.Of(key.Row, key.Col)], !on);
        }

        string IValueProvider.Value => IsThere ? Vm.ShownIn(key.Row, key.Col) : "";

        bool IValueProvider.IsReadOnly => !IsThere || Vm.Editor.Refusal(_sheet, Area.Of(key.Row, key.Col)) is { Key: not "refused.array" };

        /// <summary>As if it were typed there: with its checks, and as one step that can be undone.</summary>
        void IValueProvider.SetValue(string value)
        {
            if (!Choose(add: false))
            {
                throw new InvalidOperationException();
            }
            if (!Grid._editor.Begin(value ?? "", enterMode: true))
            {
                throw new ElementNotEnabledException();
            }
            if (!Grid._editor.Finish())
            {
                if (Vm.Shell.HasDialog)
                {
                    // The user is being asked about it; the answer goes on with what was typed.
                    return;
                }
                // Nobody is there to correct it.
                var problem = Vm.Problem;
                Grid._editor.Cancel();
                throw new ArgumentException(problem ?? "", nameof(value));
            }
        }

        private Area Merged => _sheet.MergeAt(key.Row, key.Col) ?? Area.Of(key.Row, key.Col);

        int IGridItemProvider.Row => key.Row;

        int IGridItemProvider.Column => key.Col;

        int IGridItemProvider.RowSpan => Merged.Rows;

        int IGridItemProvider.ColumnSpan => Merged.Cols;

        IRawElementProviderSimple IGridItemProvider.ContainingGrid => ProviderFromPeer(owner);

        IRawElementProviderSimple[] ITableItemProvider.GetColumnHeaderItems() => IsThere ? owner.Give([new PartKey(PartKind.ColumnHead, 0, key.Col)]) : [];

        IRawElementProviderSimple[] ITableItemProvider.GetRowHeaderItems() => IsThere ? owner.Give([new PartKey(PartKind.RowHead, key.Row, 0)]) : [];

        bool ISelectionItemProvider.IsSelected => IsThere && (IsCell ? Grid.Place.Areas.Any(a => a.Contains(key.Row, key.Col)) : Picture is { } p && Vm.ChosenPicture?.Drawing.Index == p.Drawing.Index);

        IRawElementProviderSimple ISelectionItemProvider.SelectionContainer => ProviderFromPeer(owner);

        void ISelectionItemProvider.Select() => Choose(add: false);

        void ISelectionItemProvider.AddToSelection() => Choose(add: IsCell);

        void ISelectionItemProvider.RemoveFromSelection() => throw new InvalidOperationException();

        void IScrollItemProvider.ScrollIntoView()
        {
            MustBeThere();
            if (Picture is { } p)
            {
                Vm.ChoosePicture(p);
                Vm.RevealPicture();
            }
            else
            {
                Grid.BringIntoView(key.Row, key.Col);
            }
        }

        /// <summary>A press: on a head it selects the line, on a button of the sheet it presses it, a picture is chosen.</summary>
        void IInvokeProvider.Invoke()
        {
            MustBeThere();
            // Pressing a button may take long, or ask something: whoever has pressed it is not to wait for that.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (!IsThere || IsShut || !Vm.FinishTyping())
                {
                    return;
                }
                switch (key.Kind)
                {
                    case PartKind.Corner:
                        Grid.Place.Select(Area.Whole, Grid.Place.Active);
                        break;
                    case PartKind.ColumnHead:
                        Grid.Place.Select(new Area(0, key.Col, A1.MaxRows - 1, key.Col));
                        break;
                    case PartKind.RowHead:
                        Grid.Place.Select(new Area(key.Row, 0, key.Row, A1.MaxCols - 1));
                        break;
                    case PartKind.Slice when Grid.SliceOf(key) is var (info, box):
                        Grid.PressSlice(info, box);
                        return;
                    case PartKind.Lever when Grid.LeverOf(key) is var (chart, lever):
                        Vm.OpenLever(chart, lever.Index);
                        return;
                    case PartKind.Picture when Picture is { } p:
                        Vm.ChoosePicture(p);
                        if (p.IsButton)
                        {
                            Vm.PressButtonCommand.Execute(null);
                        }
                        return;
                }
                Grid.Announce();
            });
        }

        ExpandCollapseState IExpandCollapseProvider.ExpandCollapseState => IsThere && Vm.PivotFoldAt(key.Row, key.Col) is { } group ? group.Folded ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded : IsActive && Grid._editor.IsOpened ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

        /// <summary>Folds a group of a pivot table; false when the cell is none.</summary>
        private bool FoldGroup(bool fold)
        {
            if (Vm.PivotFoldAt(key.Row, key.Col) is not { } group)
            {
                return false;
            }
            if (group.Folded != fold && Choose(add: false))
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Vm.FoldPivot(key.Row, key.Col));
            }
            return true;
        }

        void IExpandCollapseProvider.Expand()
        {
            MustBeThere();
            if (FoldGroup(false))
            {
                return;
            }
            if (Choose(add: false))
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Grid.Press(Key.Down, ModifierKeys.Alt));
            }
        }

        void IExpandCollapseProvider.Collapse()
        {
            MustBeThere();
            if (FoldGroup(true))
            {
                return;
            }
            if (IsActive && Grid._editor.IsOpened)
            {
                Grid._editor.Cancel();
            }
        }
    }
}
