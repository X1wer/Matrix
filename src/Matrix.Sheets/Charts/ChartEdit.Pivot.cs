// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.Charts;

/// <summary>A pivot table as its charts are to show it.</summary>
/// <param name="Points">Its series, points and results.</param>
/// <param name="Sheet">The sheet it is on.</param>
/// <param name="Name">What it is called.</param>
/// <param name="Body">Its cells.</param>
internal sealed record PivotView(PivotPoints Points, Sheet Sheet, string Name, Area Body)
{
    /// <summary>The series and points the charts have been made for, with the numbers of now; null when these are the same.</summary>
    public (IReadOnlyList<PivotEnd> Series, IReadOnlyList<PivotEnd> Points)? Before { get; init; }

    /// <summary>The cell the heading of a chart was taken from, when that was the name of the only value.</summary>
    public (int Row, int Col)? OldValueCell { get; init; }

    /// <summary>The table had several values before.</summary>
    public bool HadSeveral { get; init; }

    /// <summary>The definition of the table, which remembers the looks of what is not shown at the moment.</summary>
    public XElement? Definition { get; init; }

    public static PivotView Of(PivotTable table) => new(table.Understand().Points, table.Sheet, table.Name, table.Body) { Definition = table.Xml };
}

/// <summary>
/// Charts that show a pivot table. The file names the table ("pivotSource"), and every series the cells of a column of it, totals and all; what is remembered beside these addresses is what is
/// really drawn. So the pictures come from there, and it is written anew whenever the table is. Looks belong to items: the table keeps a list of them ("chartFormats"), and an item that comes back has its
/// colour again, here and in Excel.
/// </summary>
internal sealed partial class ChartEdit
{
    private const long ValuesField = 4294967294;

    /// <summary>Stands for an item that is folded away.</summary>
    private const int NoItem = 1048832;

    // ---- A new one ----

    /// <summary>Fills an empty chart with what a pivot table shows.</summary>
    /// <param name="title">Its heading; empty for none, null for the name of the only value.</param>
    /// <param name="number">By this the table tells the looks of its charts apart.</param>
    public void Fill(ChartForm form, PivotView view, string? title, int number)
    {
        var points = view.Points;
        var few = points.Points.Count <= 24;
        var series = new List<XElement>();
        for (var i = 0; i < points.Series.Count; i++)
        {
            var s = new XElement(C + "ser", V("idx", i), V("order", i));
            Look(s, form, Accent(i), few);
            Point(s, form.Kind, view, i);
            series.Add(s);
        }
        Tie(view, number);
        Fill(form, series, points.Points.Count, true, false);
        if (title is null)
        {
            LinkTitle(view);
        }
        else
        {
            SetTitle(title);
        }
    }

    // ---- Which table ----

    /// <summary>The element that ties a chart to a pivot table; null for all other charts, and for what is hardly a chart.</summary>
    internal static XElement? TieOf(XElement space) => space.Name.Namespace == C && Chart.Child(space, "chart") is { } root && Chart.Child(root, "plotArea") is not null ? Chart.Child(space, "pivotSource") : null;

    private bool IsTied => TieOf(space) is not null;

    /// <summary>
    /// The pivot table a chart is tied to; null when it is tied to none, or to one that is not there. The file says "[Book.xlsx]Sheet!Table", without any quotes. Where the sheet has got another name
    /// and nobody has told the chart, the addresses of its series still say where the table is.
    /// </summary>
    internal static PivotTable? TableOf(XElement space, Workbook book)
    {
        if (TieOf(space) is not { } tie || Chart.Child(tie, "name")?.Value is not { Length: > 0 } name)
        {
            return null;
        }
        foreach (var t in book.Sheets.SelectMany(s => s.Pivots.All))
        {
            if (name.EndsWith("]" + t.Sheet.Name + "!" + t.Name, StringComparison.OrdinalIgnoreCase))
            {
                return t;
            }
        }
        var shown = space.Descendants(C + "val").Select(v => ChartData.Source(v)).OfType<XElement>().Select(r => Chart.Child(r, "f")?.Value).FirstOrDefault(f => f is not null);
        return shown is not null && Parser.TryParse(shown.Trim(), FormulaSyntax.InFile, 0, 0, out var tree) && tree is AreaNode { Sheet: { Book: null, Last: null } on } a && a.At(0, 0) is { } area && book.FindSheet(on.Name) is { } sheet
            ? sheet.Pivots.All.FirstOrDefault(t => t.Body.Overlaps(area) && name.EndsWith("!" + t.Name, StringComparison.OrdinalIgnoreCase)) : null;
    }

    /// <summary>A chart as its pivot table is now: the same object when there is nothing to be changed, or the table is not understood.</summary>
    internal static XElement Current(XElement space, Sheet home)
    {
        if (TableOf(space, home.Book) is not { IsUnderstood: true } table)
        {
            return space;
        }
        var now = new XElement(space);
        new ChartEdit(now, home).Fit(PivotView.Of(table));
        return XNode.DeepEquals(now, space) ? space : now;
    }

    /// <summary>Ties a chart to a table.</summary>
    /// <param name="number">By this the table tells the looks of its charts apart.</param>
    internal void Tie(PivotView view, int number)
    {
        Drop(space, "pivotSource");
        Add(space, new XElement(C + "pivotSource", new XElement(C + "name", ""), V("fmtId", number)), SpaceOrder);
        NameTie(space, view.Sheet.Name, view.Name);
        Drop(space, "extLst");
        SetButtons(true);
    }

    internal static void NameTie(XElement space, string sheet, string table)
    {
        var name = Chart.Child(TieOf(space)!, "name")!;
        var tail = sheet + "!" + table;
        if (!name.Value.EndsWith("]" + tail, StringComparison.OrdinalIgnoreCase))
        {
            // Excel wants some file in front of it; which one does not matter.
            name.Value = (name.Value.StartsWith('[') && name.Value.IndexOf(']') is > 1 and var end ? name.Value[..(end + 1)] : "[Book1.xlsx]") + tail;
        }
    }

