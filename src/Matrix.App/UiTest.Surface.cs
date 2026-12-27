// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>Every tab, panel and page in a small and in a large window, with usual and with the largest letters.</summary>
internal sealed partial class UiTest
{
    /// <summary>The usual sizes of a laptop and of a monitor.</summary>
    private static readonly (double Width, double Height, int Percent, string Name)[] Surfaces = [(1366, 768, 100, "laptop-100"), (1366, 768, 250, "laptop-250"), (1920, 1080, 100, "monitor-100"), (1920, 1080, 250, "monitor-250")];

    /// <summary>One kind of window at a time, so the two can run side by side.</summary>
    private async Task Surface(string kind)
    {
        await NewBook();
        await MakeEverything();
        foreach (var (width, height, percent, name) in Surfaces.Where(s => s.Name.StartsWith(kind, StringComparison.Ordinal)))
        {
            (_window.Width, _window.Height) = (width, height);
            host.Settings.Update(s => s.TextScale = percent / 100.0);
            await Settle(300);
            await EveryTab(name, percent);
            await EveryPanel(name);
            await EveryPage(name);
        }
        Check(_explained >= 10, $"{_explained} first fields were looked at");
        host.Settings.Update(s => s.TextScale = 1);
        (_window.Width, _window.Height) = (1380, 880);
        await Settle(200);
        if (kind == "laptop")
        {
            await EnglishTabs();
            OneNameOnePurpose();
            Go("B3");
            Book.TableCommand.Execute(null);
            var colours = ((TablePanel)Book.Panel!).ColorChoices.Select(c => c.Text).ToList();
            Same(colours.Count, colours.Distinct().Count(), "every colour of tables has its own name: " + string.Join(", ", colours));
            Book.ClosePanel();
            Book.CompareCommand.Execute(null);
            await Until(() => Book.Panel is ComparePanel, "the comparison is ready");
            Check(((ComparePanel)Book.Panel!).Summary.StartsWith(Loc.Get("Compare_Nothing"), StringComparison.Ordinal), "a new workbook holds no results of Excel to compare with: " + ((ComparePanel)Book.Panel!).Summary);
            Book.ClosePanel();
        }
    }

    /// <summary>A sheet that has something for every panel to show.</summary>
    private async Task MakeEverything()
    {
        Fill("A1", ["Hónap", "Bevétel", "Kiadás", "Megtakarítás", "Kategória"], ["január", "120000", "80000", "=B2-C2", "Lakás"], ["február", "95000", "105000", "=B3-C3", "Autó"], ["március", "140000", "90000", "=B4-C4", "Lakás"], ["április", "160000", "120000", "=B5-C5", "Étel"], ["május", "130000", "110000", "=B6-C6", "Étel"]);
        Go("A1:E6");
        Book.TableCommand.Execute(null);
        Book.ClosePanel();
        Go("B2:D6");
        Book.FormatCommand.Execute("#,##0\\ \"Ft\"");
        Fill("K1", ["Kategória", "Bolt neve", "Összeg"], ["Élelmiszer", "Piac Győr", "4000"], ["Lakás", "Vízmű Pécs", "6000"], ["Élelmiszer", "Piac Győr", "4000"]);
        Fill("G1", ["Név", "Honlap", "Megjegyzés"], ["Kati", "pelda.hu", "igen"], ["Pista", "", "nem"]);
        Book.Book.History.Run("test", () =>
        {
            Book.Editor.SetNote(Sheet, new CellPos(1, 6), "Telefonszáma megváltozott, januártól a másikon érhető el.");
            Book.Editor.SetLink(Sheet, new CellPos(1, 7), global::Matrix.Sheets.Editing.LinkTarget.FromTyped("pelda.hu")!, null);
            Book.Editor.AddRule(Sheet, [new Area(1, 3, 5, 3)], new RuleDraft(RuleKind.Cell) { Comparison = Comparison.Less, First = "0", Look = new StyleChange { Fill = 0xFCE4E4, Color = 0x8E1010 } });
            Book.Editor.SetCheck(Sheet, null, [new Area(1, 8, 9, 8)], new CheckDraft(CheckKind.List) { Items = ["igen", "nem", "talán"] });
            Book.Editor.DefineName("Bevételek", Sheet, new Area(1, 1, 5, 1));
        }, null);
        Go("A1:C6");
        Book.NewChartCommand.Execute(null);
        ((NewChartPanel)Book.Panel!).TitleText = "Családi pénzügyek";
        ((NewChartPanel)Book.Panel!).MakeCommand.Execute(null);
        Book.ClosePanel();
        Book.ChoosePicture(null);
        Book.RecordCommand.Execute(null);
        Go("H9");
        Type("Ez a felvétel egyik lépése");
        Go("H10");
        Type("=SZUM(Táblázat1[Bevétel])");
        Book.StopRecordingCommand.Execute(null);
        Book.ClosePanel();
        Go("B3");
        await Settle(200);
    }

