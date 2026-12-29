// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.Vba.Run;

/// <summary>Something that lies on a sheet: as a shape, as the frame of a chart, or as the chart in it. It stays the same one when others come and go.</summary>
/// <param name="of">Which of these it is taken for.</param>
/// <param name="runner">Who asks.</param>
/// <param name="sheet">Where it lies.</param>
/// <param name="number">The number the file has for it.</param>
/// <param name="life">How often one of this number has been deleted before; the file gives numbers out again.</param>
internal sealed class VbaDrawn(VbaClass of, VbaRunner runner, Sheet sheet, int number, int life) : VbaObject
{
    public VbaDrawn(VbaClass of, VbaRunner runner, Sheet sheet, int number)
        : this(of, runner, sheet, number, runner.LivesOf(sheet, number))
    {
    }

    public override VbaClass Class => of;

    public override Workbook On => sheet.Book;

    public Sheet Sheet => runner.Alive(sheet);

    /// <summary>The number the file has for it; none when it was deleted, though another one may have got its number since.</summary>
    public int Number => life == runner.LivesOf(sheet, number) ? number : -1;

    /// <summary>It is deleted: whoever still holds it holds nothing.</summary>
    public void End() => runner.EndOf(sheet, number);

    /// <summary>As it is now, to be changed. It is an error to use one that was deleted; one in a group can only be looked at here.</summary>
    public Drawing Now => runner.DrawingsOn(Sheet).Find(d => d.Id == Number) ?? throw (runner.InGroups(Sheet).ContainsKey(Number) ? VbaRunner.Unsupported("GroupItems(…)") : new VbaError(424));

    public VbaDrawn As(VbaClass other) => new(other, runner, sheet, number, life);

    public Chart Chart => runner.ChartOf(this);
}

/// <summary>Several drawings at once: "Selection.ShapeRange", or what is in a group.</summary>
internal sealed class VbaDrawnList(IReadOnlyList<VbaDrawn> all, VbaClass? of = null) : VbaObject
{
    public override VbaClass Class => of ?? VbaClasses.ShapeRange;

    public override Workbook? On => all.Count > 0 ? all[0].On : null;

    public IReadOnlyList<VbaDrawn> All => all;

    public override IEnumerator<object?> Each(VbaRunner runner) => all.Cast<object?>().ToList().GetEnumerator();
}

/// <summary>
/// What lies on a sheet, for macros. Places are in points, as they are there; what is not known of the screen is worked out from the widths and heights in the file. A shape can be made, moved,
/// written on and coloured; there is no member that would fetch a picture, follow a link or name another macro.
/// </summary>
public sealed partial class VbaRunner
{
    private const double Point = 12_700;

    /// <summary>So many drawings one sheet can have here.</summary>
    private const int MostDrawings = 2_000;

    private (Sheet Sheet, object? Package, object? Link, List<Drawing> All, IReadOnlyDictionary<int, ShapePart>? Parts, Dictionary<int, VbaGrouped>? Grouped) _drawn;

    private readonly Dictionary<(Sheet Sheet, int Number), int> _lives = [];

    internal int LivesOf(Sheet sheet, int number) => _lives.GetValueOrDefault((sheet, number));

    internal void EndOf(Sheet sheet, int number) => _lives[(sheet, number)] = LivesOf(sheet, number) + 1;

    /// <summary>What is selected instead of cells, by the sheet it is on: a shape, a chart, a part of one.</summary>
    private readonly Dictionary<Sheet, VbaObject> _picked = [];

    // ---- Which ones ----

    internal List<Drawing> DrawingsOn(Sheet sheet)
    {
        var (package, link) = ((object?)sheet.Book.Package, (object?)sheet.Element("drawing"));
        if (_drawn.All is null || _drawn.Sheet != sheet || !ReferenceEquals(_drawn.Package, package) || !ReferenceEquals(_drawn.Link, link))
        {
            var all = Drawing.All(sheet);
            WorkGuard.Tick(100 + all.Count * 20);
            _drawn = (sheet, package, link, all, null, null);
        }
        return _drawn.All!;
    }

