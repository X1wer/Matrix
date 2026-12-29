// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.Vba.Run;

/// <summary>Shapes, lines and boxes with words, as macros see them. Pictures from outside, links, and the macro a shape is for are not in these lists, and must never be.</summary>
internal static partial class VbaClasses
{
    /// <summary>The names files give to the shapes, in the order of their numbers from 1 on (asked of Excel itself). Empty where Excel has none, or makes another one of it.</summary>
    private static readonly string[] ShapeNames =
        ("rect parallelogram trapezoid diamond roundRect octagon triangle rtTriangle ellipse hexagon plus pentagon can cube bevel foldedCorner smileyFace donut noSmoking blockArc heart lightningBolt sun moon arc bracketPair bracePair plaque leftBracket rightBracket "
        + "leftBrace rightBrace rightArrow leftArrow upArrow downArrow leftRightArrow upDownArrow quadArrow leftRightUpArrow bentArrow uturnArrow leftUpArrow bentUpArrow curvedRightArrow curvedLeftArrow curvedUpArrow curvedDownArrow stripedRightArrow "
        + "notchedRightArrow homePlate chevron rightArrowCallout leftArrowCallout upArrowCallout downArrowCallout leftRightArrowCallout upDownArrowCallout quadArrowCallout circularArrow flowChartProcess flowChartAlternateProcess flowChartDecision "
        + "flowChartInputOutput flowChartPredefinedProcess flowChartInternalStorage flowChartDocument flowChartMultidocument flowChartTerminator flowChartPreparation flowChartManualInput flowChartManualOperation flowChartConnector "
        + "flowChartOffpageConnector flowChartPunchedCard flowChartPunchedTape flowChartSummingJunction flowChartOr flowChartCollate flowChartSort flowChartExtract flowChartMerge flowChartOnlineStorage flowChartDelay flowChartMagneticTape "
        + "flowChartMagneticDisk flowChartMagneticDrum flowChartDisplay irregularSeal1 irregularSeal2 star4 star5 star8 star16 star24 star32 ribbon2 ribbon ellipseRibbon2 ellipseRibbon verticalScroll horizontalScroll wave doubleWave wedgeRectCallout "
        + "wedgeRoundRectCallout wedgeEllipseCallout cloudCallout borderCallout1 - borderCallout2 borderCallout3 callout1 accentCallout1 accentCallout2 accentCallout3 - - callout2 callout3 - accentBorderCallout1 accentBorderCallout2 "
        + "accentBorderCallout3 actionButtonBlank actionButtonHome actionButtonHelp actionButtonInformation actionButtonBackPrevious actionButtonForwardNext actionButtonBeginning actionButtonEnd actionButtonReturn actionButtonDocument actionButtonSound "
        + "actionButtonMovie - - flowChartOfflineStorage leftRightRibbon diagStripe pie nonIsoscelesTrapezoid decagon heptagon dodecagon star6 star7 star10 star12 round1Rect round2SameRect round2DiagRect snipRoundRect snip1Rect snip2SameRect "
        + "snip2DiagRect frame halfFrame teardrop chord corner mathPlus mathMinus mathMultiply mathDivide mathEqual mathNotEqual cornerTabs squareTabs plaqueTabs gear6 gear9 funnel pieWedge leftCircularArrow leftRightCircularArrow swooshArrow cloud "
        + "chartX chartStar chartPlus").Split(' ');

    private static string ShapeNamed(int number) => number >= 1 && number <= ShapeNames.Length && ShapeNames[number - 1] is var name && name != "-" ? name : throw new VbaError(VbaRunner.NoDrawing);

    private static VbaDrawn D(VbaObject o) => o as VbaDrawn ?? ((VbaPart)o).Drawn;

    /// <summary>"Type": 1 a shape, 3 a chart, 6 a group, 9 a line, 13 a picture, 17 a box for words.</summary>
    internal static int KindOf(ShapePart part, bool isWords) => part.Children is not null ? 6 : part.Preset is "line" ? 9 : isWords ? 17 : part.Preset.Length > 0 ? 1 : 5;

    private static VbaMember OfDrawn(string name, Func<VbaRunner, VbaDrawn, object?> get, Action<VbaRunner, VbaDrawn, object?> put, VbaType type = VbaType.Variant) => Property(name, (r, o) => get(r, D(o)), (r, o, v) => put(r, D(o), v), type);

    /// <summary>What a tri-state of Office says: -1 yes, 0 no.</summary>
    private static int Tri(bool yes) => yes ? -1 : 0;

