// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Text;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;
using Matrix.Shell.Localization;

namespace Matrix.App;

/// <summary>Files of banks and other programs: what is in them is not always what they are called.</summary>
internal sealed partial class UiTest
{
    private async Task ForeignFiles()
    {
        await Part("a web page called xls", PageAsWorkbook);
        await Part("a web page called xlsx", PageUnderAGoodName);
        await Part("a text called xls", TextAsWorkbook);
        await Part("a page without a table", PageWithoutATable);
        await Part("a workbook of LibreOffice", LibreWorkbook);
        await Part("a workbook in XML", XmlWorkbook);
        await Part("a web archive", WebArchive);
        await Part("looks of foreign files", ForeignLooks);
    }

    /// <summary>A statement as a bank hands it out; made up here.</summary>
    private const string BankPage = """
        <!DOCTYPE html><html><head><meta charset="utf-8"><title>Számlatörténet</title><link rel="stylesheet" href="http://127.0.0.1:9/x.css"><style>th { background-color: #003366; color: #ffffff }</style></head><body><img src="http://127.0.0.1:9/logo.png"><h1>Számlatörténet</h1>
        <table border="1"><tr><th>Dátum</th><th>Megjegyzés</th><th>Összeg</th><th>Számlaszám</th><th>Kód</th></tr>
        <tr><td>03/12/2026</td><td>Bolt a sarkon</td><td>-12,345.60</td><td>11773016-01234567-00000000</td><td>0012345</td></tr><tr><td>05/12/2026</td><td>Fizetés</td><td>450,000.00</td><td>10300002-10203040-50607080</td><td>0000077</td></tr>
        <tr><td>07/12/2026</td><td>Ajándék &amp; csomag</td><td>-8,999.00</td><td>11600006-00000000-12345678</td><td>0100000</td></tr></table></body></html>
        """;