    private async Task EveryTab(string name, int percent)
    {
        for (var tab = 0; tab < 6; tab++)
        {
            View.Ribbon.Show(tab, remember: false);
            await Settle(150);
            await Shot($"tab{tab}-{name}");
            Whole(View.Ribbon, $"tab {tab}, {name}");
            var labels = (Visibility)View.Ribbon.Resources["MxToolLabels"] == Visibility.Visible;
            var wide = All<WrapPanel>(View.Ribbon).First(w => w.IsVisible && w.Children.Count > 1 && w.Children[0] is Border).Children.Cast<FrameworkElement>().Sum(g => g.DesiredSize.Width);
            Note($"      tab {tab}, {name}: {View.Ribbon.ActualHeight:0} high, its groups {wide:0} of {View.Ribbon.ActualWidth:0} wide, the sheet {View.Grid.ActualHeight:0}, small buttons {(labels ? "with" : "WITHOUT")} labels");
            Check(View.Grid.ActualHeight > 60 || View.Ribbon.Folds, $"the sheet has room under tab {tab}, {name}: {View.Grid.ActualHeight:0}");
            Check(labels || percent > 100, $"the small buttons of tab {tab} say what they do, {name}");
            View.Ribbon.FocusTools();
            Speaks(View.Ribbon, $"tab {tab}, {name}");
            ByKeys(View.Ribbon, $"tab {tab}, {name}");
            View.FocusSheet();
            Check(BottomIsSeen(), $"the names of the sheets are seen under tab {tab}, {name}");
            if (View.Ribbon.Folds)
            {
                var row = All<ButtonBase>(View.Ribbon).Where(b => b.IsVisible && b is not RepeatButton).Skip(5).Max(b => b.ActualHeight);
                var scroll = All<ScrollViewer>(View.Ribbon).First();
                var room = scroll.ViewportHeight;
                Check(scroll.ScrollableHeight < 1 || room >= 1.9 * Math.Min(row, 62), $"everything or two rows of buttons are seen of tab {tab}, {name}: {room:0} for buttons of {row:0}");
            }
        }
        View.Ribbon.Show(View.Ribbon.Folds ? -1 : 0, remember: false);
        await Settle(100);
    }

    private bool BottomIsSeen()
    {
        var button = All<ButtonBase>(View).First(b => b.IsVisible && b.Name == "ZoomIn");
        var window = (FrameworkElement)_window.Content;
        return button.TransformToAncestor(window).TransformBounds(new Rect(button.RenderSize)).Bottom <= window.ActualHeight + 1;
    }