    private static bool IsYes(VbaRunner r, object? v) => v is bool b ? b : r.Convert.ToInt(v) is 0 ? false : true;

    private static IEnumerable<VbaMember> Places() =>
    [
        OfDrawn("Left", (r, d) => Near(r.BoxOf(d).Left), (r, d, v) => Lay(r, d, b => b with { Left = r.Convert.ToDouble(v) }), VbaType.Double),
        OfDrawn("Top", (r, d) => Near(r.BoxOf(d).Top), (r, d, v) => Lay(r, d, b => b with { Top = r.Convert.ToDouble(v) }), VbaType.Double),
        OfDrawn("Width", (r, d) => Near(r.BoxOf(d).Width), (r, d, v) => Lay(r, d, b => Positive(r, v) is var w ? b with { Width = w, Height = r.IsLocked(d) && b.Width > 0 ? b.Height * w / b.Width : b.Height } : b), VbaType.Double),
        OfDrawn("Height", (r, d) => Near(r.BoxOf(d).Height), (r, d, v) => Lay(r, d, b => Positive(r, v) is var h ? b with { Height = h, Width = r.IsLocked(d) && b.Height > 0 ? b.Width * h / b.Height : b.Width } : b), VbaType.Double),
        OfDrawn("Placement", (r, d) => r.GoesWith(d) switch { "twoCell" => 1, "oneCell" => 2, _ => 3 }, (r, d, v) => r.SetTraits(d, new Editor.DrawingTraits(GoesWith: r.Convert.ToInt(v) switch { 1 => "twoCell", 2 => "oneCell", 3 => "absolute", _ => throw new VbaError(1004) })), VbaType.Long),
        Get("TopLeftCell", (r, o) => r.Cells(D(o).Sheet, Area.Of(D(o).Now.From.Row, D(o).Now.From.Col)), gives: "Range"),
        Get("BottomRightCell", (r, o) => D(o).Now.To is { } to ? r.Cells(D(o).Sheet, Area.Of(to.Row, to.Col)) : throw VbaRunner.Unsupported("BottomRightCell"), gives: "Range"),
        OfDrawn("Name", (r, d) => r.NameOf(d), (r, d, v) => r.SetTraits(d, new Editor.DrawingTraits(Name: r.Convert.ToText(v) is { Length: > 0 and <= 255 } name && !name.StartsWith(Drawing.ButtonName, StringComparison.Ordinal) ? name : throw new VbaError(1004))), VbaType.String),
        Do("Delete", (r, o, _) =>
        {
            var (d, sheet) = (D(o), D(o).Sheet);
            // What is in a group goes with it: its numbers are given out again as well.
            var inside = r.InGroups(sheet).Where(g => g.Value.Group.Id == d.Number).Select(g => g.Key).ToList();
            r.Editor.DeleteDrawing(sheet, d.Now);
            inside.ForEach(n => r.EndOf(sheet, n));
            d.End();
            r.Touch(sheet, Area.Of(0, 0));
        }),
        Get("Application", (_, _) => One(ref s_app, Application!), gives: "Application"),
    ];

    /// <summary>Points go through whole pixels and back: what is meant is not lost in the ninth digit.</summary>
    private static double Near(double v) => Math.Round(v, 5);

    private static double Positive(VbaRunner r, object? v) => r.Convert.ToDouble(v) is >= 0 and <= 169_056 and var size ? size : throw new VbaError(1004);

    private static void Lay(VbaRunner r, VbaDrawn d, Func<(double Left, double Top, double Width, double Height), (double Left, double Top, double Width, double Height)> change)
    {
        var before = r.BoxOf(d);
        var (left, top, width, height) = change(before);
        if ((Math.Abs(width - before.Width) > 1e-9 || Math.Abs(height - before.Height) > 1e-9) && r.TurnOf(d).Turn is not 0 and var turn)
        {
            // The corner that was its upper left one stays where it is seen, turned as it may be (measured).
            double x = (width - before.Width) / 2, y = (height - before.Height) / 2, cos = Math.Cos(turn * Math.PI / 180), sin = Math.Sin(turn * Math.PI / 180);
            (left, top) = (left + (x * cos) - (y * sin) - x, top + (x * sin) + (y * cos) - y);
        }
        r.PlaceDrawn(d, left, top, width, height);
    }

    /// <summary>A shape, a line or a group of them.</summary>
    private static void CanTurn(VbaRunner r, VbaDrawn d, string what)
    {
        if (r.KindOf(d) != DrawingKind.Shape || r.PartOf(d) is null)
        {
            throw VbaRunner.Unsupported("Shape." + what);
        }
    }

