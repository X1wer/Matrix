// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Templates;

/// <summary>A workbook that is ready to be filled in: the amounts are the user's, the formulas are there.</summary>
public sealed class Template
{
    private readonly Action<TemplateMaker> _build;
    private readonly string _hu;
    private readonly string _en;

    private Template(string id, string hu, string en, Action<TemplateMaker> build) => (Id, _hu, _en, _build) = (id, hu, en, build);

    /// <summary>What there is, in the order it is offered.</summary>
    public static IReadOnlyList<Template> All { get; } =
    [
        new("budget", "Költségvetés", "Budget", Budget),
        new("journal", "Napló", "Journal", Journal),
        new("bills", "Számlák", "Bills", Bills),
        new("inventory", "Leltár", "Inventory", Inventory),
        new("addresses", "Címlista", "Addresses", Addresses),
    ];

    public string Id { get; }

    /// <summary>A new workbook in the language given; "today" is for the month and the year it begins with.</summary>
    public Workbook Make(CultureInfo culture, DateTime today)
    {
        var maker = new TemplateMaker(culture, today, culture.TwoLetterISOLanguageName == "hu" ? _hu : _en);
        _build(maker);
        return maker.Finish();
    }

    private const int Free = 25;

    /// <summary>What comes in and what goes out in a month: planned, and as it came to be.</summary>
    private static void Budget(TemplateMaker m)
    {
        var sheet = m.Book.Sheets[0];
        string name = m.T("Költségvetés", "Budget"), kind = m.T("Típus", "Type"), item = m.T("Tétel", "Item"), plan = m.T("Terv", "Planned"), fact = m.T("Tény", "Actual"), gap = m.T("Eltérés", "Difference"), comes = m.T("Bevétel", "Income"), goes = m.T("Kiadás", "Expense");
        m.Title(sheet, m.T("Havi költségvetés", "Monthly budget"), m.T("Írd be, mennyit tervezel, és hó közben azt, ami tényleg lett. A piros eltérés azt jelenti: rosszabbul alakult a tervnél.", "Enter what you plan, and during the month what it really came to. A red difference means it turned out worse than planned."));
        m.Put(sheet, "A4", m.T("Hónap", "Month"), new StyleChange { Bold = true });
        m.Put(sheet, "B4", new DateTime(m.Today.Year, m.Today.Month, 1), new StyleChange { Format = m.T("yyyy\\.\\ mmmm", "mmmm\\ yyyy"), HAlign = HAlign.Left, Bold = true });
        foreach (var (cell, text) in new[] { ("C6", plan), ("D6", fact), ("E6", gap) })
        {
            m.Put(sheet, cell, text, new StyleChange { Bold = true, HAlign = HAlign.Right });
        }
        foreach (var (row, text, what) in new[] { (7, m.T("Bevétel összesen", "Total income"), comes), (8, m.T("Kiadás összesen", "Total expenses"), goes) })
        {
            m.Put(sheet, "B" + row, text, new StyleChange { Bold = true });
            m.Formula(sheet, "C" + row, $"SUMIFS({name}[{plan}],{name}[{kind}],\"{what}\")");
            m.Formula(sheet, "D" + row, $"SUMIFS({name}[{fact}],{name}[{kind}],\"{what}\")");
        }
        m.Formula(sheet, "E7", "D7-C7");
        m.Formula(sheet, "E8", "C8-D8");
        m.Put(sheet, "B9", m.T("Marad", "Left over"), new StyleChange { Bold = true, FontSize = 14 });
        m.Formula(sheet, "C9", "C7-C8");
        m.Formula(sheet, "D9", "D7-D8");
        m.Formula(sheet, "E9", "D9-C9");
        m.Style(sheet, "C7:E9", new StyleChange { Format = m.Money });
        m.Style(sheet, "C9:E9", new StyleChange { Bold = true, FontSize = 14 });
        m.Style(sheet, "B9:E9", new StyleChange { Fill = 0xDDEBF7, Top = new Edge(LineStyle.Thin, null) });
        m.Editor.SetHeight(sheet, 8, 8, 22);
        string[] ins = m.IsHungarian ? ["Fizetés", "Nyugdíj", "Családi pótlék", "Egyéb bevétel"] : ["Salary", "Pension", "Child benefit", "Other income"];
        string[] outs = m.IsHungarian
            ? ["Lakbér, törlesztés", "Közös költség", "Villany", "Gáz, fűtés", "Víz", "Internet, telefon", "Élelmiszer", "Közlekedés", "Egészség, gyógyszer", "Ruha", "Biztosítás", "Szórakozás", "Megtakarítás", "Egyéb kiadás"]
            : ["Rent, mortgage", "Maintenance fee", "Electricity", "Gas, heating", "Water", "Internet, phone", "Groceries", "Transport", "Health, medicine", "Clothes", "Insurance", "Leisure", "Savings", "Other expenses"];
        object[][] data = [.. ins.Select(i => new object[] { comes, i }), .. outs.Select(o => new object[] { goes, o })];
        var table = m.Table(sheet, "A11", name, data.Length + 6,
        [
            new(kind, 14) { Check = m.Choice(comes, goes) },
            new(item, 30),
            new(plan, 18) { Format = m.Money, Align = HAlign.Right },
            new(fact, 18) { Format = m.Money, Align = HAlign.Right },
            new(gap, 18) { Format = m.Money, Align = HAlign.Right, Formula = $"IF(AND([@{plan}]=\"\",[@{fact}]=\"\"),\"\",IF([@{kind}]=\"{comes}\",[@{fact}]-[@{plan}],[@{plan}]-[@{fact}]))" },
        ], data);
        m.MarkNegative(sheet, table.DataArea with { Col1 = 4, Col2 = 4 }, new Area(6, 4, 8, 4), new Area(8, 2, 8, 3));
        m.Page(sheet, false, 11);
        TemplateMaker.Start(sheet, "C12");
    }

