// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Matrix.Sheets.Vba.Run;

/// <summary>The constants of VBA and Excel that mean something to what is done here.</summary>
internal static class VbaConstants
{
    private static readonly Dictionary<string, object?> All = Make(
        // VBA
        "vbOKOnly 0 vbOKCancel 1 vbAbortRetryIgnore 2 vbYesNoCancel 3 vbYesNo 4 vbRetryCancel 5 vbCritical 16 vbQuestion 32 vbExclamation 48 vbInformation 64 vbDefaultButton1 0 vbDefaultButton2 256 vbDefaultButton3 512 vbDefaultButton4 768 "
        + "vbApplicationModal 0 vbSystemModal 4096 vbMsgBoxSetForeground 65536 vbMsgBoxRight 524288 vbOK 1 vbCancel 2 vbAbort 3 vbRetry 4 vbIgnore 5 vbYes 6 vbNo 7 "
        + "vbBinaryCompare 0 vbTextCompare 1 vbUseCompareOption -1 vbUpperCase 1 vbLowerCase 2 vbProperCase 3 vbUseSystem 0 vbUseSystemDayOfWeek 0 vbSunday 1 vbMonday 2 vbTuesday 3 vbWednesday 4 vbThursday 5 vbFriday 6 vbSaturday 7 "
        + "vbFirstJan1 1 vbFirstFourDays 2 vbFirstFullWeek 3 vbGeneralDate 0 vbLongDate 1 vbShortDate 2 vbLongTime 3 vbShortTime 4 vbTrue -1 vbFalse 0 vbUseDefault -2 vbObjectError -2147221504 "
        + "vbBlack 0 vbRed 255 vbGreen 65280 vbYellow 65535 vbBlue 16711680 vbMagenta 16711935 vbCyan 16776960 vbWhite 16777215 "
        + "vbEmpty 0 vbNull 1 vbInteger 2 vbLong 3 vbSingle 4 vbDouble 5 vbCurrency 6 vbDate 7 vbString 8 vbObject 9 vbError 10 vbBoolean 11 vbVariant 12 vbDecimal 14 vbByte 17 vbLongLong 20 vbArray 8192 "
        // Directions, moving, clearing
        + "xlUp -4162 xlDown -4121 xlToLeft -4159 xlToRight -4161 xlShiftDown -4121 xlShiftToRight -4161 xlShiftUp -4162 xlShiftToLeft -4159 xlFormatFromLeftOrAbove 0 xlFormatFromRightOrBelow 1 "
        // Looks
        + "xlNone -4142 xlAutomatic -4105 xlColorIndexNone -4142 xlColorIndexAutomatic -4105 xlSolid 1 xlPatternSolid 1 xlPatternNone -4142 xlPatternAutomatic -4105 xlLineStyleNone -4142 xlContinuous 1 xlDash -4115 xlDashDot 4 xlDashDotDot 5 xlDot -4118 xlDouble -4119 xlSlantDashDot 13 "
        + "xlHairline 1 xlThin 2 xlMedium -4138 xlThick 4 xlEdgeLeft 7 xlEdgeTop 8 xlEdgeBottom 9 xlEdgeRight 10 xlInsideVertical 11 xlInsideHorizontal 12 xlDiagonalDown 5 xlDiagonalUp 6 "
        + "xlLeft -4131 xlCenter -4108 xlRight -4152 xlTop -4160 xlBottom -4107 xlGeneral 1 xlFill 5 xlJustify -4130 xlCenterAcrossSelection 7 xlDistributed -4117 xlHAlignLeft -4131 xlHAlignCenter -4108 xlHAlignRight -4152 xlHAlignGeneral 1 xlVAlignTop -4160 xlVAlignCenter -4108 "
        + "xlVAlignBottom -4107 xlContext -5002 xlLTR -5003 xlRTL -5004 xlHorizontal -4128 xlVertical -4166 xlUpward -4171 xlDownward -4170 xlUnderlineStyleNone -4142 xlUnderlineStyleSingle 2 xlUnderlineStyleDouble -4119 xlUnderlineStyleSingleAccounting 4 xlUnderlineStyleDoubleAccounting 5 "
        + "xlThemeFontNone 0 xlThemeFontMajor 1 xlThemeFontMinor 2 xlThemeColorDark1 1 xlThemeColorLight1 2 xlThemeColorDark2 3 xlThemeColorLight2 4 xlThemeColorAccent1 5 xlThemeColorAccent2 6 xlThemeColorAccent3 7 xlThemeColorAccent4 8 xlThemeColorAccent5 9 xlThemeColorAccent6 10 "
        // Copying
        + "xlPasteAll -4104 xlPasteValues -4163 xlPasteFormulas -4123 xlPasteFormats -4122 xlPasteAllExceptBorders 7 xlPasteColumnWidths 8 xlPasteValuesAndNumberFormats 12 xlPasteFormulasAndNumberFormats 11 xlPasteComments -4144 xlPasteValidation 6 xlPasteAllUsingSourceTheme 13 "
        + "xlPasteSpecialOperationNone -4142 xlPasteSpecialOperationAdd 2 xlPasteSpecialOperationSubtract 3 xlPasteSpecialOperationMultiply 4 xlPasteSpecialOperationDivide 5 xlCopy 1 xlCut 2 "
        // Sorting, filtering, finding
        + "xlAscending 1 xlDescending 2 xlYes 1 xlNo 2 xlGuess 0 xlSortOnValues 0 xlSortOnCellColor 1 xlSortOnFontColor 2 xlSortNormal 0 xlSortTextAsNumbers 1 xlTopToBottom 1 xlLeftToRight 2 xlSortColumns 1 xlSortRows 2 xlPinYin 1 xlStroke 2 "
        + "xlAnd 1 xlOr 2 xlTop10Items 3 xlBottom10Items 4 xlTop10Percent 5 xlBottom10Percent 6 xlFilterValues 7 xlFilterCellColor 8 xlFilterFontColor 9 xlFilterDynamic 11 "
        + "xlValues -4163 xlFormulas -4123 xlComments -4144 xlPart 2 xlWhole 1 xlByRows 1 xlByColumns 2 xlNext 1 xlPrevious 2 "
        + "xlCellTypeLastCell 11 xlCellTypeVisible 12 xlCellTypeBlanks 4 xlCellTypeConstants 2 xlCellTypeFormulas -4123 xlCellTypeComments -4144 xlNumbers 1 xlTextValues 2 xlLogical 4 xlErrors 16 "
        + "xlFillDefault 0 xlFillCopy 1 xlFillSeries 2 xlFillFormats 3 xlFillValues 4 xlFillDays 5 xlFillWeekdays 6 xlFillMonths 7 xlFillYears 8 xlLinearTrend 9 xlGrowthTrend 10 "
        // The rest
        + "xlCalculationAutomatic -4105 xlCalculationManual -4135 xlCalculationSemiautomatic 2 xlA1 1 xlR1C1 -4150 xlSheetVisible -1 xlSheetHidden 0 xlSheetVeryHidden 2 xlWorksheet -4167 xlChart -4109 xlMinimized -4140 xlMaximized -4137 xlNormal -4143 xlDefault -4143 xlWait 2 xlBeep -1 "
        + "xlErrDiv0 2007 xlErrNA 2042 xlErrName 2029 xlErrNull 2000 xlErrNum 2036 xlErrRef 2023 xlErrValue 2015");