    private static void Turn(VbaRunner r, VbaDrawn d, double degrees)
    {
        CanTurn(r, d, "Rotation");
        var (left, top, width, height) = r.BoxOf(d);
        r.PlaceDrawn(d, left, top, width, height, double.IsFinite(degrees) && Math.Abs(degrees) <= 1e6 ? degrees : throw new VbaError(1004));
    }

    private static IEnumerable<VbaMember> OfShape() =>
    [
        .. Places(),
        Get("ID", (_, o) => D(o).Number is > 0 and var number ? number : throw new VbaError(424), VbaType.Long),
        .. OfGroups(),
        Get("Type", (r, o) => D(o) is var d && r.KindOf(d) switch
        {
            DrawingKind.Other when r.IsSmartArt(d) => 24, DrawingKind.Chart => 3, DrawingKind.Picture => 13, DrawingKind.Slicer => 25, DrawingKind.Shape when r.PartOf(d) is { } part => KindOf(part, r.IsWords(d)), _ => throw VbaRunner.Unsupported("Shape.Type"),
        } is var type ? type : 0, VbaType.Long),
        OfDrawn("AutoShapeType", (r, d) => r.KindOf(d) != DrawingKind.Shape || r.PartOf(d) is { Children: not null } ? -2 : Array.IndexOf(ShapeNames, r.Shaped(d, "AutoShapeType").Preset) is >= 0 and var i ? i + 1 : -2, (r, d, v) =>
        {
            var name = ShapeNamed(r.Convert.ToInt(v));
            r.Shaped(d, "AutoShapeType");
            r.Editor.SetShapeKind(d.Sheet, d.Now, name);
            r.Touch(d.Sheet, Area.Of(0, 0));
        }, VbaType.Long),
        OfDrawn("Visible", (_, d) => Tri(!d.Now.IsHidden), (r, d, v) => r.SetTraits(d, new Editor.DrawingTraits(Hidden: !IsYes(r, v))), VbaType.Long),
        OfDrawn("LockAspectRatio", (r, d) => Tri(r.IsLocked(d)), (r, d, v) => r.SetTraits(d, new Editor.DrawingTraits(Locked: IsYes(r, v))), VbaType.Long),
        OfDrawn("AlternativeText", (_, d) => d.Now.Description, (r, d, v) =>
        {
            r.Editor.DescribeDrawing(d.Sheet, d.Now, r.Convert.ToText(v) is { Length: <= 8_000 } text ? text : throw new VbaError(1004));
            r.Touch(d.Sheet, Area.Of(0, 0));
        }, VbaType.String),
        OfDrawn("Rotation", (r, d) => (float)r.TurnOf(d).Turn, (r, d, v) => Turn(r, d, r.Convert.ToDouble(v)), VbaType.Single),
        Do("IncrementRotation Increment", (r, o, a) => Turn(r, D(o), r.TurnOf(D(o)).Turn + r.Number(a[0]))),
        Do("IncrementLeft Increment", (r, o, a) => Lay(r, D(o), b => b with { Left = b.Left + r.Number(a[0]) })),
        Do("IncrementTop Increment", (r, o, a) => Lay(r, D(o), b => b with { Top = b.Top + r.Number(a[0]) })),
        Get("HorizontalFlip", (r, o) => Tri(r.TurnOf(D(o)).FlipX), VbaType.Long),
        Get("VerticalFlip", (r, o) => Tri(r.TurnOf(D(o)).FlipY), VbaType.Long),
        Do("Flip FlipCmd", (r, o, a) =>
        {
            var d = D(o);
            CanTurn(r, d, "Flip");
            var (turn, x, y) = r.TurnOf(d);
            var (left, top, width, height) = r.BoxOf(d);
            // Seen in a mirror, what was turned to the right is turned to the left.
            r.PlaceDrawn(d, left, top, width, height, (360 - turn) % 360, r.Int(a[0]) switch { 0 => (!x, y), 1 => (x, !y), _ => throw new VbaError(1004) });
        }),
        Do("ZOrder ZOrderCmd", (r, o, a) =>
        {
            r.Editor.OrderDrawing(D(o).Sheet, D(o).Now, r.Int(a[0]) switch { 0 => LayerMove.Front, 1 => LayerMove.Back, 2 => LayerMove.Forward, 3 => LayerMove.Backward, _ => throw new VbaError(1004) });
            r.Touch(D(o).Sheet, Area.Of(0, 0));
        }),
        Get("ZOrderPosition", (r, o) => D(o).Now is var now ? r.CountedOn(D(o).Sheet).FindIndex(d => d.Id == now.Id) + 1 : 0, VbaType.Long),
        Get("HasChart", (r, o) => Tri(r.KindOf(D(o)) == DrawingKind.Chart), VbaType.Long),
        Get("Chart", (_, o) => D(o).Now.Kind == DrawingKind.Chart ? D(o).As(Chart!) : throw new VbaError(1004), gives: "Chart"),
        Get("Fill", (_, o) => new VbaPart(FillFormat!, D(o)), gives: "FillFormat"),
        Get("Line", (_, o) => new VbaPart(LineFormat!, D(o)), gives: "LineFormat"),
        Get("TextFrame", (_, o) => new VbaPart(TextFrame!, D(o)), gives: "TextFrame"),
        Get("TextFrame2", (_, o) => new VbaPart(TextFrame2!, D(o)), gives: "TextFrame2"),
        Do("Select Replace?", (r, o, _) => r.Pick(D(o).Sheet, D(o).As(DrawingObject!))),
    ];

