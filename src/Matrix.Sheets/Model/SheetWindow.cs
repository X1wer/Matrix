// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;

namespace Matrix.Sheets.Model;

/// <summary>How a sheet is looked at.</summary>
public enum ViewKind
{
    Normal,

    /// <summary>Cells, with the places where pages begin; what is not printed is grey.</summary>
    Breaks,

    /// <summary>Sheets of paper with their margins, headers and footers.</summary>
    Pages,
}

/// <summary>A window that is cut into parts, each of which scrolls on its own.</summary>
/// <param name="Down">How much of the sheet is above the cut, in 1/96 inch at 100%; 0 when nothing is cut in that direction.</param>
/// <param name="Across">The same to the left of the other cut.</param>
public sealed record WindowCut(double Down, double Across)
{
    /// <summary>Larger than any screen.</summary>
    public const double Most = 20_000;

    /// <summary>The same as far as anybody could see it: files give it in whole twentieths of a point.</summary>
    public static bool IsSame(WindowCut? a, WindowCut? b) => a is null || b is null ? a is null && b is null : Math.Abs(a.Down - b.Down) < 0.25 && Math.Abs(a.Across - b.Across) < 0.25;
}

/// <summary>
/// What a file says about the window of a sheet: the way it is looked at, what stays in sight, where the window is cut, and the zoom of each view. The rules were
/// found by measuring (Excel 2024, 2026-12-28), see "Views" in docs/ARCHITECTURE.md.
/// </summary>
internal static class SheetWindow
{
    /// <summary>Twentieths of a point in 1/96 inch.</summary>
    private const double Twips = 15;

    private static string SlotOf(ViewKind kind) => kind switch { ViewKind.Breaks => "zoomScaleSheetLayoutView", ViewKind.Pages => "zoomScalePageLayoutView", _ => "zoomScaleNormal" };

    private static string? NameOf(ViewKind kind) => kind switch { ViewKind.Breaks => "pageBreakPreview", ViewKind.Pages => "pageLayout", _ => null };

    private static string Text(double v) => v.ToString(CultureInfo.InvariantCulture);

    private static int Whole(double zoom) => (int)Math.Round(Math.Clamp(zoom, 0.1, 4) * 100);

    public static bool IsHeld(XElement? pane) => (string?)pane?.Attribute("state") is "frozen" or "frozenSplit";

    public static ViewKind KindOf(XElement? view) => (string?)view?.Attribute("view") switch
    {
        "pageBreakPreview" => ViewKind.Breaks,
        // With rows held at the top Excel shows such a sheet in the usual way.
        "pageLayout" when !IsHeld(view!.Element(view.Name.Namespace + "pane")) => ViewKind.Pages,
        _ => ViewKind.Normal,
    };

