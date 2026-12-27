// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Common.Files;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files.Foreign;

/// <summary>
/// Opens whatever is in a file, not what it is called: banks, accounting programs and web pages hand out texts, web pages and XML under the name of a
/// workbook, and an old workbook may be called .xlsx.
/// </summary>
public static class ForeignFile
{
    private enum What { Excel, Old, OpenDocument, FlatDocument, SpreadsheetXml, Page, Text, Unknown }

    /// <summary>Opens a file as what it is.</summary>
    /// <param name="content">All of it.</param>
    /// <param name="culture">The language of numbers and dates.</param>
    /// <param name="sheetName">What the sheet of a text or a page is called.</param>
    /// <param name="isText">The name says that it is a text: then only what is certainly something else is taken for that.</param>
    /// <returns>The workbook, and how it was read when that can be chosen.</returns>
    /// <exception cref="FileOpenException">Nobody can make a table of it.</exception>
    public static (Workbook Book, TextImport? Import) Open(byte[] content, CultureInfo culture, string sheetName, bool isText = false)
    {
        var what = Look(content);
        if (isText && what == What.Page)
        {
            try
            {
                return WebPage.Read(content, culture, sheetName);
            }
            catch (FileOpenException e) when (e.Problem == OpenProblem.NoTable)
            {
                what = What.Text;
            }
        }
        what = isText && (what == What.Unknown || content.Length == 0) ? What.Text : what;
        switch (what)
        {
            case What.Old:
                return (OldWorkbook.Read(content, culture), null);
            case What.OpenDocument:
                return (OpenDocument.Read(content, culture), null);
            case What.FlatDocument:
                return (OpenDocument.ReadFlat(content, culture), null);
            case What.SpreadsheetXml:
                return (SpreadsheetXml.Read(content, culture), null);
            case What.Page:
                return WebPage.Read(content, culture, sheetName);
            case What.Text:
                var import = new TextImport(content, culture);
                return (Csv.Read(import, import.Guess, culture, sheetName), import);
            default:
                return (XlsxReader.Read(content, culture), null);
        }
    }

    private static What Look(byte[] file)
    {
        if (file.Length >= 4 && file[0] == 'P' && file[1] == 'K')
        {
            return OpenDocument.IsOne(file) ? What.OpenDocument : What.Excel;
        }
        if (OldWorkbook.IsOne(file))
        {
            return What.Old;
        }
        if (file.Length >= 4 && file[0] == 0xD0 && file[1] == 0xCF || file.Length == 0)
        {
            return What.Excel;
        }
        if (Mime.IsOne(file))
        {
            return What.Page;
        }
        // The first letters are enough; half a letter at the end does not matter.
        var head = Csv.Decode(file.Length > 40_000 ? Whole(file[..40_000]) : file, CultureInfo.InvariantCulture).Text;
        if (!IsWritten(head))
        {
            return What.Unknown;
        }
        var start = head.AsSpan().TrimStart();
        if (start.Length == 0 || start[0] != '<')
        {
            return What.Text;
        }
        bool Has(string text) => head.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Has(SpreadsheetXml.Name) && !Has("<html"))
        {
            return What.SpreadsheetXml;
        }
        if (Has(Odf.Office.NamespaceName) && !Has("<html"))
        {
            return What.FlatDocument;
        }
        string[] marks = ["<html", "<!doctype html", "<table", "<body", "<head", "<meta", "<style", "<div", "<!--", "<?xml", "<p>", "<center", "<font", "<title", "<script", "<b>", "<h1", "<h2", "<span", "<form", "<br"];
        foreach (var mark in marks)
        {
            if (start.StartsWith(mark, StringComparison.OrdinalIgnoreCase))
            {
                // Any other XML is told from a page by having no table; that is said then.
                return What.Page;
            }
        }
        return What.Text;
    }

    /// <summary>Cuts at the end of a letter of UTF-8, so that a part of a file is not taken for something else.</summary>
    private static byte[] Whole(byte[] part)
    {
        var end = part.Length;
        while (end > part.Length - 4 && (part[end - 1] & 0xC0) == 0x80)
        {
            end--;
        }
        return end > 0 && end > part.Length - 4 && part[end - 1] >= 0xC0 ? part[..(end - 1)] : part;
    }

    /// <summary>Whether somebody could have written it: a picture or a program is full of signs no text has.</summary>
    private static bool IsWritten(string text)
    {
        var strange = 0;
        foreach (var c in text)
        {
            strange += c < ' ' && c is not ('\t' or '\r' or '\n' or '\f' or (char)0x1A) || c is (char)0xFFFD or (char)0x7F ? 1 : 0;
        }
        return text.Length > 0 && strange <= text.Length / 500;
    }
}
