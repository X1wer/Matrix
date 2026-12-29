// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.Editing;

/// <summary>Where one end of a line is to be.</summary>
/// <param name="Shape">The number of the shape it is tied to; 0 when it is loose.</param>
/// <param name="Site">Which place of the shape; -1 for the one that suits best.</param>
/// <param name="At">Where a loose end is, in EMU from the corner of the sheet.</param>
public readonly record struct LineEnd(int Shape, int Site, (double X, double Y) At)
{
    public static LineEnd On(int shape, int site = -1) => new(shape, site, default);

    public static LineEnd Loose(double x, double y) => new(0, 0, (x, y));

    public bool IsLoose => Shape <= 0;
}

/// <summary>Something on a sheet a line can be tied to.</summary>
/// <param name="Drawing">Which of the drawings it is, or is in.</param>
/// <param name="Shape">Where it lies, in EMU.</param>
public sealed record TieTarget(Drawing Drawing, PlacedShape Shape)
{
    /// <summary>The number the file has for it.</summary>
    public int Id => Shape.Part.Id;

    public IReadOnlyList<TieSpot> Sites { get; } = Shape.Sites;
}

/// <summary>
/// Lines that are tied to shapes. Whatever is done to a sheet, one place looks after them (<see cref="TieKeeper"/>): when a shape is somewhere else afterwards, has another size, is turned, or is gone,
/// its lines follow or let go. A line whose shapes stay where they are is not touched, however another program has drawn it.
/// </summary>
public sealed partial class Editor
{
    /// <summary>Closer than this is the same place: a hundredth of a dot of the screen.</summary>
    private const double Same = 100;

    private ILayout Room => Layout ?? PlainLayout.Only;

    // ---- What lies where ----

    /// <summary>What one sheet has to do with ties.</summary>
    private sealed class Lying
    {
        public List<Drawing> Drawings { get; init; } = [];

        public IReadOnlyList<ShapeBox> Boxes { get; init; } = [];

        /// <summary>Every shape there is, also those in groups, by its number.</summary>
        public Dictionary<int, TieTarget> Shapes { get; } = [];

        /// <summary>The lines with a tie, those in groups as well.</summary>
        public List<(Drawing Drawing, PlacedShape Line, bool IsInside)> Lines { get; } = [];

        public TieSpot? SpotOf(ShapeTie? tie) => tie is { } t && Shapes.TryGetValue(t.Shape, out var shape) && t.Site < shape.Sites.Count ? shape.Sites[t.Site] : null;
    }

    private static readonly ConditionalWeakTable<object, object> s_tied = [];

    /// <summary>Whether a line on the sheet is tied to something. Asked at every edit, so each description is looked through only once.</summary>
    private static bool HasTies(Sheet sheet)
    {
        if (sheet.Book.Package is not { } package || DrawingPart(sheet, package) is not { } part || package.Identity(part) is not { } identity)
        {
            return false;
        }
        return (bool)s_tied.GetValue(identity, _ => package.Bytes(part) is { } bytes && (bytes.AsSpan().IndexOf("stCxn"u8) >= 0 || bytes.AsSpan().IndexOf("endCxn"u8) >= 0));
    }

    private Lying Lie(Sheet sheet)
    {
        if (sheet.Book.Package is not { } package || DrawingPart(sheet, package) is not { } part || package.Xml(part) is not { } root)
        {
            return new Lying();
        }
        var drawings = Drawing.All(sheet);
        var lying = new Lying { Drawings = drawings, Boxes = Room.BoxesOf(sheet, drawings) };
        var anchors = Drawing.Anchors(root).ToList();
        for (var i = 0; i < drawings.Count; i++)
        {
            Formulas.WorkGuard.Tick(20);
            if (drawings[i].Index >= anchors.Count || Drawing.Content(anchors[drawings[i].Index]) is not { } content || ShapePicture.Bare(content) is not { } whole)
            {
                continue;
            }
            foreach (var p in whole.SeenIn(lying.Boxes[i]))
            {
                if (p.Part.IsLine)
                {
                    if (p.Part.Begin is not null || p.Part.End is not null)
                    {
                        lying.Lines.Add((drawings[i], p, whole.Children is not null));
                    }
                }
                else if (p.Part.Id > 0)
                {
                    // Two with the same number: the first is meant, as everywhere.
                    lying.Shapes.TryAdd(p.Part.Id, new TieTarget(drawings[i], p));
                }
            }
        }
        return lying;
    }

