// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using XText = Matrix.Sheets.Files.XText;

namespace Matrix.Sheets.Editing;

/// <summary>Where the notes go on paper.</summary>
public enum NotesOnPaper
{
    None,

    /// <summary>In a list on pages of their own, after the sheet.</summary>
    AtEnd,

    /// <summary>Where they lie on the sheet; only those that are always shown there.</summary>
    AsShown,
}

/// <summary>What is printed in place of errors such as #N/A.</summary>
public enum ErrorsOnPaper { Shown, Blank, Dash, NotAvailable }

/// <summary>How a sheet is printed. The lengths are in inches, as in the file.</summary>
public sealed record PageSettings
{
    /// <summary>Windows' number of the paper size; 9 is A4.</summary>
    public int Paper { get; init; } = 9;

    public bool Landscape { get; init; }

    /// <summary>The sheet is made smaller so that all its columns fit on the page, or on <see cref="Wide"/> pages side by side.</summary>
    public bool FitWidth { get; init; }

    /// <summary>With <see cref="FitWidth"/>: everything on one page, or on <see cref="Tall"/> pages under each other.</summary>
    public bool FitHeight { get; init; }

    public int Wide { get; init; } = 1;

    public int Tall { get; init; } = 1;

    /// <summary>In percent, when the sheet is not fitted.</summary>
    public int Scale { get; init; } = 100;

    public double Left { get; init; } = 0.7;

    public double Right { get; init; } = 0.7;

    public double Top { get; init; } = 0.75;

    public double Bottom { get; init; } = 0.75;

    /// <summary>From the edge of the paper to the header.</summary>
    public double HeaderAt { get; init; } = 0.3;

    public double FooterAt { get; init; } = 0.3;

    public bool GridLines { get; init; }

    public bool Headings { get; init; }

    public bool Center { get; init; }

    public bool CenterDown { get; init; }

    /// <summary>Header and footer in Excel's notation ("&amp;CPage &amp;P"), see <see cref="HeaderCode"/>.</summary>
    public string Header { get; init; } = "";

    public string Footer { get; init; } = "";

    /// <summary>The first page of all that is printed has a header and a footer of its own.</summary>
    public bool OtherFirst { get; init; }

    public string FirstHeader { get; init; } = "";

    public string FirstFooter { get; init; } = "";

    /// <summary>So has every second page.</summary>
    public bool OtherEven { get; init; }

    public string EvenHeader { get; init; } = "";

    public string EvenFooter { get; init; } = "";

    /// <summary>Header and footer become smaller together with the sheet.</summary>
    public bool EndsScale { get; init; } = true;

    /// <summary>They begin at the margins of the sheet; otherwise three quarters of an inch from the edge.</summary>
    public bool EndsAlign { get; init; } = true;

    /// <summary>Only this area is printed; when there are several, the one around them all.</summary>
    public Area? PrintArea { get; init; }

    /// <summary>The areas when there are several ("A1:B5,D10:E12"), each of which begins a page; otherwise null.</summary>
    public string? PrintAreas { get; init; }

    /// <summary>Rows repeated at the top of every page.</summary>
    public (int First, int Last)? TitleRows { get; init; }

    /// <summary>Columns repeated at the left of every page.</summary>
    public (int First, int Last)? TitleCols { get; init; }

    public NotesOnPaper Notes { get; init; }

    public ErrorsOnPaper Errors { get; init; }

    /// <summary>Without backgrounds, and everything written in black.</summary>
    public bool Plain { get; init; }

    /// <summary>The number of the first page; null to go on counting from the sheet before.</summary>
    public int? FirstNumber { get; init; }

    /// <summary>Pages are counted from left to right first, not downwards.</summary>
    public bool OverThenDown { get; init; }

    /// <summary>The areas to be printed; none when that is the whole sheet.</summary>
    public IReadOnlyList<Area> AllAreas => PrintArea is not { } one ? [] : PrintAreas is { } list && A1.Ranges(list.Replace(',', ' ')) is { Count: > 0 } several ? several : [one];

