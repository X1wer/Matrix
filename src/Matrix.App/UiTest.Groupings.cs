// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Common.Settings;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>GROUPBY, PIVOTBY and what came with them: written with the help of the program, slow ones that do not hold up the window, and results only Excel can give.</summary>
internal sealed partial class UiTest
{
    private async Task Groupings()
    {
        await GroupsTyped();
        await GroupsThatTakeLong();
        await GroupsOfExcel();
        await GroupsLooks();
    }

    private void Shops() => Fill("A1", ["Bolt", "Fajta", "Év", "Összeg"], ["Észak", "Alma", "2023", "10"], ["Dél", "Körte", "2023", "20"], ["Észak", "Alma", "2024", "30"], ["Dél", "Alma", "2024", "40"], ["Észak", "Körte", "2023", "50"], ["Kelet", "Alma", "2024", "60"]);

    private async Task GroupsTyped()
    {
        await NewBook();
        Shops();
        var typed = View.Grid.Editor;
        Go("F1");
        typed.Begin("=GROUPBY(A2:A7;D2:D7;SZU", enterMode: true);
        await Settle();
        Check(typed.IsListOpen && typed.Suggestions.Count > 0 && typed.Suggestions[0].Name == "SZUM", "the functions that can be given to it are offered");
        await Shot("grouping-offered");
        typed.OnKey(Key.Tab, ModifierKeys.None);
        await Settle();
        Same("=GROUPBY(A2:A7;D2:D7;SZUM", typed.Text, "the chosen one is put there by its name alone");
        Check(typed.Hint.StartsWith("GROUPBY(sorok; értékek; függvény", StringComparison.Ordinal) && typed.Hint.Contains("Microsoft 365", StringComparison.Ordinal), "the hint tells what it needs, and which Excel knows it: " + typed.Hint);
        await Shot("grouping-hint");
        typed.OnKey(Key.Enter, ModifierKeys.None);
        await Settle();
        Same("Dél 60 | Észak 90 | Kelet 60 | Összeg 210", string.Join(" | ", Enumerable.Range(1, 4).Select(r => Shown("F" + r) + " " + Shown("G" + r))), "groups with their sums");
        Go("I1");
        typed.Begin("=SZUM(D2:D7;ÁTL", enterMode: true);
        await Settle();
        typed.OnKey(Key.Tab, ModifierKeys.None);
        Same("=SZUM(D2:D7;ÁTLAG(", typed.Text, "anywhere else a chosen function has its bracket");
        typed.Cancel();
        Go("I1");
        Type("=PIVOTBY(A2:A7;C2:C7;D2:D7;SZUM)");
        await Settle();
        Same("2023 | 2024 | Összeg", $"{Shown("J1")} | {Shown("K1")} | {Shown("L1")}", "a pivot table from a formula");
        Same("Észak 60 30 90", $"{Shown("I3")} {Shown("J3")} {Shown("K3")} {Shown("L3")}", "with its numbers");
        await Shot("grouping-pivotby");
        Go("I8");
        Type("=XMLSZŰRÉS(\"<a><b>1</b><b>két</b></a>\";\"//b\")");
        await Settle();
        Same("1 két", Shown("I8") + " " + Shown("I9"), "parts of a text in XML");
        Go("D2");
        Type("1010");
        await Settle();
        Same("1090", Shown("G2"), "they follow the list");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("90", Shown("G2"), "and one step takes it back");
        Book.FunctionsCommand.Execute(null);
        await Settle();
        var functions = (FunctionsPanel)Book.Panel!;
        functions.Search = "csoport";
        await Settle();
        Check(functions.Items.Any(i => i.Name == "GROUPBY"), "the list of functions finds it by what it does");
        functions.Chosen = functions.Items.First(i => i.Name == "GROUPBY");
        await Shot("grouping-functions", WholePanel);
        Usable("the list of functions");
        Book.ClosePanel();
    }

    /// <summary>Several seconds for the first groups, however quick the computer is: a function somebody has written counts to a large number for each of them.</summary>
    private static string Slow(int count) => $"=GROUPBY(A2:A7;D2:D7;LAMBDA(x;REDUCE(0;SORSZÁMLISTA({count});LAMBDA(a;b;a+b))*0+SZUM(x)))";

