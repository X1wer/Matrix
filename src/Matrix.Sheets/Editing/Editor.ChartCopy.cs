// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>A chart that has been copied or cut, as it was at that moment.</summary>
/// <param name="Sheet">The sheet it is on.</param>
/// <param name="Drawing">The chart.</param>
/// <param name="IsCut">It leaves its place when it is laid somewhere else.</param>
public sealed record ChartClip(Sheet Sheet, Drawing Drawing, bool IsCut)
{
    /// <summary>The chart is still there; otherwise this is all that is left of it.</summary>
    public bool IsLive { get; init; } = true;

    /// <summary>What is left when the chart is gone: a copy, which takes nothing away when it is pasted.</summary>
    public ChartClip Loose() => this with { IsCut = false, IsLive = false };

    /// <summary>The file as it was: packages do not change, an edit makes a new one.</summary>
    internal OoxmlPackage Package { get; init; } = null!;

    internal string Part { get; init; } = "";

    /// <summary>What stands for the chart among the drawings.</summary>
    internal XElement Content { get; init; } = null!;
}

public sealed partial class Editor
{
    /// <summary>Remembers a chart, to be laid somewhere else as a chart, not as its picture.</summary>
    public ChartClip CopyChart(Sheet sheet, Drawing drawing, bool cut = false)
    {
        if (cut)
        {
            CheckObjects(sheet);
        }
        if (drawing.ChartPart is null || Book.Package is not { } package || sheet.Part is not { } home || package.RelOfKind(home, "drawing") is not { } rel || package.Xml(rel.Target) is not { } root
            || Drawing.Anchors(root).ElementAtOrDefault(drawing.Index) is not { } anchor || Drawing.Content(anchor) is not { } content)
        {
            throw new EditRefusedException("refused.chartKind");
        }
        return new ChartClip(sheet, drawing, cut) { Package = package, Part = rel.Target, Content = new XElement(content) };
    }

    /// <summary>Lays a copied chart on a sheet of the same workbook. It shows the cells it has shown; one that was cut moves.</summary>
    /// <returns>Which one it is among the drawings of the sheet.</returns>
    public int PasteChart(ChartClip clip, Sheet sheet, DrawingPlace place)
    {
        CheckObjects(sheet);
        var old = clip.IsCut && Book.Sheets.Contains(clip.Sheet) ? Drawing.Of(clip.Sheet).FirstOrDefault(d => d.Index == clip.Drawing.Index && d.Name == clip.Drawing.Name) : null;
        if (old is not null)
        {
            CheckObjects(clip.Sheet);
        }
        using var note = Note(sheet, [], () => clip.Drawing.Name.Length > 0 && Drawing.Of(clip.Sheet).Count(d => d.Name == clip.Drawing.Name) == 1 ? new PasteChartStep(clip.Drawing.Name, clip.Sheet.Name, clip.IsCut, place, "") : new SkippedStep("record.sameName"));
        var index = 0;
        Do(clip.IsCut ? "undo.moveChart" : "undo.pasteChart", sheet, Area.Of(place.From.Row, place.From.Col), () =>
        {
            if (old is not null)
            {
                DeleteDrawing(clip.Sheet, old);
            }
            index = AddDrawing("undo.pasteChart", sheet, place, (package, part, number) =>
            {
                var names = Drawing.Of(sheet).Select(d => d.Name).ToHashSet();
                // The one that moves keeps its name; a copy gets one of its own, so that both can be told apart.
                var name = old is not null && !names.Contains(old.Name) ? old.Name : FreeName(names, number);
                return CopyContent(clip.Package, clip.Part, clip.Content, package, part, number, name, place.Size, null);
            }, clip.Drawing.Prints);
        });
        note?.Add<PasteChartStep>(s => s with { Made = Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name ?? "" });
        return index;
    }

    private string FreeName(HashSet<string> names, int number)
    {
        string Name(int n) => (Hungarian ? "Diagram " : "Chart ") + n;
        var n = number - 1;
        while (names.Contains(Name(n)))
        {
            n++;
        }
        return Name(n);
    }

