// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>Edits only macros of Excel ask for: the panels have no need of a chart with nothing in it, or of a series without cells. A recording never holds one of them.</summary>
public sealed partial class Editor
{
    /// <summary>Lays a chart on a sheet that shows nothing yet.</summary>
    /// <returns>Which one it is among the drawings of the sheet.</returns>
    internal int AddEmptyChart(Sheet sheet, ChartForm form, DrawingPlace place)
    {
        CheckObjects(sheet);
        var edit = ChartEdit.New(sheet);
        edit.FillEmpty(form);
        return AddDrawing("undo.addChart", sheet, place, (package, part, number) => ChartFrame(package, part, edit.Space, new XElement(Xdr + "cNvPr", new XAttribute("id", number), new XAttribute("name", (Hungarian ? "Diagram " : "Chart ") + (number - 1))), place.Size));
    }

    /// <summary>Changes something in a chart of the older kind; those of Excel 2016 are described in another way.</summary>
    internal void EditChart(Sheet sheet, Drawing drawing, Action<ChartEdit> change) =>
        ChangeChart("undo.chartSeries", sheet, drawing, e => change(e as ChartEdit ?? throw new EditRefusedException("refused.chartKind")), _ => new SkippedStep("undo.chartSeries"));
}
