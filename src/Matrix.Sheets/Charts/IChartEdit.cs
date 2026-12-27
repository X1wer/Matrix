// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>What can be changed in every chart, however its file describes it.</summary>
internal interface IChartEdit
{
    /// <summary>The whole description.</summary>
    XElement Space { get; }

    /// <summary>Takes other cells for the data.</summary>
    void SetSource(ChartSource source);

    /// <summary>The heading of the chart; empty for none.</summary>
    void SetTitle(string text);

    /// <summary>The words along an axis; empty for none.</summary>
    void SetAxisTitle(string axis, string text);

    /// <summary>Where the numbers of an axis begin and end; null leaves it to the program.</summary>
    void SetLimits(string axis, double? min, double? max);

    /// <summary>Where the list of the series stands; null for nowhere.</summary>
    void SetLegend(Side? side);

    /// <summary>Whether values are written beside the marks.</summary>
    void SetLabels(bool shown);

    /// <summary>The colour of a series or of one of its points; null gives it back to the program.</summary>
    void SetColor(int index, int? point, Rgb? color);

    /// <summary>Leaves only what can be recognized in a very small picture.</summary>
    void Strip();
}
