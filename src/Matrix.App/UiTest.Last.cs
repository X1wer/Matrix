// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>What was looked at again before 0.4.0: windows that cannot be drawn any more, and what the parts of that version do together.</summary>
internal sealed partial class UiTest
{
    private async Task LastWork()
    {
        // One of them alone: MATRIX_UI_ONLY=3.
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        if (only == "lost")
        {
            await LosePicture();
            return;
        }
        var all = new[] { PicturesLost, KeyboardStarts, EndlessRules, LargeLetters, AskingCosts };
        for (var i = 0; i < all.Length; i++)
        {
            if (only is null || only == (i + 1).ToString(CultureInfo.InvariantCulture))
            {
                await all[i]();
            }
        }
    }

    /// <summary>In a process of its own: three workbooks are open, one saved, one changed, one still being typed into, and Windows cannot draw any more. This never comes back.</summary>
    private async Task LosePicture()
    {
        await NewBook();
        Type("mentve");
        await SaveTo("mentett.xlsx");
        var saved = _window;
        _window = host.NewWindow();
        await NewBook();
        Type("régi");
        await SaveTo("átírt.xlsx");
        Go("A2");
        Type("új");
        _window = host.NewWindow();
        await NewBook();
        Type("sosem mentett");
        Go("B1");
        View.Grid.Editor.Begin("félbehagyott", enterMode: true);
        await Settle();
        host.StartsAnew = true;
        if (Environment.GetEnvironmentVariable("MATRIX_LOST") == "stuck")
        {
            // Now and then the thread of the windows itself never comes back from drawing. What the automatic copies hold is what there is.
            foreach (var w in host.Windows)
            {
                w.ViewModel.KeepForRecovery(force: true);
            }
            typeof(ShellHost).GetMethod("StartAnewSoon", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(host, null);
            Thread.Sleep(90_000);
        }
        // Something the thread that draws does not understand: it gives up as it does when the driver of the graphics card fails (UCEERR_RENDERTHREADFAILURE), and nothing says so.
        const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var context = typeof(System.Windows.Media.Visual).Assembly.GetType("System.Windows.Media.MediaContext")!;
        var channel = context.GetProperty("Channel", Any)!.GetValue(context.GetProperty("CurrentMediaContext", Any)!.GetValue(null))!;
        var nonsense = Marshal.AllocHGlobal(32);
        Marshal.Copy(Enumerable.Repeat((byte)0x7F, 32).ToArray(), 0, nonsense, 32);
        channel.GetType().GetMethods(Any).First(m => m.Name == "SendCommand" && m.GetParameters().Length == 2).Invoke(channel, [nonsense, 32]);
        if (Environment.GetEnvironmentVariable("MATRIX_LOST") == "resize")
        {
            await Settle();
            saved.Width -= 40;
        }
        await Task.Delay(15_000);
        Check(false, "the program has noticed that nothing can be drawn");
    }

    private async Task SaveTo(string name)
    {
        _picker.Answers.Enqueue(Path.Combine(host.Paths.DataDir, name));
        Shell.SaveAsCommand.Execute(null);
        await Until(() => IsFree && Shell.FilePath is not null, name + " is saved");
    }

    /// <summary>The thread that draws gives up: the program starts again by itself, and everything is there.</summary>
    private async Task PicturesLost()
    {
        await Task.WhenAll(PictureLost("resize"), PictureLost("wait"), PictureLost("stuck"));
    }

    /// <param name="how">What shows it: a window that gets another size, or nothing at all; or the windows do not answer any more.</param>
    private async Task PictureLost(string how)
    {
        var folder = Directory.CreateDirectory(Path.Combine(host.Paths.DataDir, "lost-" + how)).FullName;
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        foreach (var a in (string[])["--data-dir", folder, "--ui-test", "--part", "L"])
        {
            start.ArgumentList.Add(a);
        }
        start.Environment["MATRIX_LOST"] = how;
        start.Environment["MATRIX_UI_ONLY"] = "lost";
        start.Environment["MATRIX_NO_ACTIVATE"] = "1";
        var clock = Stopwatch.StartNew();
        using var first = Process.Start(start)!;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(80));
        try
        {
            await first.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            first.Kill();
        }
        var log = Path.Combine(folder, "logs", "errors.log");
        var told = Directory.EnumerateFiles(folder, "errors.log", SearchOption.AllDirectories).Select(File.ReadAllText).FirstOrDefault() ?? "";
        Note($"      {how}: {clock.ElapsedMilliseconds} ms; " + told.Split('\n')[0]);
        if (Regex.Match(told, @"started again: (\d+)") is not { Success: true } again)
        {
            Check(false, "the program has started again: " + log + "\n" + File.ReadAllText(Path.Combine(folder, "ui-test", "report.txt")));
            return;
        }
        using var next = Process.GetProcessById(int.Parse(again.Groups[1].Value, CultureInfo.InvariantCulture));
        try
        {
            var seen = "";
            var names = new List<string>();
            for (var i = 0; i < 100 && !seen.Contains("Újraindult a program", StringComparison.Ordinal); i++)
            {
                await Task.Delay(300);
                (names, seen) = await Task.Run(() => WindowsOf(next.Id));
            }
            Check(seen.Contains("Újraindult a program", StringComparison.Ordinal), "it says why it has started again");
            Same(3, names.Count, "as many windows as before: " + string.Join(" | ", names));
            foreach (var (name, cell, text) in (IEnumerable<(string, string, string)>)[("mentett", "A1", "mentve"), ("átírt", "A1", "régi"), ("átírt", "A2", "új"), ("Új táblázat", "A1", "sosem mentett"), ("Új táblázat", "B1", how == "stuck" ? "" : "félbehagyott")])
            {
                var value = await Task.Run(() => CellOf(next.Id, name, cell));
                for (var i = 0; i < 160 && value != text; i++)
                {
                    // On a busy computer the last file is still being opened when that is said.
                    await Task.Delay(250);
                    value = await Task.Run(() => CellOf(next.Id, name, cell));
                }
                Check(value == text, $"{name}, {cell}: [{value}], wanted [{text}]");
            }
            Same("átírt.xlsx • – Mátrix | mentett.xlsx – Mátrix | Új táblázat • – Mátrix", string.Join(" | ", names.Order(StringComparer.InvariantCulture)), "what was not saved is still marked so");
        }
        finally
        {
            next.Kill();
            await next.WaitForExitAsync();
        }
    }