    private string Made(string name, byte[] content)
    {
        var path = Path.Combine(OutDir, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private async Task Opened(string path)
    {
        await NewBook();
        await Shell.OpenAsync(path);
        await Until(() => Book.OpenedFrom == path && !Shell.IsBusy, Path.GetFileName(path) + " is open");
        await Settle(300);
    }

    private static bool Holds(string? text, string key) => text?.Contains(Loc.Get(key), StringComparison.Ordinal) == true;

    private async Task PageAsWorkbook()
    {
        var bytes = Encoding.UTF8.GetBytes(BankPage);
        var path = Made("szamla.xls", bytes);
        await Opened(path);
        await Shot("page");
        Check(Holds(Book.Notice, "Notice_WebNamed") && Holds(Book.Notice, "Import_Look") && Book.HasImportSettings, "it is said what it is, and that it can be read in another way: " + Book.Notice);
        Check(!Book.Book.History.IsDirty, "nothing has been changed by opening it");
        Same("Számlatörténet|Dátum|Bolt a sarkon|0012345", string.Join('|', Shown("A1"), Shown("A2"), Shown("B3"), Shown("E3")), "its table is there, with its accents and its zeros in front");
        Check(Sheet.ValueAt(2, 2).Number == -12345.6 && Sheet.ValueAt(3, 2).Number == 450_000, "the amounts are numbers, though written in the English way");
        Same(46359.0, Sheet.ValueAt(2, 0).Number, "the third of December, as the likelier one");

        // Is it December, or March? The panel for text files says it here, too.
        Book.ImportSettingsCommand.Execute(null);
        await Settle(200);
        var panel = (ImportPanel)Book.Panel!;
        Same(Loc.Get("Import_PageTitle"), panel.Title, "the panel is about a page");
        Check(!panel.HasSeparator && panel.HasEncodings, "nothing is asked that a page says itself");
        Same("Dátum|Megjegyzés|Összeg|Számlaszám|Kód", string.Join('|', panel.Columns.Select(c => c.Name)), "every column can be set");
        Usable("settings of a page");
        await Shot("page-settings");
        panel.Columns[0].Kind = panel.Kinds.First(k => k.Value is { Kind: ImportKind.Date, Order: DateOrder.MonthFirst });
        Same(46093.0, Sheet.ValueAt(2, 0).Number, "read as the twelfth of March");
        panel.SkipsPreface = true;
        Same("Dátum", Shown("A1"), "without the line above");
        Check(Book.Book.Styles[Sheet.StyleAt(0, 0)] is { Fill.Value: 0x003366, Bold: true }, "the look goes along");
        panel.DoneCommand.Execute(null);
        await Told();
        Shell.UndoCommand.Execute(null);
        await Told();
        Same("Számlatörténet", Shown("A1"), "all of it is one step to undo");
        Fill("F3", ["=C3*2"]);
        await Settle(100);
        Check(!Book.HasImportSettings && Book.Notice is null, "after something else the settings are over");
        Same(-24691.2, Sheet.ValueAt(2, 5).Number, "one can work with it");

        // It is never written over: the name for a new workbook is offered.
        var target = Path.Combine(OutDir, "szamla.xlsx");
        _picker.Answers.Enqueue(target);
        Shell.SaveCommand.Execute(null);
        await Until(() => File.Exists(target) && IsFree && !Book.Book.History.IsDirty, "saved as a new file, without a question");
        Check(!Shell.HasDialog && Shell.FilePath == target, "and that is the open one now");
        Check(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "what the bank has sent is as it was");
        Same(-24691.2, XlsxReader.Read(File.ReadAllBytes(target), Loc.Instance.Texts.Culture).Sheets[0].ValueAt(2, 5).Number, "the new one has everything");
    }

    private async Task PageUnderAGoodName()
    {
        // Under this name it could be written over with a workbook, and nobody would know that it was something else.
        var bytes = Encoding.UTF8.GetBytes(BankPage);
        var path = Made("kivonat.xlsx", bytes);
        await Opened(path);
        Fill("A9", ["x"]);
        var copy = Path.Combine(OutDir, "kivonat (másolat).xlsx");
        _picker.Answers.Enqueue(null);
        Shell.SaveCommand.Execute(null);
        await Until(() => Shell.Dialog?.Title == Loc.Get("Concern_KindTitle"), "before it is written over it is said what it is");
        Same(Loc.F("Concern_KindText", "kivonat.xlsx", Loc.Get("Kind_Web")), Shell.Dialog!.Text, "in these words");
        await Settle(500);
        Usable("question before another kind of file is written over");
        await Shot("page-question");
        await Answer(-1);
        await Until(() => IsFree, "given up");
        Check(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)) && Book.Book.History.IsDirty, "then nothing is saved");
        _picker.Answers.Clear();
        _picker.Answers.Enqueue(copy);
        Shell.SaveCommand.Execute(null);
        await Answer(0);
        await Until(() => File.Exists(copy) && IsFree && !Book.Book.History.IsDirty, "the safer way makes a copy");
        Check(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)) && Shell.FilePath == copy, "and leaves the file alone");
        Fill("A9", ["y"]);
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "saved again");
        Check(!Shell.HasDialog, "the copy is a workbook: no question any more");

        await Opened(path);
        Fill("A9", ["z"]);
        Shell.SaveCommand.Execute(null);
        await Answer(1);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "written over, when the user says so");
        Same(BookSource.Excel, XlsxReader.Read(File.ReadAllBytes(path), Loc.Instance.Texts.Culture).Source, "then it is a workbook");
        Fill("A9", ["zz"]);
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "and saved again");
        Check(!Shell.HasDialog, "without a question");
    }

    private async Task TextAsWorkbook()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var bytes = Encoding.GetEncoding(1250).GetBytes("Dátum\tNév\tÖsszeg\r\n2026.12.24\tŐri\t1 234,50\r\n2026.12.25\tŰrge\t-20,00\r\n");
        var path = Made("lista.xls", bytes);
        await Opened(path);
        Check(Holds(Book.Notice, "Notice_TextNamed") && Holds(Book.Notice, "Import_Look") && Book.HasImportSettings, "it is said that it is a text: " + Book.Notice);
        Same("Őri|Űrge", $"{Shown("B2")}|{Shown("B3")}", "with its accents");
        Same(1234.5, Sheet.ValueAt(1, 2).Number, "and its amounts");
        await Shot("text-as-workbook");
        Book.ImportSettingsCommand.Execute(null);
        await Settle(100);
        Check(((ImportPanel)Book.Panel!).HasSeparator, "what divides it can be chosen");
        Book.ClosePanel();
        var target = Path.Combine(OutDir, "lista.xlsx");
        _picker.Answers.Enqueue(target);
        Shell.SaveCommand.Execute(null);
        await Until(() => File.Exists(target) && IsFree, "saved as a new file");
        Check(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "the text is as it was");

        // A text under its own name is opened and saved as before.
        path = Made("lista.csv", Encoding.UTF8.GetBytes("1;2\r\n5;6\r\n"));
        await Opened(path);
        Same(Loc.Get("Import_Opened"), Book.Notice, "a text file is only a text file");
        Fill("A2", ["3"]);
        Shell.SaveCommand.Execute(null);
        await Until(() => IsFree && !Book.Book.History.IsDirty, "and saved as one");
        Check(!Shell.HasDialog && File.ReadAllText(path).Contains("3;6", StringComparison.Ordinal), "without a question");
    }

    private async Task PageWithoutATable()
    {
        var path = Made("lejart.xls", "<html><body><p>A munkamenet lejárt. Jelentkezzen be újra.</p></body></html>"u8.ToArray());
        await NewBook();
        var opening = Shell.OpenAsync(path);
        await Until(() => Shell.Dialog?.Title == Loc.Get("Open_Failed"), "a message of the bank is no table");
        Same(Loc.F("Open_NoTable", "lejart.xls"), Shell.Dialog?.Text, "and it is said what may have happened");
        await Settle(400);
        Usable("message about a page without a table");
        await Shot("no-table");
        await Answer(-1);
        await opening;
        Check(!Shell.HasDialog && Shell.FilePath is null, "nothing else happens");
    }

    private async Task LibreWorkbook()
    {
        var path = OldFile("foreign.ods");
        var bytes = File.ReadAllBytes(path);
        await Opened(path);
        await Shot("ods");
        Check(Holds(Book.Notice, "Notice_OpenDocument") && Holds(Book.Notice, "Old_pictures"), "it is said what it is, and what does not come along: " + Book.Notice);
        Check(!Book.HasImportSettings, "there is nothing to choose about how it is read");
        Same("Munka1|Adat", string.Join('|', Book.Tabs.Select(t => t.Name)), "its sheets; the hidden one stays hidden");
        Same("2026. 12. 24.|-12 500 Ft|12,50%|26:30:15", string.Join('|', Shown("A2"), Money("C2"), Shown("F2"), Shown("G2")), "every value as it was");
        Same("=C2/2", Book.Editor.EditText(Sheet, 1, 3), "with its formulas");
        Same("Egy jegyzet\nkét sorban", Sheet.Notes.At(5, 5)?.Text.Replace("Valaki:\n", "", StringComparison.Ordinal), "and its note");
        Check(Book.PicturesOf(Sheet).Count(p => p.Image is not null) == 1, "the picture that is in the file is shown, the one from elsewhere is not");
        Check(Sheet.LookAt(1, 2).Fill is { Value: 0xFFCCCC }, "the colouring rule colours");
        Fill("C2", ["-13000"]);
        Same(-6500.0, Sheet.ValueAt(1, 3).Number, "its formulas work");
        var target = Path.Combine(OutDir, "foreign.xlsx");
        _picker.Answers.Enqueue(target);
        Shell.SaveCommand.Execute(null);
        await Until(() => Shell.Dialog?.Title == Loc.Get("Concern_OldTitle"), "before saving it is said what the new file will not have");
        Check(Holds(Shell.Dialog!.Text, "Old_pictures") && Shell.Dialog.Text.Contains(Loc.F("Old_formulas", Book.Book.LostFormulas), StringComparison.Ordinal), "by name: " + Shell.Dialog.Text);
        await Answer(0);
        await Until(() => File.Exists(target) && IsFree && !Book.Book.History.IsDirty, "saved as a new file");
        Check(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "the ods is as it was");
        await Opened(target);
        Check(Book.Notice?.Contains(Loc.Get("Notice_OpenDocument"), StringComparison.Ordinal) != true && Sheet.ValueAt(1, 3).Number == -6500, "opened again it is a file like any other: " + Book.Notice);
    }

    private async Task XmlWorkbook()
    {
        var path = OldFile("foreign-xml.xls");
        await Opened(path);
        Check(Holds(Book.Notice, "Notice_Xml"), "it is said what it is: " + Book.Notice);
        Same("Számlák|Üres", string.Join('|', Book.Tabs.Select(t => t.Name)), "its sheets");
        Same("Kovács & Társa|1270", $"{Shown("A2")}|{Sheet.ValueAt(1, 3).Number}", "its cells");
        Same("=C2*1,27", Book.Editor.EditText(Sheet, 1, 3), "its formulas, as one writes them here");
        await Shot("xml");
    }

    private async Task WebArchive()
    {
        var path = OldFile("foreign.mht");
        await Opened(path);
        Check(Holds(Book.Notice, "Notice_Web") && !Book.HasImportSettings, "it is said what it is: " + Book.Notice);
        Same("Table|Rules|Groups", string.Join('|', Book.Tabs.Select(t => t.Name)), "every sheet of it is there");
        Same("Day|Group", $"{Shown("A1")}|{Shown("B1")}", "with its cells");
        await Shot("archive");
        var target = Path.Combine(OutDir, "archive.xlsx");
        _picker.Answers.Enqueue(target);
        Shell.SaveCommand.Execute(null);
        await Until(() => File.Exists(target) && IsFree, "saved as a new file");
        Check(!Shell.HasDialog, "without a question");
    }

    private async Task ForeignLooks()
    {
        await NewBook();
        host.Settings.Update(s => s.TextScale = 2.5);
        (_window.Width, _window.Height) = (1366, 728);
        await Settle(300);
        await Opened(Made("nagy.xls", Encoding.UTF8.GetBytes(BankPage)));
        await Shot("page-large");
        Check(View.Grid.RectOf(1, 0) is not null, "with the largest letters on a small screen the sheet can still be seen");
        Book.ImportSettingsCommand.Execute(null);
        await Settle(200);
        Usable("the settings of a page with the largest letters");
        await Shot("page-large-settings");
        Book.ClosePanel();
        await Settle(100);
        Check(Book.HasImportSettings, "the panel is closed again, and can be opened");
        host.Settings.Update(s => s.TextScale = 1);
        (_window.Width, _window.Height) = (1380, 880);
        await Settle(200);
    }
}
