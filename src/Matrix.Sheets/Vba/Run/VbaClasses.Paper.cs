// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>
/// How a sheet is printed, and the window it is seen in. Settings only: there is no member here that would send anything to a printer or write a file, and none can be added (see VbaFenceTests).
/// What is read and what is refused was measured in Excel.
/// </summary>
internal static partial class VbaClasses
{
    private const double Inch = 72;

    private static PageSettings PageOf(VbaObject o) => PageSettings.Of(((VbaPart)o).Sheet);

    private static void SetPage(VbaRunner r, VbaObject o, Func<PageSettings, PageSettings> change)
    {
        var sheet = ((VbaPart)o).Sheet;
        r.ForgetClip();
        r.Editor.SetPage(sheet, change(PageSettings.Of(sheet)));
        r.Touch(sheet, Area.Of(0, 0));
    }

    private static VbaMember OfPage(string name, Func<PageSettings, object?> get, Func<VbaRunner, PageSettings, object?, PageSettings> put, VbaType type = VbaType.Variant) =>
        Property(name, (_, o) => get(PageOf(o)), (r, o, v) => SetPage(r, o, p => put(r, p, v)), type);

    private static VbaMember Margin(string name, Func<PageSettings, double> get, Func<PageSettings, double, PageSettings> put) =>
        OfPage(name, p => Math.Round(get(p) * Inch, 6), (r, p, v) => r.Convert.ToDouble(v) / Inch is >= 0 and <= 40 and var inches ? put(p, inches) : throw new VbaError(1004), VbaType.Double);

    /// <summary>One of the six places for words above and below a page.</summary>
    private static VbaMember Ends(string name, bool header, int part) => OfPage(name, p => HeaderCode.Split(header ? p.Header : p.Footer)[part], (r, p, v) =>
    {
        var code = Said(r.Convert.ToText(v), header ? p.Header : p.Footer, part);
        return header ? p with { Header = code } : p with { Footer = code };
    }, VbaType.String);

    private static string Said(string words, string code, int part)
    {
        var parts = HeaderCode.Split(code);
        parts[part] = words;
        var whole = words.Contains("&G", StringComparison.OrdinalIgnoreCase) && HeaderCode.Read(words).Any(p => p.Field == HeaderField.Picture) ? throw VbaRunner.Unsupported("&G") : HeaderCode.Join(parts);
        return words.Length > HeaderCode.MaxLength || whole.Length > HeaderCode.MaxLength ? throw new VbaError(1004) : whole;
    }

    private static readonly (string Name, bool Header, int Part)[] EndParts =
        [("LeftHeader", true, 0), ("CenterHeader", true, 1), ("RightHeader", true, 2), ("LeftFooter", false, 0), ("CenterFooter", false, 1), ("RightFooter", false, 2)];

    /// <summary>Rows or columns that are printed on every page: "$1:$2". A single cell stands for its row.</summary>
    private static (int First, int Last)? TitlesFrom(VbaRunner r, Sheet sheet, object? v, bool rows)
    {
        var text = v is false ? "" : r.Convert.ToText(v).Trim();
        if (text.Length == 0)
        {
            return null;
        }
        if (r.RangeOf(text, sheet) is not { Areas: [var a] } found || found.Sheet != sheet || (rows ? a.IsWholeCols : a.IsWholeRows))
        {
            throw new VbaError(1004);
        }
        return rows ? (a.Row1, a.Row2) : (a.Col1, a.Col2);
    }

    /// <summary>The sizes of paper this program knows, by the numbers Windows has for them.</summary>
    private static readonly HashSet<int> Papers = [1, 2, 3, 4, 5, 6, 7, 8, 9, 11, 12, 13, 20, 27, 28, 29, 30, 31, 33, 34, 66, 70];