    /// <summary>Every income and expense by day with a running balance; on the other sheet by month and by category.</summary>
    private static void Journal(TemplateMaker m)
    {
        var sheet = m.Book.Sheets[0];
        string name = m.T("Napló", "Journal"), day = m.T("Dátum", "Date"), what = m.T("Megnevezés", "Description"), category = m.T("Kategória", "Category"), comes = m.T("Bevétel", "Income"), goes = m.T("Kiadás", "Expense"), balance = m.T("Egyenleg", "Balance");
        string summary = m.T("Összesítő", "Summary"), categories = m.T("Kategóriák", "Categories"), opening = m.T("NyitóEgyenleg", "OpeningBalance");
        var sums = m.Editor.AddSheet(1, summary);
        string[] list = m.IsHungarian
            ? ["Fizetés", "Nyugdíj", "Egyéb bevétel", "Élelmiszer", "Lakás, rezsi", "Közlekedés", "Egészség", "Ruha", "Háztartás", "Szórakozás", "Ajándék", "Egyéb kiadás"]
            : ["Salary", "Pension", "Other income", "Groceries", "Home, utilities", "Transport", "Health", "Clothes", "Household", "Leisure", "Gifts", "Other expenses"];
        m.Editor.DefineName(opening, sums, new Area(4, 1, 4, 1));

        m.Title(sheet, m.T("Bevételek és kiadások", "Income and expenses"), m.T("Minden bevétel és kiadás egy új sor. Az egyenleget a program számolja, a havi és kategóriánkénti összeg az Összesítő lapon van.", "Every income and expense is a new row. The balance is worked out for you; the totals by month and category are on the Summary sheet."));
        var table = m.Table(sheet, "A3", name, Free + 5,
        [
            new(day, 15) { Format = BuiltInFormats.ShortDate, Align = HAlign.Left, Check = m.AnyDay },
            new(what, 34),
            new(category, 22) { Check = new CheckDraft(CheckKind.List) { First = m.Typed($"{summary}!$A$27:$A${26 + list.Length + 8}", 0, 0), IsEnforced = false } },
            new(comes, 18) { Format = m.Money, Align = HAlign.Right },
            new(goes, 18) { Format = m.Money, Align = HAlign.Right },
            new(balance, 18) { Format = m.Money, Align = HAlign.Right, Formula = $"IF(AND([@{comes}]=\"\",[@{goes}]=\"\"),\"\",{opening}+SUM(INDEX({name}[{comes}],1):[@{comes}])-SUM(INDEX({name}[{goes}],1):[@{goes}]))" },
        ]);
        m.MarkNegative(sheet, table.DataArea with { Col1 = 5, Col2 = 5 });
        m.Editor.Freeze(sheet, 3, 0);
        m.Page(sheet, false, 3);
        TemplateMaker.Start(sheet, "A4");

        m.Title(sums, m.T("Összesítő", "Summary"), m.T("Ide csak az évet és a nyitó egyenleget írd be, a többit a program számolja a Napló lapból.", "Enter only the year and the opening balance here; everything else is worked out from the Journal sheet."));
        m.Put(sums, "A4", m.T("Év", "Year"), new StyleChange { Bold = true });
        m.Put(sums, "B4", m.Today.Year, new StyleChange { Bold = true, FontSize = 14, Fill = 0xFFF2CC });
        m.Put(sums, "A5", m.T("Nyitó egyenleg", "Opening balance"), new StyleChange { Bold = true });
        m.Put(sums, "B5", 0, new StyleChange { Bold = true, FontSize = 14, Fill = 0xFFF2CC, Format = m.Money });
        m.Result(sums, 6, m.T("Jelenlegi egyenleg", "Current balance"), $"{opening}+SUM({name}[{comes}])-SUM({name}[{goes}])", m.Money);
        m.Editor.SetHeight(sums, 3, 4, 22);
        var head = new StyleChange { Bold = true, Fill = 0xD9E2F3, Bottom = new Edge(LineStyle.Thin, null), HAlign = HAlign.Right };
        m.Put(sums, "A8", m.T("Hónap", "Month"), head with { HAlign = HAlign.Left });
        m.Put(sums, "B8", comes, head);
        m.Put(sums, "C8", goes, head);
        m.Put(sums, "D8", m.T("Marad", "Left over"), head);
        for (var i = 1; i <= 12; i++)
        {
            var row = 8 + i;
            m.Formula(sums, "A" + row, $"DATE($B$4,{i},1)", new StyleChange { Format = "mmmm", HAlign = HAlign.Left });
            m.Formula(sums, "B" + row, $"SUMIFS({name}[{comes}],{name}[{day}],\">=\"&$A{row},{name}[{day}],\"<\"&EDATE($A{row},1))");
            m.Formula(sums, "C" + row, $"SUMIFS({name}[{goes}],{name}[{day}],\">=\"&$A{row},{name}[{day}],\"<\"&EDATE($A{row},1))");
            m.Formula(sums, "D" + row, $"B{row}-C{row}");
        }
        m.Put(sums, "A21", m.T("Egész évben", "Whole year"));
        foreach (var c in "BCD")
        {
            m.Formula(sums, c + "21", $"SUM({c}9:{c}20)");
        }
        m.Style(sums, "B9:D21", new StyleChange { Format = m.Money });
        m.Style(sums, "A21:D21", new StyleChange { Bold = true, Top = new Edge(LineStyle.Thin, null) });
        m.MarkNegative(sums, new Area(8, 3, 20, 3), new Area(5, 1, 5, 1));
        m.Put(sums, "A24", m.T("Mire mennyi ment el az évben?", "How much went on what this year?"), new StyleChange { Bold = true, FontSize = 14 });
        m.Put(sums, "A25", m.T("Saját kategóriát az üres sorokba írhatsz; a naplóban is ezek közül választhatsz.", "Write categories of your own into the empty rows; these are the ones to choose from in the journal."), new StyleChange { Italic = true, Color = 0x595959 });
        string Year(string column) => $"IF([@{category}]=\"\",\"\",SUMIFS({name}[{column}],{name}[{category}],[@{category}],{name}[{day}],\">=\"&DATE($B$4,1,1),{name}[{day}],\"<\"&DATE($B$4+1,1,1)))";
        m.Table(sums, "A26", categories, list.Length + 8,
        [
            new(category, 24),
            new(comes, 18) { Format = m.Money, Align = HAlign.Right, Formula = Year(comes) },
            new(goes, 18) { Format = m.Money, Align = HAlign.Right, Formula = Year(goes) },
        ], [.. list.Select(c => new object[] { c })]);
        m.Editor.SetWidth(sums, 3, 3, 18);
        m.Editor.AddChart(sums, new ChartForm(ChartKind.Column), m.Editor.ChartSourceFor(sums, [new Area(7, 0, 19, 2)]), m.T("Bevétel és kiadás havonta", "Income and expenses by month"), new DrawingPlace(new CellPos(3, 5), default, new CellPos(21, 14), default, (0, 0), (9525 * 576, 9525 * 390)));
        m.Page(sums, true);
        TemplateMaker.Start(sums, "B5");
    }

