// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Common.Files;

/// <summary>Why a file cannot be opened; the window has an understandable sentence for each.</summary>
public enum OpenProblem
{
    /// <summary>Not a file of the expected kind, or not a file the program knows.</summary>
    NotKnown,

    /// <summary>A workbook from before Excel 97 (.xls), older than those that can be read.</summary>
    OldFormat,

    /// <summary>Protected with a password.</summary>
    Encrypted,

    Damaged,

    Empty,

    TooLarge,

    /// <summary>A web page, or something like it, in which there is no table: a bank may hand out a message under the name of the list one has asked for.</summary>
    NoTable,

    /// <summary>The file cannot be read (missing, locked, no permission).</summary>
    NoAccess,
}

public sealed class FileOpenException(OpenProblem problem, string message, Exception? inner = null) : Exception(message, inner)
{
    public OpenProblem Problem { get; } = problem;
}