    public static readonly VbaClass PageSetup = new VbaClass("PageSetup").With(
    [
        OfPage("Orientation", p => p.Landscape ? 2 : 1, (r, p, v) => p with { Landscape = r.Convert.ToInt(v) switch { 1 => false, 2 => true, _ => throw new VbaError(1004) } }, VbaType.Long),
        OfPage("PaperSize", p => p.Paper, (r, p, v) => p with { Paper = r.Convert.ToInt(v) is var n && Papers.Contains(n) ? n : throw new VbaError(1004) }, VbaType.Long),
        Margin("LeftMargin", p => p.Left, (p, v) => p with { Left = v }), Margin("RightMargin", p => p.Right, (p, v) => p with { Right = v }),
        Margin("TopMargin", p => p.Top, (p, v) => p with { Top = v }), Margin("BottomMargin", p => p.Bottom, (p, v) => p with { Bottom = v }),
        Margin("HeaderMargin", p => p.HeaderAt, (p, v) => p with { HeaderAt = v }), Margin("FooterMargin", p => p.FooterAt, (p, v) => p with { FooterAt = v }),
        OfPage("CenterHorizontally", p => p.Center, (r, p, v) => p with { Center = r.Convert.ToBool(v) }, VbaType.Boolean),
        OfPage("CenterVertically", p => p.CenterDown, (r, p, v) => p with { CenterDown = r.Convert.ToBool(v) }, VbaType.Boolean),
        OfPage("PrintGridlines", p => p.GridLines, (r, p, v) => p with { GridLines = r.Convert.ToBool(v) }, VbaType.Boolean),
        OfPage("PrintHeadings", p => p.Headings, (r, p, v) => p with { Headings = r.Convert.ToBool(v) }, VbaType.Boolean),
        OfPage("BlackAndWhite", p => p.Plain, (r, p, v) => p with { Plain = r.Convert.ToBool(v) }, VbaType.Boolean),
        OfPage("Order", p => p.OverThenDown ? 2 : 1, (r, p, v) => p with { OverThenDown = r.Convert.ToInt(v) switch { 1 => false, 2 => true, _ => throw new VbaError(1004) } }, VbaType.Long),
        OfPage("PrintComments", p => p.Notes switch { NotesOnPaper.AtEnd => 1, NotesOnPaper.AsShown => 16, _ => VbaConstants.None },
            (r, p, v) => p with { Notes = r.Convert.ToInt(v) switch { 1 => NotesOnPaper.AtEnd, 16 => NotesOnPaper.AsShown, VbaConstants.None => NotesOnPaper.None, _ => throw new VbaError(1004) } }, VbaType.Long),
        OfPage("PrintErrors", p => (int)p.Errors, (r, p, v) => p with { Errors = r.Convert.ToInt(v) is >= 0 and <= 3 and var n ? (ErrorsOnPaper)n : throw new VbaError(1004) }, VbaType.Long),
        OfPage("FirstPageNumber", p => p.FirstNumber ?? VbaConstants.Automatic, (r, p, v) => p with { FirstNumber = r.Convert.ToInt(v) switch { VbaConstants.Automatic => null, var n => n } }, VbaType.Long),
        OfPage("OddAndEvenPagesHeaderFooter", p => p.OtherEven, (r, p, v) => p with { OtherEven = r.Convert.ToBool(v) }, VbaType.Boolean),
        OfPage("DifferentFirstPageHeaderFooter", p => p.OtherFirst, (r, p, v) => p with { OtherFirst = r.Convert.ToBool(v) }, VbaType.Boolean),
        OfPage("ScaleWithDocHeaderFooter", p => p.EndsScale, (r, p, v) => p with { EndsScale = r.Convert.ToBool(v) }, VbaType.Boolean),
        OfPage("AlignMarginsHeaderFooter", p => p.EndsAlign, (r, p, v) => p with { EndsAlign = r.Convert.ToBool(v) }, VbaType.Boolean),
        .. EndParts.Select(e => Ends(e.Name, e.Header, e.Part)),
        Get("EvenPage", (_, o) => new VbaPart(PaperPage!, new VbaSheet(((VbaPart)o).Sheet), 2), gives: "Page"),
        Get("FirstPage", (_, o) => new VbaPart(PaperPage!, new VbaSheet(((VbaPart)o).Sheet), 1), gives: "Page"),

        // ---- How large ----
        Property("Zoom", (r, o) => r.FitOf(((VbaPart)o).Sheet) is { IsOn: false } f ? f.Scale : false, (r, o, v) => r.Fit(((VbaPart)o).Sheet, f => v is false ? f with { IsOn = true } : f with { IsOn = false, Scale = r.Convert.ToInt(v) is >= 10 and <= 400 and var n ? n : throw new VbaError(1004) })),
        Property("FitToPagesWide", (r, o) => r.FitOf(((VbaPart)o).Sheet).Wide is { } n ? n : false, (r, o, v) => r.Fit(((VbaPart)o).Sheet, f => f with { Wide = PagesOf(r, v) })),
        Property("FitToPagesTall", (r, o) => r.FitOf(((VbaPart)o).Sheet).Tall is { } n ? n : false, (r, o, v) => r.Fit(((VbaPart)o).Sheet, f => f with { Tall = PagesOf(r, v) })),

        // ---- Which cells ----
        // Several of them are divided by the sign of the language, as Excel says it.
        Property("PrintArea", (r, o) => string.Join(r.Book.Culture.TwoLetterISOLanguageName == "en" ? "," : ";", PageOf(o).AllAreas.Select(a => AddressOf(a, true, true))), (r, o, v) =>
        {
            var sheet = ((VbaPart)o).Sheet;
            var text = v is false ? "" : r.Convert.ToText(v).Trim();
            var cells = text.Length == 0 ? null : r.RangeOf(text, sheet);
            if (cells is not null && (cells.Sheet != sheet || cells.Areas.Count > 100))
            {
                throw new VbaError(1004);
            }
            SetPage(r, o, p => p.Print(cells?.Areas ?? []));
        }, VbaType.String),
        Property("PrintTitleRows", (_, o) => PageOf(o).TitleRows is var (first, last) ? AddressOf(new Area(first, 0, last, A1.MaxCols - 1), true, true) : "", (r, o, v) => SetPage(r, o, p => p with { TitleRows = TitlesFrom(r, ((VbaPart)o).Sheet, v, true) }), VbaType.String),
        Property("PrintTitleColumns", (_, o) => PageOf(o).TitleCols is var (first, last) ? AddressOf(new Area(0, first, A1.MaxRows - 1, last), true, true) : "", (r, o, v) => SetPage(r, o, p => p with { TitleCols = TitlesFrom(r, ((VbaPart)o).Sheet, v, false) }), VbaType.String),

        // How finely the printer works is its own business: it is recorded by Excel each time, and says nothing here.
        Usual("PrintQuality", 600, (_, _) => true),
        Usual("Draft", false, IsNo),
    ]);