    /// <summary>Whether everything Excel would count is known here: notes and the controls of the "Developer" tab are drawings there, too.</summary>
    internal List<Drawing> CountedOn(Sheet sheet)
    {
        var all = DrawingsOn(sheet);
        if (sheet.Notes.All.Any() || sheet.Xml.Descendants().Any(e => e.Name.LocalName == "control") || all.Exists(d => d.Id == 0) || all.DistinctBy(d => d.Id).Count() < all.Count)
        {
            throw Unsupported("Shapes (Comment, Control)");
        }
        return all;
    }

    /// <summary>The one a macro means: by its place, counted from the lowest, or by its name.</summary>
    internal VbaDrawn DrawnAt(Sheet sheet, object? index, VbaClass of, bool chartsOnly)
    {
        var plain = Plain(index);
        if (plain is VbaArray)
        {
            throw Unsupported("Shapes(Array(…))");
        }
        Drawing? found;
        if (plain is string name)
        {
            // Names need not be the only ones of their kind: Excel takes the first.
            found = DrawingsOn(sheet).Find(d => (!chartsOnly || d.Kind == DrawingKind.Chart) && d.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && d.Id > 0);
            if (found is null && !chartsOnly && InGroups(sheet).FirstOrDefault(g => g.Value.Shape is { } s && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { Key: > 0 and var inside })
            {
                // One in a group is found by its name as well.
                return new VbaDrawn(of, this, sheet, inside);
            }
        }
        else
        {
            var all = CountedOn(sheet).Where(d => !chartsOnly || d.Kind == DrawingKind.Chart).ToList();
            found = Int(plain) is >= 1 and var n && n <= all.Count ? all[n - 1] : null;
        }
        return found is null ? throw new VbaError(chartsOnly && plain is not string ? 1004 : NoDrawing) : new VbaDrawn(of, this, sheet, found.Id);
    }

    /// <summary>What Excel says when there is no shape of this name or number.</summary>
    internal const int NoDrawing = -2147024809;

    // ---- What they look like ----

    internal ShapePart? PartOf(VbaDrawn d)
    {
        if (InsideOf(d) is { } inside)
        {
            return inside.Shape is null ? null : LookOf(d.Sheet, inside);
        }
        var now = d.Now;
        _drawn.Parts ??= ShapePicture.Of(d.Sheet, _drawn.All!);
        return _drawn.Parts.GetValueOrDefault(now.Index);
    }

    /// <summary>A shape by itself. Of a group or a picture nobody can say in one word what it is like.</summary>
    internal ShapePart Shaped(VbaDrawn d, string what) => PartOf(d) is { Children: null } part && KindOf(d) == DrawingKind.Shape ? part : throw Unsupported("Shape." + what);

    internal void Dress(VbaDrawn d, ShapeDress look)
    {
        if (!look.IsSound)
        {
            throw new VbaError(1004);
        }
        if (d.Now.Kind != DrawingKind.Shape)
        {
            throw Unsupported("Shape.Fill");
        }
        Editor.DressShape(d.Sheet, d.Now, look);
        Touch(d.Sheet, Area.Of(0, 0));
    }

    private readonly Dictionary<(Sheet Sheet, int Number, bool Line), int> _lastColors = [];

    /// <summary>A surface or a line that is shown again has the colour it had before.</summary>
    internal void ShowColor(VbaDrawn d, bool line, bool shown)
    {
        var part = Shaped(d, line ? "Line" : "Fill");
        var now = line ? part.Line?.Ink.Color : part.Fill is PlainFill p ? p.Ink.Color : null;
        var isThere = line ? part.Line is not null : part.Fill is not null;
        if (isThere == shown)
        {
            return;
        }
        var key = (d.Sheet, d.Number, line);
        if (!shown)
        {
            if (now is { } color)
            {
                _lastColors[key] = color.Value;
            }
            Dress(d, line ? new ShapeDress { Line = -1 } : new ShapeDress { Fill = -1 });
            return;
        }
        var again = _lastColors.TryGetValue(key, out var last) ? last : Themed(5).Value;
        Dress(d, line ? new ShapeDress { Line = again } : new ShapeDress { Fill = again });
    }

    // ---- Where they lie ----

    /// <summary>Where a cell begins, in points.</summary>
    internal (double X, double Y) CornerOf(Sheet sheet, int row, int col)
    {
        if (LayoutOf(sheet) is { } layout)
        {
            WorkGuard.Tick(16 + ((row + col) / 8));
            var (x, y) = layout.CornerOf(sheet, row, col);
            return (x / Point, y / Point);
        }
        double left = 0, top = 0;
        for (var c = 0; c < col; c++)
        {
            left += Wide(sheet, c);
        }
        WorkGuard.Tick(row / 4);
        for (var r = 0; r < row; r++)
        {
            top += High(sheet, r);
        }
        return (left * 0.75, top * 0.75);
    }

    private Macros.ILayout? LayoutOf(Sheet sheet) => sheet.Book == _home.Book ? _layout : Of(sheet.Book).Editor.Layout;

    private DrawingPlace PlaceOf(Sheet sheet, double left, double top, double width, double height)
    {
        if (!(double.IsFinite(left) && double.IsFinite(top) && width is >= 0 and <= 200_000 && height is >= 0 and <= 200_000) || left > 2_000_000 || top > 20_000_000)
        {
            throw new VbaError(1004);
        }
        (left, top) = (Math.Max(0, left), Math.Max(0, top));
        if (LayoutOf(sheet) is { } layout)
        {
            return layout.PlaceOf(sheet, (left * Point, top * Point), (width * Point, height * Point));
        }
        (int, double) Find(double at, int most, Func<Sheet, int, double> size)
        {
            for (var i = 0; i < most; i++)
            {
                WorkGuard.Tick();
                var s = size(sheet, i) * 0.75;
                if (at < s - 1e-9)
                {
                    return (i, Math.Max(0, at) * Point);
                }
                at -= s;
            }
            return (most - 1, 0);
        }
        var ((col, x), (row, y), (toCol, toX), (toRow, toY)) = (Find(left, A1.MaxCols, Wide), Find(top, A1.MaxRows, High), Find(left + width, A1.MaxCols, Wide), Find(top + height, A1.MaxRows, High));
        return new DrawingPlace(new CellPos(row, col), (x, y), new CellPos(toRow, toCol), (toX, toY), (left * Point, top * Point), (width * Point, height * Point));
    }

    /// <summary>The box of a drawing in points, as it is before it is turned.</summary>
    internal (double Left, double Top, double Width, double Height) BoxOf(VbaDrawn d)
    {
        if (InsideOf(d) is { } inside)
        {
            var box = PlacedOf(d.Sheet, inside).Box;
            return (box.X / Point, box.Y / Point, box.Width / Point, box.Height / Point);
        }
        var (left, top, wide, high) = SeenOf(d.Sheet, d.Now);
        return ShapePart.LiesAcross(TurnOf(d).Turn) ? (left + ((wide - high) / 2), top + ((high - wide) / 2), high, wide) : (left, top, wide, high);
    }

    /// <summary>What the anchor of a drawing says, in points.</summary>
    private (double Left, double Top, double Width, double Height) SeenOf(Sheet sheet, Drawing now)
    {
        var (x, y) = now.IsAbsolute ? (0, 0) : CornerOf(sheet, now.From.Row, now.From.Col);
        (x, y) = (x + (now.FromOffset.X / Point), y + (now.FromOffset.Y / Point));
        double width = now.Size.X / Point, height = now.Size.Y / Point;
        if (now.To is { } to)
        {
            var (right, bottom) = CornerOf(sheet, to.Row, to.Col);
            (width, height) = (Math.Max(0, right + (now.ToOffset.X / Point) - x), Math.Max(0, bottom + (now.ToOffset.Y / Point) - y));
        }
        return (x, y, width, height);
    }

    /// <summary>How it is turned, and in which mirror; in a group Excel tells the turn as it is seen, and the mirror as the shape itself has it (measured).</summary>
    internal (double Turn, bool FlipX, bool FlipY) TurnOf(VbaDrawn d) => InsideOf(d) is { } inside ? PlacedOf(d.Sheet, inside) is var p ? (((p.Turn % 360) + 360) % 360, p.Part.FlipX, p.Part.FlipY) : default : d.Now.Kind == DrawingKind.Shape && PartOf(d) is { } part ? (part.Turn, part.FlipX, part.FlipY) : default;

    /// <summary>Lays it somewhere else, or makes it another size.</summary>
    internal void PlaceDrawn(VbaDrawn d, double left, double top, double width, double height, double? turn = null, (bool X, bool Y)? flip = null)
    {
        var now = TurnOf(d);
        var (degrees, mirrored) = (((((turn ?? now.Turn) % 360) + 360) % 360), flip ?? (now.FlipX, now.FlipY));
        var before = BoxOf(d);
        var seen = ShapePart.LiesAcross(degrees) ? (Left: left + ((width - height) / 2), Top: top + ((height - width) / 2), Width: height, Height: width) : (Left: left, Top: top, Width: width, Height: height);
        var place = PlaceOf(d.Sheet, seen.Left, seen.Top, seen.Width, seen.Height);
        if (turn is not null || flip is not null)
        {
            Editor.TurnDrawing(d.Sheet, d.Now, degrees, mirrored.Item1, mirrored.Item2, place);
        }
        else
        {
            Editor.PlaceDrawing(d.Sheet, d.Now, place, Math.Abs(before.Width - width) > 1e-6 || Math.Abs(before.Height - height) > 1e-6);
        }
        Touch(d.Sheet, Area.Of(0, 0));
    }

    internal bool IsLocked(VbaDrawn d) => ContentOf(d) is { } content && Editing.Editor.LocksOf(content, false) is { } locks && (string?)locks.Attribute("noChangeAspect") is "1" or "true";

    internal string GoesWith(VbaDrawn d) => d.Now.IsAbsolute ? "absolute" : d.Now.To is null ? "oneCell" : d.Sheet.Book.Package is { } package && package.RelOfKind(d.Sheet.Part!, "drawing") is { } rel && package.Xml(rel.Target) is { } root
        && Drawing.Anchors(root).ElementAtOrDefault(d.Now.Index) is { } anchor ? (string?)anchor.Attribute("editAs") ?? "twoCell" : "twoCell";

    internal void SetTraits(VbaDrawn d, Editor.DrawingTraits traits)
    {
        Editor.SetTraits(d.Sheet, d.Now, traits);
        Touch(d.Sheet, Area.Of(0, 0));
    }

    // ---- New ones ----

    private void CheckRoom(Sheet sheet)
    {
        if (DrawingsOn(sheet).Count >= MostDrawings)
        {
            throw new EditRefusedException("refused.drawingsMany", MostDrawings);
        }
    }

    internal VbaDrawn AddShape(Sheet sheet, string kind, double left, double top, double width, double height, bool flipX = false, bool flipY = false)
    {
        CheckRoom(sheet);
        if (!ShapeKinds.CanMake(kind))
        {
            throw Unsupported("AddShape " + kind);
        }
        var index = Editor.AddShape(sheet, kind, PlaceOf(sheet, left, top, width, height), flipX: flipX, flipY: flipY);
        return Made(sheet, index, VbaClasses.Shape);
    }

    /// <summary>What was just laid on the sheet. In Excel it goes along with the cells, and is sized with them.</summary>
    private VbaDrawn Made(Sheet sheet, int index, VbaClass of)
    {
        var now = DrawingsOn(sheet).Find(d => d.Index == index) ?? throw new VbaError(1004);
        Editor.SetTraits(sheet, now, new Editor.DrawingTraits(GoesWith: "twoCell"));
        Touch(sheet, Area.Of(0, 0));
        return new VbaDrawn(of, this, sheet, now.Id);
    }

    // ---- Selecting ----

    /// <summary>What is selected on the sheet in front: cells, unless a drawing was selected after them.</summary>
    internal VbaObject Selected
    {
        get
        {
            var sheet = Active;
            if (!_picked.TryGetValue(sheet, out var picked))
            {
                return SelectionOn(sheet).Cells;
            }
            try
            {
                if (picked is VbaDrawnList several)
                {
                    foreach (var one in several.All.Where(d => InsideOf(d) is null))
                    {
                        _ = one.Now;
                    }
                    return picked;
                }
                if ((picked as VbaDrawn ?? (picked as VbaPart)?.Drawn) is not { } drawn || InsideOf(drawn) is null)
                {
                    _ = (picked as VbaDrawn ?? (picked as VbaPart)?.Drawn)?.Now;
                }
                return picked;
            }
            catch (VbaError)
            {
                // It was deleted: the cells are selected again.
                _picked.Remove(sheet);
                return SelectionOn(sheet).Cells;
            }
        }
    }

    internal void Pick(Sheet sheet, VbaObject thing)
    {
        if (thing is VbaDrawn drawn && InsideOf(drawn) is null)
        {
            // One that was deleted cannot be selected.
            _ = drawn.Now;
        }
        _picked[sheet] = sheet == _front.Active ? thing : throw new VbaError(1004);
    }

    /// <summary>One is selected as itself, several as a list of them.</summary>
    internal void Pick(IReadOnlyList<VbaDrawn> all)
    {
        if (all.Count > 0)
        {
            Pick(all[0].Sheet, all.Count == 1 ? all[0].As(VbaClasses.DrawingObject) : new VbaDrawnList(all, VbaClasses.DrawingObjects));
        }
    }

    /// <summary>The chart that is worked with, or a part of it; Nothing when none is.</summary>
    internal VbaObject ActiveChart => (Selected switch { VbaDrawn d => d, VbaPart { Owner: VbaDrawn d } => d, _ => null }) is { } drawn && KindOf(drawn) == DrawingKind.Chart ? drawn.As(VbaClasses.Chart) : VbaObject.Nothing;

    internal string TypeNameOf(VbaDrawn d) => d.Class != VbaClasses.DrawingObject ? d.Class.Name : KindOf(d) switch
    {
        DrawingKind.Picture => "Picture",
        DrawingKind.Shape when PartOf(d) is { Children: not null } => "GroupObject",
        DrawingKind.Shape when PartOf(d) is { Children: null } part => VbaClasses.KindOf(part, IsWords(d)) switch { 17 => "TextBox", 9 => "Line", _ when IsConnector(d) => "Line", _ => part.Preset switch { "rect" => "Rectangle", "ellipse" => "Oval", _ => throw Unsupported("TypeName(Selection)") } },
        _ => throw Unsupported("TypeName(Selection)"),
    };

    /// <summary>It was made as a box for words.</summary>
    internal bool IsWords(VbaDrawn d) => ContentOf(d) is { Name.LocalName: "sp" } content && content.Descendants().FirstOrDefault(e => e.Name.LocalName == "cNvSpPr")?.Attribute("txBox") is { } box && (string)box is "1" or "true";

    internal static string Whole(double v) => v.ToString(CultureInfo.InvariantCulture);
}