    public static readonly VbaClass Shape = new VbaClass("Shape").With(OfShape()).With(Get("Parent", (_, o) => new VbaSheet(D(o).Sheet), gives: "Worksheet"));

    /// <summary>What "Selection" is when a drawing is selected.</summary>
    public static readonly VbaClass DrawingObject = new VbaClass("DrawingObject").With(Places()).With(
        Get("ShapeRange", (_, o) => new VbaDrawnList([D(o).As(Shape)]), gives: "ShapeRange"),
        Do("Select Replace?", (r, o, _) => r.Pick(D(o).Sheet, o)));

    /// <summary>What "Selection" is when several drawings are selected.</summary>
    public static readonly VbaClass DrawingObjects = new VbaClass("DrawingObjects").With(
        Get("ShapeRange", (_, o) => new VbaDrawnList(((VbaDrawnList)o).All), gives: "ShapeRange"),
        Get("Count", (_, o) => ((VbaDrawnList)o).All.Count, VbaType.Long),
        Several(Places().First(m => m.Name == "Delete")),
        Do("Select Replace?", (r, o, _) => r.Pick(((VbaDrawnList)o).All)));

    /// <summary>Several of them: what is said counts for each, and what is asked for has to be the same for all.</summary>
    public static readonly VbaClass ShapeRange = new VbaClass("ShapeRange").With(OfShape().Where(m => m.Name != "Select").Select(Several)).With(
        Do("Select Replace?", (r, o, _) => r.Pick(((VbaDrawnList)o).All)),
        Get("Count", (_, o) => ((VbaDrawnList)o).All.Count, VbaType.Long),
        Call("Group", (r, o, _) => r.Group(((VbaDrawnList)o).All), gives: "Shape"),
        Call("Item Index", (r, o, a) => ((VbaDrawnList)o).All is var all && r.Int(a[0]) is >= 1 and var n && n <= all.Count ? all[n - 1] : throw new VbaError(VbaRunner.NoDrawing), gives: "Shape"));

    private static VbaMember Several(VbaMember m) => new()
    {
        Name = m.Name, Parameters = m.Parameters, Least = m.Least, IsOpen = m.IsOpen, Type = m.Type, Gives = m.Gives,
        Get = m.Get is not { } get ? null : (r, o, a) =>
        {
            var all = ((VbaDrawnList)o).All;
            if (m.Gives is not null && all.Count != 1)
            {
                throw VbaRunner.Unsupported("ShapeRange." + m.Name);
            }
            object? first = null;
            for (var i = 0; i < all.Count; i++)
            {
                var one = get(r, all[i], a);
                first = i == 0 || Equals(one, first) ? one : throw VbaRunner.Unsupported("ShapeRange." + m.Name);
            }
            return first;
        },
        Put = m.Put is not { } put ? null : (r, o, a, v) =>
        {
            foreach (var one in ((VbaDrawnList)o).All)
            {
                put(r, one, a, v);
            }
        },
    };