    /// <summary>Into how many pages it has to fit; null when that is left to the length of the list. Nought is only understood while Excel has not looked at it yet.</summary>
    private static int? PagesOf(VbaRunner r, object? v) => v is false ? null : r.Convert.ToInt(v) switch { >= 1 and <= 32_767 and var n => n, 0 when r.Settings.GetValueOrDefault("PrintCommunication", true) is false => null, _ => throw new VbaError(1004) };

    /// <summary>The first page, or the even ones, when they have headers and footers of their own.</summary>
    public static readonly VbaClass PaperPage = new VbaClass("Page").With(EndParts.Select((e, i) => Get(e.Name, (_, o) => new VbaPart(HeaderFooter!, new VbaSheet(((VbaPart)o).Sheet), ((VbaPart)o).Number * 10 + i), gives: "HeaderFooter")));

    private static string EndOf(PageSettings p, int number) => (number / 10, EndParts[number % 10].Header) switch { (1, true) => p.FirstHeader, (1, _) => p.FirstFooter, (_, true) => p.EvenHeader, _ => p.EvenFooter };

    public static readonly VbaClass HeaderFooter = new VbaClass("HeaderFooter").With(
        Property("Text", (_, o) => HeaderCode.Split(EndOf(PageOf(o), ((VbaPart)o).Number))[EndParts[((VbaPart)o).Number % 10].Part], (r, o, v) => SetPage(r, o, p =>
        {
            var number = ((VbaPart)o).Number;
            var (_, header, part) = EndParts[number % 10];
            var code = Said(r.Convert.ToText(v), EndOf(p, number), part);
            return (number / 10, header) switch { (1, true) => p with { FirstHeader = code }, (1, _) => p with { FirstFooter = code }, (_, true) => p with { EvenHeader = code }, _ => p with { EvenFooter = code } };
        }), VbaType.String));

    // ---- Where pages begin ----

    /// <summary>
    /// Only what is certain: a new page can be begun and taken away. How many there are Excel itself says wrong as long as it does not show them, so that is not answered.
    /// </summary>
    private static VbaClass Breaks(string name, bool rows) => new VbaClass(name).With(
        Do("Add Before", (r, o, a) =>
        {
            var before = a[0] as VbaRange ?? throw new VbaError(1004);
            var (sheet, at) = (((VbaPart)o).Sheet, before.Area);
            if (before.Sheet != sheet || (rows ? at.Row1 : at.Col1) == 0)
            {
                throw new VbaError(1004);
            }
            Break(r, sheet, at, rows, true);
        }));

    public static readonly VbaClass HPageBreaks = Breaks("HPageBreaks", true), VPageBreaks = Breaks("VPageBreaks", false);

    private static void Break(VbaRunner r, Sheet sheet, Area at, bool rows, bool on)
    {
        r.Editor.BreakPage(sheet, at, rows, on);
        r.Touch(sheet, Area.Of(0, 0));
    }

    private static IEnumerable<VbaMember> OfPaper() =>
    [
        Get("PageSetup", (_, o) => new VbaPart(PageSetup!, o), gives: "PageSetup"),
        Get("HPageBreaks", (_, o) => new VbaPart(HPageBreaks!, o), gives: "HPageBreaks"),
        Get("VPageBreaks", (_, o) => new VbaPart(VPageBreaks!, o), gives: "VPageBreaks"),
        Do("ResetAllPageBreaks", (r, o, _) =>
        {
            r.Editor.ClearBreaks(On(o));
            r.Touch(On(o), Area.Of(0, 0));
        }),
        // Only the dotted lines on the screen of Excel; here they are a view of their own.
        Setting("DisplayPageBreaks", false),
    ];

