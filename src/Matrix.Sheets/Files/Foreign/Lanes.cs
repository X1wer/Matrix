// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files.Foreign;

/// <summary>
/// Areas that do not lie over each other, gone through from the top of a sheet to its bottom: those that reach into the row in question stand beside each other, so
/// one look finds out whether a place is free. (Asking each of them would take minutes with the hundred thousands of areas a small file can name.)
/// </summary>
internal sealed class Lanes
{
    /// <param name="Id">From 1: what is not there has 0.</param>
    private readonly record struct Lane(int Col1, int Col2, int Row2, int Id);

    private readonly SortedSet<Lane> _open = new(Comparer<Lane>.Create((a, b) => a.Col1 != b.Col1 ? a.Col1.CompareTo(b.Col1) : a.Id.CompareTo(b.Id)));
    private readonly PriorityQueue<Lane, int> _ends = new();

    /// <summary>Goes on to a row further down; never back.</summary>
    public void To(int row)
    {
        while (_ends.TryPeek(out var lane, out var end) && end < row)
        {
            _ends.Dequeue();
            _open.Remove(lane);
        }
    }

    /// <summary>The numbers of those that reach into the row and lie over these columns.</summary>
    public IEnumerable<int> Over(int col1, int col2)
    {
        var last = new Lane(col2, 0, 0, int.MaxValue);
        while (_open.GetViewBetween(new Lane(int.MinValue, 0, 0, 0), last).Max is { Id: > 0 } lane && lane.Col2 >= col1)
        {
            yield return lane.Id - 1;
            last = lane with { Id = lane.Id - 1 };
        }
    }

    public bool IsFree(int col1, int col2) => !Over(col1, col2).Any();

    /// <summary>It begins in the row in question.</summary>
    public void Add(Area area, int id)
    {
        var lane = new Lane(area.Col1, area.Col2, area.Row2, id + 1);
        _open.Add(lane);
        _ends.Enqueue(lane, lane.Row2);
    }
}