    /// <summary>What lines can be tied to on a sheet, the lowest first.</summary>
    public IReadOnlyList<TieTarget> TieTargets(Sheet sheet) => [.. Lie(sheet).Shapes.Values.Where(t => !t.Drawing.IsHidden && t.Sites.Count > 0)];

    /// <summary>What a line is tied to now: the shapes at its beginning and its end, with the number of the place. Null for a loose end, and for one whose shape is not there.</summary>
    public (TieTarget? Begin, int BeginSite, TieTarget? End, int EndSite) TiesOf(Sheet sheet, Drawing line)
    {
        if (!HasTies(sheet))
        {
            return (null, -1, null, -1);
        }
        var lying = Lie(sheet);
        if (lying.Lines.Find(l => !l.IsInside && l.Drawing.Index == line.Index) is not { Line: { } found })
        {
            return (null, -1, null, -1);
        }
        (TieTarget?, int) Of(ShapeTie? tie) => lying.SpotOf(tie) is not null ? (lying.Shapes[tie!.Value.Shape], tie.Value.Site) : (null, -1);
        var ((a, i), (b, j)) = (Of(found.Part.Begin), Of(found.Part.End));
        return (a, i, b, j);
    }

    /// <summary>What the ends of a line are tied to, or where they are.</summary>
    public (LineEnd Begin, LineEnd End) EndsOf(Sheet sheet, Drawing line)
    {
        var (a, i, b, j) = TiesOf(sheet, line);
        var (begin, end) = SpotsOf(sheet, line);
        return (a is null ? begin : LineEnd.On(a.Id, i), b is null ? end : LineEnd.On(b.Id, j));
    }

    /// <summary>Where the ends of a line are, whatever they are tied to.</summary>
    public (LineEnd Begin, LineEnd End) SpotsOf(Sheet sheet, Drawing line)
    {
        if (AnchorOf(sheet, line) is not { } anchor || Drawing.Content(anchor) is not { } content || ShapePicture.Bare(content) is not { IsLine: true } part)
        {
            throw new EditRefusedException("refused.shapeKind");
        }
        var ends = part.SeenIn(Room.BoxesOf(sheet, [line])[0]).First().Ends;
        return (LineEnd.Loose(ends.Begin.X, ends.Begin.Y), LineEnd.Loose(ends.End.X, ends.End.Y));
    }

    // ---- Looking after them ----

    private (OoxmlPackage? Package, long Position, Dictionary<Sheet, Lying> Sheets)? _lies;

    /// <summary>Sheets on which rows or columns have got another size in this edit.</summary>
    private readonly HashSet<Sheet> _resized = [];

    /// <summary>Sheets on which rows, columns or cells were put in or taken out in this edit.</summary>
    private readonly HashSet<Sheet> _shifted = [];

    private sealed class TieKeeper
    {
        private readonly Editor _editor;
        private readonly Dictionary<Sheet, (object Part, Lying Lying)> _before = [];

        public TieKeeper(Editor editor)
        {
            _editor = editor;
            editor._resized.Clear();
            editor._shifted.Clear();
            var book = editor.Book;
            var known = editor._lies is { } l && l.Package == book.Package && l.Position == book.History.Position ? l.Sheets : null;
            foreach (var sheet in book.Sheets.Where(HasTies))
            {
                _before[sheet] = (IdentityOf(sheet), known?.GetValueOrDefault(sheet) ?? editor.Lie(sheet));
            }
        }

        private static object IdentityOf(Sheet sheet) => sheet.Book.Package!.Identity(DrawingPart(sheet, sheet.Book.Package)!)!;

        /// <summary>What is known of the sheets now, for the next edit.</summary>
        public Dictionary<Sheet, Lying> Now { get; } = [];

        public void Keep()
        {
            foreach (var (sheet, (part, before)) in _before)
            {
                if (!_editor.Book.Sheets.Contains(sheet) || !HasTies(sheet))
                {
                    continue;
                }
                if (!_editor._resized.Contains(sheet) && ReferenceEquals(IdentityOf(sheet), part))
                {
                    Now[sheet] = before;
                    continue;
                }
                var now = _editor.Lie(sheet);
                Now[sheet] = _editor.Follow(sheet, before, now) ? _editor.Lie(sheet) : now;
            }
        }
    }

    private static bool IsAt(Spot a, Spot b) => Math.Abs(a.X - b.X) <= Same && Math.Abs(a.Y - b.Y) <= Same;