    /// <summary>Bills with their days: what is late and what is due soon says so itself.</summary>
    private static void Bills(TemplateMaker m)
    {
        var sheet = m.Book.Sheets[0];
        string name = m.T("Számlák", "Bills"), whom = m.T("Kinek", "To whom"), why = m.T("Miért", "What for"), amount = m.T("Összeg", "Amount"), due = m.T("Határidő", "Due date"), paid = m.T("Fizetve", "Paid on"), state = m.T("Állapot", "State");
        string done = m.T("Fizetve", "Paid"), late = m.T("Lejárt", "Overdue"), soon = m.T("Hamarosan lejár", "Due soon"), open = m.T("Fizetendő", "To pay"), none = m.T("Nincs határidő", "No due date");
        m.Title(sheet, m.T("Számlák és határidők", "Bills and due dates"), m.T("Ha kifizettél egy számlát, írd a napját a Fizetve oszlopba. Az állapotot a program írja.", "When you have paid a bill, put the day into the Paid on column. The state is filled in for you."));
        const string month = "DATE(YEAR(TODAY()),MONTH(TODAY()),1)";
        m.Result(sheet, 3, m.T("Fizetendő összesen", "Still to pay"), $"SUMIFS({name}[{amount}],{name}[{state}],\"<>{done}\")", m.Money);
        m.Result(sheet, 4, m.T("Ebből már lejárt", "Of this overdue"), $"SUMIFS({name}[{amount}],{name}[{state}],\"{late}\")", m.Money);
        m.Result(sheet, 5, m.T("7 napon belül lejár", "Due within 7 days"), $"SUMIFS({name}[{amount}],{name}[{state}],\"{soon}\")", m.Money);
        m.Result(sheet, 6, m.T("Ebben a hónapban fizetve", "Paid this month"), $"SUMIFS({name}[{amount}],{name}[{paid}],\">=\"&{month},{name}[{paid}],\"<\"&EDATE({month},1))", m.Money);
        var table = m.Table(sheet, "A8", name, Free,
        [
            new(whom, 28),
            new(why, 26),
            new(amount, 18) { Format = m.Money, Align = HAlign.Right },
            new(due, 16) { Format = BuiltInFormats.ShortDate, Align = HAlign.Center, Check = m.AnyDay },
            new(paid, 16) { Format = BuiltInFormats.ShortDate, Align = HAlign.Center, Check = m.AnyDay },
            new(state, 20) { Formula = $"IF([@{amount}]=\"\",\"\",IF([@{paid}]<>\"\",\"{done}\",IF([@{due}]=\"\",\"{none}\",IF([@{due}]<TODAY(),\"{late}\",IF([@{due}]<=TODAY()+7,\"{soon}\",\"{open}\")))))" },
        ]);
        var states = table.DataArea with { Col1 = 5, Col2 = 5 };
        m.Mark(sheet, states, late, 0xFFC7CE, 0x9C0006);
        m.Mark(sheet, states, soon, 0xFFEB9C, 0x7F6000);
        m.Mark(sheet, states, done, 0xC6EFCE, 0x006100);
        m.Page(sheet, true, 8);
        TemplateMaker.Start(sheet, "A9");
    }

