// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>How a sheet is printed. The lengths are in inches, as in the file.</summary>
public sealed record PageSettings
{
    /// <summary>Windows' number of the paper size; 9 is A4.</summary>
    public int Paper { get; init; } = 9;

    public bool Landscape { get; init; }

    /// <summary>The sheet is made smaller so that all its columns fit on the page.</summary>
    public bool FitWidth { get; init; }

    /// <summary>With <see cref="FitWidth"/>: everything on one page.</summary>
    public bool FitHeight { get; init; }

    /// <summary>In percent, when the sheet is not fitted.</summary>
    public int Scale { get; init; } = 100;

    public double Left { get; init; } = 0.7;

    public double Right { get; init; } = 0.7;

    public double Top { get; init; } = 0.75;

    public double Bottom { get; init; } = 0.75;

    public bool GridLines { get; init; }

    public bool Headings { get; init; }

    public bool Center { get; init; }

    /// <summary>Header and footer in Excel's notation ("&amp;CPage &amp;P").</summary>
    public string Header { get; init; } = "";

    public string Footer { get; init; } = "";

    /// <summary>Only this area is printed.</summary>
    public Area? PrintArea { get; init; }

    /// <summary>Rows repeated at the top of every page.</summary>
    public (int First, int Last)? TitleRows { get; init; }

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
                8 => (297 / 25.4, 420 / 25.4),
                11 => (148 / 25.4, 210 / 25.4),
                12 or 13 => (182 / 25.4, 257 / 25.4),
                _ => (210 / 25.4, 297 / 25.4),
            };
            return Landscape ? (h, w) : (w, h);
        }
    }

    public static PageSettings Of(Sheet sheet)
    {
        static double Number(XElement? e, string name, double missing) => double.TryParse((string?)e?.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : missing;
        XElement? setup = sheet.Element("pageSetup"), margins = sheet.Element("pageMargins"), options = sheet.Element("printOptions"), hf = sheet.Element("headerFooter");
        var fit = Sheet.Flag(sheet.Element("sheetPr")?.Element(sheet.N + "pageSetUpPr"), "fitToPage", false);
        Area? area = null;
        (int, int)? titles = null;
        foreach (var n in sheet.Book.Names.Where(n => n.Scope == sheet && n.IsBuiltIn))
        {
            // Several areas are printed as the one around them all.
            var areas = n.Tree is null ? [] : Areas(n.Tree).Select(a => a.At(0, 0)).OfType<Area>().ToList();
            if (n.Name.Equals("_xlnm.Print_Area", StringComparison.OrdinalIgnoreCase) && areas.Count > 0)
            {
                area = new Area(areas.Min(a => a.Row1), areas.Min(a => a.Col1), areas.Max(a => a.Row2), areas.Max(a => a.Col2));
            }
            else if (n.Name.Equals("_xlnm.Print_Titles", StringComparison.OrdinalIgnoreCase) && areas.Find(a => a.IsWholeRows) is { Rows: > 0 } rows && rows.IsWholeRows)
            {
                titles = (rows.Row1, rows.Row2);
            }
        }
        return new PageSettings
        {
            Paper = (int)Number(setup, "paperSize", 9),
            Landscape = (string?)setup?.Attribute("orientation") == "landscape",
            FitWidth = fit && Number(setup, "fitToWidth", 1) > 0,
            FitHeight = fit && Number(setup, "fitToHeight", 1) > 0,
            Scale = (int)Math.Clamp(Number(setup, "scale", 100), 10, 400),
            Left = Number(margins, "left", 0.7),
            Right = Number(margins, "right", 0.7),
            Top = Number(margins, "top", 0.75),
            Bottom = Number(margins, "bottom", 0.75),
            GridLines = Sheet.Flag(options, "gridLines", false),
            Headings = Sheet.Flag(options, "headings", false),
            Center = Sheet.Flag(options, "horizontalCentered", false),
            Header = hf?.Element(sheet.N + "oddHeader")?.Value ?? "",
            Footer = hf?.Element(sheet.N + "oddFooter")?.Value ?? "",
            PrintArea = area,
            TitleRows = titles,
        };
    }

    private static IEnumerable<AreaNode> Areas(Node node) => node switch
    {
        AreaNode a => [a],
        BinaryNode b => Areas(b.Left).Concat(Areas(b.Right)),
        ParenNode p => Areas(p.Arg),
        _ => [],
    };
}

public sealed partial class Editor
{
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
            setup.SetAttributeValue("fitToWidth", page.FitWidth || page.FitHeight ? page.FitWidth ? null : 0 : setup.Attribute("fitToWidth")?.Value);
            setup.SetAttributeValue("fitToHeight", page.FitWidth || page.FitHeight ? page.FitHeight ? null : 0 : setup.Attribute("fitToHeight")?.Value);
            if (page.Paper != old.Paper || page.Landscape != old.Landscape)
            {
                // The printer's own settings hold the old paper; they would win.
                setup.SetAttributeValue(Sheet.RelNs + "id", null);
            }
            Book.SetXml(sheet, "pageSetup", setup);

            var margins = Copy("pageMargins");
            foreach (var (name, value) in new[] { ("left", page.Left), ("right", page.Right), ("top", page.Top), ("bottom", page.Bottom) })
            {
                margins.SetAttributeValue(name, Invariant(value));
            }
            foreach (var name in new[] { "header", "footer" }.Where(x => margins.Attribute(x) is null))
            {
                margins.SetAttributeValue(name, "0.3");
            }
            Book.SetXml(sheet, "pageMargins", margins);

            var options = Copy("printOptions");
            options.SetAttributeValue("gridLines", page.GridLines ? 1 : null);
            options.SetAttributeValue("headings", page.Headings ? 1 : null);
            options.SetAttributeValue("horizontalCentered", page.Center ? 1 : null);
            Book.SetXml(sheet, "printOptions", options.HasAttributes ? options : null);

            if (page.Header != old.Header || page.Footer != old.Footer)
            {
                var hf = Copy("headerFooter");
                hf.Elements().Where(e => e.Name.LocalName is "oddHeader" or "oddFooter").Remove();
                if (page.Footer.Length > 0)
                {
                    hf.AddFirst(new XElement(n + "oddFooter", page.Footer));
                }
                if (page.Header.Length > 0)
                {
                    hf.AddFirst(new XElement(n + "oddHeader", page.Header));
                }
                Book.SetXml(sheet, "headerFooter", hf.HasElements ? hf : null);
            }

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
            if (page.PrintArea != old.PrintArea)
            {
                SetBuiltIn(sheet, "_xlnm.Print_Area", page.PrintArea is { } a ? prefix + A1.AbsRange(a) : null);
            }
            if (page.TitleRows != old.TitleRows)
            {
                SetBuiltIn(sheet, "_xlnm.Print_Titles", page.TitleRows is { } t ? $"{prefix}${t.First + 1}:${t.Last + 1}" : null);
            }
        });
    }
}