    /// <summary>The content of an anchor for another place: with parts of its own, because a chart belongs to one place only.</summary>
    /// <param name="from">The file it is taken from.</param>
    /// <param name="fromPart">The part of the drawings there.</param>
    /// <param name="content">What stands for the chart.</param>
    /// <param name="to">The file it goes into; it is changed.</param>
    /// <param name="toPart">The part of the drawings there.</param>
    /// <param name="number">A free number among the drawings; null keeps the one it has.</param>
    /// <param name="name">What it is called.</param>
    /// <param name="size">How large it is.</param>
    /// <param name="sheets">The sheet whose cells it showed, and the one whose cells it is to show now; null when they stay the same.</param>
    private XElement CopyContent(OoxmlPackage from, string fromPart, XElement content, OoxmlPackage to, string toPart, int? number, string? name, (double X, double Y) size, (Sheet From, Sheet To)? sheets)
    {
        var frame = new XElement(content);
        var about = frame.Descendants().First(e => e.Name.LocalName == "cNvPr");
        if (number is { } n)
        {
            about.SetAttributeValue("id", n);
        }
        if (name is not null)
        {
            about.SetAttributeValue("name", name);
        }
        // An identity of its own that newer programs give it: two of the same would be one and the same thing.
        about.Elements().Where(e => e.Name.LocalName == "extLst").Remove();
        var chart = frame.Descendants().First(e => e.Name.LocalName == "chart" && e.Attributes().Any(a => a.Name.Namespace == Sheet.RelNs));
        var link = chart.Attributes().First(a => a.Name.Namespace == Sheet.RelNs);
        var rel = from.Rel(fromPart, link.Value)!;
        var part = CopyPart(from, rel.Target, to);
        var space = to.Xml(part);
        if (space is not null)
        {
            Resettle(space, sheets);
            SettleTie(space, to, part, sheets);
            to.Set(part, space);
        }
        link.Value = to.AddRel(toPart, rel.Type, part);
        // Whatever else it leads to, a page that opens with a click for one, is linked from the new place as well.
        foreach (var other in frame.DescendantsAndSelf().Attributes().Where(a => a.Name.Namespace == Sheet.RelNs && a != link).ToList())
        {
            if (from.Rel(fromPart, other.Value) is { } there && (there.External || to.Has(there.Target)))
            {
                other.Value = to.AddRel(toPart, there.Type, there.Target, there.External);
            }
            else
            {
                other.Parent!.Remove();
            }
        }
        // One of the newer kind needs the words for older programs around it again.
        if (space?.Name.Namespace != Chart.Newer)
        {
            return frame;
        }
        var made = ChartFrame(link.Value, space, new XElement(about), size);
        made.DescendantsAndSelf().First(e => e.Name.LocalName == "graphicFrame").SetAttributeValue("macro", (string?)frame.Attribute("macro") ?? "");
        return made;
    }

    /// <summary>A copy of a part with everything that belongs to it; pictures can be shared.</summary>
    private static string CopyPart(OoxmlPackage from, string part, OoxmlPackage to)
    {
        // One after the other, not inside each other: a file may name thousands of parts that lead from one to the next.
        var known = new Dictionary<string, string>();
        var open = new Queue<string>();
        var first = Copied(part);
        while (open.TryDequeue(out var one))
        {
            if (from.Rels(one) is { Count: > 0 } rels)
            {
                // With the same ids, so nothing inside the part has to be changed.
                to.SetRels(known[one], [.. rels.Select(r => r.External || !from.Has(r.Target) ? r : r with { Target = Copied(r.Target) })]);
            }
        }
        return first;

        string Copied(string part)
        {
            if (known.TryGetValue(part, out var done))
            {
                return done;
            }
            WorkGuard.Tick(1000);
            if (part.Contains("/media/", StringComparison.OrdinalIgnoreCase) && to.Has(part) && ReferenceEquals(to.Identity(part), from.Identity(part)))
            {
                return known[part] = part;
            }
            var at = PartNumber().Match(part);
            var copy = to.FreeName(at.Groups[1].Value.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal) + "{0}" + at.Groups[2].Value.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal));
            known[part] = copy;
            to.Set(copy, from.Bytes(part) ?? [], from.TypeOf(part));
            open.Enqueue(part);
            return copy;
        }
    }

    /// <summary>"xl/charts/chart", its number and ".xml".</summary>
    [GeneratedRegex(@"^(.*?)\d*(\.[^./]+)?$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex PartNumber();

    /// <summary>
    /// The addresses of a chart in a new place. The hidden names Excel gives the cells of the newer charts belong to one chart each,
    /// so what they stand for is written instead.
    /// </summary>
    private void Resettle(XElement space, (Sheet From, Sheet To)? sheets)
    {
        foreach (var f in space.Descendants().Where(e => e.Name.LocalName == "f" && !e.HasElements).ToList())
        {
            var text = f.Value.Trim();
            if (text.StartsWith("_xlchart", StringComparison.OrdinalIgnoreCase) && Book.FindName(text, null) is { } name)
            {
                f.Value = text = name.Tree is BinaryNode ? $"({name.Text})" : name.Text;
            }
            if (sheets is var (from, to) && Parser.TryParse(text, FormulaSyntax.InFile, 0, 0, out var tree))
            {
                var now = Rewriter.Rewrite(tree!, x => x is AreaNode { Sheet: { Book: null, Last: null } s } a && string.Equals(s.Name, from.Name, StringComparison.OrdinalIgnoreCase) ? a with { Sheet = new SheetSpec(to.Name) } : x);
                if (!ReferenceEquals(now, tree))
                {
                    f.Value = Printer.Print(now, FormulaSyntax.InFile, 0, 0);
                }
            }
        }
    }
}
