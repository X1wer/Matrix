// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Tests;

/// <summary>
/// Workbooks with pivot tables written by hand the way Excel writes them. The cells of the tables are written down here,
/// too; the program must come to the same ones by itself.
/// </summary>
public static class PivotSample
{
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    /// <param name="Data">The list on the sheet "Adatok"; text beginning with a digit is typed in as a number or a day.</param>
    /// <param name="Cells">The pivot table's cells from A1 on, on the sheet "Kimutatás".</param>
    public sealed record Parts(string[][] Data, object?[][] Cells, string Definition, string Cache, string Records);

    public static byte[] Build(Parts p, Action<Editor>? more = null)
    {
        var book = Workbook.Create(Hu, "Adatok");
        var ed = new Editor(book);
        var data = book.Sheets[0];
        for (var r = 0; r < p.Data.Length; r++)
        {
            for (var c = 0; c < p.Data[r].Length; c++)
            {
                if (p.Data[r][c].Length > 0)
                {
                    ed.SetInput(data, r, c, p.Data[r][c]);
                }
            }
        }
        var sheet = ed.AddSheet(1, "Kimutatás");
        book.History.Run("x", () =>
        {
            for (var r = 0; r < p.Cells.Length; r++)
            {
                for (var c = 0; c < p.Cells[r].Length; c++)
                {
                    if (p.Cells[r][c] is { } v)
                    {
                        book.Put(sheet, r, c, new Cell(v is string s ? s : Convert.ToDouble(v, CultureInfo.InvariantCulture)));
                    }
                }
            }
        });
        more?.Invoke(ed);
        var package = OoxmlPackage.Read(XlsxWriter.Write(book));
        var main = package.MainPart!;
        var home = package.Rels(main).Where(r => r.Kind == "worksheet").ElementAt(1).Target;
        const string sml = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        package.Set("xl/pivotCache/pivotCacheDefinition1.xml", XElement.Parse(p.Cache), sml + "pivotCacheDefinition+xml");
        package.Set("xl/pivotCache/pivotCacheRecords1.xml", XElement.Parse(p.Records), sml + "pivotCacheRecords+xml");
        package.Set("xl/pivotTables/pivotTable1.xml", XElement.Parse(p.Definition), sml + "pivotTable+xml");
        package.AddRel("xl/pivotCache/pivotCacheDefinition1.xml", R + "/pivotCacheRecords", "xl/pivotCache/pivotCacheRecords1.xml");
        package.AddRel("xl/pivotTables/pivotTable1.xml", R + "/pivotCacheDefinition", "xl/pivotCache/pivotCacheDefinition1.xml");
        package.AddRel(home, R + "/pivotTable", "xl/pivotTables/pivotTable1.xml");
        var id = package.AddRel(main, R + "/pivotCacheDefinition", "xl/pivotCache/pivotCacheDefinition1.xml");
        var xml = package.Xml(main)!;
        XNamespace n = FullSample.Main;
        xml.Element(n + "calcPr")!.AddAfterSelf(new XElement(n + "pivotCaches", new XElement(n + "pivotCache", new XAttribute("cacheId", 12), new XAttribute(XNamespace.Get(R) + "id", id))));
        package.Set(main, xml);
        return package.ToBytes();
    }

    private const string Common = "applyNumberFormats=\"0\" applyBorderFormats=\"0\" applyFontFormats=\"0\" applyPatternFormats=\"0\" applyAlignmentFormats=\"0\" applyWidthHeightFormats=\"1\" dataCaption=\"Értékek\" updatedVersion=\"6\" minRefreshableVersion=\"3\" useAutoFormatting=\"1\" itemPrintTitles=\"1\" createdVersion=\"6\" indent=\"0\"";
    private const string Style = "<pivotTableStyleInfo name=\"PivotStyleLight16\" showRowHeaders=\"1\" showColHeaders=\"1\" showRowStripes=\"0\" showColStripes=\"0\" showLastColumn=\"1\"/>";
    private const string CacheHead = $"xmlns=\"{FullSample.Main}\" xmlns:r=\"{R}\" r:id=\"rId1\" refreshedBy=\"Minta\" refreshedDate=\"46000.5\" createdVersion=\"6\" refreshedVersion=\"6\" minRefreshableVersion=\"3\"";