    private async Task GroupsThatTakeLong()
    {
        await NewBook();
        Shops();
        // How much this computer does in a second: the quickest of three, for the first one is slow, and so is any other while the computer is busy with something else.
        var clock = new Stopwatch();
        var least = double.MaxValue;
        for (var i = 0; i < 3; i++)
        {
            clock.Restart();
            Fill("P1", [Slow(20_000 + i)]);
            least = Math.Min(least, clock.Elapsed.TotalSeconds);
            Fill("P1", [""]);
        }
        var count = (int)Math.Clamp(20_000 / Math.Max(least, 0.001) * 4, 50_000, 1_000_000);
        Go("F1");
        var ticks = 0;
        var pressed = -1L;
        clock.Restart();
        var said = await Meanwhile(() => Type(Slow(count)), async () =>
        {
            for (var i = 0; i < 10; i++)
            {
                await Task.Delay(20);
                ticks++;
            }
            Check(BusyWords.StartsWith(Loc.Get("Busy_Formula"), StringComparison.Ordinal) || BusyWords.StartsWith("Folyamatban", StringComparison.Ordinal), "the window says that a formula is being worked out: " + BusyWords);
            SavePng(Seen((FrameworkElement?)null), Path.Combine(OutDir, $"{++_shot:D2}-grouping-busy.png"));
            await Until(() => BusyWords.StartsWith(Loc.Get("Busy_Formula"), StringComparison.Ordinal), "it goes on with the formula alone");
            Check(CancelButton is { IsVisible: true, IsEnabled: true, ActualHeight: >= 44 }, "and can be told to stop");
            pressed = clock.ElapsedMilliseconds;
            PressButton(CancelButton);
        }, holds: false);
        Note($"      20,000 took {least * 1000:0} ms, so {count:#,0} were counted; called off after {pressed} ms, over after {clock.ElapsedMilliseconds} ms");
        await Settle();
        Check(said && ticks == 10, "the window goes on while a slow formula is worked out");
        Same(Loc.Get("Busy_FormulaOff"), Shell.Toast, "called off, it is told what that means");
        Check(Shown("F1") == "#HIÁNYZIK" && Sheet.Suspects.At(0, 5)?.Kind == SuspectKind.Slow && Book.Editor.EditText(Sheet, 0, 5) == Slow(count), "the formula has stayed, and has no result: " + Shown("F1"));
        await Shot("grouping-off");
        // A shorter one, for which F9 is patient enough.
        Go("F1");
        Type(Slow(count / 3));
        await Settle();
        Same("90", Shown("G2"), "one that is just written is waited for");
        Check(Sheet.Suspects.At(0, 5) is null && !Book.Editor.HasTablesBehind, "and has no mark");

        // A number of its list is changed: the numbers from before stay when it takes too long.
        Book.Book.Calculator.MostForTables = TimeSpan.FromMilliseconds(1);
        Go("D2");
        Type("1010");
        await Settle();
        Same("90", Shown("G2"), "what takes long keeps what it has");
        Same(Loc.Get("Busy_FormulaOld"), Shell.Toast, "and that is told");
        Go("D3");
        clock.Restart();
        Type("20");
        Check(clock.ElapsedMilliseconds < 1500, $"the next number does not wait for it ({clock.ElapsedMilliseconds} ms to type)");
        await Settle();
        Go("G2");
        await Settle();
        await Shot("grouping-old");
        Book.SuspectsCommand.Execute(null);
        await Settle();
        Check(((SuspectPanel)Book.Panel!) is { CanQuieten: false, MendText: { Length: > 0 } }, "the mark says why");
        await Shot("grouping-old-why", WholePanel);
        Usable("a formula with an old result");
        PressSide(Loc.Get("Suspect_Behind_Mend"));
        await Settle();
        Same("1090", Shown("G2"), "its button works it out");
        Check(Sheet.Suspects.At(1, 6) is null, "and the mark is gone");
        Book.ClosePanel();
        Go("D2");
        Type("10");
        await Settle();
        Book.RecalculateCommand.Execute(null);
        await Settle();
        Same("90", Shown("G2"), "so does F9");
        Check(!Book.Editor.HasTablesBehind, "nothing is left to be done");
        Book.Book.Calculator.MostForTables = TimeSpan.FromSeconds(2);
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("1010", Shown("D2"), "each number typed is one step");
    }

