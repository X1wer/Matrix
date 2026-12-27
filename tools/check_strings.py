# SPDX-FileCopyrightText: 2026 Mátrix contributors
# SPDX-License-Identifier: GPL-3.0-or-later
"""Checks the texts of the program: both languages have the same keys and placeholders, every key used exists, none is left over."""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent / "src"
MODULES = ["Matrix.Shell", "Matrix.Sheets.UI"]
# Keys put together while the program runs: prefix, then the values.
FAMILIES = {
    "Format_": "General Number Currency Accounting Date Time Percent Fraction Scientific Text Custom",
    "Line_": "Thin Medium Thick Double Dashed Dotted",
    "Border_": "All Outline ThickOutline Inside Top Bottom Left Right TopAndBottom None",
    "Color_": "White Red Orange Yellow Green Teal Blue Purple Pink Brown Gray Black",
    "Shade_": "Pale Light Dark",
    "Sum_": "SUM AVERAGE COUNT MAX MIN",
    "Rule_": "equal notEqual greaterThan greaterThanOrEqual lessThan lessThanOrEqual begins ends contains lacks",
    "When_": "Greater AtLeast Less AtMost Equal NotEqual Between NotBetween Contains NotContains BeginsWith EndsWith Blanks NotBlanks Errors NotErrors Duplicate Unique Scale Bar Icons Formula",
    "CheckKind_": "Any Whole Number Date Time Length",
    "CheckNeeds_": "Whole Number Date Time Length",
    "CheckLimit_": "None Between AtLeast AtMost Greater Less Equal NotEqual NotBetween",
    "CheckDay_": "None Between AtLeast AtMost Greater Less Equal NotEqual NotBetween",
    "CheckLevel_": "Stop Ask Tell None",
    "TableKind_": "Striped Pale Full Grid Lines Gray Block Dark None",
    "Total_": "None Sum Average Count CountNumbers Max Min StdDev Var Custom",
    "Period_": "past future today yesterday tomorrow last7Days lastWeek thisWeek nextWeek lastMonth thisMonth nextMonth thisQuarter lastQuarter nextQuarter thisYear lastYear nextYear yearToDate",
    "Paste_": "Values Formulas Formats ButBorders ValuesAndNumbers FormulasAndNumbers Widths WithWidths Notes Checks All",
    "PasteSum_": "None Add Subtract Multiply Divide",
    "FillHow_": "Usual Copy Series Formats Values Days Weekdays Months Years Line Growth",
    "Margins_": "Normal Narrow Wide Own",
    "PaperNotes_": "None AtEnd AsShown",
    "EndsField_": "Page Pages Date Time Sheet File Folder Picture",
    "Ends_": "Header0 Header1 Header2 Footer0 Footer1 Footer2",
    "ChartForm_": "Column ColumnStacked ColumnFull Bar BarStacked BarFull Line AreaStacked Pie Ring Scatter ScatterLines ColumnLines Bubble RadarLines Waterfall Histogram Radar",
    "ChartUse_": "Column ColumnStacked ColumnFull Bar BarStacked BarFull Line AreaStacked Pie Ring Scatter ScatterLines ColumnLines Bubble RadarLines Waterfall Histogram",
    "ChartMark_": "Column Line Area",
    "Trend_": "None Linear Polynomial Exponential Logarithmic Power Average",
    "TrendUse_": "Linear Polynomial Exponential Logarithmic Power Average",
    "Bins_": "Automatic Width Count",
    "Spark_": "Line Column WinLoss",
    "SparkUse_": "Line Column WinLoss",
    "ChartSide_": "Right Bottom Top Left",
    "Grid_Kind_": "Picture Chart Shape Slicer Timeline Other Button Group",
    "Slicer_": "Years Quarters Months Days Clear Several Back On",
    "PlayWhere_": "OpenSheet FromCell SamePlace",
    "PlayWhereLong_": "OpenSheet FromCell SamePlace",
    "record.": "paste sameName unusual password",
    "May_": "Cells Columns Rows InsertRows InsertColumns DeleteRows DeleteColumns Sort Filter Pivots Links Objects",
    "StyleGroup_": "Good Data Titles Colors Numbers Own",
    "Template_": "budget journal bills inventory addresses budget_Text journal_Text bills_Text inventory_Text addresses_Text",
    "PivotFn_": "Sum Count Average Max Min Product CountNums StdDev StdDevp Var Varp",
    "PivotShow_": "Plain PercentOfTotal PercentOfColumn PercentOfRow PercentOfParentRow PercentOfParentColumn PercentOfParent DifferenceFrom PercentOf PercentDifferenceFrom RunningTotal PercentOfRunningTotal RankAscending RankDescending Index",
    "PivotUnit_": "Years Quarters Months Days Ranges",
    "pivot.cannot.": "noData setting filter colours calculated valuesPlace noRows noValues disabled outside showAll subtotals sorting groups percent items",
    "MacroHelp_": "Values Variables If Rows Each Repeat Places Message Copy Lists Looks Lines Sheets Play Values_Text Variables_Text If_Text Rows_Text Each_Text Repeat_Text Places_Text Message_Text Copy_Text Lists_Text Looks_Text Lines_Text Sheets_Text Play_Text",
    "VbaVerdict_": "Calm Caution Alarm Unreadable Calm_Text Caution_Text Alarm_Text Unreadable_Text",
    "VbaAnswer_": "1 2 3 4 5 6 7",
    "VbaKind_": "Standard Document Class Form",
    "VbaControl_": "Form Label TextBox CommandButton CheckBox OptionButton ToggleButton ListBox ComboBox Frame MultiPage Page TabStrip ScrollBar SpinButton Image Other",
    "VbaStart_": "Opening Closing Event Click Button Ribbon",
    "VbaAct_": "Cells Looks Sheets Lists Talks Settings Prints Books Files Data Mail Web Programs Windows Timer Macros",
    "VbaReason_": "RunsProgram UnseenProgram Downloads Deletes Memory Keys Registry Management WritesMacros InPieces Packed OutOfSight Compiled OldSheets OutsideTemplate StartsItself RunsProgram_Text UnseenProgram_Text Downloads_Text Deletes_Text Memory_Text Keys_Text Registry_Text Management_Text WritesMacros_Text InPieces_Text Packed_Text OutOfSight_Text Compiled_Text OldSheets_Text OutsideTemplate_Text StartsItself_Text",
    "FormList_": "Auto None Values Own",
    "Flaw_": "Missing Twice Orphan",
    "Old_": "damaged views background scenarios pivots queries headerPictures formulas rules checks filters tables links objects shapes controls oldMacros names signature sharing charts newer slicers slicerStyles dataModel xmlMaps writeLock editRanges otherMacros otherObjects pictures sheetPassword sparklines",
    "Flash_Case_": "First Lower Plain PlainLower Upper Words",
    "Flash_View_": "Day Month MonthName Number Weekday Year",
    "ShapeDash_": "dash dashDot solid sysDot",
    "ShapeHead_": "arrow diamond none oval stealth triangle",
    "ShapeLine_": "Medium Thick Thin VeryThick",
    "Shape_": "arrowLine bentArrow bentLine can chevron cloudCallout cube curvedLine curvedRightArrow diamond doubleLine downArrow ellipse flowChartDocument foldedCorner frame heart hexagon homePlate leftArrow leftBrace leftRightArrow lightningBolt line mathMultiply mathPlus noSmoking rect rightArrow rightBrace roundRect smileyFace star5 sun textBox triangle upArrow uturnArrow wedgeEllipseCallout wedgeRoundRectCallout",
    "Spell_": "de-DE en-GB en-US hu-HU",
    "Kind_": "Old Binary OpenDocument Xml Web Text",
    "Open_": "OldFormat Encrypted Damaged Empty TooLarge NoTable",
}
# Names of Excel that only look like keys.
FOREIGN = {"Print_Titles"}


