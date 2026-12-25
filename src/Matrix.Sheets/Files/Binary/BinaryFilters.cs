// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Files.Old;
using Matrix.Sheets.Model;
using static Matrix.Sheets.Files.Binary.Make;

namespace Matrix.Sheets.Files.Binary;

/// <summary>Reads what is shown of a list and how it is sorted: the same records stand in sheets, tables and pivot tables.</summary>
/// <param name="lose">Notes what cannot be said in the new file.</param>
/// <param name="rules">How many looks there are for rules: a filter by colour points to one.</param>
internal sealed class BinaryFilters(Action<string> lose, int rules)
{
    private XElement? _column;
    private XElement? _choice;
    private bool _isBroken;

    /// <summary>The filter; null when there is none.</summary>
    public XElement? Filter { get; private set; }

    public XElement? Sort { get; private set; }

    /// <summary>True when the record is about filters or sorting, and has been taken.</summary>
    public bool Take(BinaryPart r)
    {
        switch (r.Kind)
        {
            case 161: // BrtBeginAFilter
                Filter = E("autoFilter", r.Area() is { } area ? new XAttribute("ref", A1.Range(area)) : null);
                break;
            case 163 when Filter is not null: // BrtBeginFilterColumn
                {
                    int column = r.Int(), flags = r.Short();
                    _column = E("filterColumn", new XAttribute("colId", column), On("hiddenButton", (flags & 1) != 0), Off("showButton", (flags & 2) != 0));
                    (_choice, _isBroken) = (null, false);
                    break;
                }
            case 164: // BrtEndFilterColumn
                if (_isBroken)
                {
                    // Half a condition would show other rows than the user has chosen.
                    _column?.Elements().Remove();
                    lose("filters");
                }
                if (_column is { } done && (done.HasElements || done.Attributes().Count() > 1))
                {
                    Filter?.Add(done);
                }
                _column = _choice = null;
                break;
            case 165: // BrtBeginFilters
                {
                    var blank = r.Flag();
                    var calendar = r.Left >= 4 ? r.Int() : 0;
                    _choice = E("filters", On("blank", blank), calendar > 0 && calendar < Calendars.Length && Calendars[calendar] is { } name ? new XAttribute("calendarType", name) : null);
                    _column?.Add(_choice);
                    break;
                }
            case 167 or 1177: // BrtFilter, BrtFilter14
                Head(r, 1177);
                _choice?.Add(E("filter", If("val", r.Text())));
                break;
            case 175: // BrtAFilterDateGroupItem
                {
                    int year = r.Short(), month = r.Short(), day = r.Int(), hour = r.Short(), minute = r.Short(), second = r.Short();
                    r.Skip(6);
                    var kind = r.Int();
                    string[] names = ["year", "month", "day", "hour", "minute", "second"];
                    int[] values = [year, month, day, hour, minute, second];
                    if (kind >= 0 && kind < names.Length)
                    {
                        _choice?.Add(E("dateGroupItem", names.Take(kind + 1).Select((n, i) => new XAttribute(n, values[i])), new XAttribute("dateTimeGrouping", names[kind])));
                    }
                    else
                    {
                        _isBroken = true;
                    }
                    break;
                }
            case 172 or 1178: // BrtBeginCustomFilters
                Head(r, 1178);
                _choice = E("customFilters", On("and", r.Flag()));
                _column?.Add(_choice);
                break;
            case 174 or 1180: // BrtCustomFilter
                {
                    Head(r, 1180);
                    int kind = r.Byte(), comparison = r.Byte();
                    var data = r.Bytes(8);
                    var value = kind switch { 4 => Number(BitConverter.ToDouble(data)), 6 => r.Text(), 8 => data[0] != 0 ? "1" : "0", 0x0C or 0x0E => " ", _ => null };
                    var name = comparison switch { 1 => "lessThan", 2 => "equal", 3 => "lessThanOrEqual", 4 => "greaterThan", 5 => "notEqual", 6 => "greaterThanOrEqual", _ => null };
                    if (value is null || name is null)
                    {
                        _isBroken = true;
                        break;
                    }
                    _choice?.Add(E("customFilter", name == "equal" ? null : new XAttribute("operator", name), If("val", value)));
                    break;
                }
            case 168: // BrtColorFilter
                {
                    int look = r.Int();
                    var isFill = r.Flag();
                    if (look < 0 || look >= rules)
                    {
                        _isBroken = true;
                        break;
                    }
                    _column?.Add(E("colorFilter", new XAttribute("dxfId", look), Off("cellColor", !isFill)));
                    break;
                }
            case 169: // BrtIconFilter
                {
                    int set = r.Int(), icon = r.Int();
                    if (BinarySheet.IconSet(set) is not { } name || set > 16)
                    {
                        _isBroken = true;
                        break;
                    }
                    _column?.Add(E("iconFilter", new XAttribute("iconSet", name), icon >= 0 ? new XAttribute("iconId", icon) : null));
                    break;
                }
            case 1181: _isBroken = true; break; // BrtIconFilter14
            case 170: // BrtTop10Filter
                {
                    var flags = r.Byte();
                    double value = r.Double(), limit = r.Double();
                    _column?.Add(E("top10", Off("top", (flags & 1) == 0), On("percent", (flags & 2) != 0), new XAttribute("val", Number(value)), (flags & 4) != 0 ? new XAttribute("filterVal", Number(limit)) : null));
                    break;
                }
            case 171: // BrtDynamicFilter
                {
                    var kind = r.Int();
                    var isApplied = (r.Byte() & 1) != 0;
                    double value = r.Double(), most = r.Double();
                    if (kind < 0 || kind >= Dynamic.Length || Dynamic[kind].Length == 0)
                    {
                        _isBroken = true;
                        break;
                    }
                    _column?.Add(E("dynamicFilter", new XAttribute("type", Dynamic[kind]), isApplied ? new XAttribute("val", Number(value)) : null, isApplied && most != 0 ? new XAttribute("maxVal", Number(most)) : null));
                    break;
                }
            case 530: // BrtBeginSortState
                {
                    var flags = r.Short();
                    Sort = r.Area() is { } sorted ? E("sortState", On("columnSort", (flags & 1) != 0), On("caseSensitive", (flags & 2) != 0), (flags & 4) != 0 ? new XAttribute("sortMethod", "stroke") : null, new XAttribute("ref", A1.Range(sorted))) : null;
                    break;
                }
            case 532: // BrtBeginSortCond
                {
                    var flags = r.Short();
                    var place = r.Area();
                    int by = (flags >> 1) & 15, first = r.Int(), second = r.Int();
                    var list = by == 0 && r.Left >= 4 ? r.TextOrNull() : null;
                    if (Sort is null || place is not { } at || by is 1 or 2 && (first < 0 || first >= rules) || by == 3 && BinarySheet.IconSet(first) is null || by > 3)
                    {
                        break;
                    }
                    Sort.Add(E("sortCondition", On("descending", (flags & 1) != 0), by switch { 1 => new XAttribute("sortBy", "cellColor"), 2 => new XAttribute("sortBy", "fontColor"), 3 => new XAttribute("sortBy", "icon"), _ => null }, new XAttribute("ref", A1.Range(at)), IfAny("customList", list),
                        by is 1 or 2 ? new XAttribute("dxfId", first) : null, by == 3 ? new XAttribute("iconSet", BinarySheet.IconSet(first)!) : null, by == 3 && second >= 0 ? new XAttribute("iconId", second) : null));
                    break;
                }
            case 162 or 166 or 173 or 531 or 533 or 1179 or 1153 or (>= 671 and <= 672): break;
            case 1152 or (>= 5081 and <= 5094): lose("filters"); break; // conditions for signs of 2010, and for values with parts
            default: return false;
        }
        return true;
    }

    /// <summary>The kinds of Excel 2010 begin with some room for later.</summary>
    private static void Head(BinaryPart r, int kind)
    {
        if (r.Kind == kind)
        {
            r.Int();
        }
    }

    private static readonly string?[] Calendars = [null, "gregorian", "gregorianUs", "japan", "taiwan", "korea", "hijri", "thai", "hebrew", "gregorianMeFrench", "gregorianArabic", "gregorianXlitEnglish", "gregorianXlitFrench"];

    private static readonly string[] Dynamic =
    [
        "", "aboveAverage", "belowAverage", "", "", "", "", "", "tomorrow", "today", "yesterday", "nextWeek", "thisWeek", "lastWeek", "nextMonth", "thisMonth", "lastMonth", "nextQuarter", "thisQuarter", "lastQuarter", "nextYear", "thisYear", "lastYear", "yearToDate",
        "Q1", "Q2", "Q3", "Q4", "M1", "M2", "M3", "M4", "M5", "M6", "M7", "M8", "M9", "M10", "M11", "M12",
    ];
}
