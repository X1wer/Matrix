// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Vba.Run;

/// <summary>Something that can be called or asked for: a function of the language, or a member of a thing.</summary>
internal sealed class VbaMember
{
    public required string Name { get; init; }

    /// <summary>The names of what it can be given.</summary>
    public string[] Parameters { get; init; } = [];

    /// <summary>How many of them cannot be left out.</summary>
    public int Least { get; init; }

    /// <summary>The last one stands for any number of values.</summary>
    public bool IsOpen { get; init; }

    public Func<VbaRunner, VbaObject, object?[], object?>? Get { get; init; }

    public Action<VbaRunner, VbaObject, object?[], object?>? Put { get; init; }

    /// <summary>It can be given a thing, not only the value of one.</summary>
    public bool TakesThing { get; init; }

    /// <summary>What type the result has; Variant when that depends.</summary>
    public VbaType Type { get; init; }

    /// <summary>For a thing: which.</summary>
    public string? Gives { get; init; }

    /// <summary>Where a parameter with this name is; -1 when there is none.</summary>
    public int IndexOf(string parameter) => Array.FindIndex(Parameters, p => string.Equals(p, parameter, StringComparison.OrdinalIgnoreCase));

    /// <summary>Puts what was given into the order of the parameters; what was left out is marked.</summary>
    public object?[] Bind(ReadOnlySpan<object?> given, string?[]? names)
    {
        if (IsOpen)
        {
            return names is null ? given.ToArray() : throw new VbaError(448);
        }
        if (given.Length > Parameters.Length)
        {
            throw new VbaError(450);
        }
        var bound = new object?[Parameters.Length];
        Array.Fill(bound, VbaMissing.Value);
        for (var i = 0; i < given.Length; i++)
        {
            var at = names?[i] is { } name ? IndexOf(name) : i;
            if (at < 0)
            {
                throw new VbaError(448);
            }
            bound[at] = given[i];
        }
        for (var i = 0; i < Least; i++)
        {
            if (bound[i] is VbaMissing)
            {
                throw new VbaError(449);
            }
        }
        return bound;
    }
}

/// <summary>A kind of thing, with everything macros can do with it here. What is not in these lists cannot be reached, whatever a macro says.</summary>
internal class VbaClass(string name)
{
    public string Name { get; } = name;

    public Dictionary<string, VbaMember> Members { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What is meant when only the thing itself is named: the value of cells.</summary>
    public VbaMember? Default { get; private set; }

    /// <summary>What is meant when something in parentheses follows it.</summary>
    public VbaMember? Item { get; private set; }

    public VbaMember? Find(string member) => Members.GetValueOrDefault(member);

    public VbaClass With(params VbaMember[] members) => With((IEnumerable<VbaMember>)members);

    public VbaClass With(IEnumerable<VbaMember> members)
    {
        foreach (var m in members)
        {
            Members.Add(m.Name, m);
        }
        Item = Find("Item");
        return this;
    }

    /// <summary>What is meant when something in parentheses follows it, when that has no name of its own: Me("TextBox1").</summary>
    public VbaClass Items(VbaMember item)
    {
        Item = item;
        return this;
    }

    public VbaClass Stands(string member)
    {
        Default = Members[member];
        return this;
    }
}

/// <summary>All kinds of things there are for macros.</summary>
internal static partial class VbaClasses
{
    public static readonly VbaClass Nothing = new("Nothing");

    private static readonly Dictionary<string, VbaClass> All = new(StringComparer.OrdinalIgnoreCase);

