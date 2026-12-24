// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Common.Forms;

/// <summary>What is wrong with a field that has been taken all the same, or came from somewhere else.</summary>
public enum FlawKind
{
    None,

    /// <summary>It should be filled in.</summary>
    Missing,

    /// <summary>It may stand on one record only.</summary>
    Twice,

    /// <summary>There is no such thing in the table it refers to.</summary>
    Orphan,
}

/// <summary>Where a field leads.</summary>
/// <param name="Source">The records it refers to.</param>
/// <param name="Record">The one that is meant; -1 when there is none.</param>
/// <param name="Key">The field of <paramref name="Source"/> that is compared.</param>
public sealed record LinkedRecord(IRecordSource Source, int Record, int Key);

/// <summary>Records that refer to another one: the invoices of a customer.</summary>
/// <param name="Source">The table they are in.</param>
/// <param name="Records">Which of its records, in order.</param>
/// <param name="Field">The field that refers.</param>
/// <param name="Key">What stands there, as it would be typed; empty when the record cannot be referred to yet.</param>
public sealed record RelatedRecords(IRecordSource Source, IReadOnlyList<int> Records, int Field, string Key);