    public static readonly VbaClass Shapes = new VbaClass("Shapes").With(
        Get("Count", (r, o) => r.CountedOn(((VbaPart)o).Sheet).Count, VbaType.Long),
        Call("Item Index", (r, o, a) => r.DrawnAt(((VbaPart)o).Sheet, a[0], Shape, false), gives: "Shape"),
        Call("Range Index", (r, o, a) =>
        {
            var sheet = ((VbaPart)o).Sheet;
            VbaDrawn One(object? index)
            {
                try
                {
                    return r.DrawnAt(sheet, index, Shape, false);
                }
                catch (VbaError e) when (e.Number == VbaRunner.NoDrawing)
                {
                    // One of several is not there: Excel has another number for that.
                    throw new VbaError(1004);
                }
            }
            var all = r.Plain(a[0]) is VbaArray list ? Enumerable.Range(0, Math.Min(list.Data.Length, 2_000)).Select(i => One(list.At(i))).DistinctBy(d => d.Number).ToList() : [r.DrawnAt(sheet, a[0], Shape, false)];
            return all.Count > 0 ? new VbaDrawnList(all) : throw new VbaError(1004);
        }, gives: "ShapeRange"),
        Call("AddShape Type Left Top Width Height", (r, o, a) => r.AddShape(((VbaPart)o).Sheet, ShapeNamed(r.Int(a[0])), r.Number(a[1]), r.Number(a[2]), r.Number(a[3]), r.Number(a[4])), gives: "Shape"),
        Call("AddTextbox Orientation Left Top Width Height", (r, o, a) => r.Int(a[0]) != 1 ? throw VbaRunner.Unsupported("AddTextbox Orientation") : r.AddShape(((VbaPart)o).Sheet, ShapeKinds.TextBox, r.Number(a[1]), r.Number(a[2]), r.Number(a[3]), r.Number(a[4])), gives: "Shape"),
        Call("AddLine BeginX BeginY EndX EndY", (r, o, a) => Between(r, o, "line", a, 0), gives: "Shape"),
        Call("AddConnector Type BeginX BeginY EndX EndY", (r, o, a) => Between(r, o, r.Int(a[0]) switch { 1 => "straightConnector1", 2 => "bentConnector3", 3 => "curvedConnector3", _ => throw new VbaError(VbaRunner.NoDrawing) }, a, 1), gives: "Shape"),
        Call("AddChart2 Style? XlChartType? Left? Top? Width? Height? NewLayout?", (r, o, a) => r.AddChart(((VbaPart)o).Sheet, IsLeft(a[1]) || r.Int(a[1]) == -1 ? null : r.Int(a[1]), a[2], a[3], a[4], a[5], true).As(Shape), gives: "Shape"),
        Call("AddChart XlChartType? Left? Top? Width? Height? NewLayout?", (r, o, a) => r.AddChart(((VbaPart)o).Sheet, IsLeft(a[0]) || r.Int(a[0]) == -1 ? null : r.Int(a[0]), a[1], a[2], a[3], a[4], true).As(Shape), gives: "Shape"));

