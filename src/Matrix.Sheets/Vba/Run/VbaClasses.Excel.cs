// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>The program, the workbook and its sheets, as macros see them.</summary>
internal static partial class VbaClasses
{
    // ---- What there is without a name before it ----

    private static VbaObject One(ref VbaPlain? there, VbaClass of) => there ??= new VbaPlain(of);

    private static VbaPlain? s_app, s_functions, s_debug, s_forms, s_books, s_windows;

    private static VbaRange OfActive(VbaRunner r, VbaBy by) => r.Cells(r.Active, Area.Whole, by);

    /// <summary>Members the application has, and that can stand alone as well.</summary>
    private static VbaMember[] Everywhere() =>
    [
        Get("ActiveSheet", (r, _) => new VbaSheet(r.Active), gives: "Worksheet"),
        Get("ActiveCell", (r, _) => r.SelectionOn(r.Active).Active, gives: "Range"),
        // Cells most of the time, but it can be a drawing: what it has is only known when the macro runs.
        Get("Selection", (r, _) => r.Selected, VbaType.Object),
        Get("ActiveChart", (r, _) => r.ActiveChart, gives: "Chart"),
        Get("ActiveWorkbook", (r, _) => r.InFront.Thing, gives: "Workbook"),
        Get("ThisWorkbook", (r, _) => r.Home.Thing, gives: "Workbook"),
        Get("ActiveWindow", (r, _) => r.InFront.Window, gives: "Window"),
        // Only by their names, and only after the user has said yes to each: no list of them, no way to open or to close one.
        Get("Workbooks", (_, _) => One(ref s_books, Workbooks!), gives: "?Workbooks"),
        Get("Windows", (_, _) => One(ref s_windows, Windows!), gives: "?Windows"),
        Get("Application", (_, _) => One(ref s_app, Application!), gives: "Application"),
        Get("WorksheetFunction", (_, _) => One(ref s_functions, WorksheetFunction!), gives: "WorksheetFunction"),
        Get("Worksheets", (r, _) => r.Hand.Sheets, gives: "Sheets"),
        Get("Sheets", (r, _) => r.Hand.Sheets, gives: "Sheets"),
        Get("Names", (r, _) => r.Hand.Names, gives: "Names"),
        Call("Range Cell1 Cell2?", (r, _, a) => r.RangeOf(a[0], a[1], r.Active), gives: "Range"),
        Get("Cells", (r, _) => OfActive(r, VbaBy.Cells), gives: "Range"),
        Get("Rows", (r, _) => OfActive(r, VbaBy.Rows), gives: "Range"),
        Get("Columns", (r, _) => OfActive(r, VbaBy.Columns), gives: "Range"),
        Call("Intersect a b c? d? e? f? g? h?", (_, _, a) => VbaRunner.Common([.. Ranges(a)]), gives: "Range"),
        Call("Union a b c? d? e? f? g? h?", (r, _, a) => r.Together(Ranges(a)), gives: "Range"),
        Do("Calculate", (r, _, _) => r.CalculateNow()),
    ];

    private static IEnumerable<VbaRange> Ranges(object?[] all) => all.Where(x => !IsLeft(x)).Select(x => VbaRunner.Thing(x) as VbaRange ?? throw new VbaError(VbaRunner.Thing(x).IsNothing ? 5 : 13));

    public static readonly VbaClass Global = new VbaClass("Global").With([
        .. Everywhere(),
        Get("Err", (r, _) => r.Err, gives: "Err"),
        Get("Debug", (_, _) => One(ref s_debug, Debug!), gives: "Debug"),
    ]);

    // ---- The application ----

    /// <summary>What only changes how Excel itself works: remembered, but it means nothing here.</summary>
    private static VbaMember Setting(string name, object usual) => Property(name, (r, _) => r.Settings.GetValueOrDefault(name, usual), (r, _, v) => r.Settings[name] = v);

