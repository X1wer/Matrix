// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text;

namespace Matrix.Tests;

/// <summary>
/// Builds a workbook by hand, in the shape Excel writes, that holds one of (nearly) everything: formulas, a shared and a
/// dynamic array formula, formats, merged cells, conditional formats (old and x14), sparklines, a table, a pivot table with
/// its cache, a chart, a chart sheet, a picture, notes, a threaded comment, data validation, links, names, custom XML,
/// printer settings, a hidden sheet, a part of an unknown kind and (xlsm) a macro project.
/// </summary>
public static class FullSample
{
    public const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Pkg = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private const string Decl = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n";

    /// <summary>The macros in the sample with macros.</summary>
    public static readonly byte[] MacroProject = new VbaSample { Modules = [new("ThisWorkbook", Sheets.Vba.VbaModuleKind.Document, ""), new("Munka1", Sheets.Vba.VbaModuleKind.Document, ""), new("Költségek", Sheets.Vba.VbaModuleKind.Standard, VbaSample.Budget)] }.Build();

    /// <summary>Only the beginning of a project of macros, and then nonsense.</summary>
    public static readonly byte[] Rubbish = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, .. Enumerable.Range(0, 3000).Select(i => (byte)(i * 7 % 251))];

    /// <summary>A 2 × 2 red PNG.</summary>
    public static readonly byte[] Picture = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==");

    public static byte[] Build(bool macros = false)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in Parts(macros))
            {
                var e = zip.CreateEntry(name);
                e.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var s = e.Open();
                s.Write(bytes);
            }
        }
        return ms.ToArray();
    }

    private static string Rels(params (string Id, string Type, string Target)[] rels) =>
        Decl + $"<Relationships xmlns=\"{Pkg}\">" + string.Concat(rels.Select(r => $"<Relationship Id=\"{r.Id}\" Type=\"{r.Type}\" Target=\"{r.Target}\"{(r.Target.Contains(':') ? " TargetMode=\"External\"" : "")}/>")) + "</Relationships>";

    private static IEnumerable<(string Name, byte[] Bytes)> Parts(bool macros)
    {
        var parts = new List<(string, byte[])>();
        void Text(string name, string text) => parts.Add((name, Encoding.UTF8.GetBytes(text)));

        const string sml = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        Text("[Content_Types].xml", Decl + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
            + "<Default Extension=\"bin\" ContentType=\"" + sml + "printerSettings\"/>"
            + "<Default Extension=\"png\" ContentType=\"image/png\"/>"
            + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
            + "<Default Extension=\"vml\" ContentType=\"application/vnd.openxmlformats-officedocument.vmlDrawing\"/>"
            + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
            + $"<Override PartName=\"/xl/workbook.xml\" ContentType=\"{(macros ? "application/vnd.ms-excel.sheet.macroEnabled.main+xml" : sml + "sheet.main+xml")}\"/>"
            + string.Concat(Enumerable.Range(1, 4).Select(i => $"<Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"{sml}worksheet+xml\"/>"))
            + $"<Override PartName=\"/xl/chartsheets/sheet1.xml\" ContentType=\"{sml}chartsheet+xml\"/>"
            + "<Override PartName=\"/xl/theme/theme1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.theme+xml\"/>"
            + $"<Override PartName=\"/xl/styles.xml\" ContentType=\"{sml}styles+xml\"/>"
            + $"<Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"{sml}sharedStrings+xml\"/>"
            + $"<Override PartName=\"/xl/calcChain.xml\" ContentType=\"{sml}calcChain+xml\"/>"
            + $"<Override PartName=\"/xl/metadata.xml\" ContentType=\"{sml}sheetMetadata+xml\"/>"
            + $"<Override PartName=\"/xl/tables/table1.xml\" ContentType=\"{sml}table+xml\"/>"
            + $"<Override PartName=\"/xl/comments1.xml\" ContentType=\"{sml}comments+xml\"/>"
            + "<Override PartName=\"/xl/threadedComments/threadedComment1.xml\" ContentType=\"application/vnd.ms-excel.threadedcomments+xml\"/>"
            + "<Override PartName=\"/xl/persons/person.xml\" ContentType=\"application/vnd.ms-excel.person+xml\"/>"
            + "<Override PartName=\"/xl/drawings/drawing1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawing+xml\"/>"
            + "<Override PartName=\"/xl/drawings/drawing2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawing+xml\"/>"
            + "<Override PartName=\"/xl/charts/chart1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawingml.chart+xml\"/>"
            + "<Override PartName=\"/xl/charts/chart2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawingml.chart+xml\"/>"
            + $"<Override PartName=\"/xl/pivotCache/pivotCacheDefinition1.xml\" ContentType=\"{sml}pivotCacheDefinition+xml\"/>"
            + $"<Override PartName=\"/xl/pivotCache/pivotCacheRecords1.xml\" ContentType=\"{sml}pivotCacheRecords+xml\"/>"
            + $"<Override PartName=\"/xl/pivotTables/pivotTable1.xml\" ContentType=\"{sml}pivotTable+xml\"/>"
            + "<Override PartName=\"/customXml/itemProps1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.customXmlProperties+xml\"/>"
            + "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>"
            + "<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>"
            + "<Override PartName=\"/docProps/custom.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.custom-properties+xml\"/>"
            + (macros ? "<Override PartName=\"/xl/vbaProject.bin\" ContentType=\"application/vnd.ms-office.vbaProject\"/>" : "")
            + "</Types>");
        Text("_rels/.rels", Rels(("rId1", R + "/officeDocument", "xl/workbook.xml"),
            ("rId2", "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties", "docProps/core.xml"),
            ("rId3", R + "/extended-properties", "docProps/app.xml"), ("rId4", R + "/custom-properties", "docProps/custom.xml")));
        Text("docProps/core.xml", Decl + "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"><dc:creator>Minta</dc:creator><dcterms:created xsi:type=\"dcterms:W3CDTF\">2026-01-02T03:04:05Z</dcterms:created></cp:coreProperties>");
        Text("docProps/app.xml", Decl + "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>Microsoft Excel</Application><AppVersion>16.0300</AppVersion></Properties>");
        Text("docProps/custom.xml", Decl + "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/custom-properties\" xmlns:vt=\"http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes\"><property fmtid=\"{D5CDD505-2E9C-101B-9397-08002B2CF9AE}\" pid=\"2\" name=\"Projekt\"><vt:lpwstr>Minta</vt:lpwstr></property></Properties>");
        Text("customXml/item1.xml", "<adat xmlns=\"urn:minta\">megmarad</adat>");
        Text("customXml/itemProps1.xml", Decl + "<ds:datastoreItem ds:itemID=\"{11111111-2222-3333-4444-555555555555}\" xmlns:ds=\"http://schemas.openxmlformats.org/officeDocument/2006/customXml\"><ds:schemaRefs/></ds:datastoreItem>");
        Text("customXml/_rels/item1.xml.rels", Rels(("rId1", R + "/customXmlProps", "itemProps1.xml")));

        Text("xl/workbook.xml", Decl + $"<workbook xmlns=\"{Main}\" xmlns:r=\"{R}\" xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" mc:Ignorable=\"x15\" xmlns:x15=\"http://schemas.microsoft.com/office/spreadsheetml/2010/11/main\">"
            + "<fileVersion appName=\"xl\" lastEdited=\"7\" lowestEdited=\"7\" rupBuild=\"27928\"/><workbookPr defaultThemeVersion=\"166925\"/>"
            + "<bookViews><workbookView xWindow=\"0\" yWindow=\"0\" windowWidth=\"28800\" windowHeight=\"15000\" activeTab=\"0\"/></bookViews>"
            + "<sheets><sheet name=\"Költségek\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"Adatok\" sheetId=\"2\" r:id=\"rId2\"/><sheet name=\"Kimutatás lap\" sheetId=\"3\" r:id=\"rId3\"/><sheet name=\"Rejtett\" sheetId=\"4\" state=\"hidden\" r:id=\"rId4\"/><sheet name=\"Diagramlap\" sheetId=\"5\" r:id=\"rId5\"/></sheets>"
            + "<definedNames><definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"0\" hidden=\"1\">Költségek!$A$3:$D$8</definedName><definedName name=\"_xlnm.Print_Area\" localSheetId=\"0\">Költségek!$A$1:$F$12</definedName><definedName name=\"_xlnm.Print_Titles\" localSheetId=\"0\">Költségek!$1:$3</definedName><definedName name=\"Áfa\">Rejtett!$A$1</definedName></definedNames>"
            + "<calcPr calcId=\"191029\"/><pivotCaches><pivotCache cacheId=\"7\" r:id=\"rId10\"/></pivotCaches>"
            + "<extLst><ext uri=\"{140A7094-0E35-4892-8432-C4D2E57EDEB5}\" xmlns:x15=\"http://schemas.microsoft.com/office/spreadsheetml/2010/11/main\"><x15:workbookPr chartTrackingRefBase=\"1\"/></ext></extLst></workbook>");
        var wbRels = new List<(string, string, string)>
        {
            ("rId1", R + "/worksheet", "worksheets/sheet1.xml"), ("rId2", R + "/worksheet", "worksheets/sheet2.xml"), ("rId3", R + "/worksheet", "worksheets/sheet3.xml"),
            ("rId4", R + "/worksheet", "worksheets/sheet4.xml"), ("rId5", R + "/chartsheet", "chartsheets/sheet1.xml"), ("rId6", R + "/theme", "theme/theme1.xml"),
            ("rId7", R + "/styles", "styles.xml"), ("rId8", R + "/sharedStrings", "sharedStrings.xml"), ("rId9", R + "/calcChain", "calcChain.xml"),
            ("rId10", R + "/pivotCacheDefinition", "pivotCache/pivotCacheDefinition1.xml"), ("rId11", R + "/sheetMetadata", "metadata.xml"),
            ("rId12", "http://schemas.microsoft.com/office/2017/10/relationships/person", "persons/person.xml"), ("rId13", R + "/customXml", "../customXml/item1.xml"),
            ("rId14", "urn:minta:jovobeli-resz", "jovobeli/valami1.xml"),
        };
        if (macros)
        {
            wbRels.Add(("rId15", "http://schemas.microsoft.com/office/2006/relationships/vbaProject", "vbaProject.bin"));
            parts.Add(("xl/vbaProject.bin", MacroProject));
        }
        Text("xl/_rels/workbook.xml.rels", Rels([.. wbRels]));
        Text("xl/jovobeli/valami1.xml", "<valami xmlns=\"urn:minta:jovobeli\">ismeretlen rész</valami>");
        Text("xl/theme/theme1.xml", Theme);
        Text("xl/styles.xml", Styles);
        Text("xl/calcChain.xml", Decl + $"<calcChain xmlns=\"{Main}\"><c r=\"D4\" i=\"1\"/><c r=\"D5\"/><c r=\"D6\"/><c r=\"D7\"/><c r=\"D8\"/><c r=\"D9\"/><c r=\"F4\"/></calcChain>");
        Text("xl/metadata.xml", Decl + $"<metadata xmlns=\"{Main}\" xmlns:xda=\"http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray\"><metadataTypes count=\"1\"><metadataType name=\"XLDAPR\" minSupportedVersion=\"120000\" copy=\"1\" pasteAll=\"1\" pasteValues=\"1\" merge=\"1\" splitFirst=\"1\" rowColShift=\"1\" clearFormats=\"1\" clearComments=\"1\" assign=\"1\" coerce=\"1\" cellMeta=\"1\"/></metadataTypes><futureMetadata name=\"XLDAPR\" count=\"1\"><bk><extLst><ext uri=\"{{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}}\"><xda:dynamicArrayProperties fDynamic=\"1\" fCollapsed=\"0\"/></ext></extLst></bk></futureMetadata><cellMetadata count=\"1\"><bk><rc t=\"1\" v=\"0\"/></bk></cellMetadata></metadata>");
        Text("xl/persons/person.xml", Decl + "<personList xmlns=\"http://schemas.microsoft.com/office/spreadsheetml/2018/threadedcomments\"><person displayName=\"Minta\" id=\"{AAAAAAAA-0000-0000-0000-000000000001}\" userId=\"minta\" providerId=\"None\"/></personList>");

        Text("xl/sharedStrings.xml", Decl + $"<sst xmlns=\"{Main}\" count=\"17\" uniqueCount=\"12\">"
            + "<si><r><t xml:space=\"preserve\">Havi </t></r><r><rPr><b/><sz val=\"14\"/><color rgb=\"FFFF0000\"/><rFont val=\"Calibri\"/><family val=\"2\"/><scheme val=\"minor\"/></rPr><t>költségek</t></r></si>"
            + "<si><t>Tétel</t></si><si><t>Hónap</t></si><si><t>Összeg</t></si><si><t>Áfával</t></si>"
            + "<si><t>Lakbér</t></si><si><t>Villany</t></si><si><t>Gáz</t></si><si><t>Víz</t></si><si><t>Internet</t></si><si><t>Összesen</t></si><si><t>részletek</t></si></sst>");

        Text("xl/worksheets/sheet1.xml", Sheet1);
        Text("xl/worksheets/_rels/sheet1.xml.rels", Rels(("rId1", R + "/drawing", "../drawings/drawing1.xml"), ("rId2", R + "/vmlDrawing", "../drawings/vmlDrawing1.vml"),
            ("rId3", R + "/comments", "../comments1.xml"), ("rId4", R + "/printerSettings", "../printerSettings/printerSettings1.bin"),
            ("rId5", R + "/hyperlink", "https://example.com/"), ("rId6", "http://schemas.microsoft.com/office/2017/10/relationships/threadedComment", "../threadedComments/threadedComment1.xml"),
            // Links nobody should be led to by a click: a script, a program on the disk, one on the network. And a letter.
            ("rId7", R + "/hyperlink", "javascript:alert(1)"), ("rId8", R + "/hyperlink", "file:///C:/Windows/System32/calc.exe"), ("rId9", R + "/hyperlink", "file:///\\\\szerver\\megosztas\\program.exe"),
            ("rId10", R + "/hyperlink", "mailto:minta@example.com?subject=K%C3%B6lts%C3%A9gek")));
        parts.Add(("xl/printerSettings/printerSettings1.bin", [.. Enumerable.Range(0, 220).Select(i => (byte)i)]));
        Text("xl/comments1.xml", Decl + $"<comments xmlns=\"{Main}\"><authors><author>Minta</author><author>tc={{BBBBBBBB-0000-0000-0000-000000000001}}</author></authors><commentList><comment ref=\"A4\" authorId=\"0\" shapeId=\"0\"><text><r><t>Ez egy jegyzet</t></r></text></comment><comment ref=\"B5\" authorId=\"1\" shapeId=\"0\"><text><t>[Threaded comment] Kérdés</t></text></comment></commentList></comments>");
        Text("xl/threadedComments/threadedComment1.xml", Decl + "<ThreadedComments xmlns=\"http://schemas.microsoft.com/office/spreadsheetml/2018/threadedcomments\"><threadedComment ref=\"B5\" dT=\"2026-01-02T03:04:05.00\" personId=\"{AAAAAAAA-0000-0000-0000-000000000001}\" id=\"{BBBBBBBB-0000-0000-0000-000000000001}\"><text>Kérdés</text></threadedComment><threadedComment ref=\"B5\" dT=\"2026-01-03T03:04:05.00\" personId=\"{AAAAAAAA-0000-0000-0000-000000000001}\" id=\"{BBBBBBBB-0000-0000-0000-000000000002}\" parentId=\"{BBBBBBBB-0000-0000-0000-000000000001}\"><text>Válasz</text></threadedComment></ThreadedComments>");
        Text("xl/drawings/vmlDrawing1.vml", "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:o=\"urn:schemas-microsoft-com:office:office\" xmlns:x=\"urn:schemas-microsoft-com:office:excel\"><o:shapelayout v:ext=\"edit\"><o:idmap v:ext=\"edit\" data=\"1\"/></o:shapelayout><v:shapetype id=\"_x0000_t202\" coordsize=\"21600,21600\" o:spt=\"202\" path=\"m,l,21600r21600,l21600,xe\"><v:stroke joinstyle=\"miter\"/><v:path gradientshapeok=\"t\" o:connecttype=\"rect\"/></v:shapetype>"
            + "<v:shape id=\"_x0000_s1025\" type=\"#_x0000_t202\" style=\"position:absolute;margin-left:60pt;margin-top:40pt;width:108pt;height:60pt;z-index:1;visibility:hidden\" fillcolor=\"#ffffe1\" o:insetmode=\"auto\"><v:fill color2=\"#ffffe1\"/><v:shadow on=\"t\" color=\"black\" obscured=\"t\"/><v:path o:connecttype=\"none\"/><v:textbox style=\"mso-direction-alt:auto\"><div style=\"text-align:left\"></div></v:textbox><x:ClientData ObjectType=\"Note\"><x:MoveWithCells/><x:SizeWithCells/><x:Anchor>1, 15, 2, 10, 3, 31, 6, 9</x:Anchor><x:AutoFill>False</x:AutoFill><x:Row>3</x:Row><x:Column>0</x:Column></x:ClientData></v:shape>"
            + "<v:shape id=\"_x0000_s1026\" type=\"#_x0000_t202\" style=\"position:absolute;visibility:hidden\" fillcolor=\"#ffffe1\" o:insetmode=\"auto\"><v:fill color2=\"#ffffe1\"/><x:ClientData ObjectType=\"Note\"><x:MoveWithCells/><x:SizeWithCells/><x:Anchor>2, 15, 3, 10, 4, 31, 7, 9</x:Anchor><x:AutoFill>False</x:AutoFill><x:Row>4</x:Row><x:Column>1</x:Column></x:ClientData></v:shape></xml>");
        Text("xl/drawings/drawing1.xml", Decl + $"<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"{A}\">"
            + "<xdr:twoCellAnchor><xdr:from><xdr:col>7</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>2</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>13</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>16</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>"
            + $"<xdr:graphicFrame macro=\"\"><xdr:nvGraphicFramePr><xdr:cNvPr id=\"2\" name=\"Diagram 1\"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr><xdr:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/></xdr:xfrm><a:graphic><a:graphicData uri=\"{C}\"><c:chart xmlns:c=\"{C}\" xmlns:r=\"{R}\" r:id=\"rId1\"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor>"
            + $"<xdr:oneCellAnchor><xdr:from><xdr:col>7</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>18</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:ext cx=\"952500\" cy=\"952500\"/><xdr:pic><xdr:nvPicPr><xdr:cNvPr id=\"3\" name=\"Kép 2\" descr=\"piros\"/><xdr:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></xdr:cNvPicPr></xdr:nvPicPr><xdr:blipFill><a:blip xmlns:r=\"{R}\" r:embed=\"rId2\"/><a:stretch><a:fillRect/></a:stretch></xdr:blipFill><xdr:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"952500\" cy=\"952500\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></xdr:spPr></xdr:pic><xdr:clientData/></xdr:oneCellAnchor>"
            + "<xdr:twoCellAnchor><xdr:from><xdr:col>10</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>18</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>12</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>21</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to><xdr:sp macro=\"\" textlink=\"\"><xdr:nvSpPr><xdr:cNvPr id=\"4\" name=\"Szövegdoboz 3\"/><xdr:cNvSpPr txBox=\"1\"/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"1\" cy=\"1\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></xdr:spPr><xdr:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"hu-HU\"/><a:t>Szövegdoboz</a:t></a:r></a:p></xdr:txBody></xdr:sp><xdr:clientData/></xdr:twoCellAnchor></xdr:wsDr>");
        Text("xl/drawings/_rels/drawing1.xml.rels", Rels(("rId1", R + "/chart", "../charts/chart1.xml"), ("rId2", R + "/image", "../media/image1.png")));
        parts.Add(("xl/media/image1.png", Picture));
        Text("xl/charts/chart1.xml", Chart("Költségek!$A$4:$A$8", "Költségek!$C$4:$C$8", "Költségek!$C$3"));
        Text("xl/charts/chart2.xml", Chart("Adatok!$A$2:$A$5", "Adatok!$B$2:$B$5", "Adatok!$B$1"));

        Text("xl/worksheets/sheet2.xml", Decl + $"<worksheet xmlns=\"{Main}\" xmlns:r=\"{R}\"><dimension ref=\"A1:C5\"/><sheetViews><sheetView workbookViewId=\"0\"/></sheetViews><sheetFormatPr defaultRowHeight=\"15\"/><sheetData>"
            + "<row r=\"1\"><c r=\"A1\" t=\"inlineStr\"><is><t>Név</t></is></c><c r=\"B1\" t=\"inlineStr\"><is><t>Darab</t></is></c><c r=\"C1\" t=\"inlineStr\"><is><t>Dupla</t></is></c></row>"
            + "<row r=\"2\"><c r=\"A2\" t=\"inlineStr\"><is><t>alma</t></is></c><c r=\"B2\"><v>3</v></c><c r=\"C2\"><f>Tabla1[[#This Row],[Darab]]*2</f><v>6</v></c></row>"
            + "<row r=\"3\"><c r=\"A3\" t=\"inlineStr\"><is><t>körte</t></is></c><c r=\"B3\"><v>5</v></c><c r=\"C3\"><f>Tabla1[[#This Row],[Darab]]*2</f><v>10</v></c></row>"
            + "<row r=\"4\"><c r=\"A4\" t=\"inlineStr\"><is><t>alma</t></is></c><c r=\"B4\"><v>4</v></c><c r=\"C4\"><f>Tabla1[[#This Row],[Darab]]*2</f><v>8</v></c></row>"
            + "<row r=\"5\"><c r=\"A5\" t=\"inlineStr\"><is><t>szilva</t></is></c><c r=\"B5\"><v>10</v></c><c r=\"C5\"><f>Tabla1[[#This Row],[Darab]]*2</f><v>20</v></c></row>"
            + "</sheetData><pageMargins left=\"0.7\" right=\"0.7\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/><tableParts count=\"1\"><tablePart r:id=\"rId1\"/></tableParts></worksheet>");
        Text("xl/worksheets/_rels/sheet2.xml.rels", Rels(("rId1", R + "/table", "../tables/table1.xml")));
        Text("xl/tables/table1.xml", Decl + $"<table xmlns=\"{Main}\" id=\"1\" name=\"Tabla1\" displayName=\"Tabla1\" ref=\"A1:C5\" totalsRowShown=\"0\"><autoFilter ref=\"A1:C5\"/><tableColumns count=\"3\"><tableColumn id=\"1\" name=\"Név\"/><tableColumn id=\"2\" name=\"Darab\"/><tableColumn id=\"3\" name=\"Dupla\"><calculatedColumnFormula>Tabla1[[#This Row],[Darab]]*2</calculatedColumnFormula></tableColumn></tableColumns><tableStyleInfo name=\"TableStyleMedium2\" showFirstColumn=\"0\" showLastColumn=\"0\" showRowStripes=\"1\" showColumnStripes=\"0\"/></table>");

        Text("xl/worksheets/sheet3.xml", Decl + $"<worksheet xmlns=\"{Main}\"><dimension ref=\"A3:B7\"/><sheetViews><sheetView workbookViewId=\"0\"/></sheetViews><sheetFormatPr defaultRowHeight=\"15\"/><sheetData>"
            + "<row r=\"3\"><c r=\"A3\" t=\"inlineStr\"><is><t>Sorcímkék</t></is></c><c r=\"B3\" t=\"inlineStr\"><is><t>Összeg / Darab</t></is></c></row>"
            + "<row r=\"4\"><c r=\"A4\" t=\"inlineStr\"><is><t>alma</t></is></c><c r=\"B4\"><v>7</v></c></row><row r=\"5\"><c r=\"A5\" t=\"inlineStr\"><is><t>körte</t></is></c><c r=\"B5\"><v>5</v></c></row>"
            + "<row r=\"6\"><c r=\"A6\" t=\"inlineStr\"><is><t>szilva</t></is></c><c r=\"B6\"><v>10</v></c></row><row r=\"7\"><c r=\"A7\" t=\"inlineStr\"><is><t>Végösszeg</t></is></c><c r=\"B7\"><v>22</v></c></row>"
            + "</sheetData><pageMargins left=\"0.7\" right=\"0.7\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/></worksheet>");
        Text("xl/worksheets/_rels/sheet3.xml.rels", Rels(("rId1", R + "/pivotTable", "../pivotTables/pivotTable1.xml")));
        Text("xl/pivotTables/pivotTable1.xml", Decl + $"<pivotTableDefinition xmlns=\"{Main}\" name=\"Kimutatás1\" cacheId=\"7\" applyNumberFormats=\"0\" applyBorderFormats=\"0\" applyFontFormats=\"0\" applyPatternFormats=\"0\" applyAlignmentFormats=\"0\" applyWidthHeightFormats=\"1\" dataCaption=\"Értékek\" updatedVersion=\"8\" minRefreshableVersion=\"3\" useAutoFormatting=\"1\" itemPrintTitles=\"1\" createdVersion=\"8\" indent=\"0\" outline=\"1\" outlineData=\"1\" multipleFieldFilters=\"0\"><location ref=\"A3:B7\" firstHeaderRow=\"1\" firstDataRow=\"1\" firstDataCol=\"1\"/><pivotFields count=\"3\"><pivotField axis=\"axisRow\" showAll=\"0\"><items count=\"4\"><item x=\"0\"/><item x=\"1\"/><item x=\"2\"/><item t=\"default\"/></items></pivotField><pivotField dataField=\"1\" showAll=\"0\"/><pivotField showAll=\"0\"/></pivotFields><rowFields count=\"1\"><field x=\"0\"/></rowFields><rowItems count=\"4\"><i><x/></i><i><x v=\"1\"/></i><i><x v=\"2\"/></i><i t=\"grand\"><x/></i></rowItems><colItems count=\"1\"><i/></colItems><dataFields count=\"1\"><dataField name=\"Összeg / Darab\" fld=\"1\" baseField=\"0\" baseItem=\"0\"/></dataFields><pivotTableStyleInfo name=\"PivotStyleLight16\" showRowHeaders=\"1\" showColHeaders=\"1\" showRowStripes=\"0\" showColStripes=\"0\" showLastColumn=\"1\"/></pivotTableDefinition>");
        Text("xl/pivotTables/_rels/pivotTable1.xml.rels", Rels(("rId1", R + "/pivotCacheDefinition", "../pivotCache/pivotCacheDefinition1.xml")));
        Text("xl/pivotCache/pivotCacheDefinition1.xml", Decl + $"<pivotCacheDefinition xmlns=\"{Main}\" xmlns:r=\"{R}\" r:id=\"rId1\" refreshedBy=\"Minta\" refreshedDate=\"46000\" createdVersion=\"8\" refreshedVersion=\"8\" minRefreshableVersion=\"3\" recordCount=\"4\"><cacheSource type=\"worksheet\"><worksheetSource ref=\"A1:C5\" sheet=\"Adatok\"/></cacheSource><cacheFields count=\"3\"><cacheField name=\"Név\" numFmtId=\"0\"><sharedItems count=\"3\"><s v=\"alma\"/><s v=\"körte\"/><s v=\"szilva\"/></sharedItems></cacheField><cacheField name=\"Darab\" numFmtId=\"0\"><sharedItems containsSemiMixedTypes=\"0\" containsString=\"0\" containsNumber=\"1\" containsInteger=\"1\" minValue=\"3\" maxValue=\"10\"/></cacheField><cacheField name=\"Dupla\" numFmtId=\"0\"><sharedItems containsSemiMixedTypes=\"0\" containsString=\"0\" containsNumber=\"1\" containsInteger=\"1\" minValue=\"6\" maxValue=\"20\"/></cacheField></cacheFields></pivotCacheDefinition>");
        Text("xl/pivotCache/_rels/pivotCacheDefinition1.xml.rels", Rels(("rId1", R + "/pivotCacheRecords", "pivotCacheRecords1.xml")));
        Text("xl/pivotCache/pivotCacheRecords1.xml", Decl + $"<pivotCacheRecords xmlns=\"{Main}\" count=\"4\"><r><x v=\"0\"/><n v=\"3\"/><n v=\"6\"/></r><r><x v=\"1\"/><n v=\"5\"/><n v=\"10\"/></r><r><x v=\"0\"/><n v=\"4\"/><n v=\"8\"/></r><r><x v=\"2\"/><n v=\"10\"/><n v=\"20\"/></r></pivotCacheRecords>");

        Text("xl/worksheets/sheet4.xml", Decl + $"<worksheet xmlns=\"{Main}\"><dimension ref=\"A1\"/><sheetViews><sheetView workbookViewId=\"0\"/></sheetViews><sheetFormatPr defaultRowHeight=\"15\"/><sheetData><row r=\"1\"><c r=\"A1\" s=\"3\"><v>0.27</v></c></row></sheetData><pageMargins left=\"0.7\" right=\"0.7\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/></worksheet>");
        Text("xl/chartsheets/sheet1.xml", Decl + $"<chartsheet xmlns=\"{Main}\" xmlns:r=\"{R}\"><sheetPr/><sheetViews><sheetView workbookViewId=\"0\"/></sheetViews><pageMargins left=\"0.7\" right=\"0.7\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/><drawing r:id=\"rId1\"/></chartsheet>");
        Text("xl/chartsheets/_rels/sheet1.xml.rels", Rels(("rId1", R + "/drawing", "../drawings/drawing2.xml")));
        Text("xl/drawings/drawing2.xml", Decl + $"<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"{A}\"><xdr:absoluteAnchor><xdr:pos x=\"0\" y=\"0\"/><xdr:ext cx=\"9303026\" cy=\"6073588\"/><xdr:graphicFrame macro=\"\"><xdr:nvGraphicFramePr><xdr:cNvPr id=\"2\" name=\"Diagram 1\"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr><xdr:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/></xdr:xfrm><a:graphic><a:graphicData uri=\"{C}\"><c:chart xmlns:c=\"{C}\" xmlns:r=\"{R}\" r:id=\"rId1\"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:absoluteAnchor></xdr:wsDr>");
        Text("xl/drawings/_rels/drawing2.xml.rels", Rels(("rId1", R + "/chart", "../charts/chart2.xml")));
        return parts;
    }

    private static string Chart(string cat, string val, string title) => Decl + $"<c:chartSpace xmlns:c=\"{C}\" xmlns:a=\"{A}\" xmlns:r=\"{R}\"><c:roundedCorners val=\"0\"/><c:chart><c:title><c:overlay val=\"0\"/></c:title><c:autoTitleDeleted val=\"0\"/><c:plotArea><c:layout/><c:barChart><c:barDir val=\"col\"/><c:grouping val=\"clustered\"/><c:varyColors val=\"0\"/><c:ser><c:idx val=\"0\"/><c:order val=\"0\"/><c:tx><c:strRef><c:f>{title}</c:f></c:strRef></c:tx><c:spPr><a:solidFill><a:srgbClr val=\"FF8800\"/></a:solidFill></c:spPr><c:invertIfNegative val=\"0\"/><c:cat><c:strRef><c:f>{cat}</c:f></c:strRef></c:cat><c:val><c:numRef><c:f>{val}</c:f></c:numRef></c:val></c:ser><c:gapWidth val=\"77\"/><c:axId val=\"1001\"/><c:axId val=\"1002\"/></c:barChart><c:catAx><c:axId val=\"1001\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"b\"/><c:crossAx val=\"1002\"/></c:catAx><c:valAx><c:axId val=\"1002\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"l\"/><c:crossAx val=\"1001\"/></c:valAx></c:plotArea><c:plotVisOnly val=\"1\"/><c:dispBlanksAs val=\"gap\"/></c:chart></c:chartSpace>";

    private static readonly string Sheet1 = Decl + $"<worksheet xmlns=\"{Main}\" xmlns:r=\"{R}\" xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" mc:Ignorable=\"x14ac xr\" xmlns:x14ac=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/ac\" xmlns:xr=\"http://schemas.microsoft.com/office/spreadsheetml/2014/revision\" xr:uid=\"{{00000000-0001-0000-0000-000000000000}}\">"
        + "<sheetPr><tabColor rgb=\"FF00B0F0\"/><outlinePr summaryBelow=\"0\"/></sheetPr><dimension ref=\"A1:F9\"/>"
        + "<sheetViews><sheetView showGridLines=\"0\" tabSelected=\"1\" zoomScale=\"120\" zoomScaleNormal=\"120\" workbookViewId=\"0\"><pane ySplit=\"3\" topLeftCell=\"A4\" activePane=\"bottomLeft\" state=\"frozen\"/><selection pane=\"bottomLeft\" activeCell=\"C5\" sqref=\"C5\"/></sheetView></sheetViews>"
        + "<sheetFormatPr defaultRowHeight=\"15\" outlineLevelRow=\"1\" x14ac:dyDescent=\"0.25\"/><cols><col min=\"1\" max=\"1\" width=\"24.7109375\" style=\"1\" customWidth=\"1\"/><col min=\"3\" max=\"4\" width=\"14.7109375\" bestFit=\"1\" customWidth=\"1\"/></cols><sheetData>"
        + "<row r=\"1\" spans=\"1:6\" ht=\"30\" customHeight=\"1\" x14ac:dyDescent=\"0.25\"><c r=\"A1\" s=\"5\" t=\"s\"><v>0</v></c><c r=\"B1\" s=\"5\"/><c r=\"C1\" s=\"5\"/><c r=\"D1\" s=\"5\"/></row>"
        + "<row r=\"3\" spans=\"1:6\" x14ac:dyDescent=\"0.25\"><c r=\"A3\" s=\"4\" t=\"s\"><v>1</v></c><c r=\"B3\" s=\"4\" t=\"s\"><v>2</v></c><c r=\"C3\" s=\"4\" t=\"s\"><v>3</v></c><c r=\"D3\" s=\"4\" t=\"s\"><v>4</v></c></row>"
        + "<row r=\"4\" spans=\"1:6\" outlineLevel=\"1\"><c r=\"A4\" s=\"1\" t=\"s\"><v>5</v></c><c r=\"B4\" s=\"6\"><v>46023</v></c><c r=\"C4\" s=\"2\"><v>180000</v></c><c r=\"D4\" s=\"2\"><f t=\"shared\" ref=\"D4:D8\" si=\"0\">C4*(1+Áfa)</f><v>228600</v></c><c r=\"F4\" cm=\"1\"><f t=\"array\" ref=\"F4:F6\">_xlfn._xlws.SORT(C4:C6)</f><v>12500</v></c></row>"
        + "<row r=\"5\" spans=\"1:6\" outlineLevel=\"1\"><c r=\"A5\" s=\"1\" t=\"s\"><v>6</v></c><c r=\"B5\" s=\"6\"><v>46024</v></c><c r=\"C5\" s=\"2\"><v>12500</v></c><c r=\"D5\" s=\"2\"><f t=\"shared\" si=\"0\"/><v>15875</v></c><c r=\"F5\"><v>21300</v></c></row>"
        + "<row r=\"6\" spans=\"1:6\" outlineLevel=\"1\"><c r=\"A6\" s=\"1\" t=\"s\"><v>7</v></c><c r=\"B6\" s=\"6\"><v>46025</v></c><c r=\"C6\" s=\"2\"><v>21300</v></c><c r=\"D6\" s=\"2\"><f t=\"shared\" si=\"0\"/><v>27051</v></c><c r=\"F6\"><v>180000</v></c></row>"
        + "<row r=\"7\" spans=\"1:6\"><c r=\"A7\" s=\"1\" t=\"s\"><v>8</v></c><c r=\"B7\" s=\"6\"><v>46026</v></c><c r=\"C7\" s=\"2\"><v>4300</v></c><c r=\"D7\" s=\"2\"><f t=\"shared\" si=\"0\"/><v>5461</v></c></row>"
        + "<row r=\"8\" spans=\"1:6\"><c r=\"A8\" s=\"1\" t=\"s\"><v>9</v></c><c r=\"B8\" s=\"6\"><v>46027</v></c><c r=\"C8\" s=\"2\"><v>7990</v></c><c r=\"D8\" s=\"2\"><f t=\"shared\" si=\"0\"/><v>10147.3</v></c></row>"
        + "<row r=\"9\" spans=\"1:6\"><c r=\"A9\" s=\"4\" t=\"s\"><v>10</v></c><c r=\"B9\" t=\"s\"><v>11</v></c><c r=\"C9\" s=\"2\"><f>SUM(C4:C8)</f><v>226090</v></c><c r=\"D9\" s=\"2\"><f>SUM(D4:D8)</f><v>287134.3</v></c></row>"
        + "</sheetData><autoFilter ref=\"A3:D8\"/><mergeCells count=\"1\"><mergeCell ref=\"A1:D1\"/></mergeCells>"
        + "<conditionalFormatting sqref=\"C4:C8\"><cfRule type=\"cellIs\" dxfId=\"0\" priority=\"1\" operator=\"greaterThan\"><formula>20000</formula></cfRule></conditionalFormatting>"
        + "<conditionalFormatting sqref=\"D4:D8\"><cfRule type=\"dataBar\" priority=\"2\"><dataBar><cfvo type=\"min\"/><cfvo type=\"max\"/><color rgb=\"FF638EC6\"/></dataBar><extLst><ext xmlns:x14=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/main\" uri=\"{B025F937-C7B1-47D3-B67F-A62EFF666E3E}\"><x14:id>{CCCCCCCC-0000-0000-0000-000000000001}</x14:id></ext></extLst></cfRule></conditionalFormatting>"
        + "<conditionalFormatting sqref=\"B4:B8\"><cfRule type=\"expression\" dxfId=\"1\" priority=\"3\" stopIfTrue=\"1\"><formula>$C4&gt;MAX($C$4:$C$8)/2</formula></cfRule></conditionalFormatting>"
        + "<conditionalFormatting sqref=\"A4:A8\"><cfRule type=\"containsText\" dxfId=\"0\" priority=\"4\" operator=\"containsText\" text=\"Vil\"><formula>NOT(ISERROR(SEARCH(\"Vil\",A4)))</formula></cfRule></conditionalFormatting>"
        + "<conditionalFormatting sqref=\"F4:F6\"><cfRule type=\"colorScale\" priority=\"5\"><colorScale><cfvo type=\"min\"/><cfvo type=\"percentile\" val=\"50\"/><cfvo type=\"max\"/><color rgb=\"FFF8696B\"/><color rgb=\"FFFFEB84\"/><color rgb=\"FF63BE7B\"/></colorScale></cfRule></conditionalFormatting>"
        + "<conditionalFormatting sqref=\"C4:C8\"><cfRule type=\"iconSet\" priority=\"6\"><iconSet iconSet=\"3Arrows\"><cfvo type=\"percent\" val=\"0\"/><cfvo type=\"percent\" val=\"5\"/><cfvo type=\"percent\" val=\"67\"/></iconSet></cfRule></conditionalFormatting>"
        + "<dataValidations count=\"3\" xWindow=\"200\" yWindow=\"300\"><dataValidation type=\"list\" allowBlank=\"1\" showInputMessage=\"1\" showErrorMessage=\"1\" sqref=\"A4:A8\" xr:uid=\"{00000000-0002-0000-0000-000000000000}\"><formula1>\"Lakbér,Villany,Gáz,Víz,Internet\"</formula1></dataValidation>"
        + "<dataValidation type=\"whole\" errorStyle=\"warning\" imeMode=\"off\" allowBlank=\"1\" showInputMessage=\"1\" showErrorMessage=\"1\" errorTitle=\"Összeg\" error=\"Az összeg 1 és 1 000 000 Ft között lehet.\" promptTitle=\"Összeg\" prompt=\"Forintban, kerekítve.\" sqref=\"C4:C8\"><formula1>1</formula1><formula2>MAX(1000000,$C$9)</formula2></dataValidation>"
        // As Excel writes items that have a comma in them.
        + "<dataValidation type=\"list\" allowBlank=\"1\" showErrorMessage=\"1\" sqref=\"E5:E8\"><mc:AlternateContent xmlns:x12ac=\"http://schemas.microsoft.com/office/spreadsheetml/2011/1/ac\"><mc:Choice Requires=\"x12ac\"><x12ac:list>\"1,5\",\"2,5\",3</x12ac:list></mc:Choice><mc:Fallback><formula1>\"1,5,2,5,3\"</formula1></mc:Fallback></mc:AlternateContent></dataValidation></dataValidations>"
        + "<hyperlinks><hyperlink ref=\"B9\" r:id=\"rId5\"/><hyperlink ref=\"A10\" location=\"Adatok!B2\" tooltip=\"Az adatokhoz\" display=\"Adatok\"/><hyperlink ref=\"A11\" r:id=\"rId7\"/><hyperlink ref=\"A12\" r:id=\"rId8\"/><hyperlink ref=\"A13\" r:id=\"rId9\"/><hyperlink ref=\"A14\" r:id=\"rId10\"/></hyperlinks><printOptions gridLines=\"1\"/><pageMargins left=\"0.5\" right=\"0.5\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/><pageSetup paperSize=\"9\" orientation=\"landscape\" r:id=\"rId4\"/><headerFooter><oddFooter>&amp;C&amp;P / &amp;N</oddFooter></headerFooter>"
        + "<drawing r:id=\"rId1\"/><legacyDrawing r:id=\"rId2\"/>"
        + "<extLst><ext uri=\"{78C0D931-6437-407d-A8EE-F0AAD7539E65}\" xmlns:x14=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/main\"><x14:conditionalFormattings><x14:conditionalFormatting xmlns:xm=\"http://schemas.microsoft.com/office/excel/2006/main\"><x14:cfRule type=\"dataBar\" id=\"{CCCCCCCC-0000-0000-0000-000000000001}\"><x14:dataBar minLength=\"0\" maxLength=\"100\" gradient=\"0\"><x14:cfvo type=\"autoMin\"/><x14:cfvo type=\"autoMax\"/><x14:negativeFillColor rgb=\"FFFF0000\"/><x14:axisColor rgb=\"FF000000\"/></x14:dataBar></x14:cfRule><xm:sqref>D4:D8</xm:sqref></x14:conditionalFormatting>"
        + "<x14:conditionalFormatting xmlns:xm=\"http://schemas.microsoft.com/office/excel/2006/main\"><x14:cfRule type=\"iconSet\" priority=\"7\" id=\"{CCCCCCCC-0000-0000-0000-000000000002}\"><x14:iconSet iconSet=\"3Stars\"><x14:cfvo type=\"percent\"><xm:f>0</xm:f></x14:cfvo><x14:cfvo type=\"num\"><xm:f>$D$5</xm:f></x14:cfvo><x14:cfvo type=\"num\" gte=\"0\"><xm:f>228600</xm:f></x14:cfvo></x14:iconSet></x14:cfRule><xm:sqref>D4:D8</xm:sqref></x14:conditionalFormatting>"
        + "<x14:conditionalFormatting xmlns:xm=\"http://schemas.microsoft.com/office/excel/2006/main\"><x14:cfRule type=\"expression\" priority=\"8\" id=\"{CCCCCCCC-0000-0000-0000-000000000003}\"><xm:f>Adatok!$B$2&gt;1</xm:f><x14:dxf><font><b/><i val=\"0\"/><color rgb=\"FFFFFFFF\"/></font><fill><patternFill><bgColor rgb=\"FF375623\"/></patternFill></fill></x14:dxf></x14:cfRule><xm:sqref>A9</xm:sqref></x14:conditionalFormatting></x14:conditionalFormattings></ext>"
        + "<ext uri=\"{CCE6A557-97BC-4b89-ADB6-D9C93CAAB3DF}\" xmlns:x14=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/main\"><x14:dataValidations count=\"1\" xmlns:xm=\"http://schemas.microsoft.com/office/excel/2006/main\"><x14:dataValidation type=\"list\" allowBlank=\"1\" showInputMessage=\"1\" showErrorMessage=\"1\" xr:uid=\"{00000000-0002-0000-0000-000001000000}\"><x14:formula1><xm:f>Adatok!$A$2:$A$5</xm:f></x14:formula1><xm:sqref>E9</xm:sqref></x14:dataValidation></x14:dataValidations></ext>"
        + "<ext uri=\"{05C60535-1F16-4fd2-B633-F4F36F0B64E0}\" xmlns:x14=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/main\"><x14:sparklineGroups xmlns:xm=\"http://schemas.microsoft.com/office/excel/2006/main\"><x14:sparklineGroup displayEmptyCellsAs=\"gap\"><x14:colorSeries rgb=\"FF376092\"/><x14:sparklines><x14:sparkline><xm:f>Költségek!C4:C8</xm:f><xm:sqref>E4</xm:sqref></x14:sparkline></x14:sparklines></x14:sparklineGroup></x14:sparklineGroups></ext></extLst></worksheet>";

    private static readonly string Styles = Decl + $"<styleSheet xmlns=\"{Main}\"><numFmts count=\"2\"><numFmt numFmtId=\"164\" formatCode=\"#,##0\\ &quot;Ft&quot;\"/><numFmt numFmtId=\"165\" formatCode=\"yyyy\\.\\ mmmm\\ d\\.\"/></numFmts>"
        + "<fonts count=\"4\"><font><sz val=\"11\"/><color theme=\"1\"/><name val=\"Calibri\"/><family val=\"2\"/><charset val=\"238\"/><scheme val=\"minor\"/></font><font><b/><sz val=\"11\"/><color theme=\"0\"/><name val=\"Calibri\"/><family val=\"2\"/><charset val=\"238\"/><scheme val=\"minor\"/></font><font><b/><i/><sz val=\"18\"/><color theme=\"4\" tint=\"-0.249977111117893\"/><name val=\"Calibri\"/><family val=\"2\"/><scheme val=\"minor\"/></font><font><u/><sz val=\"11\"/><color theme=\"10\"/><name val=\"Calibri\"/><family val=\"2\"/></font></fonts>"
        + "<fills count=\"4\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor theme=\"4\"/><bgColor indexed=\"64\"/></patternFill></fill><fill><gradientFill degree=\"90\"><stop position=\"0\"><color rgb=\"FFFFFFFF\"/></stop><stop position=\"1\"><color rgb=\"FFFFCC00\"/></stop></gradientFill></fill></fills>"
        + "<borders count=\"2\"><border><left/><right/><top/><bottom/><diagonal/></border><border><left style=\"thin\"><color auto=\"1\"/></left><right style=\"thin\"><color auto=\"1\"/></right><top style=\"thin\"><color auto=\"1\"/></top><bottom style=\"double\"><color rgb=\"FFFF0000\"/></bottom><diagonal/></border></borders>"
        + "<cellStyleXfs count=\"2\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/><xf numFmtId=\"0\" fontId=\"3\" fillId=\"0\" borderId=\"0\" applyNumberFormat=\"0\" applyFill=\"0\" applyBorder=\"0\" applyAlignment=\"0\" applyProtection=\"0\"/></cellStyleXfs>"
        + "<cellXfs count=\"8\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\"><alignment horizontal=\"left\" indent=\"1\"/></xf><xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyBorder=\"1\"/><xf numFmtId=\"9\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\" applyProtection=\"1\"><alignment horizontal=\"center\" vertical=\"center\" wrapText=\"1\"/><protection locked=\"0\"/></xf><xf numFmtId=\"0\" fontId=\"2\" fillId=\"3\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" textRotation=\"0\"/></xf><xf numFmtId=\"165\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/><xf numFmtId=\"0\" fontId=\"3\" fillId=\"0\" borderId=\"0\" xfId=\"1\"/></cellXfs>"
        + "<cellStyles count=\"2\"><cellStyle name=\"Hivatkozás\" xfId=\"1\" builtinId=\"8\"/><cellStyle name=\"Normál\" xfId=\"0\" builtinId=\"0\"/></cellStyles><dxfs count=\"2\"><dxf><font><color rgb=\"FF9C0006\"/></font><fill><patternFill><bgColor rgb=\"FFFFC7CE\"/></patternFill></fill></dxf><dxf><font><b/><color theme=\"5\"/></font><numFmt numFmtId=\"165\" formatCode=\"yyyy\\.\\ mmmm\\ d\\.\"/><border><left/><right/><top style=\"thin\"><color rgb=\"FFFF0000\"/></top><bottom/></border></dxf></dxfs><tableStyles count=\"1\" defaultTableStyle=\"TableStyleMedium2\" defaultPivotStyle=\"PivotStyleLight16\"><tableStyle name=\"Saját csíkos\" pivot=\"0\" count=\"2\"><tableStyleElement type=\"headerRow\" dxfId=\"1\"/><tableStyleElement type=\"secondRowStripe\" size=\"2\" dxfId=\"0\"/></tableStyle></tableStyles><colors><mruColors><color rgb=\"FF123456\"/></mruColors></colors></styleSheet>";

    private static readonly string Theme = Decl + $"<a:theme xmlns:a=\"{A}\" name=\"Office-téma\"><a:themeElements><a:clrScheme name=\"Office\"><a:dk1><a:sysClr val=\"windowText\" lastClr=\"000000\"/></a:dk1><a:lt1><a:sysClr val=\"window\" lastClr=\"FFFFFF\"/></a:lt1><a:dk2><a:srgbClr val=\"44546A\"/></a:dk2><a:lt2><a:srgbClr val=\"E7E6E6\"/></a:lt2><a:accent1><a:srgbClr val=\"4472C4\"/></a:accent1><a:accent2><a:srgbClr val=\"ED7D31\"/></a:accent2><a:accent3><a:srgbClr val=\"A5A5A5\"/></a:accent3><a:accent4><a:srgbClr val=\"FFC000\"/></a:accent4><a:accent5><a:srgbClr val=\"5B9BD5\"/></a:accent5><a:accent6><a:srgbClr val=\"70AD47\"/></a:accent6><a:hlink><a:srgbClr val=\"0563C1\"/></a:hlink><a:folHlink><a:srgbClr val=\"954F72\"/></a:folHlink></a:clrScheme>"
        + "<a:fontScheme name=\"Office\"><a:majorFont><a:latin typeface=\"Calibri Light\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:majorFont><a:minorFont><a:latin typeface=\"Calibri\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:minorFont></a:fontScheme>"
        + "<a:fmtScheme name=\"Office\"><a:fillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:fillStyleLst><a:lnStyleLst><a:ln w=\"6350\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln><a:ln w=\"12700\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln><a:ln w=\"19050\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln></a:lnStyleLst><a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst><a:bgFillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>";
}