    /// <summary>A file whose results this program would not give: they stay, and are told to be old as soon as the list changes.</summary>
    private async Task GroupsOfExcel()
    {
        await NewBook();
        Shops();
        Go("F1");
        Type("=GROUPBY(A2:A7;D2:D7;SZUM)");
        await Settle();
        var path = Path.Combine(OutDir, "excelé.xlsx");
        File.WriteAllBytes(path, Changed(XlsxWriter.Write(Book.Book), "F4", "Mindenki"));
        await NewBook();
        await Shell.OpenAsync(path);
        await Settle(200);
        Same("Mindenki", Shown("F4"), "the results of Excel are there");
        Go("D2");
        Type("1010");
        await Settle();
        Check(Shown("G2") == "90" && Sheet.Suspects.At(0, 5)?.Kind == SuspectKind.Kept, "they stay when the list changes, with a mark");
        Go("F1");
        await Settle();
        await Shot("grouping-kept");
        Book.SuspectsCommand.Execute(null);
        await Settle();
        await Shot("grouping-kept-why", WholePanel);
        Usable("a result only Excel gives");
        PressSide(Loc.Get("Suspect_Kept_Mend"));
        await Settle();
        Same("Összeg 1210", Shown("F4") + " " + Shown("G4"), "worked out here when asked for");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("Mindenki 210", Shown("F4") + " " + Shown("G4"), "one step takes that back");
        Book.ClosePanel();
    }

    /// <summary>In the file another text stands in a cell.</summary>
    private static byte[] Changed(byte[] file, string cell, string to)
    {
        using var memory = new MemoryStream();
        memory.Write(file);
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("xl/worksheets/sheet1.xml")!;
            string text;
            using (var reader = new StreamReader(entry.Open()))
            {
                text = reader.ReadToEnd();
            }
            entry.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open(), new UTF8Encoding(false));
            writer.Write(System.Text.RegularExpressions.Regex.Replace(text, $"<c r=\"{cell}\"[^>]*>.*?</c>", $"<c r=\"{cell}\" t=\"str\"><v>{to}</v></c>"));
        }
        return memory.ToArray();
    }

    private async Task GroupsLooks()
    {
        (_window.Width, _window.Height) = (1366, 728);
        foreach (var (theme, percent, name) in new[] { (ThemeChoice.Light, 100, "light"), (ThemeChoice.Dark, 100, "dark"), (ThemeChoice.Neon, 100, "neon"), (ThemeChoice.Light, 250, "250") })
        {
            host.Settings.Update(s => (s.Theme, s.TextScale) = (theme, percent / 100.0));
            Matrix.Shell.Appearance.ApplyTheme(theme);
            Go("F1");
            Book.SuspectsCommand.Execute(null);
            await Settle(300);
            await Shot($"grouping-kept-{name}");
            Check(All<TextBlock>(View.SidePanel).Where(t => t.IsVisible && t.Text.Length > 20).All(t => t.TextWrapping != TextWrapping.NoWrap || t.ActualWidth <= View.SidePanel.ActualWidth), $"{name}: the reason can be read");
            Book.ClosePanel();
            View.Grid.Editor.Begin("=PIVOTBY(", enterMode: true);
            await Settle(200);
            await Shot($"grouping-long-hint-{name}");
            Check(View.Grid.Editor.Hint.Length > 100, $"{name}: a long hint");
            View.Grid.Editor.Cancel();
        }
        host.Settings.Update(s => (s.Theme, s.TextScale, s.Language) = (ThemeChoice.Light, 1, "en"));
        Loc.Instance.SetLanguage("en");
        Matrix.Shell.Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(300);
        View.Grid.Editor.Begin("=GROUPBY(A2:A7,D2:D7,SU", enterMode: true);
        await Settle();
        View.Grid.Editor.OnKey(Key.Tab, ModifierKeys.None);
        await Settle();
        Check(View.Grid.Editor.Hint.StartsWith("GROUPBY(rows, values, function", StringComparison.Ordinal), "in English: " + View.Grid.Editor.Hint);
        await Shot("grouping-english");
        View.Grid.Editor.Cancel();
        host.Settings.Update(s => s.Language = "hu");
        Loc.Instance.SetLanguage("hu");
        (_window.Width, _window.Height) = (1380, 880);
        await Settle(200);
    }
}