    // Excel does not have these for macros, or they mean something only in a cell.
    private static readonly HashSet<string> OnlyInCells = new([
        "INDIRECT", "CELL", "INFO", "LAMBDA", "LET", "MAP", "REDUCE", "SCAN", "BYROW", "BYCOL", "MAKEARRAY", "ISOMITTED", "IF", "IFS", "SWITCH", "CHOOSE", "HYPERLINK", "WEBSERVICE", "IMAGE", "FILTERXML", "ENCODEURL", "RTD", "GETPIVOTDATA", "FORMULATEXT", "SHEET", "SHEETS",
        "ROW", "COLUMN", "ROWS", "COLUMNS", "OFFSET", "ADDRESS", "AREAS", "TYPE", "N", "T", "NA", "TRUE", "FALSE", "NOT", "VALUE", "CODE", "CHAR", "LEN", "LEFT", "RIGHT", "MID", "UPPER", "LOWER", "NOW", "TODAY", "RAND", "ABS", "INT", "SIGN", "MOD", "EXACT", "YEAR", "MONTH",
        "DAY", "HOUR", "MINUTE", "SECOND", "DATE", "TIME", "DATEVALUE", "TIMEVALUE", "DATEDIF",
    ], StringComparer.OrdinalIgnoreCase);

    /// <summary>In a cell it is worked out only when it is needed; here everything is known already.</summary>
    private static readonly VbaMember WhenWrong = Call("IfError value otherwise", (r, _, a) => (r.Plain(a[0]) is VbaErrorValue ? r.Plain(a[1]) : r.Plain(a[0])) is var v && VbaConvert.IsNumber(v) ? r.Convert.ToDouble(v) : v);

    public static readonly VbaClass Application = MakeApplication();

    private static VbaClass MakeApplication()
    {
        var app = new VbaClass("Application").With([
            .. Everywhere(),
            Setting("ScreenUpdating", true), Property("EnableEvents", (r, _) => r.EventsAreOn, (r, _, v) => r.EventsAreOn = r.Convert.ToBool(v), VbaType.Boolean), Setting("DisplayAlerts", true), Setting("Calculation", VbaConstants.Automatic), Setting("StatusBar", false), Setting("DisplayStatusBar", true), Setting("Cursor", -4143), Setting("Interactive", true),
            Property("CutCopyMode", (r, _) => r.HasClip ? 1 : 0, (r, _, v) =>
            {
                if (r.Convert.ToInt(v) == 0)
                {
                    r.ForgetClip();
                }
            }),
            Do("CalculateFull", (r, _, _) => r.Refresh()),
            // The lists to sort by; one that is added is there until the macro ends.
            Get("CustomListCount", (r, _) => r.OrderLists.Count, VbaType.Long),
            Call("GetCustomListContents ListNum", (r, _, a) => r.Int(a[0]) is >= 1 and var n && n <= r.OrderLists.Count ? VbaArray.Of([.. r.OrderLists[n - 1]], 1) : throw new VbaError(1004)),
            Do("AddCustomList ListArray ByRow?", (r, _, a) => r.AddOrderList(a[0])),
            Do("DeleteCustomList ListNum", (r, _, a) => r.DropOrderList(r.Int(a[0]))),
            // Where the window of Excel stands: macros put their own windows in the middle of it with that. Here those stand where they can be read best.
            View("Left", 0.0), View("Top", 0.0), View("Width", 1000.0), View("Height", 700.0), View("UsableWidth", 980.0), View("UsableHeight", 560.0),
            Do("Volatile Volatile?", (_, _, _) => { }),
            // Waiting would only make the user wait.
            Call("Wait Time", (_, _, _) => true, VbaType.Boolean),
            Get("Parent", (_, _) => One(ref s_app, Application!), gives: "Application"),
            Do("Goto Reference? Scroll?", (r, _, a) =>
            {
                var to = a[0] as VbaRange ?? r.RangeOf(r.Text(a[0]), r.Active);
                r.InBook(to.Sheet, () => r.Active = to.Sheet);
                r.BringToFront(to.Sheet.Book);
                r.Select(to);
            }),
            Call("InputBox Prompt Title? Default? Left? Top? HelpFile? HelpContextID? Type?", (r, _, a) =>
            {
                var type = Or(r, a[7], 2);
                return type is not (1 or 2 or 3 or 4) ? throw VbaRunner.Unsupported("Application.InputBox Type")
                    : r.Ask(new VbaQuestion(Shortened(r.Text(a[0])), IsLeft(a[1]) ? "" : Shortened(r.Text(a[1]), 200), [], 0, 0, IsLeft(a[2]) ? "" : Shortened(r.Text(a[2]), 1024)) { WantsNumber = type == 1, WantsBool = type == 4, GivesFalse = true });
            }),
        ]);
        app.With(WhenWrong).With(OfMeasures());
        foreach (var f in ForMacros())
        {
            // Asked for in this way they give an error as a value, and do not stop the macro.
            if (app.Find(NameOf(f)) is null)
            {
                app.With(OfFunction(f, raises: false));
            }
        }
        return app;
    }