    /// <summary>Lets the lines follow their shapes; false when there was nothing to do.</summary>
    private bool Follow(Sheet sheet, Lying before, Lying now)
    {
        XElement? root = null;
        List<XElement>? anchors = null;
        var package = Book.Package!;
        var part = DrawingPart(sheet, package)!;
        XElement ContentOf(Drawing d)
        {
            anchors ??= Drawing.Anchors(root ??= package.Xml(part)!).ToList();
            return Drawing.Content(anchors[d.Index])!;
        }
        var changed = false;
        var known = new Dictionary<(string, TieSpot, TieSpot, ShapeBox?, ShapeBox?), LineLie>();
        var lies = new List<(XElement Anchor, XElement Content, LineLie Lie, ShapePart Line)>();
        var taken = new Dictionary<(int, string), int>();
        foreach (var (drawing, line, isInside) in now.Lines)
        {
            Formulas.WorkGuard.Tick(50);
            // Other programs may give a number, and a name, more than once: then the first one here was the first one there.
            var which = taken[(line.Part.Id, line.Part.Name)] = taken.GetValueOrDefault((line.Part.Id, line.Part.Name), -1) + 1;
            if (before.Lines.Where(l => l.Line.Part.Id == line.Part.Id && l.Line.Part.Name == line.Part.Name).ElementAtOrDefault(which) is not { Line: { } was })
            {
                // It has just been made, or come from elsewhere: it is as it was asked for.
                continue;
            }
            var (begin, end) = (line.Part.Begin, line.Part.End);
            var (gone, moved, turned) = (new List<string>(), false, new List<(string, int)>());
            foreach (var (tie, old, name) in new[] { (begin, was.Part.Begin, "stCxn"), (end, was.Part.End, "endCxn") })
            {
                if (tie is not { } t || tie != old)
                {
                    continue;
                }
                var spot = before.SpotOf(t);
                if (!now.Shapes.TryGetValue(t.Shape, out var shape))
                {
                    if (before.Shapes.ContainsKey(t.Shape))
                    {
                        // The shape was deleted: the line stays where it is, and its end is loose.
                        gone.Add(name);
                    }
                    continue;
                }
                if (spot is not { } place)
                {
                    continue;
                }
                var target = before.Shapes[t.Shape];
                if (shape.Shape.Part.Preset != target.Shape.Part.Preset || shape.Sites.Count != target.Sites.Count)
                {
                    // It is another shape now, whose places are elsewhere: the nearest one is meant.
                    if (Nearest(shape.Sites, place.At) is not (>= 0 and var other))
                    {
                        gone.Add(name);
                        continue;
                    }
                    if (other != t.Site)
                    {
                        turned.Add((name, other));
                    }
                    moved = true;
                    continue;
                }
                moved |= !IsAt(shape.Sites[t.Site].At, place.At);
            }
            var isElsewhere = !IsAt(line.Ends.Begin, was.Ends.Begin) || !IsAt(line.Ends.End, was.Ends.End);
            if (isInside)
            {
                // A line in a group goes with the group. Tied to something outside of it, it would have to pull the group apart: it lets go instead.
                foreach (var (tie, name) in new[] { (begin, "stCxn"), (end, "endCxn") })
                {
                    if ((moved || isElsewhere) && tie is { } t && !gone.Contains(name) && now.Shapes.TryGetValue(t.Shape, out var shape) && shape.Drawing.Index != drawing.Index)
                    {
                        gone.Add(name);
                        _toSay ??= ("note.lineInGroup", []);
                    }
                }
                moved = false;
            }
            if (gone.Count == 0 && turned.Count == 0 && !moved && !(isElsewhere && !isInside && (now.SpotOf(begin) ?? now.SpotOf(end)) is not null))
            {
                continue;
            }
            var content = isInside ? ContentOf(drawing).Descendants().FirstOrDefault(e => e.Name.LocalName == "cxnSp" && NumberOf(e) == line.Part.Id) : ContentOf(drawing);
            if (content is null)
            {
                continue;
            }
            foreach (var name in gone)
            {
                content.Descendants().Where(e => e.Name.LocalName == name).Remove();
                changed = true;
            }
            foreach (var (name, site) in turned)
            {
                content.Descendants().First(e => e.Name.LocalName == name).SetAttributeValue("idx", site);
                changed = true;
            }
            if (isInside)
            {
                continue;
            }
            ShapeTie? Now(ShapeTie? tie, string name) => gone.Contains(name) ? null : turned.Find(x => x.Item1 == name) is { Item1: not null } other ? tie!.Value with { Site = other.Item2 } : tie;
            var (from, to) = (Now(begin, "stCxn"), Now(end, "endCxn"));
            if (now.SpotOf(from) is null && now.SpotOf(to) is null)
            {
                continue;
            }
            var lie = LieOf(line.Part.Preset, now, from, to, line.Ends, known);
            // Bends that somebody has pulled about by hand stay so far along, as long as the line goes the same way.
            if (line.Part.Handles.Count > 0 && LieOf(was.Part.Preset, before, was.Part.Begin, was.Part.End, was.Ends, known) is var usual && lie.IsLike(usual) && was.Part.Preset == usual.Kind && !AreAlike(was.Part.Handles, usual.Handles))
            {
                lie = lie with { Handles = line.Part.Handles };
            }
            lies.Add((anchors![drawing.Index], content, lie, line.Part));
        }
        foreach (var ((anchor, content, lie, line), place) in lies.Zip(lies.Count > 0 ? Room.PlacesOf(sheet, [.. lies.Select(l => l.Lie.Seen)]) : []))
        {
            changed |= Lay(anchor, content, lie, line, place);
        }
        if (changed)
        {
            var copy = package.Clone();
            copy.Set(part, root!);
            Book.SetPackage(copy);
        }
        return changed;
    }