    internal static int NumberOf(XElement space) => TieOf(space) is { } tie ? Chart.Whole(tie, "fmtId") ?? 0 : -1;

    internal static void SetNumber(XElement space, int number) => Say(TieOf(space)!, "fmtId", number, ["name", "fmtId", "extLst"]);

    // ---- Buttons on the chart ----

    private static readonly XNamespace C14 = "http://schemas.microsoft.com/office/drawing/2007/8/2/chart";
    private static readonly XNamespace C16 = "http://schemas.microsoft.com/office/drawing/2014/chart";
    private static readonly string[] Zones = ["dropZoneFilter", "dropZoneCategories", "dropZoneData", "dropZoneSeries", "dropZonesVisible"];

    private static XElement? OptionsOf(XElement space) => Chart.Child(space, "extLst")?.Elements().SelectMany(e => e.Elements()).FirstOrDefault(e => e.Name == C14 + "pivotOptions");

    /// <summary>Which kinds of buttons stand on the chart: for the filters above the table, the names along the axis, the values, and the series.</summary>
    internal static (bool Filters, bool Points, bool Series) ButtonsOf(XElement space) => OptionsOf(space) is { } o && Chart.Flag(o, "dropZonesVisible", false)
        ? (Chart.Flag(o, "dropZoneFilter", false), Chart.Flag(o, "dropZoneCategories", false), Chart.Flag(o, "dropZoneSeries", false) || Chart.Child(Chart.Child(space, "chart")!, "legend") is null) : default;

    /// <summary>Whether the buttons are there.</summary>
    internal void SetButtons(bool shown)
    {
        var options = OptionsOf(space);
        if (options is null)
        {
            if (!shown)
            {
                return;
            }
            var list = Chart.Child(space, "extLst");
            if (list is null)
            {
                Add(space, list = new XElement(C + "extLst"), SpaceOrder);
            }
            list.Add(new XElement(C + "ext", new XAttribute("uri", "{781A3756-C4B2-4CAC-9D66-4F8BD8637D16}"), new XAttribute(XNamespace.Xmlns + "c14", C14), options = new XElement(C14 + "pivotOptions")));
            if (!list.Descendants(C16 + "pivotOptions16").Any())
            {
                list.Add(new XElement(C + "ext", new XAttribute("uri", "{E28EC0CA-F0BB-4C9C-879D-F8772B89E7AC}"), new XAttribute(XNamespace.Xmlns + "c16", C16), new XElement(C16 + "pivotOptions16", new XElement(C16 + "showExpandCollapseFieldButtons", new XAttribute("val", 1)))));
            }
        }
        foreach (var zone in Zones)
        {
            if (shown)
            {
                Put(options, new XElement(C14 + zone, new XAttribute("val", 1)), Zones);
            }
        }
        if (!shown)
        {
            Drop(options, "dropZonesVisible");
        }
    }

    // ---- The data ----

    private static ChartKind KindOf(XElement group) => group.Name.LocalName switch
    {
        "barChart" or "bar3DChart" => ChartKind.Column, "lineChart" or "line3DChart" => ChartKind.Line, "pieChart" or "pie3DChart" or "ofPieChart" => ChartKind.Pie, "doughnutChart" => ChartKind.Ring, "radarChart" => ChartKind.Radar,
        "surfaceChart" => ChartKind.Contour, "surface3DChart" => ChartKind.Surface, "stockChart" => ChartKind.Stock, _ => ChartKind.Area,
    };

    private static bool IsOfLines(XElement group) => group.Name.LocalName is "lineChart" or "scatterChart" || group.Name.LocalName == "radarChart" && Chart.Word(group, "radarStyle") != "filled";

    private static string? NameIn(XElement series) => ChartData.Source(Chart.Child(series, "tx")) is { } r && r.Descendants(C + "pt").FirstOrDefault() is { } p && Chart.Child(p, "v") is { } v ? Files.XText.Decode(v.Value) : null;

    private List<(XElement Group, XElement Xml)> InOrder() => [.. Groups.SelectMany(g => g.Elements(C + "ser").Select(s => (Group: g, Xml: s))).Select((s, i) => (s, i)).OrderBy(p => Chart.Whole(p.s.Xml, "order") ?? p.i).Select(p => p.s)];