    // ---- The functions of the cells ----

    private static string NameOf(FunctionInfo f) => f.Name.Replace('.', '_');

    internal static IEnumerable<FunctionInfo> ForMacros() => FunctionTable.All.Where(f => f.Body is not null && !OnlyInCells.Contains(f.Name) && NameOf(f).All(c => char.IsAsciiLetterOrDigit(c) || c == '_'));

    private static VbaMember OfFunction(FunctionInfo f, bool raises) => Call(NameOf(f) + " values*", (r, _, a) => r.Calculate(f, a, raises));

    public static readonly VbaClass WorksheetFunction = new VbaClass("WorksheetFunction").With(ForMacros().Select(f => OfFunction(f, raises: true)).Append(WhenWrong));

    // ---- The workbook ----

    public static readonly VbaClass Workbook = new VbaClass("Workbook").With(
        Get("Worksheets", (r, _) => r.Hand.Sheets, gives: "Sheets"),
        Get("Sheets", (r, _) => r.Hand.Sheets, gives: "Sheets"),
        Get("ActiveSheet", (r, _) => new VbaSheet(r.Active), gives: "Worksheet"),
        Get("Names", (r, _) => r.Hand.Names, gives: "Names"),
        Get("PivotCaches", (r, _) => r.Hand.Caches, gives: "PivotCaches"),
        Get("Application", (_, _) => One(ref s_app, Application), gives: "Application"),
        // Only the name itself: where the file is would say more about the computer than about the workbook.
        Get("Name", (r, _) => r.Hand.Name ?? throw VbaRunner.Unsupported("Workbook.Name"), VbaType.String),
        Do("Activate", (r, _, _) => r.BringToFront(r.Book))).With(OfBookGuard());

    // Nobody can name these two: "Dim w As Workbooks" stays refused.
    public static readonly VbaClass Workbooks = new VbaClass("Workbooks").With(Call("Item Index", (r, _, a) => r.BookNamed(a[0], false), gives: "Workbook"));

    public static readonly VbaClass Windows = new VbaClass("Windows").With(Call("Item Index", (r, _, a) => r.BookNamed(a[0], true), gives: "Window"));

    public static readonly VbaClass Names = new VbaClass("Names").With(
        Get("Count", (r, _) => r.SeenNames.Count, VbaType.Long),
        Call("Item Index", (r, _, a) =>
        {
            var all = r.SeenNames;
            var found = r.Plain(a[0]) is string s ? all.Find(n => n.Name.Equals(s, StringComparison.OrdinalIgnoreCase)) : r.Int(a[0]) is >= 1 and var i && i <= all.Count ? all[i - 1] : null;
            return new VbaPart(Name!, found?.Name ?? throw new VbaError(1004)) { In = r.Book };
        }, gives: "Name"),
        Call("Add Name RefersTo?", (r, _, a) =>
        {
            var name = r.Text(a[0]);
            if (a[1] is VbaRange cells)
            {
                if (cells.On != r.Book)
                {
                    // Excel would link the two files by it.
                    throw VbaRunner.Unsupported("Names.Add … Workbooks");
                }
                r.DefineName(name, cells);
            }
            else
            {
                r.DefineName(null, name, r.Plain(a[1]));
            }
            return new VbaPart(Name!, name) { In = r.Book };
        }, gives: "Name"));

    /// <summary>What a name stands for, the way a formula says it.</summary>
    private static string Meant(VbaRunner r, VbaObject o) => "=" + (Defined(r, o).Tree is { } tree ? Printer.Print(tree, FormulaSyntax.English, 0, 0) : throw new VbaError(1004));

