// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>What a macro says about paper and windows, as far as the workbook alone does not remember it.</summary>
public sealed partial class VbaRunner
{
    /// <summary>How large it is printed: with a scale, or into so many pages (null: as many as it takes). Excel remembers both, whichever of the two counts.</summary>
    internal sealed record PaperFit(bool IsOn, int Scale, int? Wide, int? Tall);

    private readonly Dictionary<Sheet, PaperFit> _fits = [];

    internal PaperFit FitOf(Sheet sheet)
    {
        if (_fits.TryGetValue(sheet, out var known))
        {
            return known;
        }
        var page = PageSettings.Of(sheet);
        int? Pages(string name) => int.TryParse((string?)sheet.Element("pageSetup")?.Attribute(name) ?? "1", NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n is > 0 and <= 32_767 ? n : null : 1;
        var isOn = Sheet.Flag(sheet.Element("sheetPr")?.Element(sheet.N + "pageSetUpPr"), "fitToPage", false);
        return _fits[sheet] = new PaperFit(isOn, page.Scale, Pages("fitToWidth"), Pages("fitToHeight"));
    }

    internal void Fit(Sheet sheet, Func<PaperFit, PaperFit> change)
    {
        var fit = _fits[sheet] = change(FitOf(sheet));
        Editor.SetPage(sheet, PageSettings.Of(sheet) with { FitWidth = fit is { IsOn: true, Wide: not null }, FitHeight = fit is { IsOn: true, Tall: not null }, Wide = fit is { IsOn: true, Wide: { } w } ? w : 1, Tall = fit is { IsOn: true, Tall: { } t } ? t : 1, Scale = fit.Scale });
        Touch(sheet, Area.Of(0, 0));
    }

    // ---- The window ----

    /// <summary>What a macro has said about the zoom; it does not count, but it is told when it is asked for.</summary>
    internal Dictionary<(Sheet Sheet, ViewKind View), double> Zooms { get; } = [];

    internal double ZoomOf(Sheet sheet) => Zooms.TryGetValue((sheet, sheet.ViewAs), out var said) ? said : Math.Round(sheet.Zoom * 100);

    /// <summary>Rows and columns that were cut off before they were held: when they are let go, the window is still cut there.</summary>
    private readonly HashSet<Sheet> _heldFromCut = [];

    private static double High(Sheet sheet, int row) => sheet.Cells.Props(row) is { Hidden: true } ? 0 : Math.Round((sheet.Cells.Props(row).Height ?? sheet.DefaultRowHeight) * 96 / 72);

    private static double Wide(Sheet sheet, int col) => sheet.ColumnAt(col) is { Hidden: true } ? 0 : Math.Truncate((256 * (sheet.ColumnAt(col)?.Width ?? sheet.DefaultColWidth) + Math.Truncate(128 / 7.0)) / 256 * 7);

    /// <summary>How many rows and columns are above and before the place where the window is cut, or stay in sight.</summary>
    internal (int Rows, int Cols) SplitOf(Sheet sheet)
    {
        if (sheet is not { FrozenRows: 0, FrozenCols: 0 })
        {
            return (sheet.FrozenRows, sheet.FrozenCols);
        }
        if (sheet.Cut is not { } cut)
        {
            return (0, 0);
        }
        int Count(double size, int from, int most, Func<Sheet, int, double> of)
        {
            var n = 0;
            for (var left = size; left >= 1 && from + n < most && n < 1000; n++)
            {
                WorkGuard.Tick();
                left -= of(sheet, from + n);
            }
            return n;
        }
        var top = sheet.ScrolledTo;
        return (Count(cut.Down, top.Row, A1.MaxRows, High), Count(cut.Across, top.Col, A1.MaxCols, Wide));
    }

    /// <summary>Cuts the window there; what was held is only cut from now on.</summary>
    internal void Split(Sheet sheet, int rows, int cols)
    {
        if (SplitOf(sheet) == (rows, cols) && sheet is { FrozenRows: 0, FrozenCols: 0 })
        {
            return;
        }
        _heldFromCut.Remove(sheet);
        if (rows == 0 && cols == 0)
        {
            if (sheet.Cut is null)
            {
                Editor.Freeze(sheet, 0, 0);
            }
            else
            {
                Editor.CutWindow(sheet, null);
            }
            return;
        }
        double Size(int count, int from, int most, Func<Sheet, int, double> of)
        {
            var sum = 0.0;
            for (var i = 0; i < count && from + i < most; i++)
            {
                WorkGuard.Tick();
                sum += of(sheet, from + i);
            }
            return sum;
        }
        var top = sheet.ScrolledTo;
        Editor.CutWindow(sheet, new WindowCut(Size(rows, top.Row, A1.MaxRows, High), Size(cols, top.Col, A1.MaxCols, Wide)));
    }

    /// <summary>Lets rows and columns stay in sight: those above the cut, and without one those above the active cell. Or lets them go again.</summary>
    internal void Hold(Sheet sheet, bool on)
    {
        var isHeld = sheet is not { FrozenRows: 0, FrozenCols: 0 };
        if (on == isHeld)
        {
            return;
        }
        if (!on)
        {
            var (rows, cols) = (sheet.FrozenRows, sheet.FrozenCols);
            var wasCut = _heldFromCut.Remove(sheet) || (string?)sheet.Element("sheetViews")?.Elements().FirstOrDefault()?.Element(sheet.N + "pane")?.Attribute("state") == "frozenSplit";
            Editor.Freeze(sheet, 0, 0);
            if (wasCut)
            {
                Split(sheet, rows, cols);
            }
            return;
        }
        if (SplitOf(sheet) is var (down, across) && (down, across) != (0, 0))
        {
            Editor.Freeze(sheet, down, across);
            _heldFromCut.Add(sheet);
            return;
        }
        var at = SelectionOn(sheet).Active.Area;
        Editor.Freeze(sheet, at.Row1, at.Col1);
    }
}