    /// <summary>
    /// Brings the chart to what the table shows now. Series that stay keep all of their looks, whatever has come before or behind them; new ones are made like those beside them.
    /// </summary>
    public void Fit(PivotView view)
    {
        var now = view.Points;
        if (Groups.Count == 0)
        {
            return;
        }
        NameTie(space, view.Sheet.Name, view.Name);
        var olds = InOrder();
        if (now.Series.Count == 0)
        {
            // Nothing is left in the table: nor is there in the chart. The series wait with their looks and names for what comes back.
            olds.ForEach(o => Empty(o.Xml));
            return;
        }
        var wasEmpty = view.Before is { Series.Count: 0 };
        var had = view.Before is { Series: { Count: > 0 } before0 } ? before0 : now.Series;
        // By their places; where the file has more or fewer than the table had, by their names.
        var known = olds.Count == had.Count && !wasEmpty ? had.Select(h => (PivotEnd?)h).ToList() : ByName(olds, had);
        var chosen = new int[now.Series.Count];
        Array.Fill(chosen, -1);
        var free = Enumerable.Range(0, olds.Count).Where(i => known[i] is not null).ToList();
        foreach (var isLoose in (bool[])[false, true])
        {
            for (var i = 0; i < chosen.Length; i++)
            {
                if (chosen[i] < 0 && free.FindIndex(o => isLoose ? known[o]!.Loose == now.Series[i].Loose : known[o]!.Key == now.Series[i].Key) is >= 0 and var at)
                {
                    chosen[i] = free[at];
                    free.RemoveAt(at);
                }
            }
        }

        var numbers = chosen.Where(c => c >= 0).Select(c => Chart.Whole(olds[c].Xml, "idx") ?? c).ToHashSet();
        var first = Groups[0];
        var allLabelled = olds.Count > 0 && olds.All(o => LabelsOf(o.Xml) is not null);
        var made = new List<(XElement Group, XElement Xml)>();
        for (var i = 0; i < chosen.Length; i++)
        {
            var end = now.Series[i];
            if (chosen[i] >= 0)
            {
                made.Add(olds[chosen[i]]);
            }
            else
            {
                var number = 0;
                while (!numbers.Add(number))
                {
                    number++;
                }
                // Beside a line for the same value it is a line, too.
                var like = Enumerable.Range(0, olds.Count).FirstOrDefault(o => known[o]?.Of == end.Of && end.Of is not null, -1);
                var (group, sibling) = like >= 0 ? olds[like] : (first, olds.Find(o => o.Group == first).Xml ?? new XElement(C + "ser"));
                made.Add((group, Another(sibling, group, number, allLabelled)));
                Recall(made[^1].Xml, group, view, end, null);
            }
            Point(made[^1].Xml, KindOf(made[^1].Group), view, i, chosen[i] >= 0 && (end.Items.Count > 0 || known[chosen[i]] is { Items.Count: 0, Value: null }));
            Say(made[^1].Xml, "order", i, SeriesOrder(KindOf(made[^1].Group)));
        }
        if (view.Before is { } before)
        {
            FitPoints(before.Points, view, made);
            FitLegend(before.Points, now, chosen, made);
        }
        // They go where they stood: Excel has kinds with parts of their own before them.
        var places = Groups.ToDictionary(g => g, g => g.Element(C + "ser")?.ElementsBeforeSelf().LastOrDefault());
        foreach (var g in Groups)
        {
            g.Elements(C + "ser").Remove();
        }
        foreach (var (group, xml) in made)
        {
            if (places[group] is { } before1)
            {
                before1.AddAfterSelf(xml);
                places[group] = xml;
            }
            else
            {
                Add(group, xml, GroupOrder(KindOf(group)));
            }
        }
        Settle();
        FitTitle(view);
    }

    /// <summary>A series of which nothing is shown just now.</summary>
    private static void Empty(XElement s)
    {
        foreach (var cache in new[] { Chart.Child(s, "cat"), Chart.Child(s, "val") }.Select(ChartData.Source).OfType<XElement>().SelectMany(r => r.Elements()).Where(e => e.Name.LocalName.EndsWith("Cache", StringComparison.Ordinal)).ToList())
        {
            cache.Elements().Where(e => e.Name.LocalName is "pt" or "lvl").Remove();
            Chart.Child(cache, "ptCount")?.SetAttributeValue("val", 0);
        }
    }

    private static List<PivotEnd?> ByName(List<(XElement Group, XElement Xml)> series, IReadOnlyList<PivotEnd> ends)
    {
        var free = ends.ToList();
        return [.. series.Select(s =>
        {
            var at = NameIn(s.Xml) is { } name ? free.FindIndex(e => e.Name == name) : -1;
            var end = at < 0 ? null : free[at];
            if (at >= 0)
            {
                free.RemoveAt(at);
            }
            return end;
        })];
    }

    /// <summary>Groups of marks that have lost all of their series go; the axis on the right goes with the last one that stood at it.</summary>
    private void Settle()
    {
        var empty = Groups.Where(g => Chart.Child(g, "ser") is null).ToList();
        if (empty.Count == 0 || empty.Count == Groups.Count)
        {
            return;
        }
        var chart = Chart.Read(space, home.Book);
        empty.ForEach(g => g.Remove());
        if (chart is not null && chart.AxesOf(chart.Groups[0]) is not null && AxesOf(chart) is ({ } usual, { } other))
        {
            OnlyRightLeft(usual, other);
        }
        DropAxes();
    }

    /// <summary>When only what stood at the axis on the right is left, that belongs to the usual one now, which has the names.</summary>
    private void OnlyRightLeft((ChartAxis Along, ChartAxis Value) usual, (ChartAxis Along, ChartAxis Value) other)
    {
        if (Groups.Any(g => Ids(g).Contains(usual.Value.Id)))
        {
            return;
        }
        foreach (var g in Groups.Where(g => Ids(g).Contains(other.Value.Id)))
        {
            foreach (var id in g.Elements(C + "axId"))
            {
                id.SetAttributeValue("val", (string?)id.Attribute("val") == other.Value.Id ? usual.Value.Id : usual.Along.Id);
            }
        }
    }

    /// <summary>
    /// A file from a program in another language has other words for days, for true and false, and for the only result. They stay, as long as they mean the same: opening and saving a file is no reason to write it in the language of this program.
    /// </summary>
    /// <param name="may">Whether something may be called so, by its level and place.</param>
    private static void KeepWords(XElement? holder, XElement now, Func<int, int, string, bool> may)
    {
        static List<XElement> Levels(XElement? source) => source?.Descendants().FirstOrDefault(e => e.Name.LocalName is "strCache" or "multiLvlStrCache") is not { } cache ? [] : cache.Name.LocalName == "strCache" ? [cache] : [.. cache.Elements(C + "lvl")];
        var (had, has) = (Levels(ChartData.Source(holder)), Levels(now));
        for (var level = 0; level < has.Count && had.Count == has.Count; level++)
        {
            var words = new Dictionary<int, string>();
            foreach (var p in had[level].Elements(C + "pt"))
            {
                if (PivotSetup.Number(p, "idx") is { } at && Chart.Child(p, "v") is { } v)
                {
                    words.TryAdd(at, v.Value);
                }
            }
            foreach (var p in has[level].Elements(C + "pt"))
            {
                if (PivotSetup.Number(p, "idx") is { } at && Chart.Child(p, "v") is { } v && words.TryGetValue(at, out var word) && word != v.Value && may(level, at, Files.XText.Decode(word)))
                {
                    v.Value = word;
                }
            }
        }
    }