    /// <summary>A page puts the keyboard where it wants it when it is loaded. On a busy computer that comes after the window has looked for the keyboard itself.</summary>
    private async Task KeyboardStarts()
    {
        await MakePeople();
        await Settle();
        for (var i = 0; i < 3; i++)
        {
            Shell.Back();
            await Settle();
            Book.FormCommand.Execute(null);
            _window.FindKeyboardAPlace();
            await Settle();
            Same("NextButton", (Focused as FrameworkElement)?.Name, "the keyboard starts where the form wants it, though the window was faster");
        }
        Shell.Back();
        await Settle();
        Shell.MenuCommand.Execute(null);
        await Settle();
        Check(Focused is System.Windows.Controls.Primitives.ButtonBase { IsVisible: true } first && _window.IsAncestorOf(first), "and on a page that wants nothing, on its first button: " + Focused);
        Shell.Back();
        await Settle();
    }

    /// <summary>A workbook made to do harm: rules whose formulas never end.</summary>
    private async Task EndlessRules()
    {
        const string Endless = "REDUCE(0,SEQUENCE(1000),LAMBDA(a,b,a+REDUCE(0,SEQUENCE(1000),LAMBDA(c,d,c+REDUCE(0,SEQUENCE(1000),LAMBDA(e,f,e+1))))))";
        await NewBook();
        Fill("A1", ["1"], ["2"], ["3"]);
        var name = Sheet.Xml.Name.Namespace;
        var clock = Stopwatch.StartNew();
        ChangeXml("conditionalFormatting", e => e.Add(new System.Xml.Linq.XAttribute("sqref", "A1:Z100"), new System.Xml.Linq.XElement(name + "cfRule", new System.Xml.Linq.XAttribute("type", "colorScale"), new System.Xml.Linq.XAttribute("priority", 1),
            new System.Xml.Linq.XElement(name + "colorScale", new System.Xml.Linq.XElement(name + "cfvo", new System.Xml.Linq.XAttribute("type", "formula"), new System.Xml.Linq.XAttribute("val", Endless)), new System.Xml.Linq.XElement(name + "cfvo", new System.Xml.Linq.XAttribute("type", "max")),
                new System.Xml.Linq.XElement(name + "color", new System.Xml.Linq.XAttribute("rgb", "FFFF0000")), new System.Xml.Linq.XElement(name + "color", new System.Xml.Linq.XAttribute("rgb", "FF00FF00"))))));
        ChangeXml("dataValidations", e => e.Add(new System.Xml.Linq.XElement(name + "dataValidation", new System.Xml.Linq.XAttribute("type", "list"), new System.Xml.Linq.XAttribute("sqref", "B1:B9"), new System.Xml.Linq.XElement(name + "formula1", Endless))));
        Go("A5");
        await Settle(300);
        await Until(() => Shell.Toast == Loc.Get("Rules_GivenUp"), "it is told that a rule is left out");
        Check(clock.Elapsed.TotalSeconds < 15, $"the window goes on after {clock.ElapsedMilliseconds} ms");
        await Shot("rule-given-up");
        Go("B2");
        await Settle(300);
        clock.Restart();
        Type("5");
        Type("6");
        await Settle(300);
        Same("5|6", Shown("B2") + "|" + Shown("B3"), "typed under a rule that would never end");
        Check(clock.Elapsed.TotalSeconds < 8, $"and soon: {clock.ElapsedMilliseconds} ms");
        Book.RulesCommand.Execute(null);
        await Settle();
        Check(Book.Panel is RulesPanel { Items: [{ IsSlow: true }] }, "the list of rules says which one");
        Usable("the list of rules with one that takes too long");
        await Shot("rules-slow");
        Book.ChecksCommand.Execute(null);
        await Settle();
        Check(Book.Panel is ChecksPanel { Items: [{ IsSlow: true }] }, "and the list of input rules: " + (Book.Panel as ChecksPanel)?.Items.FirstOrDefault());
        await Shot("checks-slow");
        Shell.PrintCommand.Execute(null);
        await Settle(400);
        Check(Shell.Page is global::Matrix.Sheets.UI.Printing.PrintPage { ViewModel.HasSlowRules: true }, "the page for printing warns of it");
        await Shot("print-slow");
        Shell.Back();
        await Settle();
        // Another chance.
        await Until(() => Shell.Toast is null, "the message goes away");
        clock.Restart();
        Book.RecalculateCommand.Execute(null);
        await Until(() => Shell.Toast == Loc.Get("Rules_GivenUp"), "F9 tries it again");
        Check(clock.Elapsed.TotalSeconds < 15, $"which ends again: {clock.ElapsedMilliseconds} ms");
    }