    private static DefinedName Defined(VbaRunner r, VbaObject o) => r.Book.Names.FirstOrDefault(n => n.Name.Equals(((VbaPart)o).Name, StringComparison.OrdinalIgnoreCase)) ?? throw new VbaError(1004);

    public static readonly VbaClass Name = new VbaClass("Name").With(
        Property("Name", (r, o) => Defined(r, o).Name, (r, o, v) =>
        {
            var (old, name) = (Defined(r, o), r.Text(v).Trim());
            // One that cannot be, or belongs to another already: Excel says nothing, and leaves it as it is.
            if (r.CanBeCalled(old, name))
            {
                r.DefineName(old, name, null);
                ((VbaPart)o).Name = name;
            }
        }, VbaType.String),
        Property("RefersTo", (r, o) => Meant(r, o), (r, o, v) => r.DefineName(Defined(r, o), Defined(r, o).Name, r.Plain(v)), VbaType.String),
        Property("Value", (r, o) => Meant(r, o), (r, o, v) => r.DefineName(Defined(r, o), Defined(r, o).Name, r.Plain(v)), VbaType.String),
        Get("Visible", (r, o) => !Defined(r, o).IsHidden, VbaType.Boolean),
        Get("RefersToRange", (r, o) => r.RangeOf(((VbaPart)o).Name, r.Active), gives: "Range"),
        Do("Delete", (r, o, _) =>
        {
            r.Editor.DeleteName(Defined(r, o), r.Active);
            r.Touch(r.Active, Area.Of(0, 0));
        })).Stands("RefersTo");

    // ---- Sheets ----

    /// <summary>Before or behind which sheet; null when it was not said.</summary>
    private static int? PlaceOf(VbaRunner r, object? before, object? after) => (IsLeft(before) ? IsLeft(after) ? null : after : before) is VbaSheet { On: var book } && book != r.Book ? throw VbaRunner.Unsupported("Before:=Workbooks") : !IsLeft(before) && VbaRunner.Thing(before) is VbaSheet b ? r.Book.Sheets.IndexOf(b.Sheet) : !IsLeft(after) && VbaRunner.Thing(after) is VbaSheet a ? r.Book.Sheets.IndexOf(a.Sheet) + 1
        : IsLeft(before) && IsLeft(after) ? null : throw new VbaError(1004);

    public static readonly VbaClass Sheets = new VbaClass("Sheets").With(
        Get("Count", (r, _) => r.Book.Sheets.Count(s => s.IsWorksheet), VbaType.Long),
        Call("Item Index", (r, _, a) =>
        {
            if (r.Plain(a[0]) is VbaArray)
            {
                throw VbaRunner.Unsupported("Sheets(Array(…))");
            }
            var sheet = r.Plain(a[0]) is string name ? r.Book.FindSheet(name) : r.Book.Sheets.Where(s => s.IsWorksheet).ElementAtOrDefault(r.Int(a[0]) is >= 1 and var i ? i - 1 : int.MaxValue);
            return new VbaSheet(sheet is { IsWorksheet: true } ? sheet : throw new VbaError(9));
        }, gives: "Worksheet"),
        Call("Add Before? After? Count? Type?", (r, _, a) =>
        {
            if (!IsLeft(a[3]) && r.Int(a[3]) != -4167)
            {
                throw VbaRunner.Unsupported("Sheets.Add Type");
            }
            var at = PlaceOf(r, a[0], a[1]) ?? r.Book.Sheets.IndexOf(r.Active);
            Sheet? made = null;
            for (var i = 0; i < (Or(r, a[2], 1) is >= 1 and <= 255 and var n ? n : throw new VbaError(1004)); i++)
            {
                made = r.Editor.AddSheet(at);
            }
            r.Active = made!;
            r.Touch(made!, Area.Of(0, 0));
            return new VbaSheet(made!);
        }, gives: "Worksheet"));

    private static Sheet On(VbaObject o) => ((VbaSheet)o).Sheet;

    private static VbaObject Beside(VbaRunner r, Sheet s, int step) => r.Book.Sheets.Where(x => x.IsWorksheet).ToList() is var all && all.ElementAtOrDefault(all.IndexOf(s) + step) is { } other && all.IndexOf(s) + step >= 0 ? new VbaSheet(other) : VbaObject.Nothing;