    /// <summary>The field one can type into at once, and the words above it, are both in sight.</summary>
    private void FirstFieldIsExplained(string what)
    {
        if (Book.Panel is { ShowsTop: true })
        {
            Check(All<ScrollViewer>(View.SidePanel).First().VerticalOffset == 0, $"what it tells is seen first, {what}");
            return;
        }
        // The window of the test does not take the keyboard away, so the focus is only a logical one.
        if (System.Windows.Input.FocusManager.GetFocusedElement(_window) is not Control field || field is not (TextBox or ComboBox) || !View.SidePanel.IsAncestorOf(field))
        {
            return;
        }
        var scroll = All<ScrollViewer>(View.SidePanel).First();
        Rect Place(FrameworkElement e) => e.TransformToAncestor(scroll).TransformBounds(new Rect(e.RenderSize));
        var here = Place(field);
        var label = All<TextBlock>((DependencyObject)scroll.Content).Where(t => t.IsVisible && t.Text.Length > 0 && !field.IsAncestorOf(t)).Select(t => (t.Text, At: Place(t)))
            .Where(t => t.At.Bottom <= here.Top + 2 && t.At.Bottom > here.Top - 30 && t.At.Left < here.Right && t.At.Right > here.Left).OrderByDescending(t => t.At.Bottom).FirstOrDefault();
        if (label.Text is null)
        {
            Note($"      nothing is written above the first field of {what}");
            return;
        }
        _explained++;
        Check(label.At.Top >= -1 && (here.Bottom <= scroll.ViewportHeight + 1 || here.Height > scroll.ViewportHeight - 40), $"“{Short(label.Text)}” is seen above its field, {what}");
    }

    private int _explained;

    private async Task EveryPanel(string name)
    {
        var steps = new (string What, string At, Action Open)[]
        {
            ("find", "B3", () => Book.FindCommand.Execute(null)),
            ("replace", "B3", () => Book.ReplaceCommand.Execute(null)),
            ("sort", "B3", () => Book.SortPanelCommand.Execute(null)),
            ("filter", "B3", () => Book.ShowFilter(0, 1)),
            ("filter-text", "E3", () => Book.ShowFilter(0, 4)),
            ("filter-days", "D3", () => Book.ShowFilter(0, 3)),
            ("paste-special", "K9", () => Book.PastePanelCommand.Execute(null)),
            ("table", "B3", () => Book.TableCommand.Execute(null)),
            ("table-ask", "G2", () => Book.Open(new TablePanel(Book))),
            ("rules", "B3", () => Book.RulesCommand.Execute(null)),
            ("rule", "B3", () => Book.Open(new RulePanel(Book, null))),
            ("checks", "I3", () => Book.ChecksCommand.Execute(null)),
            ("check", "I3", () => Book.Open(new CheckPanel(Book, null))),
            ("note", "G2", () => Book.NoteCommand.Execute(null)),
            ("link", "H2", () => Book.LinkCommand.Execute(null)),
            ("pictures", "B3", () => Book.PicturesCommand.Execute(null)),
            ("chart-new", "B3", () => Book.NewChartCommand.Execute(null)),
            ("functions", "K9", () => Book.FunctionsCommand.Execute(null)),
            ("names", "B3", () => Book.NamesCommand.Execute(null)),
            ("name-new", "B3", () => Book.Open(new NamePanel(Book, null))),
            ("goal", "D3", () => Book.GoalCommand.Execute(null)),
            ("trace", "D3", () => Book.TraceCommand.Execute(null)),
            ("steps", "D3", () => Book.StepsCommand.Execute(null)),
            ("format", "B3", () => Book.FormatCellsCommand.Execute(null)),
            ("width", "B3", () => Book.SizeCommand.Execute("cols")),
            ("height", "B3", () => Book.SizeCommand.Execute("rows")),
            ("protect", "B3", () => Book.ProtectCommand.Execute(null)),
            ("protect-book", "B3", () => Book.ProtectBookCommand.Execute(null)),
            ("letters", "K2", () => Book.LettersCommand.Execute(null)),
            ("styles", "B3", () => Book.StylesCommand.Execute(null)),
            ("sheet", "B3", () => Book.SheetCommand.Execute("rename")),
            ("summary", "B3", () => Book.SummaryCommand.Execute(null)),
            ("pivot", "B3", () => Book.PivotCommand.Execute(null)),
            ("subtotal", "K2", () => Book.SubtotalCommand.Execute(null)),
            ("subtotal-table", "B3", () => Book.SubtotalCommand.Execute(null)),
            ("repeats", "K2", () => Book.RepeatsCommand.Execute(null)),
            ("split", "L2", () => Book.SplitCommand.Execute(null)),
            ("recordings", "B3", () => Book.RecordingsCommand.Execute(null)),
            ("recording", "B3", () => Book.Open(new RecordingPanel(Book, Book.Book.Recordings[0].Id))),
        };
        foreach (var (what, at, open) in steps)
        {
            Go(at);
            open();
            await OnePanel(what, name);
        }
        // A pivot table that is there already.
        var list = Sheet;
        Go("B3");
        Book.PivotCommand.Execute(null);
        ((PivotPanel)Book.Panel!).MakeCommand.Execute(null);
        if (Book.Panel is null)
        {
            // It lay over the sheet and made way for what has been made.
            Book.PivotCommand.Execute(null);
        }
        await OnePanel("pivot-table", name);
        Shell.UndoCommand.Execute(null);
        Check(Sheet == list, "back at the list");
        var statement = Path.Combine(OutDir, "kivonat.csv");
        await File.WriteAllTextAsync(statement, Statement);
        _picker.Answers.Enqueue(statement);
        Book.ImportCommand.Execute(null);
        await Until(() => Book.Panel is ImportPanel && !Shell.IsBusy, "a text file is read");
        await OnePanel("import", name);
        Shell.UndoCommand.Execute(null);
        Go("A1");
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        Book.EditChartCommand.Execute(null);
        await OnePanel("chart", name);
        Book.ChoosePicture(null);
        // The words of an earlier step may still be there.
        var said = Shell.Toast;
        Book.CompareCommand.Execute(null);
        await Until(() => Book.Panel is ComparePanel || Shell.Toast is { } now && now != said, "the comparison is ready");
        if (Book.Panel is not null)
        {
            await OnePanel("compare", name);
        }
    }