    private static bool AreAlike(IReadOnlyList<(string Name, double Value)> a, IReadOnlyList<(string Name, double Value)> b) => a.Count == b.Count && a.Zip(b).All(x => x.First.Name == x.Second.Name && Math.Abs(x.First.Value - x.Second.Value) < 300);

    private static int NumberOf(XElement shape) => int.TryParse((string?)shape.Descendants().FirstOrDefault(x => x.Name.LocalName == "cNvPr")?.Attribute("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var no) ? no : 0;

    private static int Nearest(IReadOnlyList<TieSpot> sites, Spot at)
    {
        var (best, least) = (-1, double.MaxValue);
        for (var i = 0; i < sites.Count; i++)
        {
            var far = Math.Pow(sites[i].At.X - at.X, 2) + Math.Pow(sites[i].At.Y - at.Y, 2);
            (best, least) = far < least ? (i, far) : (best, least);
        }
        return best;
    }

    /// <summary>How a line lies between what it is tied to; an end that is loose stays where it is.</summary>
    /// <param name="known">The ways found already: many lines may go the same one.</param>
    private static LineLie LieOf(string kind, Lying lying, ShapeTie? begin, ShapeTie? end, (Spot Begin, Spot End) loose, Dictionary<(string, TieSpot, TieSpot, ShapeBox?, ShapeBox?), LineLie>? known = null)
    {
        ShapeBox? Box(ShapeTie? tie) => lying.SpotOf(tie) is null ? null : lying.Shapes[tie!.Value.Shape].Shape.Seen;
        var way = (Kind: kind, Begin: lying.SpotOf(begin) ?? new TieSpot(loose.Begin, -1), End: lying.SpotOf(end) ?? new TieSpot(loose.End, -1), First: Box(begin), Last: Box(end));
        if (known?.TryGetValue(way, out var lie) == true)
        {
            return lie;
        }
        Formulas.WorkGuard.Tick(100);
        lie = LineRoute.Between(way.Kind, way.Begin, way.End, way.First, way.Last);
        known?.Add(way, lie);
        return lie;
    }

    /// <summary>Writes down how a line lies; false when it lies so already.</summary>
    private bool Lay(Sheet sheet, XElement anchor, XElement content, LineLie lie, ShapePart now) => Lay(anchor, content, lie, now, Room.PlaceOf(sheet, (lie.Seen.X, lie.Seen.Y), (lie.Seen.Width, lie.Seen.Height)));

    private static bool Lay(XElement anchor, XElement content, LineLie lie, ShapePart now, DrawingPlace place)
    {
        var before = new XElement(anchor);
        if (FrameOf(content) is not { } frame)
        {
            return false;
        }
        frame.SetAttributeValue("rot", lie.Turn == 0 ? null : (int)Math.Round(lie.Turn * 60_000));
        frame.SetAttributeValue("flipH", lie.FlipX ? 1 : null);
        frame.SetAttributeValue("flipV", lie.FlipY ? 1 : null);
        SetAnchor(anchor, place, true);
        SetFrame(content, place, true);
        if (now.Preset.Length > 0 && (lie.Kind != now.Preset || !lie.Handles.SequenceEqual(now.Handles)))
        {
            ShapeEdit.SetKind(content, lie.Kind, lie.Handles);
        }
        return !XNode.DeepEquals(before, anchor);
    }

    // ---- Tying ----

    /// <summary>Lays a new line between two shapes, or from a shape to a place, over everything else.</summary>
    /// <returns>Which one it is among the drawings of the sheet.</returns>
    public int ConnectShapes(Sheet sheet, string kind, LineEnd begin, LineEnd end, ShapeDress? look = null)
    {
        CheckObjects(sheet);
        look ??= new ShapeDress();
        if (!ShapeKinds.IsLine(kind) || !ShapeKinds.CanMake(kind) || !look.IsSound || begin.IsLoose && end.IsLoose)
        {
            throw new EditRefusedException("refused.shapeKind");
        }
        var lying = Lie(sheet);
        var (from, to) = Settle(kind, lying, begin, end);
        var lie = LieOf(kind, lying, from, to, (new Spot(begin.At.X, begin.At.Y), new Spot(end.At.X, end.At.Y)));
        var place = Room.PlaceOf(sheet, (lie.Seen.X, lie.Seen.Y), (lie.Seen.Width, lie.Seen.Height));
        using var note = Note(sheet, [], () => Named(sheet, lying, from, begin) is { } a && Named(sheet, lying, to, end) is { } b ? new ConnectStep(kind, look, a, b, "") : new SkippedStep("record.sameName"));
        var index = AddDrawing("undo.connect", sheet, place, (_, _, number) =>
        {
            var names = Drawing.All(sheet).Select(d => d.Name).ToHashSet();
            var line = ShapeEdit.Make(Xdr, kind, number, FreeShapeName(names, 1, number), new ShapePose(lie.Turn, lie.FlipX, lie.FlipY, place.Corner, place.Size), "", TextLanguage);
            ShapeEdit.SetKind(line, lie.Kind, lie.Handles);
            ShapeEdit.SetTies(line, from, to);
            ShapeEdit.Dress(line, look);
            return line;
        });
        note?.Add<ConnectStep>(s => s with { Made = Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name ?? "" });
        return index;
    }

    /// <summary>Ties the ends of a line to shapes, or lays them somewhere else.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="line">The line.</param>
    /// <param name="begin">Where it begins.</param>
    /// <param name="end">Where it ends.</param>
    /// <param name="mayMeet">Both ends may be tied to the same shape, as they are for a moment when a macro ties one after the other.</param>
    public void TieLine(Sheet sheet, Drawing line, LineEnd begin, LineEnd end, bool mayMeet = false)
    {
        CheckObjects(sheet);
        var lying = Lie(sheet);
        using var note = Note(sheet, line, name => Settle("line", lying, begin, end, mayMeet) is var (a, b) && Named(sheet, lying, a, begin) is { } from && Named(sheet, lying, b, end) is { } to ? new TieStep(name, from, to) : new SkippedStep("record.sameName"));
        ChangeDrawing("undo.tieLine", sheet, line, Area.Of(line.From.Row, line.From.Col), (anchor, root, package, part) =>
        {
            if (Drawing.Content(anchor) is not { Name.LocalName: "cxnSp" } content || ShapePicture.Bare(content) is not { IsLine: true } now)
            {
                throw new EditRefusedException("refused.shapeKind");
            }
            var (from, to) = Settle(now.Preset, lying, begin, end, mayMeet);
            var lie = LieOf(now.Preset, lying, from, to, (new Spot(begin.At.X, begin.At.Y), new Spot(end.At.X, end.At.Y)));
            ShapeEdit.SetTies(content, from, to);
            Lay(sheet, anchor, content, lie, now);
            package.Set(part, root);
        });
    }

    /// <summary>Which places the ends are tied to; where none is named, the two that are closest to each other.</summary>
    private static (ShapeTie? Begin, ShapeTie? End) Settle(string kind, Lying lying, LineEnd begin, LineEnd end, bool mayMeet = false)
    {
        List<(ShapeTie? Tie, Spot At)> Of(LineEnd e)
        {
            if (e.IsLoose)
            {
                return [(null, new Spot(e.At.X, e.At.Y))];
            }
            if (!lying.Shapes.TryGetValue(e.Shape, out var shape) || shape.Sites.Count == 0 || e.Site >= shape.Sites.Count)
            {
                throw new EditRefusedException("refused.tieGone");
            }
            var all = shape.Sites.Select((s, i) => ((ShapeTie?)new ShapeTie(e.Shape, i), s.At)).ToList();
            return e.Site >= 0 ? [all[e.Site]] : all;
        }
        if (!begin.IsLoose && begin.Shape == end.Shape && !(mayMeet && begin.Site >= 0 && end.Site >= 0))
        {
            throw new EditRefusedException("refused.tieSame");
        }
        var (from, to) = (Of(begin), Of(end));
        var best = (from[0].Tie, to[0].Tie);
        var least = double.MaxValue;
        var isStraight = LineRoute.FamilyOf(kind) == "straight";
        foreach (var a in from)
        {
            foreach (var b in to)
            {
                Formulas.WorkGuard.Tick(2);
                double x = Math.Abs(a.At.X - b.At.X), y = Math.Abs(a.At.Y - b.At.Y), far = isStraight ? Math.Sqrt((x * x) + (y * y)) : x + y;
                // A line with corners looks best where it goes on from a side the way this one looks; two places as close as each other: the first.
                far += !isStraight && a.Tie is { } i && b.Tie is { } j ? Facing(lying.SpotOf(i)!.Value, lying.SpotOf(j)!.Value) : 0;
                if (far < least - 1)
                {
                    (best, least) = ((a.Tie, b.Tie), far);
                }
            }
        }
        return best;
    }

    private static double Facing(TieSpot a, TieSpot b)
    {
        static double Ahead(TieSpot s, Spot to) => s.Way switch { 0 => to.X - s.At.X, 1 => to.Y - s.At.Y, 2 => s.At.X - to.X, _ => s.At.Y - to.Y };
        return Ahead(a, b.At) > 0 && Ahead(b, a.At) > 0 ? 0 : 1e6;
    }

    /// <summary>An end as a recording names it: by the name of the shape, which there may be only one of. Null when it cannot be said.</summary>
    private EndNote? Named(Sheet sheet, Lying lying, ShapeTie? tie, LineEnd end)
    {
        if (tie is not { } t)
        {
            return new EndNote("", 0, Room.PlaceOf(sheet, end.At, default));
        }
        var target = lying.Shapes[t.Shape];
        var (name, home) = (target.Shape.Part.Name, target.Drawing);
        if (home.Name.Length == 0 || lying.Drawings.Count(d => d.Name == home.Name) != 1)
        {
            return null;
        }
        if (home.Id == target.Id)
        {
            return new EndNote(name, end.Site, null);
        }
        // In a group its name has to be the only one there; every diagram of words has the same names within it.
        return name.Length > 0 && lying.Shapes.Values.Count(s => s.Drawing.Index == home.Index && s.Shape.Part.Name == name) == 1 ? new EndNote(name, end.Site, null, home.Name) : null;
    }

    /// <summary>The shape of that name in a group; for recordings.</summary>
    internal int ShapeIn(Sheet sheet, Drawing group, string name) => Lie(sheet).Shapes.Values.Where(s => s.Drawing.Index == group.Index && s.Shape.Part.Name == name).ToList() is [var only] ? only.Id : throw new EditRefusedException("refused.macroObject", name);

    /// <summary>A line that was moved by itself lets go of its shapes: the ends that are somewhere else now are loose.</summary>
    private void LetGo(Sheet sheet, Drawing drawing, XElement content, DrawingPlace place)
    {
        if (content.Name.LocalName != "cxnSp" || !HasTies(sheet) || ShapePicture.Bare(content) is not { } line || line.Begin is null && line.End is null)
        {
            return;
        }
        var lying = Lie(sheet);
        if (lying.Lines.Find(l => !l.IsInside && l.Drawing.Index == drawing.Index) is not { Line: { } was })
        {
            return;
        }
        var now = line.SeenIn(new ShapeBox(place.Corner.X, place.Corner.Y, place.Size.X, place.Size.Y)).First().Ends;
        const double half = 9525 / 2.0;
        static bool IsNear(Spot a, Spot b) => Math.Abs(a.X - b.X) < half && Math.Abs(a.Y - b.Y) < half;
        var (begin, end) = (IsNear(now.Begin, was.Ends.Begin) ? line.Begin : null, IsNear(now.End, was.Ends.End) ? line.End : null);
        if (begin != line.Begin || end != line.End)
        {
            ShapeEdit.SetTies(content, begin, end);
            _toSay ??= ("note.lineLoose", []);
        }
    }
}