    /// <summary>How many whole rows are to be seen.</summary>
    private int RowsSeen
    {
        get
        {
            var grid = View.Grid;
            grid.UpdateLayout();
            return Enumerable.Range(Book.Place.Top, 60).Count(r => grid.RectOf(r, Book.Place.Left) is { } at && at.Top >= 0 && at.Bottom <= grid.ActualHeight + 0.5 && at.Height > 4);
        }
    }

    /// <summary>The largest letters in a small window: that is where whoever needs them has to see the most.</summary>
    private async Task LargeLetters()
    {
        await NewBook();
        Fill("A1", ["Tétel", "Ár"], ["Alma", "450"], ["Kenyér", "890"], ["Tej", "399"], ["Sajt", "2500"], ["Vaj", "1200"]);
        host.Settings.Update(s => s.TextScale = 2.5);
        (_window.Width, _window.Height) = (1205, 700);
        await Settle(300);
        async Task Look(string what, int least = 4)
        {
            await Settle(200);
            var rows = RowsSeen;
            Note($"      {what}: {rows} rows; view {View.ActualWidth:0}x{View.ActualHeight:0}, sheet {View.Grid.ActualHeight:0}, ribbon {View.RibbonHost.ActualHeight:0}, bars {View.Bars.ActualHeight:0}, bar {View.BarRow.ActualHeight:0}, bottom {View.BottomRow.ActualHeight:0}");
            Check(rows >= least, $"{what}: {rows} rows are seen, wanted {least}");
            await Shot("large-" + what.Replace(' ', '-'));
        }
        Go("A2");
        await Look("one sheet");
        Go("B2:B5");
        await Look("sums");
        foreach (var month in (string[])["Január", "Február", "Március", "Április", "Május", "Június", "Július"])
        {
            Book.AddSheetCommand.Execute(null);
            Book.Do(() => Book.Editor.RenameSheet(Sheet, month));
        }
        await Settle();
        Book.Show(Book.Book.Sheets[0]);
        Go("A2");
        await Look("eight sheets");
        Go("B2:B5");
        await Look("eight sheets and sums");
        View.Grid.Editor.Begin("12", enterMode: true);
        await Look("typing", 3);
        View.Grid.Editor.Cancel();
        Go("A2");
        await Settle();
        // What is folded away comes when it is asked for, and goes again.
        View.FocusSheet();
        await Settle();
        View.NextPart(back: true);
        await Settle();
        for (var i = 0; i < 6 && !View.PlaceBox.IsFocused; i++)
        {
            View.NextPart(back: true);
            await Settle();
        }
        Check(View.PlaceBox is { IsFocused: true, IsVisible: true }, "F6 leads to the field with the place, which is folded away: " + Focused);
        await Look("asked where", 3);
        View.FocusSheet();
        await Settle();
        Check(!View.BarRow.IsVisible && View.RibbonHost.IsVisible, "and it folds away again");
        // A mistake in a formula is told all the same.
        View.Grid.Editor.Begin("=HA(B2>", enterMode: true);
        View.Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
        await Settle();
        Check(Book.Problem is { Length: > 0 } && View.BarRow.IsVisible, "a wrong formula is explained");
        await Shot("large-problem");
        View.Grid.Editor.Cancel();
        await Settle();
        // Together with what has to be known about the file, or about the view.
        Book.LookAtCommand.Execute(ViewKind.Breaks);
        await Look("page breaks", 3);
        Book.LookAtCommand.Execute(ViewKind.Normal);
        Book.ShowFormulasCommand.Execute(null);
        await Look("formulas", 3);
        Book.ShowFormulasCommand.Execute(null);
        // The laptop most people have.
        (_window.Width, _window.Height) = (1366, 728);
        await Look("laptop");
        // The words of the other language are not longer.
        host.Settings.Update(s => s.Language = "en");
        Loc.Instance.SetLanguage("en");
        (_window.Width, _window.Height) = (1205, 700);
        await Look("English");
        host.Settings.Update(s => s.Language = "hu");
        Loc.Instance.SetLanguage("hu");
        host.Settings.Update(s => s.TextScale = 1);
        (_window.Width, _window.Height) = (1380, 880);
        await Settle();
    }