    /// <summary>The same, with other areas to be printed.</summary>
    public PageSettings Print(IReadOnlyList<Area> areas) => this with
    {
        PrintArea = areas.Count == 0 ? null : new Area(areas.Min(a => a.Row1), areas.Min(a => a.Col1), areas.Max(a => a.Row2), areas.Max(a => a.Col2)),
        PrintAreas = areas.Count < 2 ? null : string.Join(',', areas.Select(a => A1.Range(a))),
    };

    /// <summary>The paper's width and height in inches, lying down included.</summary>
    public (double Width, double Height) Size
    {
        get
        {
            var (w, h) = Paper switch
            {
                1 or 2 => (8.5, 11.0),
                5 => (8.5, 14.0),
                3 => (11.0, 17.0),
                4 => (17.0, 11.0),
                6 => (5.5, 8.5),
                7 => (7.25, 10.5),
                20 => (4.125, 9.5),
                8 => Metric(297, 420),
                11 => Metric(148, 210),
                // The Japanese B sizes: the numbers of Windows mean those.
                12 => Metric(257, 364),
                13 => Metric(182, 257),
                27 => Metric(110, 220),
                28 => Metric(162, 229),
                29 => Metric(324, 458),
                30 => Metric(229, 324),
                31 => Metric(114, 162),
                33 => Metric(250, 353),
                34 => Metric(176, 250),
                66 => Metric(420, 594),
                70 => Metric(105, 148),
                _ => Metric(210, 297),
            };
            return Landscape ? (h, w) : (w, h);
        }
    }

    private static (double, double) Metric(double width, double height) => (width / 25.4, height / 25.4);