    private async Task OnePanel(string what, string name)
    {
        await Settle(200);
        if (Book.Panel is null)
        {
            Check(false, $"the panel {what} is open, {name}");
            return;
        }
        await Shot($"panel-{what}-{name}");
        FirstFieldIsExplained($"panel {what}, {name}");
        await Shot($"panel-{what}-{name}-whole", WholePanel);
        Whole(View.SidePanel, $"panel {what}, {name}");
        var nameless = All<Control>(View.SidePanel).Where(c => c.IsVisible && c is ButtonBase and not RepeatButton or TextBox or ComboBox or ListBox && NameOf(c).Length == 0).ToList();
        nameless.RemoveAll(c => c.TemplatedParent is ComboBox or ScrollBar);
        Same(0, nameless.Count, $"everything in the panel {what} has a name, {name}: " + string.Join(", ", nameless.Select(b => b.GetType().Name + " " + b.Name)));
        Speaks(View.SidePanel, $"panel {what}, {name}");
        ByKeys(View.SidePanel, $"panel {what}, {name}");
        Book.ClosePanel();
        await Settle(40);
    }

    private static string NameOf(Control c) => AutomationProperties.GetName(c) is { Length: > 0 } name ? name
        : AutomationProperties.GetLabeledBy(c) is TextBlock label ? label.Text
        : c is ButtonBase ? string.Join(" ", All<TextBlock>(c).Select(t => t.Text)).Trim() : "";