    private static List<AutomationElement> TopsOf(int process) =>
        [.. AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, process)).Cast<AutomationElement>().DistinctBy(t => t.Current.NativeWindowHandle)];

    private static (List<string> Names, string Text) WindowsOf(int process)
    {
        var tops = TopsOf(process);
        var texts = tops.SelectMany(t => t.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>().Select(x => x.Current.Name));
        return ([.. tops.Select(t => t.Current.Name)], string.Join("\n", texts));
    }

    private static string? CellOf(int process, string window, string cell) =>
        TopsOf(process).Find(t => t.Current.Name.Contains(window, StringComparison.OrdinalIgnoreCase))?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, cell)) is { } found
            ? ((ValuePattern)found.GetCurrentPattern(ValuePattern.Pattern)).Current.Value : null;

    /// <summary>5: whether anything is drawn still is asked every five seconds: nobody may feel that while typing.</summary>
    private async Task AskingCosts()
    {
        await NewBook();
        Fill("A1", [.. Enumerable.Range(1, 40).Select(r => Enumerable.Range(1, 12).Select(c => (r * c).ToString(CultureInfo.InvariantCulture)).ToArray())]);
        var ask = typeof(ShellHost).Assembly.GetType("Matrix.Shell.LostPicture")!.GetMethod("IsDrawn")!.CreateDelegate<Func<bool?>>();
        var each = new List<double>();
        for (var i = 0; i < 60; i++)
        {
            // Right after a picture was ordered: then it takes longest.
            View.Grid.InvalidateVisual();
            await Settle(5);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var isDrawn = ask();
            each.Add(clock.Elapsed.TotalMilliseconds);
            if (isDrawn != true)
            {
                Check(false, "it is said to be lost: " + isDrawn);
                return;
            }
        }
        each.Sort();
        Note($"      asked 60 times: {each[30]:0.00} ms in the middle, {each[^1]:0.00} ms at most");
        Check(each[30] < 50, "it takes no time worth mentioning");
    }
}
