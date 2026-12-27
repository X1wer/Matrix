// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Xps;
using System.Windows.Xps.Packaging;
using System.Windows.Xps.Serialization;

namespace Matrix.Shell;

/// <summary>The paper a page is made for.</summary>
public sealed record PaperKind(PageMediaSizeName? Name, double Width, double Height, bool IsLandscape);

/// <summary>Prints pages; tests write them into a file.</summary>
public interface IPrinting
{
    /// <summary>Lets the user choose a printer, and sends the pages there.</summary>
    /// <param name="title">What the work is called in the list of the printer.</param>
    /// <param name="pages">The pages.</param>
    /// <param name="paper">The paper of each of them.</param>
    /// <returns>False when the user has changed their mind.</returns>
    bool Print(string title, DocumentPaginator pages, Func<int, PaperKind> paper);
}

public sealed class WindowsPrinting : IPrinting
{
    public bool Print(string title, DocumentPaginator pages, Func<int, PaperKind> paper)
    {
        var dialog = new PrintDialog { UserPageRangeEnabled = true, MinPage = 1, MaxPage = (uint)pages.PageCount, PageRange = new PageRange(1, pages.PageCount) };
        Set(dialog.PrintTicket, paper(0));
        if (dialog.ShowDialog() != true)
        {
            return false;
        }
        var first = 0;
        if (dialog.PageRangeSelection == PageRangeSelection.UserPages)
        {
            var some = new SomePages(pages, dialog.PageRange);
            (first, pages) = (some.First, some);
        }
        // The user may have chosen another printer in the dialog: our paper goes with it.
        Set(dialog.PrintTicket, paper(first));
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            dialog.PrintQueue.CurrentJobSettings.Description = title;
            Send(PrintQueue.CreateXpsDocumentWriter(dialog.PrintQueue), dialog.PrintTicket, pages, i => paper(first + i), t => dialog.PrintQueue.MergeAndValidatePrintTicket(dialog.PrintTicket, t).ValidatedPrintTicket);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
        return true;
    }

    /// <summary>Every page may lie on a paper of its own: sheets that stand and sheets that lie are printed in one go.</summary>
    internal static void Send(XpsDocumentWriter to, PrintTicket? ticket, DocumentPaginator pages, Func<int, PaperKind> paper, Func<PrintTicket, PrintTicket> possible)
    {
        var known = new Dictionary<PaperKind, PrintTicket>();
        var page = 0;
        to.WritingPrintTicketRequired += (_, e) =>
        {
            if (e.CurrentPrintTicketLevel == PrintTicketLevel.FixedDocumentSequencePrintTicket)
            {
                e.CurrentPrintTicket = ticket;
            }
            else if (e.CurrentPrintTicketLevel == PrintTicketLevel.FixedPagePrintTicket && page < pages.PageCount)
            {
                var kind = paper(page++);
                if (!known.TryGetValue(kind, out var own))
                {
                    own = new PrintTicket();
                    Set(own, kind);
                    known[kind] = own = possible(own);
                }
                e.CurrentPrintTicket = own;
            }
        };
        to.Write(pages);
    }

    private static void Set(PrintTicket? ticket, PaperKind paper)
    {
        if (ticket is null)
        {
            return;
        }
        ticket.PageOrientation = paper.IsLandscape ? PageOrientation.Landscape : PageOrientation.Portrait;
        ticket.PageMediaSize = paper.Name is { } name ? new PageMediaSize(name, paper.Width, paper.Height) : new PageMediaSize(paper.Width, paper.Height);
    }

    /// <summary>Some of the pages.</summary>
    private sealed class SomePages(DocumentPaginator all, PageRange range) : DocumentPaginator
    {
        private readonly int _last = Math.Clamp(Math.Max(range.PageFrom, range.PageTo), 1, all.PageCount) - 1;

        public int First { get; } = Math.Clamp(Math.Min(range.PageFrom, range.PageTo), 1, all.PageCount) - 1;

        public override bool IsPageCountValid => true;

        public override int PageCount => _last - First + 1;

        public override Size PageSize { get => all.PageSize; set => all.PageSize = value; }

        public override IDocumentPaginatorSource? Source => null;

        public override DocumentPage GetPage(int pageNumber) => all.GetPage(First + pageNumber);
    }
}

/// <summary>Prints into a file, the way the pages go to a printer.</summary>
public sealed class TestPrinting(string file) : IPrinting
{
    public string File => file;

    public string? Title { get; private set; }

    public bool Print(string title, DocumentPaginator pages, Func<int, PaperKind> paper)
    {
        Title = title;
        System.IO.File.Delete(file);
        using var document = new XpsDocument(file, FileAccess.ReadWrite);
        WindowsPrinting.Send(XpsDocument.CreateXpsDocumentWriter(document), new PrintTicket(), pages, paper, t => t);
        return true;
    }
}
