// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Media;

namespace Matrix.Shell;

/// <summary>
/// Letters with a name out of a file. For Windows such a name can also be a place, "\\somewhere\share\#Name", and it would fetch the letters
/// from there: opening a file must never lead anywhere, so only plain names go through.
/// </summary>
public static class FontNames
{
    /// <summary>Files made with Office's fonts are shown with a similar one where those are missing.</summary>
    private const string Others = "Calibri, Carlito, Segoe UI";

    public static bool IsPlain(string name) => name.Length is > 0 and <= 100 && !name.AsSpan().ContainsAny("/\\:#");

    /// <summary>The name with those that take its place when it is not there.</summary>
    public static string Source(string name) => IsPlain(name) ? name + ", " + Others : Others;

    public static FontFamily Family(string name) => new(Source(name));
}
