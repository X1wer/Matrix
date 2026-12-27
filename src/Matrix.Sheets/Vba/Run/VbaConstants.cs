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
        + "xlPasteSpecialOperationNone -4142 xlPasteSpecialOperationAdd 2 xlPasteSpecialOperationSubtract 3 xlPasteSpecialOperationMultiply 4 xlPasteSpecialOperationDivide 5 xlAdd 2 xlSubtract 3 xlMultiply 4 xlDivide 5 xlPasteAllMergingConditionalFormats 14 xlCopy 1 xlCut 2 "
        // Sorting, filtering, finding
        + "xlAscending 1 xlDescending 2 xlYes 1 xlNo 2 xlGuess 0 xlSortOnValues 0 xlSortOnCellColor 1 xlSortOnFontColor 2 xlSortOnIcon 3 xlSortNormal 0 xlSortTextAsNumbers 1 xlTopToBottom 1 xlLeftToRight 2 xlSortColumns 1 xlSortRows 2 xlPinYin 1 xlStroke 2 "
        + "xlAnd 1 xlOr 2 xlTop10Items 3 xlBottom10Items 4 xlTop10Percent 5 xlBottom10Percent 6 xlFilterValues 7 xlFilterCellColor 8 xlFilterFontColor 9 xlFilterIcon 10 xlFilterDynamic 11 xlFilterNoFill 12 xlFilterAutomaticFontColor 13 xlFilterNoIcon 14 "
        + "xlFilterToday 1 xlFilterYesterday 2 xlFilterTomorrow 3 xlFilterThisWeek 4 xlFilterLastWeek 5 xlFilterNextWeek 6 xlFilterThisMonth 7 xlFilterLastMonth 8 xlFilterNextMonth 9 xlFilterThisQuarter 10 xlFilterLastQuarter 11 xlFilterNextQuarter 12 "
        + "xlFilterThisYear 13 xlFilterLastYear 14 xlFilterNextYear 15 xlFilterYearToDate 16 xlFilterAllDatesInPeriodQuarter1 17 xlFilterAllDatesInPeriodQuarter2 18 xlFilterAllDatesInPeriodQuarter3 19 xlFilterAllDatesInPeriodQuarter4 20 "
        + "xlFilterAllDatesInPeriodJanuary 21 xlFilterAllDatesInPeriodFebruray 22 xlFilterAllDatesInPeriodMarch 23 xlFilterAllDatesInPeriodApril 24 xlFilterAllDatesInPeriodMay 25 xlFilterAllDatesInPeriodJune 26 xlFilterAllDatesInPeriodJuly 27 "
        + "xlFilterAllDatesInPeriodAugust 28 xlFilterAllDatesInPeriodSeptember 29 xlFilterAllDatesInPeriodOctober 30 xlFilterAllDatesInPeriodNovember 31 xlFilterAllDatesInPeriodDecember 32 xlFilterAboveAverage 33 xlFilterBelowAverage 34 "
        + "xlValues -4163 xlFormulas -4123 xlComments -4144 xlPart 2 xlWhole 1 xlByRows 1 xlByColumns 2 xlNext 1 xlPrevious 2 "
        + "xlCellTypeLastCell 11 xlCellTypeVisible 12 xlCellTypeBlanks 4 xlCellTypeConstants 2 xlCellTypeFormulas -4123 xlCellTypeComments -4144 xlNumbers 1 xlTextValues 2 xlLogical 4 xlErrors 16 "
        + "xlFillDefault 0 xlFillCopy 1 xlFillSeries 2 xlFillFormats 3 xlFillValues 4 xlFillDays 5 xlFillWeekdays 6 xlFillMonths 7 xlFillYears 8 xlLinearTrend 9 xlGrowthTrend 10 xlFlashFill 11 "
        + "xlNoRestrictions 0 xlUnlockedCells 1 xlNoSelection -4142 "
        // Windows of macros: how they are shown and closed, keys, the colours of Windows, and what their controls can be set to
        + "vbModeless 0 vbModal 1 vbFormControlMenu 0 vbFormCode 1 vbAppWindows 2 vbAppTaskManager 3 "
        + "vbKeyLButton 1 vbKeyRButton 2 vbKeyCancel 3 vbKeyMButton 4 vbKeyBack 8 vbKeyTab 9 vbKeyClear 12 vbKeyReturn 13 vbKeyShift 16 vbKeyControl 17 vbKeyMenu 18 vbKeyPause 19 vbKeyCapital 20 vbKeyEscape 27 vbKeySpace 32 vbKeyPageUp 33 "
        + "vbKeyPageDown 34 vbKeyEnd 35 vbKeyHome 36 vbKeyLeft 37 vbKeyUp 38 vbKeyRight 39 vbKeyDown 40 vbKeySelect 41 vbKeyPrint 42 vbKeyExecute 43 vbKeySnapshot 44 vbKeyInsert 45 vbKeyDelete 46 vbKeyHelp 47 vbKeyNumlock 144 vbKeyMultiply 106 "
        + "vbKeyAdd 107 vbKeySeparator 108 vbKeySubtract 109 vbKeyDecimal 110 vbKeyDivide 111 vbKeyA 65 vbKeyB 66 vbKeyC 67 vbKeyD 68 vbKeyE 69 vbKeyF 70 vbKeyG 71 vbKeyH 72 vbKeyI 73 vbKeyJ 74 vbKeyK 75 vbKeyL 76 vbKeyM 77 vbKeyN 78 vbKeyO 79 "
        + "vbKeyP 80 vbKeyQ 81 vbKeyR 82 vbKeyS 83 vbKeyT 84 vbKeyU 85 vbKeyV 86 vbKeyW 87 vbKeyX 88 vbKeyY 89 vbKeyZ 90 vbKey0 48 vbKey1 49 vbKey2 50 vbKey3 51 vbKey4 52 vbKey5 53 vbKey6 54 vbKey7 55 vbKey8 56 vbKey9 57 vbKeyNumpad0 96 "
        + "vbKeyNumpad1 97 vbKeyNumpad2 98 vbKeyNumpad3 99 vbKeyNumpad4 100 vbKeyNumpad5 101 vbKeyNumpad6 102 vbKeyNumpad7 103 vbKeyNumpad8 104 vbKeyNumpad9 105 vbKeyF1 112 vbKeyF2 113 vbKeyF3 114 vbKeyF4 115 vbKeyF5 116 vbKeyF6 117 vbKeyF7 118 "
        + "vbKeyF8 119 vbKeyF9 120 vbKeyF10 121 vbKeyF11 122 vbKeyF12 123 vbKeyF13 124 vbKeyF14 125 vbKeyF15 126 vbKeyF16 127 "
        + "vbScrollBars -2147483648 vbDesktop -2147483647 vbActiveTitleBar -2147483646 vbInactiveTitleBar -2147483645 vbMenuBar -2147483644 vbWindowBackground -2147483643 vbWindowFrame -2147483642 vbMenuText -2147483641 vbWindowText -2147483640 "
        + "vbTitleBarText -2147483639 vbActiveBorder -2147483638 vbInactiveBorder -2147483637 vbApplicationWorkspace -2147483636 vbHighlight -2147483635 vbHighlightText -2147483634 vbButtonFace -2147483633 vbButtonShadow -2147483632 "
        + "vbGrayText -2147483631 vbButtonText -2147483630 vbInactiveCaptionText -2147483629 vb3DHighlight -2147483628 vb3DDKShadow -2147483627 vb3DLight -2147483626 vbInfoText -2147483625 vbInfoBackground -2147483624 vb3DFace -2147483633 "
        + "vb3DShadow -2147483632 "
        + "fmDropEffectNone 0 fmDropEffectCopy 1 fmDropEffectMove 2 fmDropEffectCopyOrMove 3 fmActionCut 0 fmActionCopy 1 fmActionPaste 2 fmActionDragDrop 3 fmModeInherit -2 fmModeOn -1 fmModeOff 0 fmMousePointerDefault 0 fmMousePointerArrow 1 "
        + "fmMousePointerCross 2 fmMousePointerIBeam 3 fmMousePointerSizeNESW 6 fmMousePointerSizeNS 7 fmMousePointerSizeNWSE 8 fmMousePointerSizeWE 9 fmMousePointerUpArrow 10 fmMousePointerHourGlass 11 fmMousePointerNoDrop 12 "
        + "fmMousePointerAppStarting 13 fmMousePointerHelp 14 fmMousePointerSizeAll 15 fmMousePointerCustom 99 fmScrollBarsNone 0 fmScrollBarsHorizontal 1 fmScrollBarsVertical 2 fmScrollBarsBoth 3 fmScrollActionNoChange 0 fmScrollActionLineUp 1 "
        + "fmScrollActionLineDown 2 fmScrollActionPageUp 3 fmScrollActionPageDown 4 fmScrollActionBegin 5 fmScrollActionEnd 6 _fmScrollActionAbsoluteChange 7 fmScrollActionPropertyChange 8 fmScrollActionControlRequest 9 "
        + "fmScrollActionFocusRequest 10 fmCycleAllForms 0 fmCycleCurrentForm 2 fmZOrderFront 0 fmZOrderBack 1 fmBorderStyleNone 0 fmBorderStyleSingle 1 fmTextAlignLeft 1 fmTextAlignCenter 2 fmTextAlignRight 3 fmAlignmentLeft 0 fmAlignmentRight 1 "
        + "fmBackStyleTransparent 0 fmBackStyleOpaque 1 fmVerticalScrollBarSideRight 0 fmVerticalScrollBarSideLeft 1 fmLayoutEffectNone 0 fmLayoutEffectInitiate 1 _fmLayoutEffectRespond 2 fmSpecialEffectFlat 0 fmSpecialEffectRaised 1 "
        + "fmSpecialEffectSunken 2 fmSpecialEffectEtched 3 fmSpecialEffectBump 6 fmDragStateEnter 0 fmDragStateLeave 1 fmDragStateOver 2 fmPictureSizeModeClip 0 fmPictureSizeModeStretch 1 fmPictureSizeModeZoom 3 fmPictureAlignmentTopLeft 0 "
        + "fmPictureAlignmentTopRight 1 fmPictureAlignmentCenter 2 fmPictureAlignmentBottomLeft 3 fmPictureAlignmentBottomRight 4 fmButtonEffectFlat 0 fmButtonEffectSunken 2 fmOrientationAuto -1 fmOrientationVertical 0 fmOrientationHorizontal 1 "
        + "fmPicturePositionLeftTop 0 fmPicturePositionLeftCenter 1 fmPicturePositionLeftBottom 2 fmPicturePositionRightTop 3 fmPicturePositionRightCenter 4 fmPicturePositionRightBottom 5 fmPicturePositionAboveLeft 6 "
        + "fmPicturePositionAboveCenter 7 fmPicturePositionAboveRight 8 fmPicturePositionBelowLeft 9 fmPicturePositionBelowCenter 10 fmPicturePositionBelowRight 11 fmPicturePositionCenter 12 fmDisplayStyleText 1 fmDisplayStyleList 2 "
        + "fmDisplayStyleCombo 3 fmDisplayStyleCheckBox 4 fmDisplayStyleOptionButton 5 fmDisplayStyleToggle 6 fmDisplayStyleDropList 7 fmShowDropButtonWhenNever 0 fmShowDropButtonWhenFocus 1 fmShowDropButtonWhenAlways 2 fmMultiSelectSingle 0 "
        + "fmMultiSelectMulti 1 fmMultiSelectExtended 2 fmListStylePlain 0 fmListStyleOption 1 fmEnterFieldBehaviorSelectAll 0 fmEnterFieldBehaviorRecallSelection 1 fmDragBehaviorDisabled 0 fmDragBehaviorEnabled 1 fmMatchEntryFirstLetter 0 "
        + "fmMatchEntryComplete 1 fmMatchEntryNone 2 fmDropButtonStylePlain 0 fmDropButtonStyleArrow 1 fmDropButtonStyleEllipsis 2 fmDropButtonStyleReduce 3 fmStyleDropDownCombo 0 fmStyleDropDownList 2 fmTabOrientationTop 0 "
        + "fmTabOrientationBottom 1 fmTabOrientationLeft 2 fmTabOrientationRight 3 fmTabStyleTabs 0 fmTabStyleButtons 1 fmTabStyleNone 2 fmIMEModeNoControl 0 fmIMEModeOn 1 fmIMEModeOff 2 fmIMEModeDisable 3 fmIMEModeHiragana 4 fmIMEModeKatakana 5 "
        + "fmIMEModeKatakanaHalf 6 fmIMEModeAlphaFull 7 fmIMEModeAlpha 8 fmIMEModeHangulFull 9 fmIMEModeHangul 10 fmIMEModeHanziFull 11 fmIMEModeHanzi 12 fmTransitionEffectNone 0 fmTransitionEffectCoverUp 1 fmTransitionEffectCoverRightUp 2 "
        + "fmTransitionEffectCoverRight 3 fmTransitionEffectCoverRightDown 4 fmTransitionEffectCoverDown 5 fmTransitionEffectCoverLeftDown 6 fmTransitionEffectCoverLeft 7 fmTransitionEffectCoverLeftUp 8 fmTransitionEffectPushUp 9 "
        + "fmTransitionEffectPushRight 10 fmTransitionEffectPushDown 11 fmTransitionEffectPushLeft 12 "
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
        (70, "Permission denied", "Ehhez itt nincs mód: a lista cellákból készül"),
        (91, "Object variable or With block variable not set", "A változóban nincs objektum"),
        (92, "For loop not initialized", "A For ciklus nincs előkészítve"),
        (94, "Invalid use of Null", "A Null érték itt nem használható"),
        (361, "Can't load or unload this object", "Ezt nem lehet betölteni vagy bezárni"),
        (380, "Invalid property value", "Ilyen értéket ez nem vehet fel"),
        (381, "Invalid property array index", "Nincs ilyen sora vagy oszlopa a listának"),
        (400, "Form already displayed; can't show modally", "Ez az ablak már nyitva van"),
        (401, "Can't show non-modal form when modal form is displayed", "Amíg egy ablak válaszra vár, mellé nem nyitható másik, amelyik nem vár"),
        (424, "Object required", "Itt egy objektumra van szükség"),
        (438, "Object doesn't support this property or method", "Az objektumnak nincs ilyen tulajdonsága vagy művelete"),
        (448, "Named argument not found", "Nincs ilyen nevű argumentum"),
        (449, "Argument not optional", "Egy kötelező argumentum hiányzik"),
        (444, "Method not applicable in this context", "Itt ez a művelet nem végezhető el"),
        (450, "Wrong number of arguments or invalid property assignment", "Nem jó az argumentumok száma"),
        (451, "Object is not a collection", "Az objektum nem gyűjtemény"),
        (457, "This key is already associated with an element of this collection", "Ilyen kulcsú elem már van a gyűjteményben"),
        (2110, "Can't move focus to the control because it is invisible, not enabled, or of a type that does not accept the focus.", "A billentyűzet nem vihető oda: nem látszik, nem használható, vagy nem olyan fajta"),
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