    private async Task EveryPage(string name)
    {
        var pages = new (string, Action)[]
        {
            ("menu", () => Shell.MenuCommand.Execute(null)), ("settings", () => Shell.SettingsCommand.Execute(null)), ("about", () => Shell.AboutCommand.Execute(null)), ("help", () => Shell.HelpCommand.Execute(null)), ("print", () => Shell.PrintCommand.Execute(null)),
        };
        foreach (var (what, open) in pages)
        {
            open();
            await Settle(300);
            await Shot($"page-{what}-{name}");
            Check(All<ScrollViewer>((FrameworkElement)_window.Content).Where(v => v.IsVisible && !View.IsAncestorOf(v) && v.TemplatedParent is null).All(v => v.VerticalOffset < 1), $"page {what} is seen from its beginning, {name}");
            Whole((FrameworkElement)_window.Content, $"page {what}, {name}");
            Speaks((FrameworkElement)_window.Content, $"page {what}, {name}");
            ByKeys((FrameworkElement)_window.Content, $"page {what}, {name}");
            Shell.Home();
            await Settle(60);
        }
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        Book.EnlargeCommand.Execute(null);
        await Settle(300);
        await Shot($"page-chart-{name}");
        Shell.Home();
        Book.ChoosePicture(null);
        await Settle(60);
    }

    private async Task EnglishTabs()
    {
        Loc.Instance.SetLanguage("en");
        for (var tab = 0; tab < 6; tab++)
        {
            View.Ribbon.Show(tab, remember: false);
            await Settle(150);
            await Shot($"tab{tab}-english", View.Ribbon);
            Whole(View.Ribbon, $"tab {tab} in English");
        }
        Loc.Instance.SetLanguage("hu");
        View.Ribbon.Show(0, remember: false);
        await Settle();
    }

    /// <summary>No text is cut off by the element it is in or by one around it; what can be scrolled to is not cut off.</summary>
    private void Whole(FrameworkElement root, string what)
    {
        var cut = new List<string>();
        foreach (var t in All<TextBlock>(root).Where(t => t.IsVisible && t.Text.Length > 0 && t.ActualWidth > 0))
        {
            var all = new Rect(t.RenderSize);
            for (DependencyObject? at = t; at is not null; at = VisualTreeHelper.GetParent(at))
            {
                if (at is FrameworkElement f)
                {
                    var here = ReferenceEquals(f, t) ? all : t.TransformToAncestor(f).TransformBounds(all);
                    if (f is ScrollContentPresenter { CanHorizontallyScroll: false } p && (here.Left < -1 || here.Right > p.ActualWidth + 1))
                    {
                        cut.Add($"“{Short(t.Text)}” beside what can be seen ({here.Left:0}–{here.Right:0} of {p.ActualWidth:0})");
                        break;
                    }
                    if (f is ScrollContentPresenter)
                    {
                        break;
                    }
                    if (LayoutInformation.GetLayoutClip(f) is { } clip && (here.Left < clip.Bounds.Left - 1 || here.Right > clip.Bounds.Right + 1 || here.Top < clip.Bounds.Top - 2 || here.Bottom > clip.Bounds.Bottom + 2))
                    {
                        cut.Add($"“{Short(t.Text)}” by {f.GetType().Name} {f.Name} ({here.Width:0}×{here.Height:0} in {clip.Bounds.Width:0}×{clip.Bounds.Height:0})");
                        break;
                    }
                }
                if (ReferenceEquals(at, root))
                {
                    break;
                }
            }
        }
        Check(cut.Count == 0, $"nothing is cut off: {what}{(cut.Count > 0 ? ": " : "")}{string.Join("; ", cut.Distinct().Take(12))}");
    }

    private static string Short(string text) => text.Length > 40 ? text[..40] + "…" : text;

    /// <summary>The same words must not stand for two different things on one tab, and a button does not say one thing and hint another.</summary>
    private void OneNameOnePurpose()
    {
        for (var tab = 0; tab < 6; tab++)
        {
            View.Ribbon.Show(tab, remember: false);
            View.Ribbon.UpdateLayout();
            // The names of the tabs are above, in their own row.
            var names = All<ButtonBase>(All<ScrollViewer>(View.Ribbon).First()).Where(b => b.IsVisible && b is not RepeatButton && b.TemplatedParent is null).Select(NameOf).ToList();
            var twice = names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Check(twice.Count == 0, $"every name on tab {tab} is there once{(twice.Count > 0 ? ": " + string.Join(", ", twice) : "")}");
        }
        View.Ribbon.Show(0, remember: false);
    }
}
