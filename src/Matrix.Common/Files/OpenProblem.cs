// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Common.Files;

/// <summary>Why a file cannot be opened; the window has an understandable sentence for each.</summary>
public enum OpenProblem
{
    /// <summary>Not a file of the expected kind, or not a file the program knows.</summary>
    NotKnown,

    /// <summary>An old binary Office file (.xls).</summary>
    OldFormat,

    /// <summary>A binary workbook (.xlsb).</summary>
    BinaryFormat,

    /// <summary>Protected with a password.</summary>
    Encrypted,

    Damaged,

    Empty,

    TooLarge,

    /// <summary>The file cannot be read (missing, locked, no permission).</summary>
    NoAccess,
}

public sealed class FileOpenException(OpenProblem problem, string message, Exception? inner = null) : Exception(message, inner)
{
    public OpenProblem Problem { get; } = problem;
}