    /// <summary>The zoom of a view, 1 = 100%; null when the file does not say it.</summary>
    public static double? ZoomOf(XElement? view, ViewKind kind)
    {
        double? Of(string name) => double.TryParse((string?)view?.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v is >= 10 and <= 400 ? v / 100 : null;
        return kind == KindOf(view) ? Of("zoomScale") ?? 1 : Of(SlotOf(kind));
    }

    /// <summary>
    /// The room Excel's own row numbers and column letters take: it counts a cut from the edge of the window, with them. Within a few pixels, more cannot be
    /// known here: they go by the font of the workbook.
    /// </summary>
    private static (double Width, double Height) HeadsOf(Sheet sheet, double zoom, int lowest)
    {
        var digits = Math.Max(3, (lowest + 1).ToString(CultureInfo.InvariantCulture).Length);
        var line = sheet.DefaultRowHeight * 96 / 72;
        return zoom == 1 ? ((digits * 7) + 5, Math.Round(line)) : (Math.Round(((digits * 7.4) + 5) * zoom), Math.Max(9, Math.Round(line * zoom * 0.965)));
    }

    /// <summary>The last row in sight, about: the row numbers become wider with it.</summary>
    private static int LowestOf(XElement view)
    {
        const int Seen = 25;
        int Of(XElement? e) => A1.TryCell((string?)e?.Attribute("topLeftCell") ?? "", out var row, out _) ? row : 0;
        return Math.Max(Of(view), Of(view.Element(view.Name.Namespace + "pane"))) + Seen;
    }

    public static WindowCut? CutOf(Sheet sheet, XElement? view, double zoom)
    {
        if (view?.Element(view.Name.Namespace + "pane") is not { } pane || IsHeld(pane))
        {
            return null;
        }
        var heads = HeadsOf(sheet, zoom, LowestOf(view));
        double Of(string name, double head) => double.TryParse((string?)pane.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? Math.Clamp(((v / Twips) - head) / zoom, 1, WindowCut.Most) : 0;
        var cut = new WindowCut(Of("ySplit", heads.Height), Of("xSplit", heads.Width));
        return cut is { Down: 0, Across: 0 } ? null : cut;
    }

    /// <summary>Everything is one part again; the cells that were selected stay so.</summary>
    public static void Join(XElement view)
    {
        var n = view.Name.Namespace;
        var pane = view.Element(n + "pane");
        var active = (string?)pane?.Attribute("activePane") ?? "topLeft";
        if (IsHeld(pane) && KindOf(view) == ViewKind.Normal && (string?)view.Attribute("view") is not null)
        {
            // It asked for sheets of paper as well, which cannot be with rows held at the top: it goes on as it was seen.
            view.SetAttributeValue("view", null);
        }
        pane?.Remove();
        var all = view.Elements(n + "selection").ToList();
        var kept = all.Find(s => ((string?)s.Attribute("pane") ?? "topLeft") == active) ?? all.FirstOrDefault();
        foreach (var s in all.Where(s => s != kept))
        {
            s.Remove();
        }
        kept?.SetAttributeValue("pane", null);
    }

    /// <summary>Writes where the window is cut.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="view">What the file says about its window.</param>
    /// <param name="cut">Where; null to make it whole again.</param>
    /// <param name="zoom">The zoom it is looked at with.</param>
    public static void SetCut(Sheet sheet, XElement view, WindowCut? cut, double zoom)
    {
        var n = view.Name.Namespace;
        var pane = view.Element(n + "pane");
        if (cut is null)
        {
            Join(view);
            return;
        }
        // What the part above goes on showing, the one below does too, until somebody scrolls it.
        var first = (string?)pane?.Attribute("topLeftCell") ?? (string?)view.Attribute("topLeftCell") ?? "A1";
        if (IsHeld(pane))
        {
            Join(view);
            pane = null;
        }
        if (pane is null)
        {
            view.AddFirst(pane = new XElement(n + "pane"));
        }
        pane.SetAttributeValue("topLeftCell", first);
        var heads = HeadsOf(sheet, zoom, LowestOf(view));
        object? At(double size, double head) => size <= 0 ? null : Text(Math.Round(((Math.Min(size, WindowCut.Most) * zoom) + head) * Twips));
        pane.SetAttributeValue("xSplit", At(cut.Across, heads.Width));
        pane.SetAttributeValue("ySplit", At(cut.Down, heads.Height));
        pane.SetAttributeValue("state", null);
        SetActive(view, pane, cut.Down > 0 && (string?)pane.Attribute("activePane") is "bottomLeft" or "bottomRight", cut.Across > 0 && (string?)pane.Attribute("activePane") is "topRight" or "bottomRight");
        // Parts that are no longer there have nothing selected.
        view.Elements(n + "selection").Where(s => !PartsOf(cut).Contains((string?)s.Attribute("pane") ?? "topLeft")).Remove();
    }

    private static IEnumerable<string> PartsOf(WindowCut cut) =>
        cut switch { { Down: > 0, Across: > 0 } => ["topLeft", "bottomLeft", "topRight", "bottomRight"], { Down: > 0 } => ["topLeft", "bottomLeft"], _ => ["topLeft", "topRight"] };

    private static void SetActive(XElement view, XElement pane, bool low, bool right)
    {
        var name = (low, right) switch { (true, true) => "bottomRight", (true, _) => "bottomLeft", (_, true) => "topRight", _ => null };
        if ((string?)pane.Attribute("activePane") == (name ?? "topLeft"))
        {
            return;
        }
        // Where there was no cut yet, what is selected belongs to the part that has the keyboard now.
        var before = (string?)pane.Attribute("activePane");
        pane.SetAttributeValue("activePane", name);
        var n = view.Name.Namespace;
        var own = view.Elements(n + "selection").ToList();
        if (own.Count == 1 && (string?)own[0].Attribute("pane") == before)
        {
            own[0].SetAttributeValue("pane", name);
        }
    }

    /// <summary>Another way of looking at the sheet; every one keeps its zoom.</summary>
    public static void SetKind(XElement view, ViewKind kind)
    {
        var before = KindOf(view);
        var zoom = ZoomOf(view, before)!.Value;
        view.SetAttributeValue(SlotOf(before), Text(Whole(zoom)));
        // The usual zoom of the view with the breaks is 60% where nothing is said.
        var now = ZoomOf(view, kind) ?? (kind == ViewKind.Breaks ? 0.6 : 1);
        if (kind == ViewKind.Pages && IsHeld(view.Element(view.Name.Namespace + "pane")))
        {
            Join(view);
        }
        view.SetAttributeValue("view", NameOf(kind));
        view.SetAttributeValue("zoomScale", Whole(now) == 100 ? null : Text(Whole(now)));
        if (kind == ViewKind.Normal)
        {
            SetSlot(view, kind, now);
        }
    }

    /// <summary>The zoom a view is to have when somebody comes back to it. What is usual is not written down.</summary>
    private static void SetSlot(XElement view, ViewKind of, double zoom) =>
        view.SetAttributeValue(SlotOf(of), Whole(zoom) == 100 && (of == ViewKind.Pages || of == ViewKind.Normal && KindOf(view) == ViewKind.Normal) ? null : Text(Whole(zoom)));

    /// <summary>Selection, scrolling and zoom as the user has left them, so that the file opens there.</summary>
    public static void SetPlace(Sheet s, XElement view, SheetView last)
    {
        var n = view.Name.Namespace;
        var kind = KindOf(view);
        var cut = s.Cut;
        foreach (var (of, zoom) in last.Zooms ?? new Dictionary<ViewKind, double>())
        {
            if (of != kind)
            {
                SetSlot(view, of, zoom);
            }
        }
        var percent = Whole(last.Zoom);
        view.SetAttributeValue("zoomScale", percent == 100 ? null : percent);
        SetSlot(view, kind, last.Zoom);
        if (kind != ViewKind.Normal && view.Attribute("zoomScaleNormal") is null)
        {
            view.SetAttributeValue("zoomScaleNormal", 100);
        }
        var pane = view.Element(n + "pane");
        static string? First(CellPos at) => at == default ? null : at.ToString();
        if (pane is null)
        {
            view.SetAttributeValue("topLeftCell", First(last.TopLeft));
        }
        else if (IsHeld(pane))
        {
            pane.SetAttributeValue("topLeftCell", s.BehindFrozen(last.TopLeft).ToString());
            // Where nothing is frozen, both parts begin with the same line, and the view says which.
            view.SetAttributeValue("topLeftCell", First(new CellPos(s.FrozenRows > 0 ? s.ViewTopLeft.Row : last.TopLeft.Row, s.FrozenCols > 0 ? s.ViewTopLeft.Col : last.TopLeft.Col)));
        }
        else if (cut is not null)
        {
            var wide = LowestOf(view);
            view.SetAttributeValue("topLeftCell", First(last.First));
            pane.SetAttributeValue("topLeftCell", last.TopLeft.ToString());
            SetActive(view, pane, last.IsLow && cut.Down > 0, last.IsRight && cut.Across > 0);
            if (Whole(s.Zoom) != percent || HeadsOf(s, 1, wide) != HeadsOf(s, 1, LowestOf(view)))
            {
                // It is kept in the pixels of the screen: with another zoom the same rows need another place.
                SetCut(s, view, cut, percent / 100.0);
            }
        }
        var active = (string?)pane?.Attribute("activePane") is var name && name == "topLeft" ? null : name;
        var selection = view.Elements(n + "selection").FirstOrDefault(x => ((string?)x.Attribute("pane") ?? "topLeft") == (active ?? "topLeft"));
        if (selection is null)
        {
            selection = new XElement(n + "selection", active is null ? null : new XAttribute("pane", active));
            // That of the first part stands before the others.
            if ((active is null ? pane : view.Elements(n + "selection").LastOrDefault() ?? pane) is { } before)
            {
                before.AddAfterSelf(selection);
            }
            else
            {
                view.AddFirst(selection);
            }
        }
        selection.SetAttributeValue("activeCell", last.Active.ToString());
        selection.SetAttributeValue("activeCellId", null);
        selection.SetAttributeValue("sqref", A1.Range(last.Selection.Contains(last.Active) ? last.Selection : s.MergeAt(last.Active.Row, last.Active.Col) ?? Area.Of(last.Active.Row, last.Active.Col)));
    }
}
