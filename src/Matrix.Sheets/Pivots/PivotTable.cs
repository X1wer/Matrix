// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>
/// A pivot table as the file has it: a definition, and beside it a cache with a copy of the data. Its cells are ordinary
/// cells of the sheet; what this program can do with it is said by <see cref="PivotSetup"/>.
/// </summary>
public sealed class PivotTable
{
    /// <summary>The field that stands for "the values" where fields are named by numbers.</summary>
    internal const int Values = -2;

    private readonly OoxmlPackage _package;
    private XElement? _cache;

    private PivotTable(Sheet sheet, OoxmlPackage package, string part, XElement xml, Area body)
    {
        (Sheet, _package, Part, Xml, Body) = (sheet, package, part, xml, body);
        CachePart = package.RelOfKind(part, "pivotCacheDefinition")?.Target;
        var pages = Element("pageFields")?.Elements().Count() ?? 0;
        // The filters stand above the table, with an empty row between.
        PageCells = pages > 0 && body.Row1 >= pages + 1 ? new Area(body.Row1 - pages - 1, body.Col1, body.Row1 - 2, Math.Min(body.Col1 + 1, A1.MaxCols - 1)) : null;
    }

    public Sheet Sheet { get; }

    public string Part { get; }

    public string? CachePart { get; }

    /// <summary>The definition; never changed in place.</summary>
    internal XElement Xml { get; }

    internal XElement? Cache => _cache ??= CachePart is null ? null : _package.Xml(CachePart);

    internal OoxmlPackage Package => _package;

    public string Name => (string?)Xml.Attribute("name") ?? "";

    /// <summary>The cells of the table itself.</summary>
    public Area Body { get; }

    /// <summary>The names of the filters and what is chosen in them.</summary>
    public Area? PageCells { get; }

    /// <summary>The box around it. What stands beside the filters or in the row under them is in the box, but does not belong to the table (<see cref="Has"/>).</summary>
    public Area Full => PageCells is { } p ? p.Union(Body) : Body;

    public bool Has(int row, int col) => Body.Contains(row, col) || PageCells?.Contains(row, col) == true;

    public bool Overlaps(Area area) => Body.Overlaps(area) || PageCells?.Overlaps(area) == true;

    private PivotCase? _case;
    private EditRefusedException? _problem;

    /// <summary>The program can work the table out by itself, so it can be refreshed as long as its list is there.</summary>
    public bool IsUnderstood
    {
        get
        {
            if (_problem is not null)
            {
                return false;
            }
            try
            {
                Understand();
                return true;
            }
            catch (EditRefusedException)
            {
                return false;
            }
        }
    }

    /// <summary>What is known about the table once it has been checked; its cells do not change as long as this object is in use.</summary>
    /// <exception cref="EditRefusedException">It is not understood; the reason is told.</exception>
    internal PivotCase Understand()
    {
        if (_case is null && _problem is null)
        {
            try
            {
                _case = PivotCase.Of(this);
            }
            catch (EditRefusedException e)
            {
                _problem = e;
            }
        }
        return _case ?? throw new EditRefusedException(_problem!.Key, _problem.Args);
    }

    internal XElement? Element(string name) => Xml.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    /// <summary>The pivot tables of a sheet, as they are in the package.</summary>
    internal static IReadOnlyList<PivotTable> Of(Sheet sheet, OoxmlPackage? package)
    {
        if (package is null || sheet.Part is not { } home || !package.Has(home))
        {
            return [];
        }
        var all = new List<PivotTable>();
        foreach (var rel in package.Rels(home).Where(r => r.Kind == "pivotTable" && !r.External))
        {
            if (package.Xml(rel.Target) is { } xml && xml.Elements().FirstOrDefault(e => e.Name.LocalName == "location") is { } place && A1.TryRange((string?)place.Attribute("ref") ?? "", out var body))
            {
                all.Add(new PivotTable(sheet, package, rel.Target, xml, body));
            }
        }
        return all;
    }
}

/// <summary>The pivot tables of a sheet, and how their styles colour the cells.</summary>
public sealed class SheetPivots
{
    private readonly Sheet _sheet;
    private PivotLooks? _looks;

    internal SheetPivots(Sheet sheet)
    {
        _sheet = sheet;
        (Package, Part) = (sheet.Book.Package, sheet.Part);
        All = PivotTable.Of(sheet, Package);
    }

    internal OoxmlPackage? Package { get; }

    internal string? Part { get; }

    public IReadOnlyList<PivotTable> All { get; }

    public bool IsEmpty => All.Count == 0;

    public PivotTable? At(int row, int col) => All.FirstOrDefault(p => p.Has(row, col));

    internal PivotLooks Looks => _looks ??= new PivotLooks(_sheet, All);
}