    public static readonly VbaClass Worksheet = new VbaClass("Worksheet").With(
        Property("Name", (_, o) => On(o).Name, (r, o, v) =>
        {
            var name = r.Convert.ToText(v);
            if (Editor.SheetNameProblem(r.Book, name, On(o)) is not null)
            {
                throw new VbaError(1004);
            }
            r.Editor.RenameSheet(On(o), name);
            r.Touch(On(o), Area.Of(0, 0));
        }),
        Get("Index", (r, o) => r.Book.Sheets.Where(s => s.IsWorksheet).ToList().IndexOf(On(o)) + 1, VbaType.Long),
        Get("CodeName", (_, o) => (string?)On(o).Element("sheetPr")?.Attribute("codeName") ?? "", VbaType.String),
        Get("Type", (_, _) => -4167, VbaType.Long),
        Get("Parent", (r, _) => r.Hand.Thing, gives: "Workbook"),
        Get("Application", (_, _) => One(ref s_app, Application), gives: "Application"),
        Call("Range Cell1 Cell2?", (r, o, a) => r.RangeOf(a[0], a[1], On(o)), gives: "Range"),
        Get("Cells", (r, o) => r.Cells(On(o), Area.Whole), gives: "Range"),
        Get("Rows", (r, o) => r.Cells(On(o), Area.Whole, VbaBy.Rows), gives: "Range"),
        Get("Columns", (r, o) => r.Cells(On(o), Area.Whole, VbaBy.Columns), gives: "Range"),
        Get("UsedRange", (r, o) => r.Cells(On(o), r.FilledArea(On(o))), gives: "Range"),
        Do("Activate", (r, o, _) =>
        {
            r.Active = On(o);
            r.BringToFront(On(o).Book);
        }),
        Do("Select Replace?", (r, o, _) => r.Active = r.InFront.Book == On(o).Book ? On(o) : throw new VbaError(1004)),
        Do("Calculate", (r, _, _) => r.CalculateNow()),
        Do("Delete", (r, o, _) => r.DeleteSheet(On(o))),
        Do("Copy Before? After?", (r, o, a) =>
        {
            var to = PlaceOf(r, a[0], a[1]) ?? throw VbaRunner.Unsupported("Worksheet.Copy");
            r.Refresh();
            var (copy, incomplete) = r.Editor.DuplicateSheet(On(o));
            if (incomplete)
            {
                throw VbaRunner.Unsupported("Worksheet.Copy");
            }
            var from = r.Book.Sheets.IndexOf(copy);
            r.Editor.MoveSheet(copy, to > from ? to - 1 : to);
            r.Active = copy;
            r.Touch(copy, Area.Of(0, 0));
        }),
        Do("Move Before? After?", (r, o, a) =>
        {
            var to = PlaceOf(r, a[0], a[1]) ?? throw VbaRunner.Unsupported("Worksheet.Move");
            r.Editor.MoveSheet(On(o), to > r.Book.Sheets.IndexOf(On(o)) ? to - 1 : to);
            if (On(o).State == SheetState.Visible)
            {
                r.Active = On(o);
            }
            r.Touch(On(o), Area.Of(0, 0));
        }),
        Property("Visible", (_, o) => On(o).State switch { SheetState.Visible => -1, SheetState.Hidden => 0, _ => 2 }, (r, o, v) =>
        {
            var how = v is bool b ? b ? -1 : 0 : r.Convert.ToInt(v);
            var sheet = On(o);
            if (how == 2)
            {
                throw VbaRunner.Unsupported("xlSheetVeryHidden");
            }
            if (how == 0 && r.Book.Sheets.Count(s => s.State == SheetState.Visible && s != sheet) == 0)
            {
                throw new VbaError(1004);
            }
            r.Editor.SetSheetHidden(sheet, how == 0);
            if (how == 0 && r.Active == sheet)
            {
                r.Active = r.Book.Sheets.First(s => s.IsWorksheet && s.State == SheetState.Visible);
            }
            r.Touch(sheet, Area.Of(0, 0));
        }),
        Property("AutoFilterMode", (_, o) => On(o).FilterArea is not null, (r, o, v) =>
        {
            if (r.Convert.ToBool(v))
            {
                throw new VbaError(1004);
            }
            if (On(o).FilterArea is { } area)
            {
                r.Editor.ToggleFilter(On(o), area);
                r.Touch(On(o), area);
            }
        }),
        Get("FilterMode", (_, o) => On(o).Filters.Any(f => f.Filter.Elements().Any(e => e.Name.LocalName == "filterColumn")), VbaType.Boolean),
        Get("AutoFilter", (_, o) => On(o).FilterArea is null ? VbaObject.Nothing : new VbaPart(AutoFilter!, o), gives: "AutoFilter"),
        Do("ShowAllData", (r, o, _) =>
        {
            if (!On(o).Filters.Any(f => f.Filter.Elements().Any(e => e.Name.LocalName == "filterColumn")))
            {
                throw new VbaError(1004);
            }
            r.Editor.ShowAll(On(o));
            r.Touch(On(o), Area.Of(0, 0));
        }),
        Get("Tab", (_, o) => new VbaPart(Tab!, o), gives: "Tab"),
        Get("Next", (r, o) => Beside(r, On(o), 1), gives: "Worksheet"),
        Get("Previous", (r, o) => Beside(r, On(o), -1), gives: "Worksheet"),
        Do("Paste Destination? Link?", (r, o, a) =>
        {
            var link = OrNo(r, a[1]);
            if (link && !IsLeft(a[0]))
            {
                throw new VbaError(1004);
            }
            r.PasteOn(On(o), a[0], link);
        }),
        Get("Sort", (r, o) => r.SortingOf(On(o)), gives: "Sort")).With(OfGuard()).With(OfPaper()).With(OfDrawings()).With(OfPivots());