    /// <summary>Regions with their products going down, years across: the form Excel gives a new pivot table.</summary>
    public static readonly Parts Compact = new(
        [
            ["Régió", "Termék", "Év", "Ár"],
            ["Nyugat", "alma", "2025", "10"], ["Kelet", "alma", "2025", "20"], ["Kelet", "körte", "2026", "5"], ["Nyugat", "körte", "2026", "7"],
            ["Kelet", "alma", "2026", "8"], ["Nyugat", "alma", "2026", "3"], ["Kelet", "körte", "2025", "2,5"], ["Nyugat", "szilva", "2025", "4"],
        ],
        [
            [], [],
            ["Összeg / Ár", "Oszlopcímkék"],
            ["Sorcímkék", 2025, 2026, "Végösszeg"],
            ["Kelet", 22.5, 13, 35.5],
            ["alma", 20, 8, 28],
            ["körte", 2.5, 5, 7.5],
            ["Nyugat", 14, 10, 24],
            ["alma", 10, 3, 13],
            ["körte", null, 7, 7],
            ["szilva", 4, null, 4],
            ["Végösszeg", 36.5, 23, 59.5],
        ],
        $"<pivotTableDefinition xmlns=\"{FullSample.Main}\" name=\"Kimutatás1\" cacheId=\"12\" {Common} outline=\"1\" outlineData=\"1\" multipleFieldFilters=\"0\"><location ref=\"A3:D12\" firstHeaderRow=\"1\" firstDataRow=\"2\" firstDataCol=\"1\"/>"
        + "<pivotFields count=\"4\"><pivotField axis=\"axisRow\" showAll=\"0\"><items count=\"3\"><item x=\"1\"/><item x=\"0\"/><item t=\"default\"/></items></pivotField><pivotField axis=\"axisRow\" showAll=\"0\"><items count=\"4\"><item x=\"0\"/><item x=\"1\"/><item x=\"2\"/><item t=\"default\"/></items></pivotField>"
        + "<pivotField axis=\"axisCol\" showAll=\"0\"><items count=\"3\"><item x=\"0\"/><item x=\"1\"/><item t=\"default\"/></items></pivotField><pivotField dataField=\"1\" showAll=\"0\"/></pivotFields>"
        + "<rowFields count=\"2\"><field x=\"0\"/><field x=\"1\"/></rowFields><rowItems count=\"8\"><i><x/></i><i r=\"1\"><x/></i><i r=\"1\"><x v=\"1\"/></i><i><x v=\"1\"/></i><i r=\"1\"><x/></i><i r=\"1\"><x v=\"1\"/></i><i r=\"1\"><x v=\"2\"/></i><i t=\"grand\"><x/></i></rowItems>"
        + "<colFields count=\"1\"><field x=\"2\"/></colFields><colItems count=\"3\"><i><x/></i><i><x v=\"1\"/></i><i t=\"grand\"><x/></i></colItems><dataFields count=\"1\"><dataField name=\"Összeg / Ár\" fld=\"3\" baseField=\"0\" baseItem=\"0\"/></dataFields>"
        + $"{Style}<extLst><ext uri=\"{{962EF5D1-5CA2-4c93-8EF4-DBF5C05439D2}}\" xmlns:x14=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/main\"><x14:pivotTableDefinition hideValuesRow=\"1\" xmlns:xm=\"http://schemas.microsoft.com/office/excel/2006/main\"/></ext></extLst></pivotTableDefinition>",
        $"<pivotCacheDefinition {CacheHead} recordCount=\"8\"><cacheSource type=\"worksheet\"><worksheetSource ref=\"A1:D9\" sheet=\"Adatok\"/></cacheSource><cacheFields count=\"4\"><cacheField name=\"Régió\" numFmtId=\"0\"><sharedItems count=\"2\"><s v=\"Nyugat\"/><s v=\"Kelet\"/></sharedItems></cacheField>"
        + "<cacheField name=\"Termék\" numFmtId=\"0\"><sharedItems count=\"3\"><s v=\"alma\"/><s v=\"körte\"/><s v=\"szilva\"/></sharedItems></cacheField><cacheField name=\"Év\" numFmtId=\"0\"><sharedItems containsSemiMixedTypes=\"0\" containsString=\"0\" containsNumber=\"1\" containsInteger=\"1\" minValue=\"2025\" maxValue=\"2026\" count=\"2\"><n v=\"2025\"/><n v=\"2026\"/></sharedItems></cacheField>"
        + "<cacheField name=\"Ár\" numFmtId=\"0\"><sharedItems containsSemiMixedTypes=\"0\" containsString=\"0\" containsNumber=\"1\" minValue=\"2.5\" maxValue=\"20\"/></cacheField></cacheFields></pivotCacheDefinition>",
        $"<pivotCacheRecords xmlns=\"{FullSample.Main}\" count=\"8\"><r><x v=\"0\"/><x v=\"0\"/><x v=\"0\"/><n v=\"10\"/></r><r><x v=\"1\"/><x v=\"0\"/><x v=\"0\"/><n v=\"20\"/></r><r><x v=\"1\"/><x v=\"1\"/><x v=\"1\"/><n v=\"5\"/></r><r><x v=\"0\"/><x v=\"1\"/><x v=\"1\"/><n v=\"7\"/></r>"
        + "<r><x v=\"1\"/><x v=\"0\"/><x v=\"1\"/><n v=\"8\"/></r><r><x v=\"0\"/><x v=\"0\"/><x v=\"1\"/><n v=\"3\"/></r><r><x v=\"1\"/><x v=\"1\"/><x v=\"0\"/><n v=\"2.5\"/></r><r><x v=\"0\"/><x v=\"2\"/><x v=\"0\"/><n v=\"4\"/></r></pivotCacheRecords>");