    /// <summary>Points a series to its column of the table, with what the table shows there.</summary>
    /// <param name="stays">It has been in the chart before.</param>
    private void Point(XElement s, ChartKind kind, PivotView view, int series, bool stays = false)
    {
        var (points, body, order) = (view.Points, view.Body, SeriesOrder(kind));
        var sheet = Printer.SheetPrefix(new SheetSpec(view.Sheet.Name));
        XElement Texts(string name, IReadOnlyList<IReadOnlyList<string?>> levels, Area area)
        {
            XElement?[] Written(IReadOnlyList<string?> texts) => [.. texts.Select((t, i) => t is null ? null : new XElement(C + "pt", new XAttribute("idx", i), new XElement(C + "v", Files.XText.Encode(t))))];
            var count = V("ptCount", levels[0].Count);
            return levels.Count == 1 ? new XElement(C + "strRef", new XElement(C + "f", sheet + A1.AbsRange(area)), new XElement(C + "strCache", count, Written(levels[0])))
                : new XElement(C + "multiLvlStrRef", new XElement(C + "f", sheet + A1.AbsRange(area)), new XElement(C + "multiLvlStrCache", count, levels.Select(l => new XElement(C + "lvl", Written(l)))));
        }
        var (name, names) = (Texts("tx", [[points.Series[series].Name]], points.NameArea(body, series)), Texts("cat", points.Levels, points.PointArea(body)));
        if (stays)
        {
            KeepWords(Chart.Child(s, "tx"), name, (_, _, word) => points.MayCall(series, word));
        }
        if (stays && view.Before is null)
        {
            KeepWords(Chart.Child(s, "cat"), names, points.MayName);
        }
        Refer(s, "tx", name, order);
        Refer(s, "cat", names, order);
        var values = Enumerable.Range(0, points.Points.Count).Select(p => (Value: points.Value(series, p), At: points.CellOf(body, series, p))).ToList();
        var formats = values.Select(v => view.Sheet.Book.Styles[view.Sheet.StyleAt(v.At.Row, v.At.Col)].Format).ToList();
        var common = formats.Count > 0 ? formats[0] : "General";
        Refer(s, "val", new XElement(C + "numRef", new XElement(C + "f", sheet + A1.AbsRange(points.ValueArea(body, series))), new XElement(C + "numCache", new XElement(C + "formatCode", common), V("ptCount", values.Count),
            values.Select((v, i) => v.Value.IsEmpty ? null : new XElement(C + "pt", new XAttribute("idx", i), formats[i] == common ? null : new XAttribute("formatCode", formats[i]), new XElement(C + "v", v.Value.IsNumber ? N(v.Value.Number) : "#N/A"))))), order);
    }

    private static void Refer(XElement s, string name, XElement now, string[] order)
    {
        if (Chart.Child(s, name) is not { } holder)
        {
            Put(s, new XElement(C + name, now), order);
        }
        else if (ChartData.Source(holder) is not { } old)
        {
            holder.RemoveNodes();
            holder.Add(now);
        }
        else if (!IsSame(old, now))
        {
            old.ReplaceWith(now);
        }
    }