    static VbaClasses()
    {
        foreach (var c in new[] { Library, Global, Application, WorksheetFunction, Workbook, Worksheet, Sheets, Range, Areas, Font, Interior, Border, Borders, Window, Collection, Err, Debug, Names, Name, Comment, Sort, SortFields, SortField, SortOnValue, Tab, Protection, Style, Characters, AutoFilter, Filters, Filter, PageSetup, PaperPage, HeaderFooter, HPageBreaks, VPageBreaks, Shapes, Shape, ShapeRange, GroupShapes, ConnectorFormat, DrawingObject, DrawingObjects, FillFormat, LineFormat, ColorFormat, TextFrame, TextFrame2, TextRange2, ParagraphFormat, ShapeFont2,
            ChartObjects, ChartObject, Chart, ChartTitle, AxisTitle, Axis, Legend, ChartArea, PlotArea, SeriesCollection, Series, Points, Point, Trendlines, Trendline, ChartFormat,
            PivotCaches, PivotCache, PivotTables, PivotTable, PivotFields, PivotField, PivotItems, PivotItem })
        {
            All.Add(c.Name, c);
        }
        // Under names nobody can write: there are variables for a workbook, but none for the list of all of them; and what is called like something else in Excel.
        foreach (var (name, c) in new[] { ("Workbooks", Workbooks), ("Windows", Windows), ("ShapeCharacters", ShapeCharacters), ("ShapeFont", ShapeFont), ("LettersFill", LettersFill), ("ChartFill", ChartFill), ("ChartStroke", ChartStroke), ("ChartInterior", ChartInterior),
            ("ChartBorder", ChartBorder), ("DataPivotField", DataPivotField), ("CalculatedFields", CalculatedFields), ("ChartFillColor", ChartFillColor), ("ChartStrokeColor", ChartStrokeColor) })
        {
            All.Add("?" + name, c);
        }
        NameForms();
    }

    /// <summary>A kind of thing by its name, with or without the library in front of it.</summary>
    public static VbaClass? Find(string name)
    {
        name = name.StartsWith("Excel.", StringComparison.OrdinalIgnoreCase) ? name[6..] : name.StartsWith("VBA.", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;
        // "Worksheets" and "Sheets" are the same here; there is no other kind of sheet that a macro could use.
        return All.GetValueOrDefault(name.Equals("Worksheets", StringComparison.OrdinalIgnoreCase) ? "Sheets" : name) is { } c && c != Library && c != Global ? c : InForms(name);
    }

    internal static IEnumerable<VbaClass> Kinds => All.Values;

    /// <summary>Whether anything there is has a member of this name: when it is not known what a variable holds.</summary>
    /// <param name="member">Its name.</param>
    /// <param name="forms">There are windows in the project: what is on them counts as well.</param>
    public static bool AnyHas(string member, bool forms) => All.Values.Any(c => c != Library && c != Global && c.Members.ContainsKey(member)) || forms && OfForms.Values.Any(c => c.Members.ContainsKey(member));

    // ---- To write them down shortly ----

    /// <summary>"Name a b? c?": what it is called, and what it is given; with a question mark what can be left out, with an asterisk any number.</summary>
    private static VbaMember Make(string signature, Func<VbaRunner, VbaObject, object?[], object?>? get, Action<VbaRunner, VbaObject, object?[], object?>? put, VbaType type, string? gives)
    {
        var words = signature.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var parameters = words[1..];
        return new VbaMember
        {
            Name = words[0], Parameters = [.. parameters.Select(p => p.TrimEnd('?', '*'))], Least = parameters.Count(p => p[^1] is not ('?' or '*')), IsOpen = parameters is [.., var last] && last[^1] == '*',
            Get = get, Put = put, Type = gives is null ? type : VbaType.Object, Gives = gives,
        };
    }

    private static VbaMember Call(string signature, Func<VbaRunner, VbaObject, object?[], object?> get, VbaType type = VbaType.Variant, string? gives = null) => Make(signature, get, null, type, gives);

    private static VbaMember Do(string signature, Action<VbaRunner, VbaObject, object?[]> action) => Make(signature, (r, o, a) =>
    {
        action(r, o, a);
        return true;
    }, null, VbaType.Variant, null);

    private static VbaMember Get(string name, Func<VbaRunner, VbaObject, object?> get, VbaType type = VbaType.Variant, string? gives = null) => Make(name, (r, o, _) => get(r, o), null, type, gives);

    private static VbaMember Property(string name, Func<VbaRunner, VbaObject, object?> get, Action<VbaRunner, VbaObject, object?> put, VbaType type = VbaType.Variant) => Make(name, (r, o, _) => get(r, o), (r, o, _, v) => put(r, o, v), type, null);
}
