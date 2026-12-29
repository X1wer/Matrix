// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Tests;

/// <summary>
/// A workbook with a chart of every kind, put together in the form Excel writes: numbers on the sheet "Adatok", charts on
/// "Diagramok", and one chart that has a sheet of its own.
/// </summary>
internal static class ChartSample
{
    private const string C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Decl = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n";
    private const string ChartType = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";

    /// <summary>What the numbers sheet holds; one row for every month.</summary>
    public const string Numbers =
        "Hónap|Bevétel|Kiadás|Eredmény|Arány|Dátum|Hőmérséklet|x|y1|y2|Negyedév|Hó"
        + "/január|120|80|40|0,25|2026.01.15|-3,5|1|2,1|8|I. negyedév|jan./február|95|105|-10|0,1|2026.02.15|0,5|2|3,9|6,5||feb./március|140|90|50|0,3|2026.03.15|6|3|6,2|5||márc."
        + "/április|160|120|40|0,2|2026.04.15|11,5|4,5|8,8|4|II. negyedév|ápr./május|130|150|-20|0,05|2026.05.15|16|5|10,1|3,5||máj./június|180|110|70|0,1|2026.07.15|21|7|14|2||jún.";

    // ---- Pieces of a chart ----

    public static string Fill(string color) => $"<c:spPr><a:solidFill><a:srgbClr val=\"{color}\"/></a:solidFill></c:spPr>";

    public static string Accent(int n, bool line = false) => line ? $"<c:spPr><a:ln w=\"28575\" cap=\"rnd\"><a:solidFill><a:schemeClr val=\"accent{n}\"/></a:solidFill><a:round/></a:ln></c:spPr>" : $"<c:spPr><a:solidFill><a:schemeClr val=\"accent{n}\"/></a:solidFill></c:spPr>";

    /// <param name="i">Which series it is, from 0.</param>
    /// <param name="col">The column of its values.</param>
    /// <param name="look">What comes between the name and the values (colours, marks, labels).</param>
    /// <param name="cat">The categories; null for the months.</param>
    /// <param name="last">Its last row.</param>
    /// <param name="after">What comes after the values.</param>
    public static string Series(int i, char col, string look = "", string? cat = null, int last = 7, string after = "") =>
        $"<c:ser><c:idx val=\"{i}\"/><c:order val=\"{i}\"/><c:tx><c:strRef><c:f>Adatok!${col}$1</c:f></c:strRef></c:tx>{look}{cat ?? $"<c:cat><c:strRef><c:f>Adatok!$A$2:$A${last}</c:f></c:strRef></c:cat>"}<c:val><c:numRef><c:f>Adatok!${col}$2:${col}${last}</c:f></c:numRef></c:val>{after}</c:ser>";

    public static string Points(int i, char x, char y, string look = "", string after = "") =>
        $"<c:ser><c:idx val=\"{i}\"/><c:order val=\"{i}\"/><c:tx><c:strRef><c:f>Adatok!${y}$1</c:f></c:strRef></c:tx>{look}<c:xVal><c:numRef><c:f>Adatok!${x}$2:${x}$7</c:f></c:numRef></c:xVal><c:yVal><c:numRef><c:f>Adatok!${y}$2:${y}$7</c:f></c:numRef></c:yVal>{after}</c:ser>";

    public const string Dates = "<c:cat><c:numRef><c:f>Adatok!$F$2:$F$7</c:f></c:numRef></c:cat>";
    public const string TwoLevels = "<c:cat><c:multiLvlStrRef><c:f>Adatok!$K$2:$L$7</c:f></c:multiLvlStrRef></c:cat>";
    public const string NoMark = "<c:marker><c:symbol val=\"none\"/></c:marker>";
    public const string Straight = "<c:smooth val=\"0\"/>";