    private static string Groups(string first, string last, params string[] middle) => $"<groupItems count=\"{middle.Length + 2}\"><s v=\"&lt;{first}\"/>{string.Concat(middle.Select(m => $"<s v=\"{m}\"/>"))}<s v=\"&gt;{last}\"/></groupItems>";

    private static string Items(int count) => string.Concat(Enumerable.Range(0, count).Select(i => $"<item x=\"{i}\"/>"));

    /// <summary>Days by year and month in the tabular form, two values beside each other, a filter with one shop chosen.</summary>
    public static readonly Parts ByMonth = new(
        [
            ["Dátum", "Kategória", "Bolt", "Ár"],
            ["2025.11.05", "étel", "Sarki", "100"], ["2025.11.20", "ital", "Sarki", "50"], ["2025.12.24", "étel", "Nagy", "70"],
            ["2026.01.02", "étel", "Sarki", "30"], ["2026.01.15", "ital", "Nagy", "20"], ["2026.03.01", "ital", "Sarki", "10"],
        ],
        [
            ["Bolt", "Sarki"],
            [],
            ["Évek", "Dátum", "Összeg / Ár", "Darab / Ár"],
            ["2025", "nov", 150, 2],
            ["2025 összesen", null, 150, 2],
            ["2026", "jan", 30, 1],
            [null, "márc", 10, 1],
            ["2026 összesen", null, 40, 2],
            ["Végösszeg", null, 190, 4],
        ],
        $"<pivotTableDefinition xmlns=\"{FullSample.Main}\" name=\"Havi\" cacheId=\"12\" {Common} compact=\"0\" compactData=\"0\" multipleFieldFilters=\"0\"><location ref=\"A3:D9\" firstHeaderRow=\"0\" firstDataRow=\"1\" firstDataCol=\"2\" rowPageCount=\"1\" colPageCount=\"1\"/>"
        + $"<pivotFields count=\"5\"><pivotField axis=\"axisRow\" compact=\"0\" numFmtId=\"14\" outline=\"0\" showAll=\"0\"><items count=\"15\">{Items(14)}<item t=\"default\"/></items></pivotField><pivotField compact=\"0\" outline=\"0\" showAll=\"0\"/>"
        + "<pivotField axis=\"axisPage\" compact=\"0\" outline=\"0\" showAll=\"0\"><items count=\"3\"><item x=\"1\"/><item x=\"0\"/><item t=\"default\"/></items></pivotField><pivotField dataField=\"1\" compact=\"0\" outline=\"0\" showAll=\"0\"/>"
        + $"<pivotField axis=\"axisRow\" compact=\"0\" outline=\"0\" showAll=\"0\"><items count=\"5\">{Items(4)}<item t=\"default\"/></items></pivotField></pivotFields>"
        + "<rowFields count=\"2\"><field x=\"4\"/><field x=\"0\"/></rowFields><rowItems count=\"6\"><i><x v=\"1\"/><x v=\"11\"/></i><i t=\"default\"><x v=\"1\"/></i><i><x v=\"2\"/><x v=\"1\"/></i><i r=\"1\"><x v=\"3\"/></i><i t=\"default\"><x v=\"2\"/></i><i t=\"grand\"><x/></i></rowItems>"
        + "<colFields count=\"1\"><field x=\"-2\"/></colFields><colItems count=\"2\"><i><x/></i><i i=\"1\"><x v=\"1\"/></i></colItems><pageFields count=\"1\"><pageField fld=\"2\" item=\"1\" hier=\"-1\"/></pageFields>"
        + $"<dataFields count=\"2\"><dataField name=\"Összeg / Ár\" fld=\"3\" baseField=\"0\" baseItem=\"0\" numFmtId=\"3\"/><dataField name=\"Darab / Ár\" fld=\"3\" subtotal=\"count\" baseField=\"0\" baseItem=\"0\"/></dataFields>{Style}</pivotTableDefinition>",
        $"<pivotCacheDefinition {CacheHead} recordCount=\"6\"><cacheSource type=\"worksheet\"><worksheetSource ref=\"A1:D7\" sheet=\"Adatok\"/></cacheSource><cacheFields count=\"5\"><cacheField name=\"Dátum\" numFmtId=\"14\"><sharedItems containsSemiMixedTypes=\"0\" containsNonDate=\"0\" containsDate=\"1\" containsString=\"0\" minDate=\"2025-11-05T00:00:00\" maxDate=\"2026-03-02T00:00:00\" count=\"6\">"
        + "<d v=\"2025-11-05T00:00:00\"/><d v=\"2025-11-20T00:00:00\"/><d v=\"2025-12-24T00:00:00\"/><d v=\"2026-01-02T00:00:00\"/><d v=\"2026-01-15T00:00:00\"/><d v=\"2026-03-01T00:00:00\"/></sharedItems><fieldGroup par=\"4\" base=\"0\"><rangePr groupBy=\"months\" startDate=\"2025-11-05T00:00:00\" endDate=\"2026-03-02T00:00:00\"/>"
        + Groups("2025. 11. 05.", "2026. 03. 02.", "jan", "febr", "márc", "ápr", "máj", "jún", "júl", "aug", "szept", "okt", "nov", "dec") + "</fieldGroup></cacheField><cacheField name=\"Kategória\" numFmtId=\"0\"><sharedItems/></cacheField><cacheField name=\"Bolt\" numFmtId=\"0\"><sharedItems count=\"2\"><s v=\"Sarki\"/><s v=\"Nagy\"/></sharedItems></cacheField>"
        + "<cacheField name=\"Ár\" numFmtId=\"0\"><sharedItems containsSemiMixedTypes=\"0\" containsString=\"0\" containsNumber=\"1\" containsInteger=\"1\" minValue=\"10\" maxValue=\"100\"/></cacheField><cacheField name=\"Évek\" numFmtId=\"0\" databaseField=\"0\"><fieldGroup base=\"0\"><rangePr groupBy=\"years\" startDate=\"2025-11-05T00:00:00\" endDate=\"2026-03-02T00:00:00\"/>"
        + Groups("2025. 11. 05.", "2026. 03. 02.", "2025", "2026") + "</fieldGroup></cacheField></cacheFields></pivotCacheDefinition>",
        $"<pivotCacheRecords xmlns=\"{FullSample.Main}\" count=\"6\"><r><x v=\"0\"/><s v=\"étel\"/><x v=\"0\"/><n v=\"100\"/></r><r><x v=\"1\"/><s v=\"ital\"/><x v=\"0\"/><n v=\"50\"/></r><r><x v=\"2\"/><s v=\"étel\"/><x v=\"1\"/><n v=\"70\"/></r>"
        + "<r><x v=\"3\"/><s v=\"étel\"/><x v=\"0\"/><n v=\"30\"/></r><r><x v=\"4\"/><s v=\"ital\"/><x v=\"1\"/><n v=\"20\"/></r><r><x v=\"5\"/><s v=\"ital\"/><x v=\"0\"/><n v=\"10\"/></r></pivotCacheRecords>");
}
