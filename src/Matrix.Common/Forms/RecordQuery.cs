// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Common.Forms;

/// <summary>How a condition compares.</summary>
public enum QueryTest
{
    Equal,
    NotEqual,
    Greater,
    AtLeast,
    Less,
    AtMost,
    Begins,
    Ends,
    Contains,
    Lacks,

    /// <summary>Nothing stands there.</summary>
    Empty,

    /// <summary>Anything stands there.</summary>
    Filled,
}

/// <summary>A column a question is about.</summary>
/// <param name="Column">The name of the column.</param>
/// <param name="Through">
/// Empty: a column of the table that is asked. Otherwise the name of its column that refers to another table; then
/// <paramref name="Column"/> is one of that table: the town of the customer an invoice is for.
/// </param>
public sealed record QueryField(string Column, string Through = "");

/// <param name="Field">What is looked at.</param>
/// <param name="Test">How it is compared.</param>
/// <param name="Value">With what, as it would be typed.</param>
public sealed record QueryCondition(QueryField Field, QueryTest Test, string Value = "")
{
    /// <summary>It needs nothing to compare with.</summary>
    public bool IsComplete => Test is QueryTest.Empty or QueryTest.Filled;
}

/// <summary>"Show those where…": a simple question to one table.</summary>
/// <param name="Fields">What is to be seen of each record.</param>
/// <param name="Conditions">Which records are meant; without any, all of them.</param>
/// <param name="IsAny">One of the conditions is enough.</param>
public sealed record RecordQuery(IReadOnlyList<QueryField> Fields, IReadOnlyList<QueryCondition> Conditions, bool IsAny = false);
