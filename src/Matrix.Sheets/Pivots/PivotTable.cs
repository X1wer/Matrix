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

    private OoxmlPackage _package;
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
    private (int Dress, string Culture) _of;
    private (long At, int Hash)? _dress;

    /// <summary>
    /// The looks of its cells in one number, looked at once after every step. Charts write numbers and days as the cells do, and those may get another format while nothing else about the table changes.
    /// </summary>
    internal int Dress
    {
        get
        {
            var at = Sheet.Book.History.Position;
            if (_dress is not { } known || known.At != at)
            {
                var (hash, most) = (new HashCode(), 300_000);
                for (var r = Body.Row1; r <= Body.Row2; r++)
                {
                    for (var c = Body.Col1; c <= Body.Col2 && most-- > 0; c++)
                    {
                        hash.Add(Sheet.StyleAt(r, c));
                    }
                }
                _dress = known = (at, hash.ToHashCode());
            }
            return known.Hash;
        }
    }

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
        if (_case is not null && _of != (Dress, Sheet.Book.Culture.Name))
        {
            _case = null;
        }
        if (_case is null && _problem is null)
        {
            try
            {
                _case = PivotCase.Of(this);
                _of = (Dress, Sheet.Book.Culture.Name);
            }
            catch (EditRefusedException e)
            {
                _problem = e;
            }
        }
        return _case ?? throw new EditRefusedException(_problem!.Key, _problem.Args);
    }

    internal XElement? Element(string name) => Xml.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    /// <summary>
    /// In another package it is still the same: its definition, its data and the slicers have not been touched. Working out what is known of it takes its time with a long list, and moving a picture is no reason to do so again.
    /// </summary>
    private bool GoesOnIn(OoxmlPackage package, string part)
    {
        bool IsSame(string? p) => p is null || ReferenceEquals(_package.Identity(p), package.Identity(p));
        if (part != Part || _problem is not null || !IsSame(Part) || !IsSame(CachePart) || package.RelOfKind(Part, "pivotCacheDefinition")?.Target != CachePart)
        {
            return false;
        }
        var records = CachePart is null ? null : package.RelOfKind(CachePart, "pivotCacheRecords")?.Target;
        static List<object?> Slicers(OoxmlPackage p) => [.. p.PartNames.Where(n => n.Contains("licerCache", StringComparison.Ordinal) || n.Contains("imelineCache", StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(p.Identity)];
        if (records != (CachePart is null ? null : _package.RelOfKind(CachePart, "pivotCacheRecords")?.Target) || !IsSame(records) || !Slicers(package).SequenceEqual(Slicers(_package)))
        {
            return false;
        }
        _package = package;
        return true;
    }

    /// <summary>The pivot tables of a sheet, as they are in the package.</summary>
    /// <param name="before">Those it had in the package before this one.</param>
    internal static IReadOnlyList<PivotTable> Of(Sheet sheet, OoxmlPackage? package, IReadOnlyList<PivotTable>? before = null)
    {
        if (package is null || sheet.Part is not { } home || !package.Has(home))
        {
            return [];
        }
        var all = new List<PivotTable>();
        foreach (var rel in package.Rels(home).Where(r => r.Kind == "pivotTable" && !r.External))
        {
            if (before?.FirstOrDefault(t => t.GoesOnIn(package, rel.Target)) is { } same)
            {
                all.Add(same);
                continue;
            }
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

    /// <param name="before">What the sheet had until now.</param>
    internal SheetPivots(Sheet sheet, SheetPivots? before = null)
    {
        _sheet = sheet;
        (Package, Part) = (sheet.Book.Package, sheet.Part);
        All = PivotTable.Of(sheet, Package, before?.All);
    }

    internal OoxmlPackage? Package { get; }

    internal string? Part { get; }

    public IReadOnlyList<PivotTable> All { get; }

    public bool IsEmpty => All.Count == 0;

    public PivotTable? At(int row, int col) => All.FirstOrDefault(p => p.Has(row, col));

    internal PivotLooks Looks => _looks ??= new PivotLooks(_sheet, All);
}