    private static VbaDrawn Between(VbaRunner r, VbaObject o, string kind, object?[] a, int at)
    {
        var (x1, y1, x2, y2) = (r.Number(a[at]), r.Number(a[at + 1]), r.Number(a[at + 2]), r.Number(a[at + 3]));
        return r.AddShape(((VbaPart)o).Sheet, kind, Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1), x2 < x1, y2 < y1);
    }

    // ---- Colours ----

    private static readonly (int Office, string File)[] Dashes = [(1, "solid"), (4, "dash"), (5, "dashDot"), (7, "lgDash"), (8, "lgDashDot"), (9, "lgDashDotDot"), (10, "sysDash"), (11, "sysDot"), (12, "sysDashDot")];

    private static readonly string[] Heads = ["none", "triangle", "arrow", "stealth", "diamond", "oval"];

    private static Rgb FillColor(VbaRunner r, VbaDrawn d) => r.Shaped(d, "Fill").Fill switch { PlainFill p => p.Ink.Color, null => throw VbaRunner.Unsupported("Fill.ForeColor"), _ => throw VbaRunner.Unsupported("Fill (Gradient)") };

    /// <summary>The colour of a surface (0), of a line (1), of the letters (2); for a series of a chart 3 and 4.</summary>
    private static Rgb ColorOf(VbaRunner r, VbaPart p) => p.Number switch
    {
        0 => FillColor(r, p.Drawn),
        1 => r.Shaped(p.Drawn, "Line").Line is { } line ? line.Ink.Color : throw VbaRunner.Unsupported("Line.ForeColor"),
        _ => LettersOf(r, p.Drawn).Ink.Color,
    };

    private static void SetColor(VbaRunner r, VbaPart p, Rgb color) => r.Dress(p.Drawn, p.Number switch { 0 => new ShapeDress { Fill = color.Value }, 1 => new ShapeDress { Line = color.Value }, _ => new ShapeDress { TextColor = color.Value } });

    private static VbaMember[] Colours(Func<VbaRunner, VbaObject, Rgb> get, Action<VbaRunner, VbaObject, Rgb> put) =>
    [
        Property("RGB", (r, o) => VbaRunner.FromColor(get(r, o)), (r, o, v) => put(r, o, VbaRunner.ToColor(r.Convert.ToInt(v))), VbaType.Long),
        Make("ObjectThemeColor", null, (r, o, _, v) => put(r, o, r.Themed(r.Convert.ToInt(v) switch
        {
            // Office counts the colours of the theme in another way than Excel does for cells.
            >= 5 and <= 10 and var n => n, 1 or 13 => 2, 2 or 14 => 1, 3 or 15 => 4, 4 or 16 => 3, 11 => 11, 12 => 12, _ => throw new VbaError(1004),
        })), VbaType.Variant, null),
        Usual("TintAndShade", 0, (r, v) => r.Convert.ToDouble(v) == 0),
        Usual("Brightness", 0, (r, v) => r.Convert.ToDouble(v) == 0),
    ];

    public static readonly VbaClass ColorFormat = new VbaClass("ColorFormat").With(Colours((r, o) => ColorOf(r, (VbaPart)o), (r, o, c) => SetColor(r, (VbaPart)o, c))).Stands("RGB");

    public static readonly VbaClass FillFormat = new VbaClass("FillFormat").With(
        Get("ForeColor", (_, o) => new VbaPart(ColorFormat, D(o), 0), gives: "ColorFormat"),
        OfDrawn("Visible", (r, d) => Tri(r.Shaped(d, "Fill").Fill is not null), (r, d, v) => r.ShowColor(d, false, IsYes(r, v)), VbaType.Long),
        OfDrawn("Transparency", (r, d) => r.Shaped(d, "Fill").Fill is PlainFill p ? (float)Math.Round(1 - p.Ink.Alpha, 5) : throw VbaRunner.Unsupported("Fill.Transparency"),
            (r, d, v) => r.Dress(d, FillColor(r, d) is var c ? new ShapeDress { Fill = c.Value, Clear = r.Convert.ToDouble(v) is >= 0 and <= 1 and var t ? t : throw new VbaError(1004) } : new ShapeDress()), VbaType.Single),
        Do("Solid", (r, o, _) => FillColor(r, D(o))));

    public static readonly VbaClass LineFormat = new VbaClass("LineFormat").With(
        Get("ForeColor", (_, o) => new VbaPart(ColorFormat, D(o), 1), gives: "ColorFormat"),
        OfDrawn("Visible", (r, d) => Tri(r.Shaped(d, "Line").Line is not null), (r, d, v) => r.ShowColor(d, true, IsYes(r, v)), VbaType.Long),
        OfDrawn("Weight", (r, d) => r.Shaped(d, "Line").Line is { } l ? (float)l.Width : throw VbaRunner.Unsupported("Line.Weight"), (r, d, v) => r.Dress(d, new ShapeDress { Width = r.Convert.ToDouble(v) is >= 0 and <= 100 and var w ? w : throw new VbaError(1004) }), VbaType.Single),
        OfDrawn("DashStyle", (r, d) => r.Shaped(d, "Line").Line is { } l && Dashes.FirstOrDefault(x => x.File == (l.Dash.Length == 0 ? "solid" : l.Dash)) is { Office: > 0 } known ? known.Office : throw VbaRunner.Unsupported("Line.DashStyle"),
            (r, d, v) => r.Dress(d, new ShapeDress { Dash = r.Convert.ToInt(v) is var n && Dashes.FirstOrDefault(x => x.Office == n) is { Office: > 0 } known ? known.File : throw VbaRunner.Unsupported("DashStyle") }), VbaType.Long),
        Head("BeginArrowheadStyle", l => l.Begin, k => new ShapeDress { Begin = k }), Head("EndArrowheadStyle", l => l.End, k => new ShapeDress { End = k }));

    private static VbaMember Head(string name, Func<ShapeLine, LineHead?> get, Func<string, ShapeDress> put) => OfDrawn(name, (r, d) => r.Shaped(d, "Line").Line is { } l ? Array.IndexOf(Heads, get(l)?.Kind ?? "none") + 1 : throw VbaRunner.Unsupported("Line." + name),
        (r, d, v) => r.Dress(d, put(r.Convert.ToInt(v) is >= 1 and <= 6 and var n ? Heads[n - 1] : throw new VbaError(1004))), VbaType.Long);

    // ---- Words ----

    private static ShapeText? WordsOf(VbaRunner r, VbaDrawn d) => r.Shaped(d, "TextFrame").Text;

    /// <summary>The letters on it, as far as they all look the same.</summary>
    private static ShapeRun LettersOf(VbaRunner r, VbaDrawn d)
    {
        var words = WordsOf(r, d) ?? throw VbaRunner.Unsupported("TextFrame");
        var all = words.Paragraphs.SelectMany(p => p.Runs).Where(x => x.Text.Length > 0).ToList();
        if (all.Count == 0)
        {
            return words.Paragraphs.Count > 0 ? words.Paragraphs[0].End : throw VbaRunner.Unsupported("TextFrame");
        }
        return all.TrueForAll(x => x with { Text = "" } == all[0] with { Text = "" }) ? all[0] : throw VbaRunner.Unsupported("TextFrame.Characters.Font");
    }

    private static VbaMember Words(string name) => OfDrawn(name, (r, d) => WordsOf(r, d)?.Plain ?? "", (r, d, v) =>
    {
        r.Shaped(d, "TextFrame");
        r.Editor.SetShapeText(d.Sheet, d.Now, r.Convert.ToText(v) is { Length: <= 32_000 } text ? text : throw new VbaError(1004));
        r.Touch(d.Sheet, Area.Of(0, 0));
    }, VbaType.String);

    private static VbaMember[] ShapeLetters() =>
    [
        OfDrawn("Size", (r, d) => LettersOf(r, d).Size, (r, d, v) => r.Dress(d, new ShapeDress { TextSize = r.Convert.ToDouble(v) is >= 1 and <= 400 and var n ? n : throw new VbaError(1004) })),
        OfDrawn("Name", (r, d) => LettersOf(r, d).Font, (r, d, v) => r.Dress(d, new ShapeDress { Font = r.Convert.ToText(v) is { Length: > 0 and < 32 } n && n.IndexOfAny(['\\', '/', '#', ':']) < 0 ? n : throw new VbaError(1004) }), VbaType.String),
    ];

    /// <summary>The letters on a shape, as "TextFrame.Characters.Font" has them.</summary>
    public static readonly VbaClass ShapeFont = new VbaClass("Font").With(ShapeLetters()).With(
        OfDrawn("Bold", (r, d) => LettersOf(r, d).Bold, (r, d, v) => r.Dress(d, new ShapeDress { Bold = ToBool(r, v) })),
        OfDrawn("Italic", (r, d) => LettersOf(r, d).Italic, (r, d, v) => r.Dress(d, new ShapeDress { Italic = ToBool(r, v) })),
        OfDrawn("Color", (r, d) => (double)VbaRunner.FromColor(LettersOf(r, d).Ink.Color), (r, d, v) => r.Dress(d, new ShapeDress { TextColor = VbaRunner.ToColor(r.Convert.ToInt(v)).Value })));

    /// <summary>The same for "TextFrame2".</summary>
    public static readonly VbaClass ShapeFont2 = new VbaClass("Font2").With(ShapeLetters()).With(
        OfDrawn("Bold", (r, d) => Tri(LettersOf(r, d).Bold), (r, d, v) => r.Dress(d, new ShapeDress { Bold = IsYes(r, v) }), VbaType.Long),
        OfDrawn("Italic", (r, d) => Tri(LettersOf(r, d).Italic), (r, d, v) => r.Dress(d, new ShapeDress { Italic = IsYes(r, v) }), VbaType.Long),
        Get("Fill", (_, o) => new VbaPart(LettersFill!, D(o)), gives: "?LettersFill"));

    public static readonly VbaClass LettersFill = new VbaClass("FillFormat").With(
        Get("ForeColor", (_, o) => new VbaPart(ColorFormat, D(o), 2), gives: "ColorFormat"),
        Usual("Visible", -1, IsYes),
        Do("Solid", (_, _, _) => { }));

    public static readonly VbaClass ShapeCharacters = new VbaClass("Characters").With(Words("Text"), Words("Caption"), Get("Font", (_, o) => new VbaPart(ShapeFont, D(o)), gives: "?ShapeFont")).Stands("Text");

    private static readonly (int Cells, int Office, TextSide Side)[] SidesOfWords = [(-4131, 1, TextSide.Left), (-4108, 2, TextSide.Center), (-4152, 3, TextSide.Right), (-4130, 4, TextSide.Justify)];

    private static readonly (int Cells, int Office, VAlign Side)[] HeightsOfWords = [(-4160, 1, VAlign.Top), (-4108, 3, VAlign.Center), (-4107, 4, VAlign.Bottom)];

    private static VbaMember Across2(string name, bool office) => OfDrawn(name, (r, d) => WordsOf(r, d) is { Paragraphs: [var p, ..] } && SidesOfWords.First(x => x.Side == p.Side) is var s ? office ? s.Office : s.Cells : throw VbaRunner.Unsupported("TextFrame"),
        (r, d, v) => r.Dress(d, new ShapeDress { Side = r.Convert.ToInt(v) is var n && SidesOfWords.FirstOrDefault(x => (office ? x.Office : x.Cells) == n) is { Office: > 0 } s ? s.Side : throw new VbaError(1004) }), VbaType.Long);

    private static VbaMember Upright2(string name, bool office) => OfDrawn(name, (r, d) => WordsOf(r, d) is { } w && HeightsOfWords.FirstOrDefault(x => x.Side == w.Anchor) is { Office: > 0 } s ? office ? s.Office : s.Cells : throw VbaRunner.Unsupported("TextFrame"),
        (r, d, v) => r.Dress(d, new ShapeDress { Anchor = r.Convert.ToInt(v) is var n && HeightsOfWords.FirstOrDefault(x => (office ? x.Office : x.Cells) == n) is { Office: > 0 } s ? s.Side : throw new VbaError(1004) }), VbaType.Long);

    public static readonly VbaClass TextFrame = new VbaClass("TextFrame").With(
        Call("Characters Start? Length?", (_, o, a) => IsLeft(a[0]) && IsLeft(a[1]) ? new VbaPart(ShapeCharacters, D(o)) : throw VbaRunner.Unsupported("TextFrame.Characters(Start)"), gives: "?ShapeCharacters"),
        Across2("HorizontalAlignment", false), Upright2("VerticalAlignment", false));

    public static readonly VbaClass ParagraphFormat = new VbaClass("ParagraphFormat2").With(Across2("Alignment", true));

    public static readonly VbaClass TextRange2 = new VbaClass("TextRange2").With(Words("Text"),
        Call("Characters Start? Length?", (_, o, a) => IsLeft(a[0]) && IsLeft(a[1]) ? new VbaPart(TextRange2!, D(o)) : throw VbaRunner.Unsupported("TextRange.Characters(Start)"), gives: "TextRange2"),
        Get("Font", (_, o) => new VbaPart(ShapeFont2, D(o)), gives: "Font2"),
        Get("ParagraphFormat", (_, o) => new VbaPart(ParagraphFormat, D(o)), gives: "ParagraphFormat2")).Stands("Text");

    public static readonly VbaClass TextFrame2 = new VbaClass("TextFrame2").With(
        Get("TextRange", (_, o) => new VbaPart(TextRange2, D(o)), gives: "TextRange2"),
        Get("HasText", (r, o) => Tri(WordsOf(r, D(o))?.Plain.Length > 0), VbaType.Long),
        Upright2("VerticalAnchor", true));

    private static IEnumerable<VbaMember> OfDrawings() =>
    [
        Get("Shapes", (_, o) => new VbaPart(Shapes!, o), gives: "Shapes"),
        Get("ChartObjects", (_, o) => new VbaPart(ChartObjects!, o), gives: "ChartObjects"),
    ];

    /// <summary>Where cells lie on the sheet, in points: drawings are put beside them with that.</summary>
    private static IEnumerable<VbaMember> PlacesOfCells() =>
    [
        OfCells("Left", (r, c) => Near(r.CornerOf(c.Sheet, c.Area.Row1, c.Area.Col1).X), VbaType.Double),
        OfCells("Top", (r, c) => Near(r.CornerOf(c.Sheet, c.Area.Row1, c.Area.Col1).Y), VbaType.Double),
        OfCells("Width", (r, c) => Near(r.CornerOf(c.Sheet, c.Area.Row1, c.Area.Col2 + 1).X - r.CornerOf(c.Sheet, c.Area.Row1, c.Area.Col1).X), VbaType.Double),
        OfCells("Height", (r, c) => Near(r.CornerOf(c.Sheet, c.Area.Row2 + 1, c.Area.Col1).Y - r.CornerOf(c.Sheet, c.Area.Row1, c.Area.Col1).Y), VbaType.Double),
    ];
}