    private static Dictionary<string, object?> Make(string numbers)
    {
        var all = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            // As numbers they look like any other ones, but their code is not a sign that could be written.
            ["vbCr"] = "\r", ["vbLf"] = "\n", ["vbCrLf"] = "\r\n", ["vbNewLine"] = "\r\n", ["vbTab"] = "\t", ["vbNullChar"] = "\0", ["vbNullString"] = "", ["vbBack"] = "\b", ["vbFormFeed"] = "\f", ["vbVerticalTab"] = "\v",
        };
        var words = numbers.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i += 2)
        {
            all.Add(words[i], int.Parse(words[i + 1], CultureInfo.InvariantCulture));
        }
        return all;
    }

    public static bool TryGet(string name, out object? value) => All.TryGetValue(name, out value);

    public const int Up = -4162, Down = -4121, ToLeft = -4159, ToRight = -4161, None = -4142, Automatic = -4105, Center = -4108;
}

/// <summary>What the errors are called that a macro can catch.</summary>
internal static class VbaErrors
{
    private static readonly (int Number, string En, string Hu)[] All =
    [
        (3, "Return without GoSub", "Return utasítás GoSub nélkül"),
        (5, "Invalid procedure call or argument", "Érvénytelen eljáráshívás vagy argumentum"),
        (6, "Overflow", "Túlcsordulás: a szám nem fér el a neki szánt helyen"),
        (7, "Out of memory", "Elfogyott a memória"),
        (9, "Subscript out of range", "Nincs ilyen sorszámú vagy nevű elem"),
        (10, "This array is fixed or temporarily locked", "Ennek a tömbnek a mérete nem változtatható"),
        (11, "Division by zero", "Osztás nullával"),
        (13, "Type mismatch", "Nem megfelelő típusú érték"),
        (17, "Can't perform requested operation", "A kért művelet nem végezhető el"),
        (20, "Resume without error", "Resume utasítás hiba nélkül"),
        (28, "Out of stack space", "Az eljárások túl mélyen hívják egymást"),
        (91, "Object variable or With block variable not set", "A változóban nincs objektum"),
        (92, "For loop not initialized", "A For ciklus nincs előkészítve"),
        (94, "Invalid use of Null", "A Null érték itt nem használható"),
        (424, "Object required", "Itt egy objektumra van szükség"),
        (438, "Object doesn't support this property or method", "Az objektumnak nincs ilyen tulajdonsága vagy művelete"),
        (448, "Named argument not found", "Nincs ilyen nevű argumentum"),
        (449, "Argument not optional", "Egy kötelező argumentum hiányzik"),
        (450, "Wrong number of arguments or invalid property assignment", "Nem jó az argumentumok száma"),
        (451, "Object is not a collection", "Az objektum nem gyűjtemény"),
        (457, "This key is already associated with an element of this collection", "Ilyen kulcsú elem már van a gyűjteményben"),
        (1004, "Application-defined or object-defined error", "A művelet ezekkel a cellákkal vagy ezzel az értékkel nem végezhető el"),
    ];

    public static string Text(int number, bool hungarian)
    {
        foreach (var (n, en, hu) in All)
        {
            if (n == number)
            {
                return hungarian ? hu : en;
            }
        }
        return Text(1004, hungarian);
    }
}