    /// <summary>What there is, where it is, what it is worth and what has run low.</summary>
    private static void Inventory(TemplateMaker m)
    {
        var sheet = m.Book.Sheets[0];
        string name = m.T("Leltár", "Inventory"), item = m.T("Megnevezés", "Item"), kind = m.T("Kategória", "Category"), place = m.T("Hol van", "Where"), count = m.T("Mennyiség", "Quantity"), unit = m.T("Egység", "Unit"), price = m.T("Egységár", "Unit price"), worth = m.T("Érték", "Value"), least = m.T("Legalább legyen", "At least"), todo = m.T("Teendő", "To do");
        string low = m.T("Pótolni kell", "Restock"), fine = m.T("Rendben", "Fine");
        m.Title(sheet, m.T("Leltár", "Inventory"), m.T("Az értéket és a teendőt a program számolja. Ha a „Legalább legyen” oszlopba is írsz, szól, amikor valami fogyóban van.", "The value and what to do are worked out for you. With a number in the At least column it tells you when something has run low."));
        m.Result(sheet, 3, m.T("Tételek száma", "Number of items"), $"COUNTA({name}[{item}])", "#,##0");
        m.Result(sheet, 4, m.T("Összes érték", "Total value"), $"SUM({name}[{worth}])", m.Money);
        m.Result(sheet, 5, m.T("Pótolni kell", "To restock"), $"COUNTIF({name}[{todo}],\"{low}\")", "#,##0");
        var table = m.Table(sheet, "A7", name, Free,
        [
            new(item, 30),
            new(kind, 20),
            new(place, 20),
            new(count, 14) { Align = HAlign.Right },
            new(unit, 12) { Check = m.IsHungarian ? m.Choice("db", "csomag", "doboz", "üveg", "kg", "g", "l", "m", "m²") : m.Choice("pcs", "pack", "box", "bottle", "kg", "g", "l", "m", "m²") },
            new(price, 16) { Format = m.Money, Align = HAlign.Right },
            new(worth, 18) { Format = m.Money, Align = HAlign.Right, Formula = $"IF(OR([@{count}]=\"\",[@{price}]=\"\"),\"\",[@{count}]*[@{price}])" },
            new(least, 14) { Align = HAlign.Right },
            new(todo, 18) { Formula = $"IF([@{least}]=\"\",\"\",IF([@{count}]<[@{least}],\"{low}\",\"{fine}\"))" },
        ]);
        m.Mark(sheet, table.DataArea with { Col1 = 8, Col2 = 8 }, low, 0xFFEB9C, 0x7F6000);
        m.Page(sheet, true, 7);
        TemplateMaker.Start(sheet, "A8");
    }