def main() -> int:
    problems = []
    texts = {"hu": {}, "en": {}}
    for module in MODULES:
        for language in texts:
            path = ROOT / module / "Localization" / f"Strings.{language}.json"
            pairs = json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=list)
            for key, value in pairs:
                if key in texts[language]:
                    problems.append(f"{key}: twice in the {language} texts")
                texts[language][key] = value
                if not value.strip():
                    problems.append(f"{key}: empty ({language})")
    hu, en = texts["hu"], texts["en"]
    for key in sorted(hu.keys() ^ en.keys()):
        problems.append(f"{key}: only in {'hu' if key in hu else 'en'}")
    for key in sorted(hu.keys() & en.keys()):
        a, b = (sorted(set(re.findall(r"\{(\d+)", t[key]))) for t in (hu, en))
        if a != b:
            problems.append(f"{key}: other placeholders in the two languages: {a} {b}")

    used, code = set(), []
    for path in ROOT.rglob("*"):
        if path.suffix not in (".cs", ".xaml") or {"bin", "obj"} & set(path.parts):
            continue
        text = path.read_text(encoding="utf-8")
        code.append(text)
        if path.suffix == ".xaml":
            used |= set(re.findall(r"\{l:T ([\w.]+)\}", text))
        else:
            used |= set(re.findall(r'Loc\.(?:Get|F)\(\s*"([\w.]+)"\s*[,)]', text))
            used |= set(re.findall(r'(?:EditRefusedException|SaveConcern)\("([\w.]+)"', text))
            used |= set(re.findall(r'Ui\.(?:Item|Text|Hint)\("([\w.]+)"', text))
            used |= set(re.findall(r'"(undo\.\w+|refused\.\w+|macro\.[\w.]+)"', text))
    everything = "\n".join(code)
    for prefix, names in FAMILIES.items():
        used |= {prefix + n for n in names.split()}
    used = {k for k in used if not k.endswith("_")}
    known = hu.keys() | en.keys()
    for key in sorted(used - known):
        problems.append(f"{key}: used, but there is no such text")
    quoted = set(re.findall(r'"([A-Za-z]+[_.][\w.]+)"', everything))
    for key in sorted(known - used - quoted):
        if not key.startswith(("fn.", "FnCategory_", "Notice_")):
            problems.append(f"{key}: not used anywhere")
    # Keys in the form of a text key that stand in the code but are in no list (menus, buttons).
    prefixes = {k.split("_")[0] for k in known if "_" in k}
    for key in sorted(quoted - known - FOREIGN):
        if "_" in key and key.split("_")[0] in prefixes and not key.endswith("_"):
            problems.append(f"{key}: looks like a text key, but there is no such text")
    names = re.findall(r'F\("([A-Z0-9.]+)"', (ROOT / "Matrix.Sheets" / "Formulas" / "FunctionTable.cs").read_text(encoding="utf-8")) if (ROOT / "Matrix.Sheets" / "Formulas" / "FunctionTable.cs").exists() else []
    for name in names:
        if f"fn.{name}" not in known:
            problems.append(f"fn.{name}: function without a description")
    for p in problems:
        print(p)
    print(f"{len(hu)} texts, {len(problems)} problems")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