    public static readonly VbaClass AutoFilter = new VbaClass("AutoFilter").With(
        Get("Range", (r, o) => r.Cells(((VbaPart)o).Sheet, ((VbaPart)o).Sheet.FilterArea ?? throw new VbaError(424)), gives: "Range"),
        Get("FilterMode", (_, o) => ((VbaPart)o).Sheet.Filters.Any(f => f.Filter.Elements().Any(e => e.Name.LocalName == "filterColumn")), VbaType.Boolean),
        Do("ShowAllData", (r, o, _) => r.Editor.ShowAll(((VbaPart)o).Sheet)),
        Do("ApplyFilter", (r, o, _) =>
        {
            r.Refresh();
            r.Editor.Refilter(((VbaPart)o).Sheet);
            r.Touch(((VbaPart)o).Sheet, ((VbaPart)o).Sheet.FilterArea ?? Area.Of(0, 0));
        }),
        Get("Filters", (_, o) => new VbaPart(Filters!, new VbaSheet(((VbaPart)o).Sheet)), gives: "Filters"));

    public static readonly VbaClass Filters = new VbaClass("Filters").With(
        Get("Count", (_, o) => ((VbaPart)o).Sheet.FilterArea?.Cols ?? throw new VbaError(424), VbaType.Long),
        Call("Item Index", (r, o, a) => ((VbaPart)o).Sheet is var s && r.Int(a[0]) is >= 1 and var n && n <= (s.FilterArea?.Cols ?? 0) ? new VbaFilter(s, n - 1) : throw new VbaError(9), gives: "Filter"));

    public static readonly VbaClass Filter = new VbaClass("Filter").With(
        Get("On", (r, o) => r.FilterOf((VbaFilter)o) is not null, VbaType.Boolean),
        Get("Operator", (r, o) => r.FilterOf((VbaFilter)o)?.Operation ?? 0, VbaType.Long),
        Get("Criteria1", (r, o) => r.FilterOf((VbaFilter)o) is { First: { } first } ? first : throw new VbaError(1004)),
        Get("Criteria2", (r, o) => r.FilterOf((VbaFilter)o) is { Second: { } second } ? second : throw new VbaError(1004)));

    private static Rgb? Tabbed(VbaRunner r, VbaObject o) => r.Book.Styles.Colors.Read(((VbaPart)o).Sheet.TabColor);