    public static PageSettings Of(Sheet sheet)
    {
        static double Number(XElement? e, string name, double missing) => double.TryParse((string?)e?.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : missing;
        XElement? setup = sheet.Element("pageSetup"), margins = sheet.Element("pageMargins"), options = sheet.Element("printOptions"), hf = sheet.Element("headerFooter");
        var fit = Sheet.Flag(sheet.Element("sheetPr")?.Element(sheet.N + "pageSetUpPr"), "fitToPage", false);
        List<Area> printed = [];
        (int, int)? titles = null, sides = null;
        foreach (var n in sheet.Book.Names.Where(n => n.Scope == sheet && n.IsBuiltIn))
        {
            var areas = n.Tree is null ? [] : Areas(n.Tree).Select(a => a.At(0, 0)).OfType<Area>().ToList();
            if (n.Name.Equals("_xlnm.Print_Area", StringComparison.OrdinalIgnoreCase) && areas.Count > 0)
            {
                printed = areas;
            }
            else if (n.Name.Equals("_xlnm.Print_Titles", StringComparison.OrdinalIgnoreCase))
            {
                titles = areas.Where(a => a.IsWholeRows && !a.IsWholeCols).Select(a => ((int, int)?)(a.Row1, a.Row2)).FirstOrDefault();
                sides = areas.Where(a => a.IsWholeCols && !a.IsWholeRows).Select(a => ((int, int)?)(a.Col1, a.Col2)).FirstOrDefault();
            }
        }
        string Ends(string name) => hf?.Element(sheet.N + name)?.Value is { } text ? XText.Decode(text) : "";
        // What cannot be meant would leave no room on the paper.
        double Margin(string name, double usual) => Number(margins, name, usual) is >= 0 and <= 40 and var inches ? inches : usual;
        int Pages(string name) => (int)Math.Clamp(Number(setup, name, 1), 1, 32_767);
        return new PageSettings
        {
            // Excel writes zeros when it had no printer to ask: they mean what is usual.
            Paper = Number(setup, "paperSize", 9) is >= 1 and <= 200 and var paper ? (int)paper : 9,
            Landscape = (string?)setup?.Attribute("orientation") == "landscape",
            FitWidth = fit && Number(setup, "fitToWidth", 1) > 0,
            FitHeight = fit && Number(setup, "fitToHeight", 1) > 0,
            Wide = fit ? Pages("fitToWidth") : 1,
            Tall = fit ? Pages("fitToHeight") : 1,
            Scale = Number(setup, "scale", 100) is > 0 and var scale ? (int)Math.Clamp(scale, 10, 400) : 100,
            Left = Margin("left", 0.7),
            Right = Margin("right", 0.7),
            Top = Margin("top", 0.75),
            Bottom = Margin("bottom", 0.75),
            HeaderAt = Margin("header", 0.3),
            FooterAt = Margin("footer", 0.3),
            GridLines = Sheet.Flag(options, "gridLines", false),
            Headings = Sheet.Flag(options, "headings", false),
            Center = Sheet.Flag(options, "horizontalCentered", false),
            CenterDown = Sheet.Flag(options, "verticalCentered", false),
            Header = Ends("oddHeader"),
            Footer = Ends("oddFooter"),
            OtherFirst = Sheet.Flag(hf, "differentFirst", false),
            FirstHeader = Ends("firstHeader"),
            FirstFooter = Ends("firstFooter"),
            OtherEven = Sheet.Flag(hf, "differentOddEven", false),
            EvenHeader = Ends("evenHeader"),
            EvenFooter = Ends("evenFooter"),
            EndsScale = Sheet.Flag(hf, "scaleWithDoc", true),
            EndsAlign = Sheet.Flag(hf, "alignWithMargins", true),
            TitleRows = titles,
            TitleCols = sides,
            Notes = (string?)setup?.Attribute("cellComments") switch { "atEnd" => NotesOnPaper.AtEnd, "asDisplayed" => NotesOnPaper.AsShown, _ => NotesOnPaper.None },
            Errors = (string?)setup?.Attribute("errors") switch { "blank" => ErrorsOnPaper.Blank, "dash" => ErrorsOnPaper.Dash, "NA" => ErrorsOnPaper.NotAvailable, _ => ErrorsOnPaper.Shown },
            Plain = Sheet.Flag(setup, "blackAndWhite", false),
            FirstNumber = Sheet.Flag(setup, "useFirstPageNumber", false) ? (int)Math.Clamp(Number(setup, "firstPageNumber", 1) is var first && first > int.MaxValue ? first - 4_294_967_296 : first, int.MinValue, int.MaxValue) : null,
            OverThenDown = (string?)setup?.Attribute("pageOrder") == "overThenDown",
        }.Print(printed);
    }

    private static IEnumerable<AreaNode> Areas(Node node) => node switch
    {
        AreaNode a => [a],
        BinaryNode b => Areas(b.Left).Concat(Areas(b.Right)),
        ParenNode p => Areas(p.Arg),
        _ => [],
    };
}

/// <summary>The places where the user of a file wants a new page to begin: the rows and columns it begins with.</summary>
public sealed record PageBreaks(IReadOnlyList<int> Rows, IReadOnlyList<int> Cols)
{
    public bool IsEmpty => Rows.Count + Cols.Count == 0;

    public int Count => Rows.Count + Cols.Count;

