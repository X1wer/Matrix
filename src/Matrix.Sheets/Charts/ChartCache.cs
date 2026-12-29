// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>
/// Charts keep a copy of the values they show, for programs that only want to draw them. After a change of the cells it
/// is brought up to date here; a chart whose values have not changed is not touched at all.
/// </summary>
internal static class ChartCache
{
    /// <summary>Refreshes the charts of every sheet in the package that is about to be written.</summary>
    public static void Refresh(Workbook book, OoxmlPackage package)
    {
        foreach (var sheet in book.Sheets.Where(s => s.Part is not null && package.Has(s.Part)))
        {
            foreach (var drawing in package.Rels(sheet.Part!).Where(r => r is { Kind: "drawing", External: false }))
            {
                foreach (var rel in package.Rels(drawing.Target).Where(r => r is { Kind: "chart", External: false }))
                {
                    if (Chart.Space(package, rel.Target) is not { } space)
                    {
                        continue;
                    }
                    if (ChartEdit.TieOf(space) is not null)
                    {
                        // It has been written together with its pivot table; one that comes from elsewhere may lag behind.
                        if (ChartEdit.Current(space, sheet) is var now && !ReferenceEquals(now, space))
                        {
                            package.Set(rel.Target, now);
                        }
                    }
                    else if (Refresh(space, sheet))
                    {
                        package.Set(rel.Target, space);
                    }
                }
            }
        }
    }

    /// <summary>True when something in the chart has become different.</summary>
    internal static bool Refresh(XElement space, Sheet home)
    {
        if (Chart.Child(space, "chart") is not { } root || ChartEdit.TieOf(space) is not null)
        {
            // Of a pivot table a chart shows less than its cells hold.
            return false;
        }
        var visibleOnly = Chart.Flag(root, "plotVisOnly", true);
        var changed = false;
        long read = 0;
        // Series switched off in Excel stand in an extension and are left as they are.
        foreach (var source in root.Descendants().Where(e => e.Name.LocalName is "numRef" or "strRef" or "multiLvlStrRef" && e.Name.Namespace == root.Name.Namespace && !e.Ancestors().Any(a => a.Name.LocalName == "extLst")).ToList())
        {
            var cache = source.Elements().FirstOrDefault(e => e.Name.LocalName is "numCache" or "strCache" or "multiLvlStrCache");
            if (cache is null || Chart.Child(source, "f")?.Value is not { Length: > 0 } f || source.Parent is not { } holder)
            {
                continue;
            }
            var isName = holder.Name.LocalName == "tx";
            if (read > ChartData.MostInAll || ChartData.FromCells(f, home, visibleOnly && !isName) is not { FromCells: true, IsPartial: false } now)
            {
                continue;
            }
            read += now.Count;
            changed |= cache.Name.LocalName switch
            {
                "numCache" => Numbers(source, cache, now, home.Book, canBeText: holder.Name.LocalName == "cat"),
                "strCache" => Texts(cache, Written(now, home.Book)),
                _ => Levels(cache, now, holder, home, visibleOnly),
            };
        }
        return changed;
    }

    private static List<string?> Written(ChartItems items, Workbook book) => [.. items.Values.Select((v, i) => v.Kind switch
    {
        ValueKind.Empty => null,
        ValueKind.Error => Name(v.Error),
        _ => NumberFormat.For(items.Formats[i]).Format(v, book.Culture, book.Date1904).Text.Trim(),
    })];

    /// <summary>Files know the errors by their English names, and only those Excel has, too.</summary>
    private static string Name(ErrorCode e) => Errors.Name(e == ErrorCode.Circular ? ErrorCode.NA : e);