    public static readonly VbaClass Tab = new VbaClass("Tab").With(
        Property("Color", (r, o) => Tabbed(r, o) is { } c ? VbaRunner.FromColor(c) : false, (r, o, v) => r.Editor.SetTabColor(((VbaPart)o).Sheet, v is false ? null : VbaRunner.ToColor(r.Convert.ToInt(v)))),
        Property("ColorIndex", (r, o) => Tabbed(r, o) is { } c ? r.NumberOf(c) : VbaConstants.None, (r, o, v) => r.Editor.SetTabColor(((VbaPart)o).Sheet, r.Convert.ToInt(v) is VbaConstants.None or VbaConstants.Automatic ? null : r.Numbered(r.Convert.ToInt(v)))),
        Make("ThemeColor", null, (r, o, _, v) => r.Editor.SetTabColor(((VbaPart)o).Sheet, r.Themed(r.Convert.ToInt(v))), VbaType.Variant, null),
        Usual("TintAndShade", 0, (r, v) => r.Convert.ToDouble(v) == 0));

    // ---- Sorting, as Excel records it ----

    private static VbaObject AddKey(VbaRunner r, VbaObject o, object?[] a)
    {
        var (on, data) = (Or(r, a[1], 0), Or(r, a[4], 0));
        if (on is not (0 or 1 or 2) || data is not (0 or 1) || a.Length > 5 && !IsLeft(a[5]))
        {
            // The third is the one for icons.
            throw VbaRunner.Unsupported("SortFields.Add");
        }
        var field = new VbaSortField(((VbaPart)o).Sorting, a[0] is VbaRange key && key.Sheet == ((VbaPart)o).Sorting.Sheet ? key : throw new VbaError(1004)) { SortOn = on, Descending = Or(r, a[2], 1) == 2, CustomOrder = IsLeft(a[3]) ? null : r.Plain(a[3]), TextAsNumbers = data == 1 };
        field.Of.Keys.Add(field);
        return field;
    }

    private static VbaSortField Field(VbaObject o) => (VbaSortField)o;

    public static readonly VbaClass SortField = new VbaClass("SortField").With(
        Property("Key", (_, o) => Field(o).Key, (_, o, v) => Field(o).Key = v is VbaRange key && key.Sheet == Field(o).Of.Sheet ? key : throw new VbaError(1004)),
        Property("Order", (_, o) => Field(o).Descending ? 2 : 1, (r, o, v) => Field(o).Descending = r.Convert.ToInt(v) == 2),
        Property("SortOn", (_, o) => Field(o).SortOn, (r, o, v) => Field(o).SortOn = r.Convert.ToInt(v) is >= 0 and <= 2 and var on ? on : throw VbaRunner.Unsupported("SortOn")),
        Property("CustomOrder", (_, o) => Field(o).CustomOrder ?? "", (r, o, v) => Field(o).CustomOrder = r.Plain(v)),
        Property("DataOption", (_, o) => Field(o).TextAsNumbers ? 1 : 0, (r, o, v) => Field(o).TextAsNumbers = r.Convert.ToInt(v) == 1),
        Get("Priority", (_, o) => Field(o).Of.Keys.IndexOf(Field(o)) + 1, VbaType.Long),
        Get("SortOnValue", (_, o) => Field(o).SortOn == 0 ? throw new VbaError(1004) : new VbaPart(SortOnValue!, Field(o)), gives: "SortOnValue"),
        Do("Delete", (_, o, _) => Field(o).Of.Keys.Remove(Field(o))));

    public static readonly VbaClass SortOnValue = new VbaClass("SortOnValue").With(
        Property("Color", (_, o) => (double)VbaRunner.FromColor(((VbaPart)o).Field.Color ?? Rgb.White), (r, o, v) => ((VbaPart)o).Field.Color = VbaRunner.ToColor(r.Convert.ToInt(v))));