    private static VbaMember PageBreakOfCells() => OfCells("PageBreak", (_, c) =>
    {
        var rows = c.By == VbaBy.Rows || c.Area.IsWholeRows;
        Lines(c, c.Area, rows);
        var all = PageBreaks.Of(c.Sheet);
        return (rows ? all.Rows.Contains(c.Area.Row1) : all.Cols.Contains(c.Area.Col1)) ? Manual : VbaConstants.None;
    }, (r, c, v) =>
    {
        var rows = c.By == VbaBy.Rows || c.Area.IsWholeRows;
        var on = r.Convert.ToInt(v) switch { Manual => true, VbaConstants.None or VbaConstants.Automatic => false, _ => throw new VbaError(1004) };
        if (Lines(c, c.Area, rows) is var a && on && (rows ? a.Row1 : a.Col1) == 0)
        {
            throw new VbaError(1004);
        }
        Break(r, c.Sheet, rows ? a with { Row2 = a.Row1 } : a with { Col2 = a.Col1 }, rows, on);
    });

    private const int Manual = -4135;

    // ---- The window ----

    private static VbaMember OfWindow(string name, Func<VbaRunner, Sheet, object?> get, Action<VbaRunner, Sheet, object?> put, VbaType type = VbaType.Variant) => Property(name, (r, _) => get(r, r.Active), (r, _, v) =>
    {
        put(r, r.Active, v);
        r.Touch(r.Active, Area.Of(0, 0));
    }, type);

    public static readonly VbaClass Window = new VbaClass("Window").With(
        OfWindow("FreezePanes", (_, s) => s is not { FrozenRows: 0, FrozenCols: 0 }, (r, s, v) => r.Hold(s, r.Convert.ToBool(v)), VbaType.Boolean),
        OfWindow("SplitRow", (r, s) => r.SplitOf(s).Rows, (r, s, v) => r.Split(s, Lines(r, v), r.SplitOf(s).Cols), VbaType.Long),
        OfWindow("SplitColumn", (r, s) => r.SplitOf(s).Cols, (r, s, v) => r.Split(s, r.SplitOf(s).Rows, Lines(r, v)), VbaType.Long),
        OfWindow("Split", (r, s) => r.SplitOf(s) != (0, 0), (r, s, v) =>
        {
            if (!r.Convert.ToBool(v))
            {
                r.Split(s, 0, 0);
            }
            else if (r.SplitOf(s) == (0, 0))
            {
                // Above and to the left of the active cell; in the corner Excel would divide what is in sight into halves.
                var at = r.SelectionOn(s).Active.Area;
                r.Split(s, at.Row1, at is { Row1: 0, Col1: 0 } ? throw VbaRunner.Unsupported("Split") : at.Col1);
            }
        }, VbaType.Boolean),
        OfWindow("View", (_, s) => (int)s.ViewAs + 1, (r, s, v) => r.Editor.LookAt(s, r.Convert.ToInt(v) is >= 1 and <= 3 and var n ? (ViewKind)(n - 1) : throw new VbaError(1004)), VbaType.Long),
        OfWindow("DisplayGridlines", (_, s) => s.ShowGridLines, (r, s, v) => r.Editor.ShowGridLines(s, r.Convert.ToBool(v)), VbaType.Boolean),
        // How large the letters are is up to the one who has to read them: it is remembered, and changes nothing.
        OfWindow("Zoom", (r, s) => r.ZoomOf(s), (r, s, v) => r.Zooms[(s, s.ViewAs)] = v is bool ? throw VbaRunner.Unsupported("Zoom = True") : r.Convert.ToDouble(v) is >= 10 and <= 400 and var z ? z : throw new VbaError(1004)),
        View("ScrollRow", 1), View("ScrollColumn", 1),
        Usual("DisplayHeadings", true, (r, v) => r.Convert.ToBool(v)),
        Do("SmallScroll Down? Up? ToRight? ToLeft?", (_, _, _) => { }),
        Do("LargeScroll Down? Up? ToRight? ToLeft?", (_, _, _) => { }),
        Do("Activate", (r, _, _) => r.BringToFront(r.Book)));

    private static int Lines(VbaRunner r, object? v) => r.Convert.ToInt(v) is >= 0 and < 1000 and var n ? n : throw new VbaError(1004);

    /// <summary>Where the user looks is left to them.</summary>
    private static VbaMember View(string name, object usual) => Property(name, (_, _) => usual, (_, _, _) => { });

    private static IEnumerable<VbaMember> OfMeasures() =>
    [
        Call("InchesToPoints Inches", (r, _, a) => r.Number(a[0]) * Inch, VbaType.Double),
        Call("CentimetersToPoints Centimeters", (r, _, a) => r.Number(a[0]) * Inch / 2.54, VbaType.Double),
        Setting("PrintCommunication", true),
    ];
}