    private static bool Numbers(XElement source, XElement cache, ChartItems now, Workbook book, bool canBeText)
    {
        var ns = cache.Name.Namespace;
        if (canBeText && now.Values.Any(v => v.IsText))
        {
            // Names have come to where there were numbers.
            var texts = new XElement(ns + "strCache", new XElement(ns + "ptCount", new XAttribute("val", 0)));
            cache.ReplaceWith(texts);
            source.Name = ns + "strRef";
            Texts(texts, Written(now, book));
            return true;
        }
        var written = now.Values.Select(v => v.Kind switch
        {
            ValueKind.Empty => null,
            // Among numbers Excel knows this one error only, and takes a file with another one here for damaged; it writes 0 itself.
            ValueKind.Error => v.Error is ErrorCode.NA or ErrorCode.Circular ? Name(ErrorCode.NA) : "0",
            ValueKind.Text => "0",
            _ => v.Number.ToString("R", CultureInfo.InvariantCulture),
        }).ToList();
        var old = Points(cache);
        var format = Chart.Child(cache, "formatCode")?.Value ?? "General";
        // Dates have several names for the same format (that of the system); they are not a difference.
        static bool SameFormat(string a, string b) => a == b || NumberFormat.For(a).IsDate && NumberFormat.For(b).IsDate;
        var same = Chart.Whole(cache, "ptCount") == written.Count && written.Select((w, i) => old.GetValueOrDefault(i) is var o && (w is null ? o.Text is null : o.Text is not null && SameNumber(o.Text, w) && SameFormat(o.Format ?? format, now.Formats[i]))).All(x => x);
        if (same)
        {
            return false;
        }
        var common = SameFormat(format, now.Format) ? format : now.Format;
        Fill(cache, written, i => SameFormat(common, now.Formats[i]) ? null : now.Formats[i]);
        if (Chart.Child(cache, "formatCode") is { } code)
        {
            code.Value = common;
        }
        else
        {
            cache.AddFirst(new XElement(ns + "formatCode", common));
        }
        return true;
    }

    private static bool SameNumber(string a, string b) => a == b
        || double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out var y) && x.Equals(y);

    private static bool Texts(XElement cache, List<string?> now)
    {
        var old = Points(cache);
        if (Chart.Whole(cache, "ptCount") == now.Count && now.Select((t, i) => (old.GetValueOrDefault(i).Text ?? "") == (t ?? "")).All(x => x))
        {
            return false;
        }
        Fill(cache, now, _ => null);
        return true;
    }

    private static bool Levels(XElement cache, ChartItems now, XElement holder, Sheet home, bool visibleOnly)
    {
        var ns = cache.Name.Namespace;
        var values = ChartData.Read(holder.Parent is { } ser ? Chart.Child(ser, "val") ?? Chart.Child(ser, "yVal") : null, home, visibleOnly);
        var items = ChartData.Levels(now, values.Count, values.IsAcross);
        List<List<string?>> levels = [Written(items, home.Book), .. items.Outer.Select(l => l.Select(v => v.IsEmpty ? null : Written(new ChartItems([v], ["General"], true), home.Book)[0]).ToList())];
        var old = cache.Elements(ns + "lvl").ToList();
        if (Chart.Whole(cache, "ptCount") == items.Count && old.Count == levels.Count && levels.Select((l, k) => Points(old[k]) is var p && l.Select((t, i) => (p.GetValueOrDefault(i).Text ?? "") == (t ?? "")).All(x => x)).All(x => x))
        {
            return false;
        }
        old.Remove();
        Count(cache, items.Count);
        var after = Chart.Child(cache, "ptCount")!;
        foreach (var level in Enumerable.Reverse(levels))
        {
            after.AddAfterSelf(new XElement(ns + "lvl", level.Select((t, i) => t is null ? null : Point(ns, i, t))));
        }
        return true;
    }

    private static Dictionary<int, (string? Text, string? Format)> Points(XElement cache)
    {
        var all = new Dictionary<int, (string?, string?)>();
        foreach (var p in cache.Elements().Where(e => e.Name.LocalName == "pt"))
        {
            if (int.TryParse((string?)p.Attribute("idx"), NumberStyles.None, CultureInfo.InvariantCulture, out var i))
            {
                all[i] = (Chart.Child(p, "v") is { } v ? Files.XText.Decode(v.Value) : null, (string?)p.Attribute("formatCode"));
            }
        }
        return all;
    }

    private static XElement Point(XNamespace ns, int i, string text) => new(ns + "pt", new XAttribute("idx", i), new XElement(ns + "v", Files.XText.Encode(text)));

    private static void Count(XElement cache, int count)
    {
        var ns = cache.Name.Namespace;
        if (Chart.Child(cache, "ptCount") is { } old)
        {
            old.SetAttributeValue("val", count);
        }
        else if (Chart.Child(cache, "formatCode") is { } format)
        {
            format.AddAfterSelf(new XElement(ns + "ptCount", new XAttribute("val", count)));
        }
        else
        {
            cache.AddFirst(new XElement(ns + "ptCount", new XAttribute("val", count)));
        }
    }

    private static void Fill(XElement cache, List<string?> values, Func<int, string?> format)
    {
        var ns = cache.Name.Namespace;
        cache.Elements(ns + "pt").Remove();
        Count(cache, values.Count);
        Chart.Child(cache, "ptCount")!.AddAfterSelf(values.Select((v, i) =>
        {
            if (v is null)
            {
                return null;
            }
            var p = Point(ns, i, v);
            p.SetAttributeValue("formatCode", format(i));
            return p;
        }));
    }
}
