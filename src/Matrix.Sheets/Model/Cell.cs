// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.Model;

/// <summary>What a cell of the file has beyond value, formula and format; it goes back into the file as it came.</summary>
public sealed record CellExtra
{
    /// <summary>The "si" (or "is") element of a text with formatted parts or phonetic hints.</summary>
    public XElement? Rich { get; init; }

    /// <summary>Attributes this program does not interpret ("vm", "ph" and future ones).</summary>
    public IReadOnlyList<XAttribute>? Attributes { get; init; }

    /// <summary>Child elements this program does not interpret ("extLst" and future ones).</summary>
    public IReadOnlyList<XElement>? Elements { get; init; }
}

/// <summary>
/// A cell's content; it never changes, a change puts a new cell in its place (which is what makes undo simple). There can be
/// millions of them, so each holds as little as possible: a text, a formula or what else belongs to it share one place.
/// </summary>
public sealed class Cell
{
    /// <summary>What few cells have.</summary>
    private sealed record More(string? Text, Formula? Formula, CellExtra Extra);

    private readonly object? _object;
    private readonly double _number;
    private readonly int _style;
    private readonly ValueKind _kind;

    public Cell(CellValue value, Formula? formula = null, int style = 0, CellExtra? extra = null)
    {
        if (formula is null && value is { IsError: true, Error: ErrorCode.Circular })
        {
            // Only a formula can go round in circles; without it the result is what a file would hold: 0.
            value = 0.0;
        }
        _kind = value.Kind;
        _number = value.Number;
        _style = style;
        var text = value.IsText ? value.Text : null;
        // A formula beside a constant does not occur; should it ever, both are kept.
        _object = extra is not null || text is not null && formula is not null ? new More(text, formula, extra ?? NoExtra) : (object?)formula ?? text;
    }

    private static readonly CellExtra NoExtra = new();

    /// <summary>The typed-in value; for a formula see <see cref="Formulas.Formula.Result"/>.</summary>
    public CellValue Constant => _kind switch
    {
        ValueKind.Number => CellValue.Of(_number),
        ValueKind.Empty => CellValue.Empty,
        ValueKind.Text => CellValue.Of(_object as string ?? (_object as More)?.Text ?? ""),
        ValueKind.Bool => CellValue.Of(_number != 0),
        _ => CellValue.Of((ErrorCode)(int)_number),
    };

    public Formula? Formula => _object as Formula ?? (_object as More)?.Formula;

    public int Style => _style;

    public CellExtra? Extra => _object is More { Extra: var extra } && !ReferenceEquals(extra, NoExtra) ? extra : null;

    /// <summary>What the cell shows: the constant, or the formula's last result.</summary>
    public CellValue Value => Formula is { } f ? f.Result : Constant;

    /// <summary>Nothing in it but (perhaps) a format.</summary>
    public bool IsBlank => _kind == ValueKind.Empty && _object is null;

    public Cell WithStyle(int style) => style == Style ? this : new Cell(Constant, Formula, style, Extra);
}

/// <summary>The properties of a row; null height means automatic.</summary>
public sealed record RowProps
{
    public static readonly RowProps Default = new();

    /// <summary>In points.</summary>
    public double? Height { get; init; }

    /// <summary>The height was set by hand (it does not follow the text).</summary>
    public bool CustomHeight { get; init; }

    public bool Hidden { get; init; }

    /// <summary>These properties with the row hidden or shown. Rows that had the same go on sharing them.</summary>
    public RowProps WithHidden(bool hidden)
    {
        if (hidden == Hidden)
        {
            return this;
        }
        return ReferenceEquals(this, Default) ? DefaultHidden : ReferenceEquals(this, DefaultHidden) ? Default : this with { Hidden = hidden };
    }

    private static readonly RowProps DefaultHidden = new() { Hidden = true };

    /// <summary>The format of the row's empty cells.</summary>
    public int? Style { get; init; }

    /// <summary>How many groups the row is in (see <see cref="Model.Outline"/>).</summary>
    public int Outline { get; init; }

    public IReadOnlyList<XAttribute>? Attributes { get; init; }

    /// <summary>The group that ends right before this row is folded up.</summary>
    public bool Collapsed => Model.Outline.IsCollapsed(Attributes);

    public RowProps WithCollapsed(bool on) => on == Collapsed ? this : this with { Attributes = Model.Outline.Collapsed(Attributes, on) };
}

/// <summary>Columns next to each other with the same properties.</summary>
public sealed record ColSpan(int First, int Last)
{
    /// <summary>In characters of the default font, as Excel counts it; null means the sheet's default.</summary>
    public double? Width { get; init; }

    public bool Hidden { get; init; }

    public int? Style { get; init; }

    public int Outline { get; init; }

    public bool CustomWidth { get; init; }

    public IReadOnlyList<XAttribute>? Attributes { get; init; }

    public bool Collapsed => Model.Outline.IsCollapsed(Attributes);

    public ColSpan WithCollapsed(bool on) => on == Collapsed ? this : this with { Attributes = Model.Outline.Collapsed(Attributes, on) };
}