    /// <summary>They say the same; numbers may be written with more or fewer digits.</summary>
    private static bool IsSame(XElement a, XElement b)
    {
        if (a.Name != b.Name)
        {
            return false;
        }
        if (!a.HasElements && !b.HasElements)
        {
            return (a.Value == b.Value || double.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(b.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && a.Parent?.Parent?.Name.LocalName == "numCache" && Math.Abs(x - y) <= 1e-14 * Math.Max(Math.Abs(x), Math.Abs(y)))
                && a.Attributes().Where(t => !t.IsNamespaceDeclaration).Select(t => (t.Name, t.Value)).SequenceEqual(b.Attributes().Where(t => !t.IsNamespaceDeclaration).Select(t => (t.Name, t.Value)));
        }
        static List<XElement> Parts(XElement e) => [.. e.Elements().Where(x => x.Name.LocalName != "extLst")];
        var (these, those) = (Parts(a), Parts(b));
        return these.Count == those.Count && (string?)a.Attribute("idx") == (string?)b.Attribute("idx") && (string?)a.Attribute("formatCode") == (string?)b.Attribute("formatCode") && these.Zip(those).All(p => IsSame(p.First, p.Second));
    }

    // ---- Points ----

    /// <summary>What was said of single points goes with their items.</summary>
    private void FitPoints(IReadOnlyList<PivotEnd> before, PivotView view, List<(XElement Group, XElement Xml)> series)
    {
        var now = view.Points.Points;
        if (before.Count == now.Count && before.Zip(now).All(p => p.First.Key == p.Second.Key))
        {
            return;
        }
        var places = PlacesOf(before, now);
        var came = Enumerable.Range(0, now.Count).Except(places.Where(p => p >= 0)).ToList();
        for (var i = 0; i < series.Count; i++)
        {
            var (group, s) = series[i];
            var order = SeriesOrder(KindOf(group));
            var single = s.Elements(C + "dPt").ToList();
            var wereAll = single.Count >= before.Count && before.Count > 0;
            foreach (var list in new[] { single, Chart.Child(s, "dLbls")?.Elements(C + "dLbl").ToList() ?? [] })
            {
                foreach (var p in list)
                {
                    if (Chart.Whole(p, "idx") is { } at && at < places.Length && places[at] >= 0)
                    {
                        Say(p, "idx", places[at], ["idx"]);
                    }
                    else
                    {
                        p.Remove();
                    }
                }
                // They stand in the order of their numbers.
                var sorted = list.Where(p => p.Parent is not null).OrderBy(p => Chart.Whole(p, "idx")).ToList();
                if (sorted.Count > 0)
                {
                    var holder = sorted[0].Parent!;
                    sorted.ForEach(p => p.Remove());
                    sorted.ForEach(p => Add(holder, p, holder == s ? order : LabelsOrder));
                }
            }
            foreach (var p in came)
            {
                Recall(s, group, view, view.Points.Series[i], p);
            }
            if (wereAll && s.Elements(C + "dPt").FirstOrDefault() is { } like)
            {
                // Where every slice has a colour of its own, a new one gets one that no other has.
                var used = s.Elements(C + "dPt").Select(AccentIn).ToHashSet();
                foreach (var p in came.Where(p => s.Elements(C + "dPt").All(d => Chart.Whole(d, "idx") != p)))
                {
                    var number = 0;
                    while (!used.Add(number))
                    {
                        number++;
                    }
                    var d = new XElement(like);
                    d.Elements().Where(e => e.Name.LocalName is "extLst" or "explosion").Remove();
                    Say(d, "idx", p, PointOrder);
                    Recolour(d, IsOfLines(group), number);
                    PutPoint(s, d, order);
                }
            }
        }
    }

    private static int[] PlacesOf(IReadOnlyList<PivotEnd> before, IReadOnlyList<PivotEnd> now)
    {
        var (byKey, byItems) = (new Dictionary<string, int>(), new Dictionary<string, int>());
        for (var i = 0; i < now.Count; i++)
        {
            byKey.TryAdd(now[i].Key, i);
            byItems.TryAdd(now[i].Loose, i);
        }
        var taken = new HashSet<int>();
        var places = before.Select(b => byKey.TryGetValue(b.Key, out var at) && taken.Add(at) ? at : -1).ToArray();
        for (var i = 0; i < places.Length; i++)
        {
            places[i] = places[i] < 0 && byItems.TryGetValue(before[i].Loose, out var at) && taken.Add(at) ? at : places[i];
        }
        return places;
    }

    private static void PutPoint(XElement s, XElement point, string[] order)
    {
        var number = Chart.Whole(point, "idx");
        s.Elements(C + "dPt").Where(d => Chart.Whole(d, "idx") == number).Remove();
        if (s.Elements(C + "dPt").LastOrDefault(e => Chart.Whole(e, "idx") < number) is { } before)
        {
            before.AddAfterSelf(point);
        }
        else if (Chart.Child(s, "dPt") is { } next)
        {
            next.AddBeforeSelf(point);
        }
        else
        {
            Add(s, point, order);
        }
    }

    /// <summary>Entries of the list of colours the user has taken out are named by their numbers.</summary>
    private void FitLegend(IReadOnlyList<PivotEnd> before, PivotPoints now, int[] chosen, List<(XElement Group, XElement Xml)> series)
    {
        if (Chart.Child(Root, "legend") is not { } legend || legend.Elements(C + "legendEntry").ToList() is not { Count: > 0 } entries)
        {
            return;
        }
        var isOfPoints = series.Count == 1 && Chart.Flag(series[0].Group, "varyColors", false) || KindOf(series[0].Group) is ChartKind.Pie or ChartKind.Ring;
        var places = isOfPoints ? PlacesOf(before, now.Points) : null;
        foreach (var e in entries)
        {
            var at = Chart.Whole(e, "idx") ?? -1;
            var to = places is not null ? places.ElementAtOrDefault(at) is >= 0 and var p && at < places.Length ? p : -1 : Array.IndexOf(chosen, at);
            if (to < 0)
            {
                e.Remove();
            }
            else
            {
                Say(e, "idx", to, ["idx"]);
            }
        }
    }

    // ---- The heading ----

    /// <summary>
    /// A heading taken from the name of the only value follows it. With several values there is none, for the series are called after them; it comes back when a single one is left.
    /// </summary>
    private void FitTitle(PivotView view)
    {
        var cell = view.Points.ValueCell(view.Body);
        var title = Chart.Child(Root, "title");
        if (title is null)
        {
            if (view.HadSeveral && cell is not null && !Chart.Flag(Root, "autoTitleDeleted", false))
            {
                LinkTitle(view);
            }
            return;
        }
        if (ChartData.Source(Chart.Child(title, "tx")) is not { } source || Chart.Child(source, "f")?.Value is not { } f || !Parser.TryParse(f.Trim(), FormulaSyntax.InFile, 0, 0, out var tree) || tree is not AreaNode { Sheet: { Book: null, Last: null } on } a
            || a.At(0, 0) is not { IsSingle: true } at || !string.Equals(on.Name, view.Sheet.Name, StringComparison.OrdinalIgnoreCase) || (at.Row1, at.Col1) != (view.OldValueCell ?? cell))
        {
            return;
        }
        if (cell is null)
        {
            title.Remove();
            Say(Root, "autoTitleDeleted", 0, RootOrder);
            return;
        }
        var now = TitleSource(view, cell.Value);
        if (!IsSame(source, now))
        {
            source.ReplaceWith(now);
        }
    }

    private static XElement TitleSource(PivotView view, (int Row, int Col) cell) => new(C + "strRef", new XElement(C + "f", Printer.SheetPrefix(new SheetSpec(view.Sheet.Name)) + A1.AbsRange(Area.Of(cell.Row, cell.Col))),
        new XElement(C + "strCache", V("ptCount", 1), new XElement(C + "pt", new XAttribute("idx", 0), new XElement(C + "v", Files.XText.Encode(view.Points.Layout.Setup.Values[0].Name)))));

    /// <summary>Heads the chart with the name of the only value of the table, wherever that stands; without one it has no heading.</summary>
    public void LinkTitle(PivotView view)
    {
        Drop(Root, "title");
        Say(Root, "autoTitleDeleted", 0, RootOrder);
        if (view.Points.ValueCell(view.Body) is { } cell)
        {
            Add(Root, new XElement(C + "title", new XElement(C + "tx", TitleSource(view, cell)), V("overlay", 0),
                new XElement(C + "txPr", new XElement(A + "bodyPr"), new XElement(A + "lstStyle"), new XElement(A + "p", new XElement(A + "pPr", new XElement(A + "defRPr", new XAttribute("sz", 1600), new XAttribute("b", 1))), new XElement(A + "endParaRPr", new XAttribute("lang", home.Book.Culture.Name))))), RootOrder);
        }
    }

    // ---- A series like another ----

    private static XElement Another(XElement sibling, XElement group, int number, bool labelled)
    {
        var s = new XElement(sibling);
        Drop(s, "dPt", "trendline", "errBars", "extLst");
        if (!labelled)
        {
            Drop(s, "dLbls");
        }
        Chart.Child(s, "dLbls")?.Elements(C + "dLbl").Remove();
        Say(s, "idx", number, SeriesOrder(KindOf(group)));
        Recolour(s, IsOfLines(group), number);
        return s;
    }

    /// <summary>Which of the usual colours a point has; −1 for one of its own.</summary>
    private static int AccentIn(XElement e)
    {
        var color = Chart.Child(e, "spPr") is { } look ? (Chart.Child(look, "solidFill") ?? (Chart.Child(look, "ln") is { } ln ? Chart.Child(ln, "solidFill") : null))?.Elements().FirstOrDefault() : null;
        for (var n = 0; color is not null && n < 54; n++)
        {
            if (XNode.DeepEquals(color, Accent(n).Elements().First()))
            {
                return n;
            }
        }
        return -1;
    }

    /// <summary>Gives the marks another of the usual colours; lines around them and shades stay as they are.</summary>
    private static void Recolour(XElement e, bool isOfLines, int number)
    {
        void Fill(XElement? holder, bool isMark)
        {
            if (holder?.Elements().FirstOrDefault(x => Fills.Contains(x.Name.LocalName) && x.Name.LocalName != "noFill") is not { } fill)
            {
                return;
            }
            var accents = fill.Descendants(A + "schemeClr").Where(c => ((string?)c.Attribute("val"))?.StartsWith("accent", StringComparison.Ordinal) == true).ToList();
            if (fill.Name.LocalName == "solidFill" ? isMark || accents.Count > 0 : accents.Count == 0 && isMark)
            {
                // What one can see through stays so.
                var now = Accent(number);
                now.Elements().First().Add(fill.Descendants(A + "alpha").Take(1).Select(a => new XElement(a)));
                fill.ReplaceWith(now);
                return;
            }
            foreach (var c in accents)
            {
                c.SetAttributeValue("val", "accent" + ((number % 6) + 1));
            }
        }
        var look = Chart.Child(e, "spPr");
        var line = look is null ? null : Chart.Child(look, "ln");
        Fill(look, !isOfLines);
        Fill(line, isOfLines);
        var marker = Chart.Child(e, "marker") is { } m ? Chart.Child(m, "spPr") : null;
        Fill(marker, true);
        Fill(marker is null ? null : Chart.Child(marker, "ln"), false);
    }

    // ---- What the table remembers of looks ----

    private static List<(long Field, int Item)> ReferencesOf(PivotEnd series, PivotEnd? point) =>
    [
        (ValuesField, series.Value ?? point?.Value ?? 0),
        .. series.Items.Concat(point?.Items ?? []).OrderBy(i => i.Field).Select(i => ((long)i.Field, i.Place < 0 ? NoItem : i.Place)),
    ];

    private static XElement? EntryOf(XElement? definition, int chart, List<(long Field, int Item)> references, bool isWhole) => definition is null ? null : Entries(definition, chart).FirstOrDefault(e => Sheet.Flag(e, "series", false) == isWhole && Said(e).SequenceEqual(references));

    private static IEnumerable<XElement> Entries(XElement definition, int chart) => (definition.Element(definition.Name.Namespace + "chartFormats")?.Elements() ?? []).Where(e => PivotSetup.Number(e, "chart") == chart);

    private static List<(long, int)> Said(XElement entry) => [.. entry.Descendants().Where(r => r.Name.LocalName == "reference").Select(r => (long.TryParse((string?)r.Attribute("field"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var f) ? f == PivotTable.Values ? ValuesField : f : -1,
        r.Elements().Where(x => x.Name.LocalName == "x").ToList() is [var x] ? PivotSetup.Number(x, "v") ?? 0 : -1)).OrderByDescending(r => r.Item1 == ValuesField).ThenBy(r => r.Item1)];

    private XElement? FormatWith(int number) => Chart.Child(Root, "pivotFmts")?.Elements(C + "pivotFmt").FirstOrDefault(f => Chart.Whole(f, "idx") == number);

    /// <summary>
    /// An item that comes back looks as it did. The first of the usual colours stands in the file for "whichever comes next", so that one is not taken for its own.
    /// </summary>
    private void Recall(XElement s, XElement group, PivotView view, PivotEnd series, int? point)
    {
        if (EntryOf(view.Definition, NumberOf(space), ReferencesOf(series, point is { } p ? view.Points.Points[p] : null), point is null) is not { } entry || PivotSetup.Number(entry, "format") is not { } number || FormatWith(number) is not { } format)
        {
            return;
        }
        var isOwn = IsOwn(format);
        var labels = Chart.Child(format, "dLbl") is { } l && LabelsIn(l) ? l : null;
        if (!isOwn && labels is null)
        {
            return;
        }
        var order = SeriesOrder(KindOf(group));
        if (point is { } at)
        {
            if (isOwn)
            {
                PutPoint(s, new XElement(C + "dPt", V("idx", at), IsOfLines(group) && Chart.Child(format, "marker") is { } m ? new XElement(m) : null, V("bubble3D", 0), Chart.Child(format, "spPr") is { } look ? new XElement(look) : null), order);
            }
            return;
        }
        if (isOwn)
        {
            foreach (var part in new[] { Chart.Child(format, "spPr"), IsOfLines(group) ? Chart.Child(format, "marker") : null }.OfType<XElement>())
            {
                Put(s, new XElement(part), order);
            }
        }
        if (labels is not null)
        {
            Put(s, new XElement(C + "dLbls", labels.Elements().Where(e => e.Name.LocalName is not ("idx" or "layout" or "tx" or "extLst")).Select(e => new XElement(e))), order);
        }
    }

    /// <summary>A look that is not one of the usual ones.</summary>
    private static bool IsOwn(XElement e) => new[] { Chart.Child(e, "spPr"), Chart.Child(e, "marker") }.OfType<XElement>().SelectMany(p => p.DescendantsAndSelf()).Any(x => x.Name.LocalName is "srgbClr" or "prstClr" or "sysClr" or "gradFill" or "pattFill" or "blipFill" or "prstDash" or "custDash"
        || x.Name.LocalName == "schemeClr" && (string?)x.Attribute("val") is { } c && (c.StartsWith("accent", StringComparison.Ordinal) ? c != "accent1" && e.Name.LocalName == "pivotFmt" : !c.StartsWith("tx", StringComparison.Ordinal) && !c.StartsWith("bg", StringComparison.Ordinal)));

    private static bool LabelsIn(XElement labels) => !Chart.Flag(labels, "delete", false) && ((string[])["showVal", "showPercent", "showCatName", "showSerName"]).Any(n => Chart.Flag(labels, n, false));

    /// <summary>
    /// Writes down in the table what is special about the looks of the chart, as Excel does it: that way they are not lost when an item goes and comes back, or Excel works out the table anew.
    /// </summary>
    /// <param name="definition">The table; it is changed.</param>
    public void TellLooks(XElement definition, PivotPoints now)
    {
        var chart = NumberOf(space);
        var series = InOrder();
        if (series.Count != now.Series.Count)
        {
            return;
        }
        for (var i = 0; i < series.Count; i++)
        {
            var (group, s) = series[i];
            Tell(definition, chart, ReferencesOf(now.Series[i], null), true, s, IsOfLines(group));
            foreach (var p in s.Elements(C + "dPt"))
            {
                if (Chart.Whole(p, "idx") is { } at && at < now.Points.Count)
                {
                    Tell(definition, chart, ReferencesOf(now.Series[i], now.Points[at]), false, p, IsOfLines(group));
                }
            }
        }
        if (PivotSetup.Number(definition, "chartFormat") is not { } count || count <= chart)
        {
            definition.SetAttributeValue("chartFormat", chart + 1);
        }
    }

    private void Tell(XElement definition, int chart, List<(long Field, int Item)> references, bool isWhole, XElement from, bool isOfLines)
    {
        var entry = EntryOf(definition, chart, references, isWhole);
        var isOwn = IsOwn(from);
        var labels = isWhole ? LabelsOf(from) : null;
        if (entry is null && !isOwn && labels is null)
        {
            return;
        }
        if (Chart.Child(Root, "pivotFmts") is not { } formats)
        {
            Add(Root, formats = new XElement(C + "pivotFmts"), RootOrder);
        }
        var number = PivotSetup.Number(entry, "format");
        var format = number is { } known ? FormatWith(known) : null;
        if (entry is null)
        {
            number = formats.Elements(C + "pivotFmt").Select(f => Chart.Whole(f, "idx") ?? 0).Concat(Entries(definition, chart).Select(e => PivotSetup.Number(e, "format") ?? 0)).DefaultIfEmpty(-1).Max() + 1;
            var n = definition.Name.Namespace;
            entry = new XElement(n + "chartFormat", new XAttribute("chart", chart), new XAttribute("format", number), isWhole ? new XAttribute("series", 1) : null,
                new XElement(n + "pivotArea", new XAttribute("type", "data"), new XAttribute("outline", 0), new XAttribute("fieldPosition", 0), new XElement(n + "references", new XAttribute("count", references.Count),
                    references.Select(r => new XElement(n + "reference", new XAttribute("field", r.Field), new XAttribute("count", 1), new XAttribute("selected", 0), new XElement(n + "x", new XAttribute("v", r.Item)))))));
            var list = definition.Element(n + "chartFormats") is { } there ? new XElement(there) : new XElement(n + "chartFormats");
            list.Add(entry);
            list.SetAttributeValue("count", list.Elements().Count());
            PivotWriter.Put(definition, list);
        }
        if (format is null)
        {
            formats.Add(format = new XElement(C + "pivotFmt", V("idx", number!.Value)));
        }
        string[] order = ["idx", "spPr", "txPr", "marker", "dLbl", "extLst"];
        // With one of the usual colours it is the program's again, whichever of them it is.
        var look = Chart.Child(from, "spPr");
        if (isOwn ? !IsLike(look, Chart.Child(format, "spPr")) : IsOwn(format))
        {
            Drop(format, "spPr");
            if (look is not null)
            {
                var copy = new XElement(look);
                if (!isOwn)
                {
                    var holder = new XElement(C + "x", copy);
                    Recolour(holder, isOfLines, 0);
                    copy.Remove();
                }
                Add(format, copy, order);
            }
        }
        if (isOfLines && Chart.Child(from, "marker") is { } marker && !IsLike(marker, Chart.Child(format, "marker")))
        {
            Put(format, new XElement(marker), order);
        }
        var had = Chart.Child(format, "dLbl");
        if (labels is not null)
        {
            var label = new XElement(C + "dLbl", V("idx", 0), labels.Elements().Where(e => e.Name.LocalName is not ("dLbl" or "extLst" or "showLeaderLines" or "leaderLines" or "delete")).Select(e => new XElement(e)));
            if (had is null || !LabelsIn(had) || !label.Elements().Where(e => e.Name.LocalName.StartsWith("show", StringComparison.Ordinal)).All(e => Chart.Word(had, e.Name.LocalName) == (string?)e.Attribute("val")))
            {
                Put(format, label, order);
            }
        }
        else if (isWhole && had is not null && LabelsIn(had))
        {
            foreach (var shown in had.Elements().Where(e => e.Name.LocalName.StartsWith("show", StringComparison.Ordinal)))
            {
                shown.SetAttributeValue("val", 0);
            }
        }
    }

    /// <summary>What the table remembers of one chart counts for another one, too.</summary>
    internal static void CopyLooks(XElement definition, int from, int to)
    {
        if (Entries(definition, from).Select(e => new XElement(e)).ToList() is { Count: > 0 } copies)
        {
            var list = definition.Element(definition.Name.Namespace + "chartFormats")!;
            copies.ForEach(c => c.SetAttributeValue("chart", to));
            list.Add(copies);
            list.SetAttributeValue("count", list.Elements().Count());
        }
        definition.SetAttributeValue("chartFormat", Math.Max(PivotSetup.Number(definition, "chartFormat") ?? 0, to + 1));
    }

    private static bool IsLike(XElement? a, XElement? b) => a is null ? b is null : b is not null && XNode.DeepEquals(a, b);

    // ---- Without the table ----

    /// <summary>
    /// The table goes, and the chart stays as an ordinary one with the numbers it has shown last. Excel does the same, but forgets the names of the points.
    /// </summary>
    /// <param name="cells">The cells of the table, when they stay: then the chart shows these.</param>
    public void Untie(PivotView? cells)
    {
        Drop(space, "pivotSource");
        Drop(Root, "pivotFmts");
        foreach (var options in space.Descendants().Where(e => e.Name == C14 + "pivotOptions" || e.Name == C16 + "pivotOptions16").Select(e => e.Parent!).ToList())
        {
            options.Remove();
        }
        space.Elements(C + "extLst").Where(e => !e.HasElements).Remove();
        var series = InOrder();
        cells = cells?.Points.Series.Count == series.Count ? cells : null;
        for (var i = 0; i < series.Count; i++)
        {
            var (group, s) = series[i];
            var order = SeriesOrder(KindOf(group));
            if (cells is not null && PointAtCells(s, cells, i, order))
            {
                continue;
            }
            if (NameIn(s) is { } name)
            {
                Put(s, new XElement(C + "tx", new XElement(C + "v", Files.XText.Encode(name))), order);
            }
            if (Chart.Child(s, "cat") is { } names && ChartData.Remembered(names) is { Count: > 0 } known)
            {
                Put(s, new XElement(C + "cat", Typed(known)), order);
            }
            if (Chart.Child(s, "val") is { } values && ChartData.Source(values) is { } source && Chart.Child(source, "numCache") is { } cache)
            {
                // Excel takes a file for damaged that has an error among typed numbers.
                Put(s, new XElement(C + "val", new XElement(C + "numLit", cache.Elements().Where(e => Chart.Child(e, "v")?.Value.StartsWith('#') != true).Select(e => new XElement(e)))), order);
            }
        }
        if (Chart.Child(Root, "title") is { } title && ChartData.Source(Chart.Child(title, "tx")) is { } heading && heading.Descendants(C + "v").FirstOrDefault()?.Value is { } text)
        {
            if (cells is null)
            {
                SetTitle(Files.XText.Decode(text));
            }
        }

        ChartCache.Refresh(space, home);
    }

    /// <summary>Points a series to the very cells the table has shown it from, without the totals between them; false when their addresses would be too long.</summary>
    private bool PointAtCells(XElement s, PivotView view, int series, string[] order)
    {
        var (points, body) = (view.Points, view.Body);
        var prefix = Printer.SheetPrefix(new SheetSpec(view.Sheet.Name));
        string Written(int col)
        {
            var runs = new List<Area>();
            foreach (var row in points.Points.Select((_, p) => points.CellOf(body, series, p).Row))
            {
                if (runs.Count > 0 && runs[^1].Row2 == row - 1)
                {
                    runs[^1] = runs[^1] with { Row2 = row };
                }
                else
                {
                    runs.Add(Area.Of(row, col));
                }
            }
            return runs is [var only] ? prefix + A1.AbsRange(only) : "(" + string.Join(",", runs.Select(a => prefix + A1.AbsRange(a))) + ")";
        }
        var values = Written(points.CellOf(body, series, 0).Col);
        if (values.Length > 8000)
        {
            return false;
        }
        string Text(int row, int col) => Formats.NumberFormat.For(view.Sheet.Book.Styles[view.Sheet.StyleAt(row, col)].Format).Format(view.Sheet.ValueAt(row, col), view.Sheet.Book.Culture, view.Sheet.Book.Date1904).Text.Trim();
        static XElement Reference(string kind, string cache, string f, params object?[] more) => new(C + kind, new XElement(C + "f", f), new XElement(C + cache, more, V("ptCount", 0)));
        var name = points.Series[series].Name;
        var heading = points.NameArea(body, series);
        Put(s, new XElement(C + "tx", Text(heading.Row2, heading.Col1) == name ? Reference("strRef", "strCache", prefix + A1.AbsRange(Area.Of(heading.Row2, heading.Col1))) : new XElement(C + "v", Files.XText.Encode(name))), order);
        // One level of names stands in cells of one column.
        var column = points.Levels.Count > 1 ? -1 : Enumerable.Range(body.Col1, Math.Max(1, points.Layout.LabelColumns)).FirstOrDefault(c => Enumerable.Range(0, points.Points.Count).All(p => Text(points.CellOf(body, series, p).Row, c) == points.Levels[0][p]), -1);
        if (column >= 0)
        {
            Put(s, new XElement(C + "cat", Reference("strRef", "strCache", Written(column))), order);
        }
        else if (Chart.Child(s, "cat") is { } names && ChartData.Remembered(names) is { Count: > 0 } known)
        {
            Put(s, new XElement(C + "cat", Typed(known)), order);
        }
        Put(s, new XElement(C + "val", Reference("numRef", "numCache", values, new XElement(C + "formatCode", "General"))), order);
        return true;
    }

    /// <summary>Names written into the chart itself. They have one level: "Food – Market".</summary>
    private static XElement Typed(ChartItems items)
    {
        var outer = new string[items.Outer.Count];
        var names = new List<string>();
        for (var i = 0; i < items.Count; i++)
        {
            for (var l = outer.Length - 1; l >= 0; l--)
            {
                outer[l] ??= "";
                if (i < items.Outer[l].Count && items.Outer[l][i] is { IsEmpty: false } v)
                {
                    // With another group everything in it is another one, too.
                    Array.Fill(outer, "", 0, l);
                    outer[l] = v.Text;
                }
            }
            names.Add(string.Join(" – ", outer.Reverse().Append(items.Values[i].IsEmpty ? "" : items.Values[i].Text).Where(t => t.Length > 0)));
        }
        return new XElement(C + "strLit", V("ptCount", names.Count), names.Select((t, i) => t.Length == 0 ? null : new XElement(C + "pt", new XAttribute("idx", i), new XElement(C + "v", Files.XText.Encode(t)))));
    }
}
