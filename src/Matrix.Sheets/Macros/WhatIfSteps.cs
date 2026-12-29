// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>A value for a cell of a case; none: the one it holds.</summary>
public sealed record CaseValue(CellPos At, string? Text);

/// <summary>What a cell is called.</summary>
public sealed record CellLabel(CellPos At, string Text);

file static class Moved
{
    /// <summary>A cell the step is about, where it is now: along with the selected cell or with its list.</summary>
    public static CellPos Now(this Player p, MacroStep step, CellPos at, string? on = null) => p.Place(step, on ?? step.On, Area.Of(at.Row, at.Col), wider: false).Area.TopLeft;

    public static (string On, Area Area) Source(this MacroStep step, CellPos at, string? on = null) => (on ?? step.On, Area.Of(at.Row, at.Col));
}

/// <summary>Values for some cells, kept under a name.</summary>
public sealed record CaseStep(string Name, IReadOnlyList<CaseValue> Cells, string? Comment) : MacroStep
{
    /// <summary>The name it had before.</summary>
    public string? Instead { get; init; }

    internal override bool NeedsPlace => false;

    internal override IEnumerable<(string On, Area Area)> Sources() => Cells.Select(c => this.Source(c.At));

    internal override void Play(Player p)
    {
        var sheet = p.Sheet(this);
        p.Editor.SaveCase(sheet, Name, [.. Cells.Select(c => (At: p.Now(this, c.At), c.Text)).Select(c => (c.At, c.Text is { } t ? (CellValue?)sheet.Cases.ValueOf(new CaseCell(c.At, t)) : null))], Comment ?? "", Instead);
    }

    internal override bool IsSound() => base.IsSound() && Name is { Length: > 0 and <= SheetCases.MostLetters } && Instead is not { Length: 0 or > SheetCases.MostLetters } && Comment is not { Length: > SheetCases.MostLetters }
        && Cells is { Count: > 0 and <= SheetCases.MostCells } && Cells.All(c => WhatIfTable.IsCell(c.At) && c.Text is not { Length: > MaxText });
}

public sealed record DropCaseStep(string Name) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override void Play(Player p) => p.Editor.DeleteCase(p.Sheet(this), Name);

    internal override bool IsSound() => base.IsSound() && Name is { Length: > 0 and <= SheetCases.MostLetters };
}

/// <summary>The values of a case put into their cells.</summary>
public sealed record ShowCaseStep(string Name) : MacroStep
{
    public bool? OverFormulas { get; init; }

    /// <summary>It was done although a check of a cell was against it.</summary>
    public bool? Accept { get; init; }

    internal override bool NeedsPlace => false;

    internal override bool Overwrites => true;

    internal override void Play(Player p) => p.Editor.ShowCase(p.Sheet(this), Name, OverFormulas == true, Accept == true);

    internal override bool IsSound() => base.IsSound() && Name is { Length: > 0 and <= SheetCases.MostLetters };
}

public sealed record CaseResultsStep(IReadOnlyList<CellPos> Results) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override IEnumerable<(string On, Area Area)> Sources() => Results.Select(r => this.Source(r));

    internal override void Play(Player p) => p.Editor.SetCaseResults(p.Sheet(this), [.. Results.Select(r => p.Now(this, r))]);

    internal override bool IsSound() => base.IsSound() && Results is { Count: <= 100 } && Results.All(WhatIfTable.IsCell);
}

/// <summary>All cases beside each other on a new sheet.</summary>
public sealed record ReportCasesStep(IReadOnlyList<CellPos> Results, IReadOnlyList<CellLabel> Labels, string Name, string Made) : MacroStep
{
    internal override bool NeedsPlace => false;

    internal override IEnumerable<(string On, Area Area)> Sources() => Results.Concat(Labels.Take(100).Select(l => l.At)).Select(r => this.Source(r));

    internal override void Play(Player p) => p.Made(Made, p.Editor.ReportCases(p.Sheet(this), [.. Results.Select(r => p.Now(this, r))], Labels.Select(l => (At: p.Now(this, l.At), l.Text)).DistinctBy(l => l.At).ToDictionary(l => l.At, l => l.Text), Name));

    internal override bool IsSound() => base.IsSound() && Results is { Count: <= 100 } && Results.All(WhatIfTable.IsCell) && Labels is { Count: <= 40_000 } && Labels.All(l => WhatIfTable.IsCell(l.At) && l.Text is { Length: <= MaxText })
        && Name is { Length: > 0 and <= 31 } && Made is { Length: > 0 and <= 31 };
}

/// <summary>A "what if" table.</summary>
public sealed record WhatIfTableStep(IReadOnlyList<WhatIfResult> Results, WhatIfInput First, WhatIfInput? Second) : MacroStep
{
    internal override IEnumerable<(string On, Area Area)> Sources() => [.. Results.Select(r => this.Source(r.At, r.On)), this.Source(First.At), .. Second is null ? [] : new[] { this.Source(Second.At) }];

    internal override bool Overwrites => true;

    internal override void Play(Player p)
    {
        var (sheet, at) = p.Place(this);
        // What it is about goes along as well, or it would show what comes of other cells.
        p.Editor.MakeWhatIfTable(sheet, new WhatIfTable([.. Results.Select(r => r with { On = r.On is { } on ? p.NameNow(on) ?? on : null, At = p.Now(this, r.At, r.On) })], First with { At = p.Now(this, First.At) },
            Second is null ? null : Second with { At = p.Now(this, Second.At) }, at.TopLeft), overwrite: true);
    }

    internal override bool IsSound() => base.IsSound() && new WhatIfTable(Results, First, Second, default).IsSound();
}

/// <summary>A list looked ahead on a new sheet.</summary>
public sealed record ForecastStep(Area Values, int? Times, int Ahead, int Season, double Certainty, bool Sum, string Name, string Made) : MacroStep
{
    /// <summary>Gaps count as nothing.</summary>
    public bool? GapsAreZero { get; init; }

    internal override bool NeedsPlace => false;

    internal override IEnumerable<(string On, Area Area)> Sources() => [(On, Values)];

    internal override void Play(Player p)
    {
        // To the new end of the list, like everything else that reached to its end.
        var (sheet, now) = p.Place(this, On, Values, wider: false);
        int? times = Times is { } t ? t + now.Col1 - Values.Col1 : null;
        p.Made(Made, p.Editor.MakeForecast(new ForecastPlan(sheet, now, times, Ahead, Season, Certainty, Sum) { GapsAreZero = GapsAreZero == true }, Name));
    }

    internal override bool IsSound() => base.IsSound() && new ForecastPlan(null!, Values, Times, Ahead, Season, Certainty, Sum).IsSound() && Name is { Length: > 0 and <= 31 } && Made is { Length: > 0 and <= 31 };
}