    public static string Labels(string shows, string place = "", string separator = "") =>
        $"<c:dLbls>{(place.Length > 0 ? $"<c:dLblPos val=\"{place}\"/>" : "")}<c:showLegendKey val=\"0\"/><c:showVal val=\"{(shows.Contains('v') ? 1 : 0)}\"/><c:showCatName val=\"{(shows.Contains('c') ? 1 : 0)}\"/><c:showSerName val=\"0\"/><c:showPercent val=\"{(shows.Contains('p') ? 1 : 0)}\"/><c:showBubbleSize val=\"0\"/>{(separator.Length > 0 ? $"<c:separator>{separator}</c:separator>" : "")}</c:dLbls>";

    public static string Ids(int a = 1, int b = 2) => $"<c:axId val=\"{a}\"/><c:axId val=\"{b}\"/>";

    public static string Bars(string series, string dir = "col", string grouping = "clustered", string rest = "", int a = 1, int b = 2, bool vary = false) =>
        $"<c:barChart><c:barDir val=\"{dir}\"/><c:grouping val=\"{grouping}\"/><c:varyColors val=\"{(vary ? 1 : 0)}\"/>{series}<c:gapWidth val=\"60\"/>{(grouping == "clustered" ? "" : "<c:overlap val=\"100\"/>")}{rest}{Ids(a, b)}</c:barChart>";

    public static string Lines(string series, string grouping = "standard", int a = 1, int b = 2) => $"<c:lineChart><c:grouping val=\"{grouping}\"/><c:varyColors val=\"0\"/>{series}<c:marker val=\"1\"/>{Ids(a, b)}</c:lineChart>";

    public static string Areas(string series, string grouping = "standard") => $"<c:areaChart><c:grouping val=\"{grouping}\"/><c:varyColors val=\"0\"/>{series}{Ids()}</c:areaChart>";

    public static string Scatter(string series, string style = "lineMarker") => $"<c:scatterChart><c:scatterStyle val=\"{style}\"/><c:varyColors val=\"0\"/>{series}{Ids()}</c:scatterChart>";

    public static string Bubble(int i, char x, char y, char size, string look = "") =>
        $"<c:ser><c:idx val=\"{i}\"/><c:order val=\"{i}\"/><c:tx><c:strRef><c:f>Adatok!${y}$1</c:f></c:strRef></c:tx>{look}<c:invertIfNegative val=\"0\"/><c:xVal><c:numRef><c:f>Adatok!${x}$2:${x}$7</c:f></c:numRef></c:xVal><c:yVal><c:numRef><c:f>Adatok!${y}$2:${y}$7</c:f></c:numRef></c:yVal><c:bubbleSize><c:numRef><c:f>Adatok!${size}$2:${size}$7</c:f></c:numRef></c:bubbleSize><c:bubble3D val=\"0\"/></c:ser>";

    public static string Bubbles(string series, int scale = 100, string rest = "") => $"<c:bubbleChart><c:varyColors val=\"0\"/>{series}<c:bubbleScale val=\"{scale}\"/><c:showNegBubbles val=\"0\"/>{rest}{Ids()}</c:bubbleChart>";

    public static string Radar(string series, string style = "marker") => $"<c:radarChart><c:radarStyle val=\"{style}\"/><c:varyColors val=\"0\"/>{series}{Ids()}</c:radarChart>";

    /// <param name="kind">The file's word for the kind.</param>
    /// <param name="more">What belongs to the kind.</param>
    /// <param name="shows">The equation and how well it fits are written.</param>
    public static string Trend(string kind, string more = "", int shows = 0) =>
        $"<c:trendline><c:spPr><a:ln w=\"19050\"><a:solidFill><a:srgbClr val=\"303030\"/></a:solidFill><a:prstDash val=\"sysDash\"/></a:ln></c:spPr><c:trendlineType val=\"{kind}\"/>{more}<c:dispRSqr val=\"{shows}\"/><c:dispEq val=\"{shows}\"/></c:trendline>";

    public static string WebAxes => Axes(catGrid: Grid);

    public static string Pie(string series, int first = 0) => $"<c:pieChart><c:varyColors val=\"1\"/>{series}<c:firstSliceAng val=\"{first}\"/></c:pieChart>";

    public static string Ring(string series, int hole = 60) => $"<c:doughnutChart><c:varyColors val=\"1\"/>{series}<c:firstSliceAng val=\"0\"/><c:holeSize val=\"{hole}\"/></c:doughnutChart>";

    public const string Grid = "<c:majorGridlines><c:spPr><a:ln w=\"9525\"><a:solidFill><a:schemeClr val=\"tx1\"><a:lumMod val=\"15000\"/><a:lumOff val=\"85000\"/></a:schemeClr></a:solidFill></a:ln></c:spPr></c:majorGridlines>";

    public static string Named(string text) => $"<c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:rPr lang=\"hu-HU\"/><a:t>{text}</a:t></a:r></a:p></c:rich></c:tx><c:overlay val=\"0\"/></c:title>";

    /// <param name="kind">catAx, valAx or dateAx.</param>
    /// <param name="id">Its number.</param>
    /// <param name="cross">The number of the other axis.</param>
    /// <param name="pos">l, t, r or b.</param>
    /// <param name="scaling">Limits and direction.</param>
    /// <param name="grid">Grid lines and title.</param>
    /// <param name="format">A number format of its own.</param>
    /// <param name="end">What comes after the crossing.</param>
    /// <param name="hidden">It is not shown.</param>
    /// <param name="crosses">Where it meets the other axis.</param>
    /// <param name="labels">Where its labels stand.</param>
    public static string Axis(string kind, int id, int cross, string pos, string scaling = "<c:orientation val=\"minMax\"/>", string grid = "", string? format = null, string end = "", bool hidden = false, string crosses = "autoZero", string labels = "nextTo") =>
        $"<c:{kind}><c:axId val=\"{id}\"/><c:scaling>{scaling}</c:scaling><c:delete val=\"{(hidden ? 1 : 0)}\"/><c:axPos val=\"{pos}\"/>{grid}<c:numFmt formatCode=\"{format ?? "General"}\" sourceLinked=\"{(format is null ? 1 : 0)}\"/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"{labels}\"/><c:crossAx val=\"{cross}\"/><c:crosses val=\"{crosses}\"/>{end}</c:{kind}>";

    /// <summary>The usual two axes; lying bars have them the other way round.</summary>
    public static string Axes(bool lying = false, string cat = "catAx", string value = "", string scaling = "<c:orientation val=\"minMax\"/>", string between = "between", string? format = null, string catScaling = "<c:orientation val=\"minMax\"/>", string catGrid = "") =>
        Axis(cat, 1, 2, lying ? "l" : "b", catScaling, catGrid) + Axis("valAx", 2, 1, lying ? "b" : "l", scaling, Grid, format, $"<c:crossBetween val=\"{between}\"/>{value}");

    public static string TwoValues(string between = "midCat") => Axis("valAx", 1, 2, "b", grid: Grid, end: $"<c:crossBetween val=\"{between}\"/>") + Axis("valAx", 2, 1, "l", grid: Grid, end: $"<c:crossBetween val=\"{between}\"/>");

    public static string Space(string plot, string title = "", string legend = "b", string blanks = "gap", bool visibleOnly = true, string root = "", bool noTitle = false, string look = "") =>
        Decl + $"<c:chartSpace xmlns:c=\"{C}\" xmlns:a=\"{A}\" xmlns:r=\"{R}\"><c:roundedCorners val=\"0\"/>{root}<c:chart>{(title.Length > 0 ? Named(title) : "")}<c:autoTitleDeleted val=\"{(noTitle ? 1 : 0)}\"/><c:plotArea><c:layout/>{plot}</c:plotArea>"
        + (legend.Length > 0 ? $"<c:legend><c:legendPos val=\"{legend}\"/><c:overlay val=\"0\"/></c:legend>" : "") + $"<c:plotVisOnly val=\"{(visibleOnly ? 1 : 0)}\"/><c:dispBlanksAs val=\"{blanks}\"/></c:chart>{look}</c:chartSpace>";

    // ---- The charts of the sample ----

    public static readonly IReadOnlyList<(string Name, string Xml)> All =
    [
        ("Oszlop", Space(Bars(Series(0, 'B', Accent(1)) + Series(1, 'C', Accent(2))) + Axes(), "Bevétel és kiadás")),
        ("Oszlop negatív értékkel", Space(Bars(Series(0, 'D', Accent(1) + Labels("v", "outEnd"))) + Axes(), legend: "")),
        ("Halmozott oszlop", Space(Bars(Series(0, 'B', Accent(1) + Labels("v", "ctr")) + Series(1, 'C', Accent(2) + Labels("v", "ctr")), grouping: "stacked") + Axes(), "Halmozott oszlop")),
        ("Százalékos oszlop", Space(Bars(Series(0, 'B', Accent(1)) + Series(1, 'C', Accent(2)), grouping: "percentStacked") + Axes(format: "0%"), "Százalékos oszlop", legend: "r")),
        ("Sáv", Space(Bars(Series(0, 'B', Accent(1) + Labels("v", "outEnd")), "bar") + Axes(lying: true, catScaling: "<c:orientation val=\"maxMin\"/>"), "Bevétel havonta", legend: "")),
        ("Halmozott sáv", Space(Bars(Series(0, 'B', Accent(1)) + Series(1, 'C', Accent(2)), "bar", "stacked") + Axes(lying: true), "Halmozott sáv", legend: "t")),
        ("Vonal", Space(Lines(Series(0, 'B', Accent(1, true) + NoMark, after: Straight) + Series(1, 'C', Accent(2, true), after: Straight)) + Axes(), "Vonal", legend: "r")),
        ("Sima vonal dátumokkal", Space(Lines(Series(0, 'G', Accent(4, true) + NoMark, Dates, after: "<c:smooth val=\"1\"/>")) + Axis("dateAx", 1, 2, "b", format: "yyyy/\\ mmm", end: "<c:auto val=\"1\"/><c:baseTimeUnit val=\"months\"/>") + Axis("valAx", 2, 1, "l", grid: Grid + Named("°C"), end: "<c:crossBetween val=\"between\"/>"), legend: "")),
        ("Terület", Space(Areas(Series(0, 'B', Accent(1)) + Series(1, 'C', Accent(2))) + Axes(between: "midCat"), "Terület")),
        ("Halmozott terület", Space(Areas(Series(0, 'B', Accent(5)) + Series(1, 'C', Accent(6)), "stacked") + Axes(between: "midCat"), "Halmozott terület")),
        ("Kör", Space(Pie(Series(0, 'B', Labels("cp", "bestFit", "\n"))), "Bevétel megoszlása", legend: "")),
        ("Kör jelmagyarázattal", Space(Pie(Series(0, 'C', Labels("p")), 90), "Kiadás megoszlása", legend: "r")),
        ("Gyűrű", Space(Ring(Series(0, 'B') + Series(1, 'C', Labels("p"))), "Gyűrű", legend: "b")),
        ("Pont", Space(Scatter(Points(0, 'H', 'I', "<c:spPr><a:ln w=\"19050\"><a:noFill/></a:ln></c:spPr>") + Points(1, 'H', 'J', Accent(2, true), Straight)) + TwoValues(), "Pontok")),
        ("Másodlagos tengely", Space(Bars(Series(0, 'B', Accent(1))) + Lines(Series(1, 'E', Accent(2, true) + NoMark, after: Straight), a: 3, b: 4) + Axes() + Axis("catAx", 3, 4, "b", hidden: true) + Axis("valAx", 4, 3, "r", format: "0%", end: "<c:crossBetween val=\"between\"/>", crosses: "max"), "Két tengely")),
        ("Két szintű kategóriák", Space(Bars(Series(0, 'B', Accent(1), TwoLevels)) + Axes(), "Negyedévek", legend: "")),
        ("Logaritmikus", Space(Bars(Series(0, 'B', Accent(3))) + Axes(scaling: "<c:logBase val=\"10\"/><c:orientation val=\"minMax\"/>", catGrid: Named("Hónap")), "Logaritmikus skála", legend: "")),
        ("Buborék", Space(Bubbles(Bubble(0, 'H', 'I', 'J', "<c:spPr><a:solidFill><a:schemeClr val=\"accent1\"><a:alpha val=\"75000\"/></a:schemeClr></a:solidFill></c:spPr>")) + TwoValues(), "Buborékok", legend: "")),
        ("Sugár", Space(Radar(Series(0, 'B', Accent(1, true) + NoMark) + Series(1, 'C', Accent(2, true))) + WebAxes, "Sugár")),
        ("Kitöltött sugár", Space(Radar(Series(0, 'B', Accent(1) + Labels("v")), "filled") + WebAxes, legend: "")),
        ("Trendvonalak", Space(Scatter(Points(0, 'H', 'I', "<c:spPr><a:ln w=\"19050\"><a:noFill/></a:ln></c:spPr>" + Trend("poly", "<c:order val=\"2\"/><c:forward val=\"1\"/>", 1)) + Points(1, 'H', 'J', Accent(2, true) + Trend("movingAvg", "<c:period val=\"2\"/>"), Straight)) + TwoValues(), "Trendvonalak", legend: "r")),
        ("Felület", Space("<c:surfaceChart><c:wireframe val=\"0\"/>" + Series(0, 'B') + Series(1, 'C') + "<c:bandFmts/><c:axId val=\"1\"/><c:axId val=\"2\"/><c:axId val=\"3\"/></c:surfaceChart>" + Axes() + "<c:serAx><c:axId val=\"3\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"b\"/><c:crossAx val=\"1\"/></c:serAx>")),
        ("Kör a körből", Space("<c:ofPieChart><c:ofPieType val=\"pie\"/><c:varyColors val=\"1\"/>" + Series(0, 'B') + "<c:gapWidth val=\"100\"/><c:secondPieSize val=\"75\"/><c:serLines/></c:ofPieChart>")),
        ("Árfolyam", Space("<c:stockChart>" + Series(0, 'B', "<c:spPr><a:ln w=\"19050\"><a:noFill/></a:ln></c:spPr>" + NoMark) + Series(1, 'C', "<c:spPr><a:ln w=\"19050\"><a:noFill/></a:ln></c:spPr>" + NoMark) + Series(2, 'D', "<c:spPr><a:ln w=\"19050\"><a:noFill/></a:ln></c:spPr>" + NoMark) + "<c:hiLowLines/><c:upDownBars><c:gapWidth val=\"150\"/><c:upBars/><c:downBars/></c:upDownBars><c:axId val=\"1\"/><c:axId val=\"2\"/></c:stockChart>" + Axes(), "Árfolyam")),
        ("Hibasávok", Space(Bars(Series(0, 'B', Accent(1) + "<c:errBars><c:errBarType val=\"both\"/><c:errValType val=\"percentage\"/><c:noEndCap val=\"0\"/><c:val val=\"10\"/></c:errBars>") + Series(1, 'C', Accent(2) + "<c:errBars><c:errBarType val=\"plus\"/><c:errValType val=\"stdErr\"/><c:noEndCap val=\"0\"/></c:errBars>")) + Axes(), "Hibasávok")),
        ("Adattábla", Space(Bars(Series(0, 'B', Accent(1)) + Series(1, 'C', Accent(2))) + Axes() + "<c:dTable><c:showHorzBorder val=\"1\"/><c:showVertBorder val=\"1\"/><c:showOutline val=\"1\"/><c:showKeys val=\"1\"/></c:dTable>", "Adattábla", legend: "")),
        ("Sáv vonallal", Space(Bars(Series(0, 'B', Accent(1))).Replace("<c:barDir val=\"col\"/>", "<c:barDir val=\"bar\"/>") + Lines(Series(1, 'C', Accent(2, true) + NoMark, after: Straight), a: 3, b: 4) + Axes().Replace("<c:axPos val=\"b\"/>", "<c:axPos val=\"x\"/>").Replace("<c:axPos val=\"l\"/>", "<c:axPos val=\"b\"/>").Replace("<c:axPos val=\"x\"/>", "<c:axPos val=\"l\"/>") + Axis("catAx", 3, 4, "b", hidden: true) + Axis("valAx", 4, 3, "r"), "Sáv vonallal")),
    ];

    /// <summary>The sample; a chart sheet called "Nagy diagram" is its last sheet.</summary>
    public static byte[] Build() => Build(Numbers, [.. All.Select(c => (c.Name, c.Xml))], Space(Bars(Series(0, 'B', Accent(1)) + Series(1, 'C', Accent(2)) + Series(2, 'D', Accent(3))) + Axes(), "Bevétel, kiadás, eredmény"));

    /// <param name="numbers">The content of the sheet "Adatok".</param>
    /// <param name="charts">Names and descriptions of the charts on the sheet "Diagramok".</param>
    /// <param name="own">A chart with a sheet of its own.</param>
    public static byte[] Build(string numbers, IReadOnlyList<(string Name, string Xml)> charts, string? own = null)
    {
        var c = new Calc("hu-HU");
        c.Ed.RenameSheet(c.S, "Adatok");
        c.Fill("A1", numbers);
        var sheet = c.Ed.AddSheet(1, "Diagramok");
        c.Ed.SetInput(sheet, 0, 0, "Diagramok");
        var package = OoxmlPackage.Read(XlsxWriter.Write(c.Book, XlsxKind.Workbook, own is null ? sheet : null));
        var main = package.MainPart!;
        void Text(string part, string xml, string type) => package.Set(part, Encoding.UTF8.GetBytes(xml), type);
        string Frame(int i, string name, string id) => $"<xdr:graphicFrame macro=\"\"><xdr:nvGraphicFramePr><xdr:cNvPr id=\"{i + 2}\" name=\"{name}\"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr><xdr:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/></xdr:xfrm><a:graphic><a:graphicData uri=\"{C}\"><c:chart xmlns:c=\"{C}\" xmlns:r=\"{R}\" r:id=\"{id}\"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/>";
        string Drawing(string anchors) => Decl + $"<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"{A}\">{anchors}</xdr:wsDr>";
        const string DrawingType = "application/vnd.openxmlformats-officedocument.drawing+xml";

        var part = package.Rels(main).Where(r => r.Kind == "worksheet").Select(r => r.Target).Last();
        var anchors = new StringBuilder();
        package.Set("xl/drawings/drawing1.xml", [], DrawingType);
        for (var i = 0; i < charts.Count; i++)
        {
            Text($"xl/charts/chart{i + 1}.xml", charts[i].Xml, ChartType);
            var id = package.AddRel("xl/drawings/drawing1.xml", R + "/chart", $"xl/charts/chart{i + 1}.xml");
            // Two beside each other, each seven columns wide and sixteen rows high.
            var (row, col) = ((i / 2 * 17) + 1, i % 2 * 8);
            anchors.Append(CultureInfo.InvariantCulture, $"<xdr:twoCellAnchor><xdr:from><xdr:col>{col}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{row}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>{col + 7}</xdr:col><xdr:colOff>304800</xdr:colOff><xdr:row>{row + 16}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>{Frame(i, charts[i].Name, id)}</xdr:twoCellAnchor>");
        }
        package.Set("xl/drawings/drawing1.xml", Encoding.UTF8.GetBytes(Drawing(anchors.ToString())), DrawingType);
        var link = package.AddRel(part, R + "/drawing", "xl/drawings/drawing1.xml");
        var xml = package.Xml(part)!;
        xml.Add(new System.Xml.Linq.XElement(xml.Name.Namespace + "drawing", new System.Xml.Linq.XAttribute(Sheet.RelNs + "id", link)));
        package.Set(part, xml);

        if (own is not null)
        {
            Text("xl/charts/chart900.xml", own, ChartType);
            package.Set("xl/drawings/drawing2.xml", [], DrawingType);
            var id = package.AddRel("xl/drawings/drawing2.xml", R + "/chart", "xl/charts/chart900.xml");
            package.Set("xl/drawings/drawing2.xml", Encoding.UTF8.GetBytes(Drawing($"<xdr:absoluteAnchor><xdr:pos x=\"0\" y=\"0\"/><xdr:ext cx=\"9303026\" cy=\"6073588\"/>{Frame(0, "Diagram 1", id)}</xdr:absoluteAnchor>")), DrawingType);
            Text("xl/chartsheets/sheet1.xml", "<x/>", "application/vnd.openxmlformats-officedocument.spreadsheetml.chartsheet+xml");
            var drawing = package.AddRel("xl/chartsheets/sheet1.xml", R + "/drawing", "xl/drawings/drawing2.xml");
            Text("xl/chartsheets/sheet1.xml", Decl + $"<chartsheet xmlns=\"{Sheet.Ns}\" xmlns:r=\"{R}\"><sheetPr/><sheetViews><sheetView workbookViewId=\"0\"/></sheetViews><pageMargins left=\"0.7\" right=\"0.7\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/><pageSetup orientation=\"landscape\"/><drawing r:id=\"{drawing}\"/></chartsheet>", "application/vnd.openxmlformats-officedocument.spreadsheetml.chartsheet+xml");
            var at = package.AddRel(main, R + "/chartsheet", "xl/chartsheets/sheet1.xml");
            var workbook = package.Xml(main)!;
            workbook.Element(Sheet.Ns + "sheets")!.Add(new System.Xml.Linq.XElement(Sheet.Ns + "sheet", new System.Xml.Linq.XAttribute("name", "Nagy diagram"), new System.Xml.Linq.XAttribute("sheetId", 9), new System.Xml.Linq.XAttribute(Sheet.RelNs + "id", at)));
            package.Set(main, workbook);
        }
        return package.ToBytes();
    }

    /// <summary>One chart over the given numbers, read as the program reads it.</summary>
    public static (Workbook Book, Sheet Sheet) One(string numbers, string xml)
    {
        var book = XlsxReader.Read(Build(numbers, [("Próba", xml)]), CultureInfo.GetCultureInfo("hu-HU"));
        return (book, book.FindSheet("Diagramok")!);
    }
}