    public static PageBreaks Of(Sheet sheet)
    {
        int[] In(string name, int most) => [.. (sheet.Element(name)?.Elements(sheet.N + "brk") ?? []).Select(b => int.TryParse((string?)b.Attribute("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : 0).Where(i => i > 0 && i < most).Distinct().Order()];
        return new PageBreaks(In("rowBreaks", A1.MaxRows), In("colBreaks", A1.MaxCols));
    }
}

public sealed partial class Editor
{
    /// <summary>Excel takes a file with more of them for damaged.</summary>
    public const int MaxBreaks = 1_000;

    /// <summary>Lets a new page begin with the first row (or column) of an area, or takes away the breaks inside it.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="area">The rows or columns.</param>
    /// <param name="rows">Rows, not columns.</param>
    /// <param name="on">False takes the breaks away: at the beginning of the area and inside it.</param>
    public void BreakPage(Sheet sheet, Area area, bool rows, bool on)
    {
        CheckWorksheet(sheet);
        using var note = Note(sheet, area, () => new PageBreakStep(rows, on));
        var (first, last) = rows ? (area.Row1, area.Row2) : (area.Col1, area.Col2);
        if (on && first == 0)
        {
            throw new EditRefusedException(rows ? "refused.breakFirstRow" : "refused.breakFirstCol");
        }
        var now = PageBreaks.Of(sheet) is var b && rows ? b.Rows : b.Cols;
        var then = on ? now.Append(first).Distinct().Order().ToList() : now.Where(i => i < first || i > last).ToList();
        if (then.Count == now.Count)
        {
            note?.Keep();
            return;
        }
        if (then.Count > MaxBreaks)
        {
            throw new EditRefusedException("refused.breaksMany", MaxBreaks);
        }
        Do(on ? "undo.break" : "undo.unbreak", sheet, area, () => SetBreaks(sheet, rows, then));
    }

    /// <summary>Lets a page begin somewhere else: earlier or later than now. It need not be a break somebody has set; from now on it is one. Those it is moved over are gone.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="rows">Rows, not columns.</param>
    /// <param name="from">The row or column the page begins with now.</param>
    /// <param name="to">The one it is to begin with.</param>
    /// <param name="scale">In percent: how small everything has to be printed so that the page before has room for more; null to leave it as it is.</param>
    public void MoveBreak(Sheet sheet, bool rows, int from, int to, int? scale = null)
    {
        CheckWorksheet(sheet);
        using var note = Note(sheet, [], () => new MoveBreakStep(rows, from, to) { Scale = scale });
        if (to <= 0)
        {
            throw new EditRefusedException(rows ? "refused.breakFirstRow" : "refused.breakFirstCol");
        }
        to = Math.Min(to, (rows ? A1.MaxRows : A1.MaxCols) - 1);
        var now = PageBreaks.Of(sheet) is var b && rows ? b.Rows : b.Cols;
        var (low, high) = (Math.Min(from, to), Math.Max(from, to));
        var then = now.Where(i => i < low || i > high).Append(to).Order().ToList();
        var page = PageSettings.Of(sheet);
        var scaled = scale is { } percent && !page.FitWidth && !page.FitHeight ? page with { Scale = Math.Clamp(percent, 10, 400) } : page;
        if (from == to && now.Contains(to) && scaled == page)
        {
            note?.Keep();
            return;
        }
        if (then.Count > MaxBreaks)
        {
            throw new EditRefusedException("refused.breaksMany", MaxBreaks);
        }
        Do("undo.moveBreak", sheet, Area.Of(0, 0), () =>
        {
            SetBreaks(sheet, rows, then);
            SetPage(sheet, scaled);
        });
    }

    /// <summary>Takes away every page break somebody has set on a sheet.</summary>
    public void ClearBreaks(Sheet sheet)
    {
        using var note = Note(sheet, [], () => new ClearBreaksStep());
        if (PageBreaks.Of(sheet).IsEmpty)
        {
            note?.Keep();
            return;
        }
        Do("undo.unbreak", sheet, Area.Of(0, 0), () =>
        {
            SetBreaks(sheet, true, []);
            SetBreaks(sheet, false, []);
        });
    }

    /// <summary>The same for several sheets, as one step to undo.</summary>
    public void ClearBreaks(IReadOnlyList<Sheet> sheets)
    {
        var some = sheets.Where(s => s.IsWorksheet && !PageBreaks.Of(s).IsEmpty).ToList();
        if (some.Count < 2 || Recorder is not null)
        {
            some.ForEach(ClearBreaks);
            return;
        }
        Do("undo.unbreak", some[0], Area.Of(0, 0), () => some.ForEach(ClearBreaks));
    }

    private void SetBreaks(Sheet sheet, bool rows, IReadOnlyList<int> at)
    {
        var (name, most) = rows ? ("rowBreaks", A1.MaxCols - 1) : ("colBreaks", A1.MaxRows - 1);
        var n = sheet.N;
        var old = sheet.Element(name)?.Elements(n + "brk").GroupBy(e => (string?)e.Attribute("id") ?? "").ToDictionary(g => g.Key, g => g.First()) ?? [];
        XElement Break(int i)
        {
            var id = i.ToString(CultureInfo.InvariantCulture);
            return old.TryGetValue(id, out var known) ? new XElement(known) : new XElement(n + "brk", new XAttribute("id", id), new XAttribute("max", most), new XAttribute("man", 1));
        }
        var all = at.Select(Break).ToList();
        Book.SetXml(sheet, name, all.Count == 0 ? null : new XElement(n + name, new XAttribute("count", all.Count), new XAttribute("manualBreakCount", all.Count(e => Sheet.Flag(e, "man", false))), all));
    }

    /// <summary>The same change for several sheets, as one step to undo.</summary>
    public void SetPages(IReadOnlyList<(Sheet Sheet, PageSettings Page)> pages)
    {
        var changed = pages.Where(p => PageSettings.Of(p.Sheet) != p.Page).ToList();
        if (changed.Count < 2)
        {
            changed.ForEach(p => SetPage(p.Sheet, p.Page));
            return;
        }
        if (Recorder is not null)
        {
            // In a recording every sheet has a line of its own; for the user it is one step all the same.
            Book.History.Run("undo.page", () => changed.ForEach(p => SetPage(p.Sheet, p.Page)), new Place(changed[0].Sheet, Area.Of(0, 0)));
            return;
        }
        Do("undo.page", changed[0].Sheet, Area.Of(0, 0), () => changed.ForEach(p => SetPage(p.Sheet, p.Page)));
    }

    public void SetPage(Sheet sheet, PageSettings page)
    {
        using var note = Note(sheet, [], () => new PageStep(page));
        var old = PageSettings.Of(sheet);
        if (old == page)
        {
            note?.Keep();
            return;
        }
        Do("undo.page", sheet, Area.Of(0, 0), () =>
        {
            var n = sheet.N;
            XElement Copy(string name) => sheet.Element(name) is { } e ? new XElement(e) : new XElement(n + name);
            var setup = Copy("pageSetup");
            setup.SetAttributeValue("paperSize", page.Paper);
            setup.SetAttributeValue("orientation", page.Landscape ? "landscape" : "portrait");
            setup.SetAttributeValue("scale", page.FitWidth || page.FitHeight || page.Scale == 100 ? null : page.Scale);
            foreach (var zero in new[] { "copies", "horizontalDpi", "verticalDpi" }.Where(x => (string?)setup.Attribute(x) == "0"))
            {
                // What Excel writes without a printer is against its own rules.
                setup.SetAttributeValue(zero, null);
            }
            if (page.FitWidth || page.FitHeight)
            {
                static object? Pages(bool fits, int count) => !fits ? 0 : count == 1 ? null : count;
                setup.SetAttributeValue("fitToWidth", Pages(page.FitWidth, page.Wide));
                setup.SetAttributeValue("fitToHeight", Pages(page.FitHeight, page.Tall));
            }
            setup.SetAttributeValue("cellComments", page.Notes switch { NotesOnPaper.AtEnd => "atEnd", NotesOnPaper.AsShown => "asDisplayed", _ => null });
            setup.SetAttributeValue("errors", page.Errors switch { ErrorsOnPaper.Blank => "blank", ErrorsOnPaper.Dash => "dash", ErrorsOnPaper.NotAvailable => "NA", _ => null });
            setup.SetAttributeValue("blackAndWhite", page.Plain ? 1 : null);
            setup.SetAttributeValue("pageOrder", page.OverThenDown ? "overThenDown" : null);
            if (page.FirstNumber != old.FirstNumber)
            {
                setup.SetAttributeValue("firstPageNumber", page.FirstNumber is { } first ? unchecked((uint)first) : null);
                setup.SetAttributeValue("useFirstPageNumber", page.FirstNumber is null ? null : 1);
            }
            if (page.Paper != old.Paper || page.Landscape != old.Landscape)
            {
                // The printer's own settings hold the old paper; they would win.
                setup.SetAttributeValue(Sheet.RelNs + "id", null);
            }
            Book.SetXml(sheet, "pageSetup", setup);

            var margins = Copy("pageMargins");
            foreach (var (name, value) in new[] { ("left", page.Left), ("right", page.Right), ("top", page.Top), ("bottom", page.Bottom), ("header", page.HeaderAt), ("footer", page.FooterAt) })
            {
                margins.SetAttributeValue(name, Invariant(value));
            }
            Book.SetXml(sheet, "pageMargins", margins);

            var options = Copy("printOptions");
            options.SetAttributeValue("gridLines", page.GridLines ? 1 : null);
            options.SetAttributeValue("headings", page.Headings ? 1 : null);
            options.SetAttributeValue("horizontalCentered", page.Center ? 1 : null);
            options.SetAttributeValue("verticalCentered", page.CenterDown ? 1 : null);
            Book.SetXml(sheet, "printOptions", options.HasAttributes ? options : null);

            var hf = Copy("headerFooter");
            foreach (var (name, on) in new[] { ("differentFirst", page.OtherFirst), ("differentOddEven", page.OtherEven) })
            {
                hf.SetAttributeValue(name, on ? 1 : null);
            }
            foreach (var (name, on) in new[] { ("scaleWithDoc", page.EndsScale), ("alignWithMargins", page.EndsAlign) })
            {
                hf.SetAttributeValue(name, on ? null : 0);
            }
            // In the order the file must have them.
            var ends = new[] { ("oddHeader", page.Header), ("oddFooter", page.Footer), ("evenHeader", page.EvenHeader), ("evenFooter", page.EvenFooter), ("firstHeader", page.FirstHeader), ("firstFooter", page.FirstFooter) };
            hf.Elements().Where(e => ends.Any(x => x.Item1 == e.Name.LocalName)).Remove();
            hf.AddFirst(ends.Where(x => x.Item2.Length > 0).Select(x => new XElement(n + x.Item1, XText.Encode(x.Item2))));
            Book.SetXml(sheet, "headerFooter", hf.HasElements || hf.HasAttributes ? hf : null);

            var p = Copy("sheetPr");
            var fit = new XElement(p.Element(n + "pageSetUpPr") ?? new XElement(n + "pageSetUpPr"));
            p.Element(n + "pageSetUpPr")?.Remove();
            fit.SetAttributeValue("fitToPage", page.FitWidth || page.FitHeight ? 1 : null);
            if (fit.HasAttributes)
            {
                p.Add(fit);
            }
            Book.SetXml(sheet, "sheetPr", p.HasElements || p.HasAttributes ? p : null);

            var prefix = Printer.SheetPrefix(new SheetSpec(sheet.Name));
            if (page.PrintArea != old.PrintArea || page.PrintAreas != old.PrintAreas)
            {
                SetBuiltIn(sheet, "_xlnm.Print_Area", page.PrintArea is null ? null : string.Join(',', page.AllAreas.Select(a => prefix + A1.AbsRange(a))));
            }
            if (page.TitleRows != old.TitleRows || page.TitleCols != old.TitleCols)
            {
                // The columns come first, as Excel writes them.
                string[] titles = [.. page.TitleCols is { } c ? [$"{prefix}${A1.Col(c.First)}:${A1.Col(c.Last)}"] : (string[])[], .. page.TitleRows is { } t ? [$"{prefix}${t.First + 1}:${t.Last + 1}"] : (string[])[]];
                SetBuiltIn(sheet, "_xlnm.Print_Titles", titles.Length > 0 ? string.Join(',', titles) : null);
            }
        });
    }
}
