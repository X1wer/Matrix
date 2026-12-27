// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Documents;

namespace Matrix.Sheets.UI.Printing;

/// <summary>The pages of one or more sheets, one after the other. The numbers go on from sheet to sheet, unless one begins with a number of its own.</summary>
public sealed class BookPages : DocumentPaginator
{
    private readonly int[] _starts;

    public BookPages(IReadOnlyList<SheetPages> parts)
    {
        // An empty sheet takes no paper.
        Parts = [.. parts.Where(p => p.PageCount > 0)];
        _starts = new int[Parts.Count];
        var number = 1;
        for (var i = 0; i < Parts.Count; i++)
        {
            _starts[i] = PageCount;
            PageCount += Parts[i].PageCount;
        }
        for (var i = 0; i < Parts.Count; i++)
        {
            number = Parts[i].Settings.FirstNumber ?? number;
            Parts[i].Among(_starts[i], PageCount, number);
            number += Parts[i].PageCount;
        }
    }

    public IReadOnlyList<SheetPages> Parts { get; }

    public override int PageCount { get; }

    public override bool IsPageCountValid => true;

    /// <summary>The cells on every page (not on those with notes).</summary>
    public IReadOnlyList<PageCells> Pages => [.. Parts.SelectMany(p => p.Pages)];

    /// <summary>The sheet a page belongs to, and its number among those of the sheet.</summary>
    public (SheetPages Part, int Number) At(int page)
    {
        var i = Array.BinarySearch(_starts, page);
        i = i >= 0 ? i : ~i - 1;
        return (Parts[i], page - _starts[i]);
    }

    /// <summary>The first page of a sheet; -1 when it has none.</summary>
    public int StartOf(Model.Sheet sheet) => Parts.ToList().FindIndex(p => p.Sheet == sheet) is >= 0 and var i ? _starts[i] : -1;

    public override Size PageSize
    {
        get => Parts.Count > 0 ? Parts[0].PageSize : new Size(794, 1123);
        // Every sheet has a paper of its own.
        set
        {
        }
    }

    public override IDocumentPaginatorSource? Source => null;

    public override DocumentPage GetPage(int pageNumber)
    {
        if (pageNumber < 0 || pageNumber >= PageCount)
        {
            return DocumentPage.Missing;
        }
        var (part, number) = At(pageNumber);
        return part.GetPage(number);
    }
}