    /// <summary>Names, telephone numbers, addresses, and whose birthday comes next.</summary>
    private static void Addresses(TemplateMaker m)
    {
        var sheet = m.Book.Sheets[0];
        string name = m.T("Címlista", "Addresses"), who = m.T("Név", "Name"), born = m.T("Születésnap", "Birthday"), next = m.T("Következő születésnap", "Next birthday"), age = m.T("Hányadik", "Turns");
        m.Title(sheet, m.T("Címlista", "Address list"), m.T("A születésnaphoz az évet is írd be (például 1950.03.12.); a következőt és azt, hogy hányadik lesz, a program számolja.", "Enter birthdays with the year (for example 3/12/1950); the next one and the age are worked out for you."));
        m.Result(sheet, 3, m.T("Nevek száma", "Number of names"), $"COUNTA({name}[{who}])", "#,##0");
        m.Result(sheet, 4, m.T("Legközelebb ünnepel", "Next to celebrate"), $"IF(COUNT({name}[{next}])=0,\"\",INDEX({name}[{who}],MATCH(MIN({name}[{next}]),{name}[{next}],0)))", "General");
        m.Result(sheet, 5, m.T("Ekkor", "On"), $"IF(COUNT({name}[{next}])=0,\"\",MIN({name}[{next}]))", BuiltInFormats.ShortDate);
        // The birthday of this year, or when that is over, of the next one. 29 February is kept on the 28th.
        string years = $"YEAR(TODAY())-YEAR([@{born}])", coming = $"EDATE([@{born}],12*({years}+(EDATE([@{born}],12*({years}))<TODAY())))";
        var table = m.Table(sheet, "A7", name, Free,
        [
            new(who, 28),
            new(m.T("Telefon", "Phone"), 24) { Format = "@" },
            new(m.T("E-mail", "E-mail"), 30),
            new(m.T("Irányítószám", "Postcode"), 17) { Format = "@" },
            new(m.T("Település", "Town"), 20),
            new(m.T("Utca, házszám", "Street"), 30),
            new(born, 16) { Format = BuiltInFormats.ShortDate, Align = HAlign.Center, Check = m.AnyDay },
            new(next, 18) { Format = BuiltInFormats.ShortDate, Align = HAlign.Center, Formula = $"IF([@{born}]=\"\",\"\",{coming})" },
            new(age, 12) { Format = m.T("0\\.", "0"), Align = HAlign.Center, Formula = $"IF([@{born}]=\"\",\"\",YEAR([@{next}])-YEAR([@{born}]))" },
            new(m.T("Megjegyzés", "Note"), 30),
        ]);
        var row = table.DataArea.Row1 + 1;
        m.MarkWhen(sheet, table.DataArea with { Col1 = 7, Col2 = 7 }, $"AND($H{row}<>\"\",$H{row}<=TODAY()+14)", 0xFFEB9C, 0x7F6000);
        m.Page(sheet, true, 7);
        TemplateMaker.Start(sheet, "A8");
    }
}
