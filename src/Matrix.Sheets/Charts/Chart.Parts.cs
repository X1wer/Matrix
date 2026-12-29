// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>By what error bars are as long as they are.</summary>
public enum ErrorKind
{
    /// <summary>The same number for every value.</summary>
    Fixed,

    /// <summary>A part of each value, in percent.</summary>
    Percent,

    /// <summary>So many standard deviations around the average of the series: the bars of all values are the same.</summary>
    Deviation,

    /// <summary>The standard error of the average.</summary>
    Standard,

    /// <summary>Numbers of their own, from cells.</summary>
    Custom,
}

/// <summary>Bars that show how far the values of a series may be off.</summary>
/// <param name="Across">They lie: it is the x of points that may be off.</param>
/// <param name="Plus">They go up from the value.</param>
/// <param name="Minus">They go down from it.</param>
/// <param name="Kind">By what they are as long as they are.</param>
/// <param name="Amount">The number, the percent or how many deviations.</param>
public sealed record ChartErrors(bool Across, bool Plus, bool Minus, ErrorKind Kind, double Amount)
{
    /// <summary>Where the numbers of their own are.</summary>
    public XElement? PlusXml { get; init; }

    public XElement? MinusXml { get; init; }

    /// <summary>No short line at their ends.</summary>
    public bool IsOpen { get; init; }

    public ChartLine Line { get; init; } = ChartLine.Auto;
}

/// <summary>Bars from the first series to the last one of a line or stock chart: empty where it went up, dark where it went down.</summary>
/// <param name="Gap">The room between them, in percent of a bar.</param>
/// <param name="Up">Where the last value is above the first one.</param>
/// <param name="Down">Where it is below.</param>
public sealed record ChartUpDown(double Gap, ChartLook Up, ChartLook Down);

/// <summary>The values of the series as a table below the chart.</summary>
/// <param name="Across">Lines between its rows.</param>
/// <param name="Upright">Lines between its columns.</param>
/// <param name="Around">A frame.</param>
/// <param name="Keys">The colours of the series beside their names.</param>
public sealed record ChartTable(bool Across, bool Upright, bool Around, bool Keys)
{
    public ChartLine Line { get; init; } = ChartLine.Auto;

    public ChartFont Font { get; init; } = ChartFont.Auto;
}

/// <summary>From where a chart with depth is looked at, in degrees.</summary>
/// <param name="Up">How far from above: 0 from the side, 90 from the top.</param>
/// <param name="Around">Turned around its middle.</param>
public sealed record ChartView3(double Up, double Around)
{
    public static readonly ChartView3 Usual = new(15, 20);
}

/// <summary>What a box chart shows of its values.</summary>
/// <param name="Inclusive">The value in the middle belongs to both halves when the quarters are worked out.</param>
/// <param name="MeanLine">The averages of a series are joined by a line.</param>
/// <param name="Mean">A cross at the average.</param>
/// <param name="Inner">The values inside the box and its whiskers as points.</param>
/// <param name="Outliers">The values far from the others as points.</param>
public sealed record ChartBox(bool Inclusive, bool MeanLine, bool Mean, bool Inner, bool Outliers)
{
    /// <summary>As Excel makes a new one.</summary>
    public static readonly ChartBox Usual = new(false, false, true, false, true);
}

/// <summary>The names of the groups in a treemap: not there, in a strip of their own, or over the largest item.</summary>
public enum ParentNames { None, Strip, Over }

public sealed partial class Chart
{
    /// <summary>A table can stand below what has names along the bottom, or bars.</summary>
    internal static bool CanHaveTable(IReadOnlyList<ChartGroup> groups) => groups.All(g => g.Kind is ChartKind.Column or ChartKind.Bar or ChartKind.Line or ChartKind.Area or ChartKind.Stock);

    private ChartLine? LineIn(XElement e, string name) => Child(e, name) is { } x ? _colors.LookOf(Child(x, "spPr")).Line : null;

    private ChartErrors ReadErrors(XElement e)
    {
        var way = Word(e, "errBarType");
        var kind = Word(e, "errValType") switch { "percentage" => ErrorKind.Percent, "stdDev" => ErrorKind.Deviation, "stdErr" => ErrorKind.Standard, "cust" => ErrorKind.Custom, _ => ErrorKind.Fixed };
        return new ChartErrors(Word(e, "errDir") == "x", way != "minus", way != "plus", kind, Number(e, "val") ?? (kind is ErrorKind.Deviation or ErrorKind.Standard ? 1 : 0))
        {
            PlusXml = Child(e, "plus"), MinusXml = Child(e, "minus"), IsOpen = Flag(e, "noEndCap", false), Line = _colors.LookOf(Child(e, "spPr")).Line,
        };
    }

    private ChartUpDown ReadUpDown(XElement e)
    {
        ChartLook Of(string name) => Child(e, name) is { } x ? _colors.LookOf(Child(x, "spPr")) : ChartLook.Auto;
        return new ChartUpDown(Math.Clamp(Number(e, "gapWidth") ?? 150, 0, 500), Of("upBars"), Of("downBars"));
    }

    private Dictionary<int, ChartLook> BandsOf(XElement e) => e.Elements().Where(x => x.Name.LocalName == "bandFmt" && Whole(x, "idx") is not null && Child(x, "spPr") is not null).GroupBy(x => Whole(x, "idx")!.Value).ToDictionary(g => g.Key, g => _colors.LookOf(Child(g.First(), "spPr")));

    private ChartTable ReadTable(XElement e) => new(Flag(e, "showHorzBorder", false), Flag(e, "showVertBorder", false), Flag(e, "showOutline", false), Flag(e, "showKeys", false)) { Line = _colors.LookOf(Child(e, "spPr")).Line, Font = FontOf(Child(e, "txPr")) };

    private static ChartView3 ReadView(XElement e)
    {
        // Below the ground nothing would be seen of the numbers: from there it is looked at from the same height above.
        static double Turn(string? s, double usual) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : usual;
        var around = Turn(Word(e, "rotY"), ChartView3.Usual.Around) % 360;
        return new ChartView3(Math.Min(90, Math.Abs(Turn(Word(e, "rotX"), ChartView3.Usual.Up))), around < 0 ? around + 360 : around);
    }

    /// <summary>What nobody here can change, though it stays in the file.</summary>
    private static List<string> KeptIn(XElement space, Chart chart)
    {
        var kept = new List<string>();
        void Add(string key, bool there)
        {
            if (there)
            {
                kept.Add(key);
            }
        }
        var all = space.Descendants().Select(e => e.Name.LocalName).ToHashSet();
        Add("depth", chart.IsFlattened);
        Add("shapes", all.Contains("userShapes"));
        Add("switchedOff", all.Any(n => n.StartsWith("filtered", StringComparison.Ordinal) && n.EndsWith("Series", StringComparison.Ordinal)) || space.Name.Namespace == Newer && space.Descendants().Any(e => e.Name.LocalName == "series" && Sheet.Flag(e, "hidden", false)));
        Add("fills", all.Overlaps(["gradFill", "pattFill", "blipFill"]));
        Add("cellLabels", all.Contains("datalabelsRange"));
        Add("more", chart.HasMore);
        return kept;
    }
}