    public static readonly VbaClass Sort = new VbaClass("Sort").With(
        Get("SortFields", (_, o) => new VbaPart(SortFields!, o), gives: "SortFields"),
        Do("SetRange Rng", (_, o, a) => ((VbaSorting)o).Range = a[0] is VbaRange r && r.Sheet == ((VbaSorting)o).Sheet ? r : throw new VbaError(1004)),
        Property("Header", (_, o) => ((VbaSorting)o).Header, (r, o, v) => ((VbaSorting)o).Header = r.Convert.ToInt(v)),
        Property("MatchCase", (_, o) => ((VbaSorting)o).MatchCase, (r, o, v) => ((VbaSorting)o).MatchCase = ToBool(r, v)),
        Property("Orientation", (_, o) => ((VbaSorting)o).IsAcross ? 2 : 1, (r, o, v) => ((VbaSorting)o).IsAcross = r.Convert.ToInt(v) switch { 1 => false, 2 => true, _ => throw new VbaError(1004) }),
        Usual("SortMethod", 1, (_, _) => true),
        Do("Apply", (r, o, _) =>
        {
            var s = (VbaSorting)o;
            if (s.Range is { } range)
            {
                r.Sort(s.Sheet, range.Area, s.Keys.Count > 0 ? s.Keys : throw new VbaError(1004), s.Header, s.MatchCase, s.IsAcross);
            }
        }));

    public static readonly VbaClass SortFields = new VbaClass("SortFields").With(
        Get("Count", (_, o) => ((VbaPart)o).Sorting.Keys.Count, VbaType.Long),
        Do("Clear", (_, o, _) => ((VbaPart)o).Sorting.Clear()),
        Call("Add Key SortOn? Order? CustomOrder? DataOption?", AddKey, gives: "SortField"),
        Call("Add2 Key SortOn? Order? CustomOrder? DataOption? SubField?", AddKey, gives: "SortField"),
        Call("Item Index", (r, o, a) => ((VbaPart)o).Sorting.Keys is var keys && r.Int(a[0]) is >= 1 and var n && n <= keys.Count ? keys[n - 1] : throw new VbaError(9), gives: "SortField"));

    // ---- What belongs to the language ----

    public static readonly VbaClass Collection = new VbaClass("Collection").With(
        Do("Add Item Key? Before? After?", (r, o, a) =>
        {
            var c = (VbaCollection)o;
            var at = !IsLeft(a[2]) ? c.Find(r, r.Plain(a[2])) : !IsLeft(a[3]) ? c.Find(r, r.Plain(a[3])) + 1 : c.Count;
            c.Add(a[0] is VbaArray list ? list.Clone() : a[0], IsLeft(a[1]) ? null : r.Plain(a[1]) as string ?? throw new VbaError(13), at);
        }),
        Get("Count", (_, o) => ((VbaCollection)o).Count, VbaType.Long),
        Call("Item Index", (r, o, a) => ((VbaCollection)o)[((VbaCollection)o).Find(r, r.Plain(a[0]))]),
        Do("Remove Index", (r, o, a) =>
        {
            var c = (VbaCollection)o;
            var at = c.Find(r, r.Plain(a[0]));
            r.Dropped(c[at]);
            c.Remove(at);
        }),
        // What "NewEnum" of a class hands on, for "For Each".
        Get("_NewEnum", (_, o) => new VbaSequence((VbaCollection)o), VbaType.Object));

    public static readonly VbaClass Err = new VbaClass("Err").With(
        Property("Number", (_, o) => ((VbaErr)o).Number, (r, o, v) => ((VbaErr)o).Number = r.Convert.ToInt(v), VbaType.Long),
        Property("Description", (_, o) => ((VbaErr)o).Description, (r, o, v) => ((VbaErr)o).Description = r.Convert.ToText(v), VbaType.String),
        Property("Source", (_, o) => ((VbaErr)o).Source, (r, o, v) => ((VbaErr)o).Source = r.Convert.ToText(v), VbaType.String),
        Do("Clear", (_, o, _) => ((VbaErr)o).Clear()),
        Do("Raise Number Source? Description? HelpFile? HelpContext?", (r, _, a) => throw new VbaError(r.Int(a[0]) is not 0 and var n ? n : 5, IsLeft(a[2]) ? null : Shortened(r.Text(a[2]))) { From = IsLeft(a[1]) ? null : Shortened(r.Text(a[1]), 200) })).Stands("Number");

    public static readonly VbaClass Debug = new VbaClass("Debug").With(
        Make("Print values*", (r, _, a) =>
        {
            // Its author reads it in a window that is not there; it is worked out all the same, for a mistake in it counts.
            foreach (var x in a)
            {
                r.Plain(x);
            }
            return null;
        }, null, VbaType.Variant, null),
        Do("Assert values*", (_, _, _) => { }));
}
