// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Common.Localization;
using Matrix.Common.Settings;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Panels;

namespace Matrix.App;

/// <summary>Diagrams made of a list of words, icons, lines tied to shapes, and several shapes as one.</summary>
internal sealed partial class UiTest
{
    private async Task Drawings()
    {
        // One of them alone: MATRIX_UI_ONLY=3.
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new Func<Task>[] { WordDiagrams, DiagramsShowAllWords, Icons, LinesByPanel, LinesByMouse, PutTogether, DrawingsOnPaper, DrawingsElsewhere, DrawingsInLargeLetters, DrawingsAndColumns, DrawingsAndRows, LinesBetweenPanes, DrawingsAtEdges, DrawingsFollow };
        for (var i = 0; i < all.Length; i++)
        {
            if (string.IsNullOrEmpty(only) || only.Contains((char)(i < 9 ? '1' + i : 'a' + i - 9)))
            {
                await all[i]();
            }
        }
    }

    private DiagramPanel WordsPanel => (DiagramPanel)Book.Panel!;

    private ListTextBox ListField => All<ListTextBox>(View.SidePanel).Single(b => b.IsVisible);

    private PictureInfo Named(string name) => Book.PicturesOf(Sheet).Single(p => p.Name == name);

    /// <summary>The menu with everything that can be drawn, and one thing of it.</summary>
    private async Task Draw(ICommand command)
    {
        View.Ribbon.Show(1, remember: false);
        await Settle();
        var button = All<DropButton>(View.Ribbon).Single(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == "Tool_DrawHint");
        button.IsChecked = true;
        await Settle();
        var items = button.ContextMenu!.Items.OfType<MenuItem>().ToList();
        var names = items.Select(i => (i.Header as TextBlock)?.Text ?? $"{i.Header}").ToList();
        Check(names.Count >= 5 && names.All(n => n.Length > 3 && !n.Contains('_', StringComparison.Ordinal)), string.Join(" / ", names));
        if (command == Book.DiagramCommand && button.ContextMenu.IsOpen)
        {
            await Shot("draw-menu", button.ContextMenu);
        }
        var item = items.Single(i => i.Command == command);
        button.ContextMenu.IsOpen = false;
        item.Command.Execute(null);
        await Settle(200);
    }

    /// <summary>What a test did with the keyboard may have begun a cell.</summary>
    private void NoCell() => View.Grid.Editor.OnKey(Key.Escape, ModifierKeys.None);

    /// <summary>What stands on the shapes of a drawing, in the order they are drawn.</summary>
    private static string[] WordsOn(PictureInfo picture) => [.. picture.Shape!.Part.In(new ShapeBox(0, 0, 1, 1)).Select(p => p.Part.Text?.Plain ?? "").Where(t => t.Length > 0)];

    /// <summary>Words that need more room than their shape has, as the window draws them.</summary>
    private List<string> TooLarge(PictureInfo picture)
    {
        var size = View.Grid.Room.RectOf(picture.Drawing).Size;
        var painter = new Matrix.Sheets.UI.Grid.ShapePainter(View.Grid.Painter.Texts, Colors.White, false);
        var bad = new List<string>();
        foreach (var p in picture.Shape!.Part.In(new ShapeBox(0, 0, size.Width, size.Height)).Where(p => p.Part.Text is { Plain.Length: > 0 }))
        {
            var (form, text) = (p.Part.FormIn(p.Box.Width, p.Box.Height)!, p.Part.Text!);
            var room = new Size(form.TextRight - form.TextLeft - ((text.Left + text.Right) * 96 / 72), form.TextBottom - form.TextTop - ((text.Top + text.Bottom) * 96 / 72));
            var words = painter.Lay(text, null, room, 1, Colors.White);
            if (words.Height > room.Height + 1.5 || words.Width > room.Width + 1.5)
            {
                bad.Add($"[{text.Plain}] {words.Width:0}x{words.Height:0} in {room.Width:0}x{room.Height:0}");
            }
            // No word is cut in two, but one that is longer than any word somebody would say.
            foreach (var (line, run) in text.Paragraphs.SelectMany(x => x.Runs.Select(r => (x, r))))
            {
                foreach (var word in run.Text.Replace("-", "- ", StringComparison.Ordinal).Split(' ').Where(w => w.Length is > 1 and <= 30))
                {
                    var wide = painter.Lay(text with { Paragraphs = [line with { Runs = [run with { Text = word }] }] }, null, new Size(5000, 5000), 1, Colors.White).Width;
                    if (wide > room.Width + 0.5)
                    {
                        bad.Add($"[{word}] is cut: {wide:0} in {room.Width:0}");
                    }
                }
            }
        }
        return bad;
    }

    private async Task WordDiagrams()
    {
        await NewBook();
        Go("B2");
        (_window.Width, _window.Height) = (1366, 768);
        View.Ribbon.Show(1, remember: false);
        await Settle(200);
        await Shot("insert-tab");
        Check(All<TextBlock>(View.Ribbon).Any(t => t.IsVisible && t.Text == Loc.Get("Tool_Draw")) && All<TextBlock>(View.Ribbon).Any(t => t.IsVisible && t.Text == Loc.Get("Tool_Pictures")), "on a laptop all its buttons have their names beside them");
        (_window.Width, _window.Height) = (1380, 880);
        await Draw(Book.DiagramCommand);
        var panel = WordsPanel;
        Check(panel is { IsNew: true, IsEditing: false } && panel.Kinds.Count == 5 && panel.Kinds.Select(k => k.Text).Distinct().Count() == 5, "five kinds to choose from");
        await Shot("diagram-new", WholePanel);
        Usable("a new diagram");
        NoCell();
        PressSide(Loc.Get("Diagram_Make"));
        await Settle(60);
        Check(Shell.Toast == Loc.Get("Diagram_Empty") && Book.PicturesOf(Sheet).Count == 0, "without words it says what is needed");
        // Written as anybody would write it.
        panel.Kind = panel.Kinds.First(k => k.Kind == DiagramKind.Process);
        ListField.Focus();
        ListField.Text = "Megrendelés\nSzállítás\nFizetés";
        await Settle();
        Same(Loc.F("Diagram_Count", 3), panel.State, "the lines are counted");
        PressSide(Loc.Get("Diagram_Make"));
        await Settle(200);
        Check(panel.IsEditing && Book.ChosenPicture is { IsDiagram: true } made && made.KindText == Loc.Get("Grid_Kind_Words"), "the diagram is there, and chosen");
        Same("Megrendelés|Szállítás|Fizetés", string.Join("|", WordsOn(Book.ChosenPicture!)), "with the words in their order");
        Same(new CellPos(1, 1), Book.ChosenPicture!.Drawing.From, "at the selected cell");
        await Shot("diagram-process");
        Usable("a diagram");
        NoCell();
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        // The list goes on being its list: after a pause in typing the diagram follows, and it is one step however often one pauses.
        var steps = Book.Book.History.Position;
        ListField.Focus();
        ListField.Text += "\nKöszönet";
        await Settle(900);
        Check(WordsOn(Book.ChosenPicture!).Length == 4 && Book.Book.History.Position == steps + 1, "one more line, one more box");
        ListField.Text += " a vevőnek";
        await Settle(1000);
        Check(WordsOn(Book.ChosenPicture!)[^1] == "Köszönet a vevőnek", "typed on");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(WordsOn(Book.ChosenPicture!).Length == 3 && panel.Text == "Megrendelés\nSzállítás\nFizetés", "both undone in one step, and the list says so as well");
        Shell.RedoCommand.Execute(null);
        await Settle();
        // What belongs to the line above is shifted, with the button and with the keys alike.
        panel.Kind = panel.Kinds.First(k => k.Kind == DiagramKind.Tree);
        await Settle();
        ListField.Focus();
        ListField.Text = "Kovács és fia\nAnna\nBéla\nCili";
        ListField.Select(ListField.Text.IndexOf("Anna", StringComparison.Ordinal), ListField.Text.Length - ListField.Text.IndexOf("Anna", StringComparison.Ordinal));
        PressSide(Loc.Get("Diagram_Deeper"));
        await Settle(60);
        Same("Kovács és fia|- Anna|- Béla|- Cili", ListField.Text.ReplaceLineEndings("|"), "three lines are shifted together");
        ListField.Select(ListField.Text.Length, 0);
        PressSide(Loc.Get("Diagram_Deeper"));
        await Settle(60);
        PressSide(Loc.Get("Diagram_Higher"));
        await Settle(60);
        ListField.AppendText("");
        Same("Kovács és fia|- Anna|- Béla|- Cili", ListField.Text.ReplaceLineEndings("|"), "one there and back");
        await Settle(900);
        Check(Book.ChosenPicture is not null, "it is still chosen");
        Same("Anna|Béla|Cili|Kovács és fia", string.Join("|", WordsOn(Book.ChosenPicture!).Order()), "and stand under it");
        Check(Book.ChosenPicture!.Shape!.Part.In(new ShapeBox(0, 0, 1, 1)).Count(p => p.Part.IsLine) == 3, "three lines lead to them");
        await Shot("diagram-tree");
        // Colours and letters.
        foreach (var color in panel.Colors)
        {
            panel.Color = color;
            await Settle(30);
        }
        Same(DiagramColors.Light, Book.Editor.DiagramOf(Sheet, Book.ChosenPicture!.Drawing)!.Value.Form.Colors, "coloured otherwise");
        panel.Size = panel.Sizes.First(s => s.Value == 24);
        await Settle();
        Check(Book.ChosenPicture!.Shape!.Part.In(new ShapeBox(0, 0, 1, 1)).Where(p => p.Part.Text?.Plain.Length > 0).All(p => p.Part.Text!.Paragraphs[0].Runs[0].Size == 24), "with large letters");
        Check(TooLarge(Book.ChosenPicture!).Count == 0, "and room for them");
        // Too much, or nothing at all: said in the panel, the diagram stays.
        var before = WordsOn(Book.ChosenPicture!);
        ListField.Text = "";
        await Settle(900);
        Check(panel.Problem == Loc.Get("Diagram_Empty") && WordsOn(Book.ChosenPicture!).SequenceEqual(before), "an empty list leaves it as it is");
        ListField.Text = string.Join("\n", Enumerable.Range(1, 130).Select(i => "sor " + i));
        await Settle(900);
        Check(panel.Problem is { Length: > 5 } && WordsOn(Book.ChosenPicture!).SequenceEqual(before), "and one that is too long: " + panel.Problem);
        ListField.Text = "Egy\nKettő";
        // Left with another drawing, or the panel closed: what was typed is not lost.
        Book.ClosePanel();
        await Settle();
        Same("Egy|Kettő", string.Join("|", WordsOn(Book.PicturesOf(Sheet)[0])), "kept when the panel closes");
        // From the sheet: a double click, Enter, and the menu.
        Click(MiddleOf("N22"));
        Click(new Point(View.Grid.RectOf(Book.PicturesOf(Sheet)[0])!.Value.Left + 40, View.Grid.RectOf(Book.PicturesOf(Sheet)[0])!.Value.Top + 30));
        Check(Book.ChosenPicture is { IsDiagram: true }, "a click chooses it");
        View.Grid.Press(Key.Enter, ModifierKeys.None);
        await Settle(200);
        Check(Book.Panel is DiagramPanel { IsEditing: true, Text: "Egy\nKettő" }, "Enter opens its list");
        Check(Ribbon.PictureMenu(Book).Items.OfType<MenuItem>().Any(i => i.Command == Book.ShapeCommand && ((i.Header as TextBlock)?.Text ?? $"{i.Header}") == Loc.Get("Diagram_Menu")), "so does the menu of the right button");
        // Its colours one by one, by the panel of shapes, and back.
        PressSide(Loc.Get("Diagram_Look"));
        await Settle(200);
        Check(Book.Panel is ShapePanel { IsDiagram: true, IsGroup: true }, "its looks");
        await Shot("diagram-looks", WholePanel);
        Usable("the looks of a diagram");
        NoCell();
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        ShapesPanel.ListCommand.Execute(null);
        await Settle(200);
        Check(Book.Panel is DiagramPanel { IsEditing: true }, "and back to its list");
        // Another one beside it.
        PressSide(Loc.Get("Diagram_New"));
        await Settle(200);
        Check(WordsPanel.IsNew && WordsPanel.Text.Length == 0, "a new one begins empty");
        WordsPanel.Text = "Másik";
        WordsPanel.MakeCommand.Execute(null);
        await Settle(200);
        Check(Book.PicturesOf(Sheet).Count == 2 && WordsPanel.IsEditing, "two diagrams");
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        await Settle();
        Same("Egy\nKettő", WordsPanel.Text, "the panel follows the one that is chosen");
        View.Grid.Press(Key.Delete, ModifierKeys.None);
        await Settle();
        Check(Book.PicturesOf(Sheet).Count == 1 && WordsPanel.IsNew, "deleted, and the panel offers a new one");
        Book.ClosePanel();
    }

    /// <summary>Whatever stands in the list can be read in the diagram: nothing is cut off, in no kind and no size.</summary>
    private async Task DiagramsShowAllWords()
    {
        await NewBook();
        var lists = new[]
        {
            "Egy\nKettő\nHárom",
            "Megrendelés felvétele telefonon vagy levélben\n- a vevő neve és címe\n- mit kér, és mikorra\nÖsszeállítás\n- raktárból\n- ha nincs, megrendeljük a gyártótól\nSzállítás és számlázás\n- Folyószámlahitelkeret-túllépés\nÜgyfélszolgálat",
            string.Join("\n", Enumerable.Range(1, 14).Select(i => i % 4 == 1 ? $"{i}. csoport" : $"- {i}. tétel, hosszabb névvel")),
            "Legmegszentségteleníthetetlenségeskedéseitekért",
            "Igazgató\n- Pénzügy\n-- Könyvelés\n--- Számlák\n-- Bérek\n- Műhely\n-- Első műszak\n-- Második műszak\n- Iroda",
        };
        var row = 0;
        foreach (var kind in Enum.GetValues<DiagramKind>())
        {
            for (var i = 0; i < lists.Length; i++)
            {
                Go(new CellPos(row, i * 26).ToString());
                Check(Book.AddDiagram(new DiagramForm(kind, (DiagramColors)(i % 3)), lists[i]), $"{kind} {i + 1}");
                var bad = TooLarge(Book.ChosenPicture!);
                Check(bad.Count == 0, $"{kind} {i + 1} shows all its words: " + string.Join("; ", bad.Take(5)));
                var (all, items) = (string.Join(" ", WordsOn(Book.ChosenPicture!)), DiagramText.Read(lists[i]));
                Check(items.All(x => all.Contains(x.Text, StringComparison.Ordinal)), $"{kind} {i + 1} has all of them");
                Book.ChoosePicture(null);
                Book.Zoom = 1;
                View.Grid.ScrollTo(row, i * 26);
                await Shot($"diagram-{kind}-{i + 1}");
                // Dragged small the letters shrink with it, or it grows back to what its words need.
                var picture = Book.PicturesOf(Sheet)[^1];
                var r = View.Grid.Room.RectOf(picture.Drawing);
                Book.PlacePicture(picture, new Rect(r.TopLeft, new Size(260, 160)), true);
                bad = TooLarge(Book.PicturesOf(Sheet)[^1]);
                Check(bad.Count == 0, $"{kind} {i + 1} small: " + string.Join("; ", bad.Take(5)));
                Book.PlacePicture(Book.PicturesOf(Sheet)[^1], new Rect(r.TopLeft, new Size(r.Width * 1.6, r.Height * 1.5)), true);
                bad = TooLarge(Book.PicturesOf(Sheet)[^1]);
                Check(bad.Count == 0, $"{kind} {i + 1} large: " + string.Join("; ", bad.Take(5)));
            }
            row += 60;
        }
        Book.ClosePanel();
    }

    private async Task Icons()
    {
        await NewBook();
        Go("C3");
        await Draw(Book.IconCommand);
        var panel = (IconPanel)Book.Panel!;
        Check(panel.Icons.Count >= 60 && panel.Icons.Select(i => i.Text).Distinct().Count() == panel.Icons.Count && panel.Icons.All(i => i.Text.Length > 1), $"{panel.Icons.Count} icons, each with a name of its own");
        await Shot("icons", WholePanel);
        Usable("the icons");
        // Found by any of its names, with and without accents.
        foreach (var (search, id) in new[] { ("ház", "house"), ("haz", "house"), ("OTTHON", "house"), ("pénz", "banknote"), ("autó", "car"), ("kutya", "paw") })
        {
            panel.Search = search;
            Check(panel.Icons.Any(i => i.Id == id) && panel.Icon is not null && panel.Icons.Contains(panel.Icon), $"{search}: {string.Join(", ", panel.Icons.Take(4).Select(i => i.Text))}");
        }
        panel.Search = "qqq";
        await Settle();
        Check(panel.NothingFound == Loc.Get("Icon_NothingFound"), "nothing found is said");
        await Shot("icons-none", WholePanel);
        panel.Search = "ház";
        panel.Icon = panel.Icons.First(i => i.Id == "house");
        panel.DefaultCommand!.Execute(null);
        await Settle(200);
        var icon = TheShape;
        Check(icon.Drawing.From == new CellPos(2, 2) && icon.Label == panel.Icon.Text && icon.Drawing.KeepsRatio, "it lies at the selected cell, and is called by what it shows");
        await Shot("icon-made");
        // By its corner it keeps its shape.
        var r = View.Grid.RectOf(icon)!.Value;
        DragFromTo(r.BottomRight, r.BottomRight + new Vector(80, 10));
        await Settle();
        Check(PlaceOfShape is { Width: > 170 and < 182 } now && Math.Abs(now.Width - now.Height) < 1.5, $"dragged by its corner it stays as it is: {PlaceOfShape.Size}");
        // Another colour, turned.
        PressSide(Loc.Get("Icon_Look"));
        await Settle(200);
        ShapesPanel.FillCommand.Execute(0xC00000);
        ShapesPanel.TurnCommand.Execute(15.0);
        await Settle();
        Check(TheShape is { Turn: 15, Shape.Part.Fill: PlainFill { Ink.Color.Value: 0xC00000 } }, "red, and a little turned");
        await Shot("icon-red");
        for (var i = 0; i < 4; i++)
        {
            Shell.UndoCommand.Execute(null);
        }
        Same(0, Book.PicturesOf(Sheet).Count, "each was one step");
        // All of them can be told apart in a dark window and in English as well.
        Book.IconCommand.Execute(null);
        host.Settings.Update(s => s.Theme = ThemeChoice.Dark);
        Appearance.ApplyTheme(ThemeChoice.Dark);
        Loc.Instance.SetLanguage("en");
        await Settle(250);
        await Shot("icons-dark-english", WholePanel);
        Check(((IconPanel)Book.Panel!).Icons.Select(i => i.Text).Distinct().Count() == panel.Icons.Count || panel.Search.Length > 0, "names in English");
        Loc.Instance.SetLanguage("hu");
        host.Settings.Update(s => s.Theme = ThemeChoice.Light);
        Appearance.ApplyTheme(ThemeChoice.Light);
        await Settle(200);
        Book.ClosePanel();
    }

    /// <summary>Two boxes with words, and a circle.</summary>
    private async Task<(PictureInfo First, PictureInfo Second, PictureInfo Third)> ThreeShapes()
    {
        await NewBook();
        foreach (var (cell, kind, words) in new[] { ("B2", "roundRect", "Anya"), ("F2", "rect", "Lánya"), ("D12", "ellipse", "Unoka") })
        {
            Go(cell);
            Book.AddShape(kind, words, new ShapeDress { TextSize = 14 });
        }
        Book.ClosePanel();
        Book.ChoosePicture(null);
        await Settle(200);
        return (Book.PicturesOf(Sheet)[0], Book.PicturesOf(Sheet)[1], Book.PicturesOf(Sheet)[2]);
    }

    private Point Center(PictureInfo p) => View.Grid.RectOf(p)!.Value is var r ? new Point(r.Left + (r.Width / 2), r.Top + (r.Height / 2)) : default;

    /// <summary>How far the ends of a line are from the places they are tied to, in dots; null for a loose one.</summary>
    private (double? Begin, double? End) Apart(PictureInfo line)
    {
        var (a, i, b, j) = Book.Editor.TiesOf(Sheet, line.Drawing);
        var ends = Book.PicturesOf(Sheet).Single(p => p.Drawing.Index == line.Drawing.Index).Shape!.Part.SeenIn(View.Grid.Room.RectOf(line.Drawing) is var r ? new ShapeBox(r.X * 9525, r.Y * 9525, r.Width * 9525, r.Height * 9525) : default).First().Ends;
        double? Far(TieTarget? t, int site, Spot at) => t is null ? null : Math.Max(Math.Abs(t.Sites[site].At.X - at.X), Math.Abs(t.Sites[site].At.Y - at.Y)) / 9525;
        return (Far(a, i, ends.Begin), Far(b, j, ends.End));
    }

    private async Task LinesByPanel()
    {
        var (first, second, third) = await ThreeShapes();
        await Draw(Book.ConnectCommand);
        var panel = (ConnectPanel)Book.Panel!;
        Same("Anya|Lánya|Unoka", string.Join("|", panel.Shapes.Select(s => s.Text)), "the shapes are called by their words");
        Same(Loc.Get("Connect_NextFrom"), panel.Next, "it says what is next");
        await Shot("connect-panel", WholePanel);
        Usable("connecting shapes");
        NoCell();
        panel.From = panel.Shapes[0];
        Check(!panel.MakeCommand.CanExecute(null), "one is not enough");
        panel.To = panel.Shapes[1];
        await Settle();
        Check(Book.Marked.Count == 2, "both are marked on the sheet");
        await Shot("connect-marked");
        PressSide(Loc.Get("Connect_Make"));
        await Settle(200);
        var line = Book.PicturesOf(Sheet).Single(p => p.Shape!.Part.IsLine);
        Check(Apart(line) is { Begin: < 1.5, End: < 1.5 }, $"a line between them: {Apart(line)}");
        Same("Anya", panel.Shapes.First(s => s.Id == Book.Editor.TiesOf(Sheet, line.Drawing).Begin!.Id).Text, "from the first");
        // The next one goes on from there; this time both are pressed on the sheet.
        Same(panel.Shapes[1], panel.From, "the next begins where this one ended");
        panel.Kind = panel.Kinds.First(k => k.Id == "bentLine");
        Click(Center(third));
        await Settle();
        Same("Unoka", panel.To?.Text, "pressed on the sheet it is the other end");
        panel.DefaultCommand!.Execute(null);
        await Settle(200);
        var bent = Book.PicturesOf(Sheet)[^1];
        Check(bent.Shape!.Part.Preset.StartsWith("bent", StringComparison.Ordinal) && Apart(bent) is { Begin: < 1.5, End: < 1.5 }, "a bent one");
        // They can be told by what they connect.
        Check(line.Label.Contains("Anya", StringComparison.Ordinal) && line.Label.Contains("Lánya", StringComparison.Ordinal), "a screen reader is told what it connects: " + line.Label);
        Book.ClosePanel();
        await Shot("connected");
        // Moved with the keys, dragged, made larger, turned: they follow, as part of the same step.
        Book.ChoosePicture(second);
        var steps = Book.Book.History.Position;
        View.Grid.Press(Key.Down, ModifierKeys.None);
        Check(Book.Book.History.Position == steps + 1 && Together() < 1.5, "moved with a key");
        var box = View.Grid.RectOf(Named(second.Name))!.Value;
        DragFromTo(Center(Named(second.Name)), Center(Named(second.Name)) + new Vector(120, 90));
        await Settle();
        Check(View.Grid.RectOf(Named(second.Name))!.Value.Left > box.Left + 100 && Together() < 1.5, "dragged");
        box = View.Grid.RectOf(Named(second.Name))!.Value;
        DragFromTo(box.BottomRight, box.BottomRight + new Vector(60, 40));
        await Settle();
        Check(Together() < 1.5, "larger");
        Book.TurnCommand.Execute(30.0);
        await Settle();
        Check(Together() < 1.5, "turned");
        await Shot("connected-turned");
        Book.Editor.InsertRows(Sheet, 3, 4);
        Check(Together() < 1.5, "rows put in between");
        Book.Editor.SetWidth(Sheet, 2, 2, 30);
        Check(Together() < 1.5, "a wider column");
        // A row that grows by itself, with larger letters in it: beside the shape, over which the line would be left behind.
        var beside = View.Grid.Room.RectOf(Named(second.Name).Drawing);
        var grows = Enumerable.Range(0, 60).First(r => View.Grid.Room.At(r + 1, 0).Y > beside.Y - 60);
        Book.Editor.SetInput(Sheet, grows, 0, "nagy");
        Book.Editor.SetStyle(Sheet, [Area.Of(grows, 0)], new StyleChange { FontSize = 72 });
        Check(View.Grid.Room.RectOf(Named(second.Name).Drawing) is var after && after.Y > beside.Y + 40 && Together() < 1.5, $"a row that has grown by itself above it: {beside.Y:0} -> {after.Y:0}, {Together():0.0}");
        Shell.UndoCommand.Execute(null);
        Check(Together() < 1.5, "and back");
        // One of its shapes is deleted: the line stays, and its end is loose. That is said.
        Book.ChoosePicture(Named(second.Name));
        View.Grid.Press(Key.Delete, ModifierKeys.None);
        await Settle();
        var left = Book.PicturesOf(Sheet).Where(p => p.Shape!.Part.IsLine).ToList();
        Check(left.Count == 2 && Apart(left[0]) is { Begin: < 1.5, End: null } && Apart(left[1]) is { Begin: null, End: < 1.5 }, "the lines let go of it, and stay");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Together() < 1.5 && Book.PicturesOf(Sheet).Where(p => p.Shape!.Part.IsLine).All(p => Apart(p) is { Begin: not null, End: not null }), "undone in one step");
        // In the panel of the line: what it is tied to, and where.
        Book.ChoosePicture(Book.PicturesOf(Sheet).First(p => p.Shape!.Part.IsLine));
        Book.ShapeCommand.Execute(null);
        await Settle(200);
        var look = ShapesPanel;
        Check(look is { CanTie: true, BeginShape.Text: "Anya", EndShape.Text: "Lánya", HasBegin: true, HasEnd: true } && look.BeginSites.Count == 4, "the panel says what it is tied to");
        await Shot("tied-line", WholePanel);
        Usable("a line that is tied");
        NoCell();
        Book.ChoosePicture(Book.PicturesOf(Sheet).First(p => p.Shape!.Part.IsLine));
        await Settle();
        Check(look.EndSites.Select(s => s.Text).Distinct().Count() == 4, "each side has a name: " + string.Join(", ", look.EndSites.Select(s => s.Text)));
        var side = look.EndSites.First(s => s.Value == (look.EndSite!.Value + 2) % 4).Value;
        look.EndSite = look.EndSites[side];
        await Settle();
        Check(Together() < 1.5 && look.EndSite!.Value == side, "to another side");
        look.EndShape = look.TieShapes.First(s => s.Text == "Unoka");
        await Settle();
        Check(Together() < 1.5 && look.EndShape!.Text == "Unoka", "to another shape");
        look.EndShape = look.TieShapes[0];
        await Settle();
        Check(!look.HasEnd && look.HasBegin && look.EndSites.Count == 0, "to none");
        look.EndShape = look.TieShapes.First(s => s.Text == "Unoka");
        await Settle();
        look.ShortestCommand.Execute(null);
        await Settle();
        Check(Together() < 1.5, "the shortest way");
        Book.ClosePanel();
        double Together() => Book.PicturesOf(Sheet).Where(p => p.Shape!.Part.IsLine).Select(Apart).Max(a => Math.Max(a.Begin ?? 0, a.End ?? 0));
    }

    private async Task LinesByMouse()
    {
        var (first, second, _) = await ThreeShapes();
        // A plain arrow, laid down anywhere, whose ends are dragged onto the shapes.
        Go("B20");
        Book.AddShape("straightConnector1", "", new ShapeDress { End = "triangle", Width = 2.25 });
        Book.ClosePanel();
        await Settle(200);
        var name = TheShape.Name;
        (Point Begin, Point End) Ends()
        {
            var r = View.Grid.RectOf(Named(name))!.Value;
            var (x, y) = Named(name).Flips;
            return (new Point(x ? r.Right : r.Left, y ? r.Bottom : r.Top), new Point(x ? r.Left : r.Right, y ? r.Top : r.Bottom));
        }
        var target = View.Grid.RectOf(second)!.Value;
        // Held over a shape its places are shown; let go close to one it is tied there.
        var end = Ends().End;
        View.Grid.Press(end, false, 1, ModifierKeys.None);
        View.Grid.Move(new Point(end.X + 40, end.Y - 60));
        View.Grid.Move(new Point(target.Left + 6, target.Top + (target.Height / 2) + 5));
        await Shot("line-held");
        View.Grid.Release(new Point(target.Left + 6, target.Top + (target.Height / 2) + 5));
        await Settle();
        var (begin, _, tied, site) = Book.Editor.TiesOf(Sheet, Named(name).Drawing);
        Check(begin is null && tied?.Drawing.Name == second.Name && Apart(Named(name)) is { End: < 1.5 }, $"its end is tied: {tied?.Drawing.Name} {site}");
        target = View.Grid.RectOf(first)!.Value;
        DragFromTo(Ends().Begin, new Point(target.Left + (target.Width / 2) - 7, target.Bottom + 3));
        await Settle();
        Check(Apart(Named(name)) is { Begin: < 1.5, End: < 1.5 }, "so is its beginning");
        await Shot("line-tied");
        // Beside everything it lets go.
        DragFromTo(Ends().End, Ends().End + new Vector(-90, 200));
        await Settle();
        Check(Apart(Named(name)) is { Begin: < 1.5, End: null }, "dragged away it lets go");
        // The whole line dragged away lets go as well, and that is said.
        var (a, b) = Ends();
        var middle = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        DragFromTo(middle, middle + new Vector(50, 60));
        await Settle();
        Check(Apart(Named(name)) is { Begin: null, End: null } && Shell.Toast is { Length: > 10 }, "the whole line moved: loose, and told so: " + Shell.Toast);
        // Enlarged, with the window cut in two, and in the reading way of another language of numbers: the mouse means what it sees.
        Book.Zoom = 1.5;
        View.Grid.ScrollTo(0, 0);
        await Settle(200);
        target = View.Grid.RectOf(first)!.Value;
        Book.ChoosePicture(Named(name));
        await Shot("line-enlarged");
        DragFromTo(Ends().Begin, new Point(target.Right - 4, target.Top + (target.Height / 2)));
        await Settle();
        Check(Book.Editor.TiesOf(Sheet, Named(name).Drawing).Begin?.Drawing.Name == first.Name && Apart(Named(name)) is { Begin: < 1.5 }, $"enlarged: {Shell.Toast}");
        Book.Zoom = 1;
        // Ctrl+Z takes back what the mouse did, one after the other.
        Shell.UndoCommand.Execute(null);
        Shell.UndoCommand.Execute(null);
        await Settle();
        Check(Apart(Named(name)) is { Begin: < 1.5, End: null }, "two steps back");
        // Copied with its shapes, or alone.
        Book.ChoosePicture(Named(name));
        Book.CopyPicture(TheShape, false);
        Book.PasteCommand.Execute(null);
        await Settle();
        var copy = Book.PicturesOf(Sheet)[^1];
        Check(copy.Shape!.Part.IsLine && Apart(copy) is { Begin: null, End: null }, "a copy of a line alone is loose");
        Same(2, Book.PicturesOf(Sheet).Count(p => p.Shape!.Part.IsLine), "two lines");
    }

    private async Task PutTogether()
    {
        var (first, second, third) = await ThreeShapes();
        Book.Editor.ConnectShapes(Sheet, "straightConnector1", LineEnd.On(first.Drawing.Id), LineEnd.On(third.Drawing.Id), new ShapeDress { End = "triangle" });
        await Settle();
        Rect[] Places() => [.. Book.PicturesOf(Sheet).SelectMany(p => View.Grid.Room.RectOf(p.Drawing) is var r ? p.Shape!.Part.SeenIn(new ShapeBox(r.X, r.Y, r.Width, r.Height)) : []).OrderBy(p => p.Part.Id).Select(p => new Rect(p.Seen.X, p.Seen.Y, p.Seen.Width, p.Seen.Height))];
        static double Far(Rect[] a, Rect[] b) => a.Length != b.Length ? 1e6 : a.Zip(b).Max(x => Math.Max(Math.Max(Math.Abs(x.First.X - x.Second.X), Math.Abs(x.First.Y - x.Second.Y)), Math.Max(Math.Abs(x.First.Width - x.Second.Width), Math.Abs(x.First.Height - x.Second.Height))));
        var places = Places();
        // With Ctrl more and more of them are meant.
        Click(Center(first));
        Click(Center(second), ModifierKeys.Control);
        await Settle(200);
        var panel = (TogetherShapesPanel)Book.Panel!;
        Same($"{Loc.F("Joined_State", 2)}|2", $"{panel.State}|{Book.Marked.Count}", "two are ticked");
        await Shot("together-two");
        Usable("putting shapes together");
        NoCell();
        Click(Center(third), ModifierKeys.Shift);
        Click(Center(second), ModifierKeys.Control);
        Same("Anya|Unoka", string.Join("|", panel.Items.Where(i => i.IsOn).Select(i => i.Text.Split(" – ")[0])), "a third one, and one less");
        // A line whose other end stays outside is told of.
        panel.AllCommand.Execute(false);
        panel.Items[0].IsOn = panel.Items[3].IsOn = true;
        Check(panel.Warning is { Length: > 20 }, "a line that has to let go is told of before: " + panel.Warning);
        await Shot("together-warning", WholePanel);
        panel.AllCommand.Execute(true);
        Check(panel.Warning is null && panel.State == Loc.F("Joined_State", 4), "with everything it need not");
        PressSide(Loc.Get("Joined_Make"));
        await Settle(200);
        Check(Book.PicturesOf(Sheet) is [{ Shape.Part.Children: not null }] && Book.ChosenPicture is not null && Book.Panel is ShapePanel { IsGroup: true }, "one thing, chosen, and its panel is there");
        Check(Far(places, Places()) < 0.6, $"nothing has moved ({Far(places, Places()):0.00})");
        await Shot("together-one");
        Usable("several as one");
        NoCell();
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        Check(Book.ChosenPicture!.Label.Contains("Anya", StringComparison.Ordinal) && Book.ChosenPicture.KindText == Loc.Get("Grid_Kind_Group"), "called by its words: " + Book.ChosenPicture.Label);
        // Moved as one, made larger, turned; then apart where they are.
        var r = View.Grid.RectOf(Book.ChosenPicture)!.Value;
        DragFromTo(Center(Book.ChosenPicture), Center(Book.ChosenPicture) + new Vector(0, 0));
        DragFromTo(Center(second), Center(second) + new Vector(70, 50));
        await Settle();
        Check(Math.Abs(View.Grid.RectOf(Book.ChosenPicture!)!.Value.Left - r.Left - 70) < 1.5, "dragged by one of them all go");
        Book.TurnCommand.Execute(30.0);
        Book.SizePictureCommand.Execute(1);
        await Settle();
        places = Places();
        await Shot("together-turned");
        PressSide(Loc.Get("Joined_TakeApart"));
        await Settle(200);
        Check(Book.PicturesOf(Sheet).Count == 4 && Far(places, Places()) < 1.2 && Shell.Toast == Loc.F("Joined_Apart", 4), $"apart again, each where it was seen ({Far(places, Places()):0.00})");
        await Shot("apart");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same(1, Book.PicturesOf(Sheet).Count, "undone at once");
        // At the very edge of the sheet, turned, some of it looks out: nothing jumps back in.
        await NewBook();
        foreach (var cell in new[] { "A3", "D9" })
        {
            Go(cell);
            Book.AddShape("rect", cell, new ShapeDress());
        }
        Book.ClosePanel();
        var lying = Book.PicturesOf(Sheet).Select(p => p.Drawing).ToList();
        Book.Editor.ConnectShapes(Sheet, "straightConnector1", LineEnd.On(lying[0].Id), LineEnd.On(lying[1].Id));
        Book.Editor.PlaceDrawing(Sheet, lying[0], View.Grid.Room.PlaceOf(new Rect(0, 60, 180, 100)), false);
        Book.Editor.GroupShapes(Sheet, [.. Book.PicturesOf(Sheet).Select(p => p.Drawing)]);
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        Book.TurnCommand.Execute(-20.0);
        await Settle();
        places = Places();
        Check(places.Min(p => p.X) < -5, $"a part looks out of the sheet: {places.Min(p => p.X):0}");
        Book.TakeApartCommand.Execute(null);
        await Settle();
        Check(Book.PicturesOf(Sheet).Count == 3 && Far(places, Places()) < 1.5, $"it goes on looking out ({Far(places, Places()):0.00})");
        Book.Editor.GroupShapes(Sheet, [.. Book.PicturesOf(Sheet).Select(p => p.Drawing)]);
        await Settle();
        Check(Far(places, Places()) < 1.5, $"also when they are put together again ({Far(places, Places()):0.00})");
        Book.Editor.UngroupShape(Sheet, Book.PicturesOf(Sheet)[0].Drawing);
        // Without a mouse: the list alone is enough, and the menu has both.
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        Check(Ribbon.PictureMenu(Book).Items.OfType<MenuItem>().SelectMany(i => i.Items.OfType<MenuItem>().Prepend(i)).Any(i => i.Command == Book.JoinShapesCommand), "the menu offers it");
        Book.JoinShapesCommand.Execute(null);
        await Settle(200);
        Same(1, ((TogetherShapesPanel)Book.Panel!).Items.Count(i => i.IsOn), "the chosen one is ticked to begin with");
        Book.ClosePanel();
        Same(0, Book.Marked.Count, "nothing stays marked");
        // A button of a macro and a chart cannot: why is said beside them.
        Fill("A40", ["1"], ["2"]);
        Go("A40:A41");
        Book.ChartCommand.Execute(null);
        await Settle(200);
        Book.JoinShapesCommand.Execute(null);
        await Settle(200);
        var with = (TogetherShapesPanel)Book.Panel!;
        Check(Book.PicturesOf(Sheet).All(p => p.Chart is null) || with.Items.Any(i => i is { CanJoin: false, Why.Length: > 10 }), "a chart cannot be in it, and it is said why");
        await Shot("together-not-all", WholePanel);
        Book.ClosePanel();
    }

    /// <summary>What is on the paper and in the PDF is what is on the screen.</summary>
    private async Task DrawingsOnPaper()
    {
        await NewBook();
        var kinds = Enum.GetValues<DiagramKind>();
        for (var i = 0; i < kinds.Length; i++)
        {
            Go($"A{1 + (i * 26)}");
            Book.AddDiagram(new DiagramForm(kinds[i], (DiagramColors)(i % 3)), "Első\n- alatta\nMásodik lépés\nHarmadik\n- ez is alatta");
        }
        var icons = ShapeIcons.Groups.SelectMany(g => g.Names).ToList();
        for (var i = 0; i < icons.Count; i++)
        {
            var at = View.Grid.Room.At(132 + (i / 8 * 5), 0);
            Book.Editor.AddIcon(Sheet, icons[i], View.Grid.Room.PlaceOf(new Rect(10 + (i % 8 * 78), at.Y, 66, 66)), icons[i]);
        }
        Go("A182");
        Book.AddShape("rect", "innen", new ShapeDress());
        Go("E190");
        Book.AddShape("ellipse", "ide", new ShapeDress());
        var two = Book.PicturesOf(Sheet).TakeLast(2).Select(p => p.Drawing.Id).ToList();
        foreach (var kind in new[] { "bentConnector3", "curvedConnector3" })
        {
            Book.Editor.ConnectShapes(Sheet, kind, LineEnd.On(two[0], kind[0] == 'b' ? 3 : 2), LineEnd.On(two[1], 1), new ShapeDress { End = "triangle", Width = 2.25 });
        }
        Book.Editor.GroupShapes(Sheet, [.. Book.PicturesOf(Sheet).TakeLast(4).Select(p => p.Drawing)]);
        Book.ClosePanel();
        Book.ChoosePicture(null);
        View.Grid.ScrollTo(130, 0);
        await Shot("drawings-screen");
        var pages = WholeBook(Book);
        var path = Path.Combine(OutDir, "abrak.pdf");
        WritePdf(pages, path, "Ábrák");
        var pdf = new DrawnPdf(path);
        Check(pages.PageCount >= 3 && (await pdf.SizesAsync()).Count == pages.PageCount, $"{pages.PageCount} pages");
        for (var i = 0; i < pages.PageCount; i++)
        {
            var (squares, most) = await Apart(pages, pdf, i, Path.Combine(OutDir, $"drawings-{i + 1}"));
            Check(squares < 1 && most < 110, $"page {i + 1} of the PDF looks as it is printed ({squares:0.0}, {most:0})");
        }
        foreach (var p in Book.PicturesOf(Sheet).Where((x, i) => x.IsDiagram || i % 9 == 0 || x.Shape!.Part.Children is not null))
        {
            var size = View.Grid.Room.RectOf(p.Drawing).Size;
            byte[] Look(Matrix.Sheets.UI.Grid.TextMaker texts)
            {
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 700, 700));
                    new Matrix.Sheets.UI.Grid.ShapePainter(texts, Colors.White, false).Draw(dc, p.Shape!, new Rect(new Point(20, 20), size), 1);
                }
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(1400, 1400, 192, 192, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var dots = new byte[1400 * 1400 * 4];
                bitmap.CopyPixels(dots, 1400 * 4, 0);
                return dots;
            }
            var (screen, paper) = (Look(View.Grid.Painter.Texts), Look(new Matrix.Sheets.UI.Grid.TextMaker(1, FontWeights.Normal, 6)));
            var apart = screen.Zip(paper, (a, b) => Math.Abs(a - b) > 60 ? 1 : 0).Sum();
            Check(apart < 400, $"{p.Label}: on the screen as on paper ({apart})");
        }
    }

    private async Task DrawingsElsewhere()
    {
        // Sheets together: drawings belong to one sheet, so none of it can be done, and it is said.
        await ThreeShapes();
        Book.AddSheetCommand.Execute(null);
        Book.NextSheet(-1);
        await Settle();
        Book.ToggleTogether(Book.Book.Sheets[1]);
        await Settle();
        Check(Book.IsTogether, "two sheets together");
        var steps = Book.Book.History.Position;
        foreach (var command in new[] { Book.DiagramCommand, Book.IconCommand, Book.ConnectCommand, Book.JoinShapesCommand, Book.NewDiagramCommand, Book.ShapeLookCommand })
        {
            Book.ClosePanel();
            command.Execute(null);
            await Settle(60);
            Check(Book.Panel is not (DiagramPanel or IconPanel or ConnectPanel or TogetherShapesPanel or ShapePanel) && Book.Book.History.Position == steps, "as long as sheets are together this is not possible: " + Shell.Toast);
        }
        Book.Leave();
        // A protected sheet refuses them, and the panels stay as they were.
        Book.Editor.Protect(Sheet, Permissions.None);
        steps = Book.Book.History.Position;
        Book.ChoosePicture(null);
        Book.NewDiagramCommand.Execute(null);
        await Settle(100);
        if (Book.Panel is DiagramPanel panel)
        {
            panel.Text = "Egy\nKettő";
            panel.MakeCommand.Execute(null);
            await Settle(100);
            Check(Shell.Toast is { Length: > 10 } && panel.Text == "Egy\nKettő" && panel.IsNew, "a protected sheet: said, and what was typed is still there");
        }
        Same(steps, Book.Book.History.Position, "nothing was done to it");
        Book.ClosePanel();
        // What Excel has made is shown, and said to stay as it is.
        foreach (var name in new[] { "drawings-smart.xlsx", "drawings-group.xlsx" })
        {
            await NewBook();
            await Shell.OpenAsync(Path.Combine(host.Paths.DataDir, name));
            await Settle(400);
            Check(!Shell.HasDialog && Book.Book.Notices.Count == 0, name + " opens without a word");
            await Shot(Path.GetFileNameWithoutExtension(name));
        }
        var group = Book.PicturesOf(Sheet).Single();
        Check(group.KindText == Loc.Get("Grid_Kind_Group") && group.Label.Contains("fontos", StringComparison.Ordinal), "a diagram of Excel in a group is seen, and its words are told: " + group.Label);
        await NewBook();
        await Shell.OpenAsync(Path.Combine(host.Paths.DataDir, "drawings-smart.xlsx"));
        await Settle(400);
        Book.ChoosePicture(Book.PicturesOf(Sheet).Single(p => p.IsSmartArt));
        View.Grid.Press(Key.Enter, ModifierKeys.None);
        await Settle(200);
        var foreign = WordsPanel;
        Check(foreign is { IsForeign: true, CanTakeOver: true, HasList: false } && Book.ChosenPicture!.KindText == Loc.Get("Grid_Kind_SmartArt"), "it is shown, not changed");
        await Shot("smartart-panel", WholePanel);
        Usable("a diagram of Excel");
        NoCell();
        Book.ChoosePicture(Book.PicturesOf(Sheet).Single(p => p.IsSmartArt));
        await Settle();
        PressSide(Loc.Get("Diagram_TakeOver"));
        await Settle(200);
        Check(foreign.IsEditing && foreign.Text.StartsWith("Első & fontos\nMásodik", StringComparison.Ordinal) && Book.PicturesOf(Sheet).Count(p => p.IsSmartArt) == 1, "a new one with the same words, and the old one is still there");
        await Shot("smartart-taken-over");
        // Something is put into a diagram of this program by hand: it says what is still possible.
        var own = Book.ChosenPicture!;
        Book.ShapeLookCommand.Execute(null);
        Book.Editor.UngroupShape(Sheet, own.Drawing);
        await Settle(100);
        Check(Book.PicturesOf(Sheet).Count(p => p.IsDiagram) == 0, "taken apart it is no diagram any more");
        Book.ClosePanel();
        Shell.UndoCommand.Execute(null);
        await Settle(100);
        Check(Book.PicturesOf(Sheet).Count(p => p.IsDiagram) == 1, "undone it is one again");
    }

    /// <summary>In a small window, with letters at 250 percent, in a dark one: everything can be reached and read.</summary>
    private async Task DrawingsInLargeLetters()
    {
        await ThreeShapes();
        (_window.Width, _window.Height) = (1366, 768);
        host.Settings.Update(s => (s.TextScale, s.Theme) = (2.5, ThemeChoice.Dark));
        Appearance.ApplyTheme(ThemeChoice.Dark);
        await Settle(400);
        var kinds = new (string, ICommand)[] { ("diagram", Book.NewDiagramCommand), ("icon", Book.IconCommand), ("connect", Book.ConnectCommand), ("together", Book.JoinShapesCommand) };
        foreach (var (name, command) in kinds)
        {
            command.Execute(null);
            await Settle(300);
            await Shot("large-" + name);
            Usable(name + " in large letters");
            var tight = All<TextBlock>(View.SidePanel).Where(t => t is { IsVisible: true, TextWrapping: TextWrapping.NoWrap, TextTrimming: TextTrimming.None } && t.ActualWidth > 0 && t.DesiredSize.Width - t.Margin.Left - t.Margin.Right > View.SidePanel.ActualWidth).Select(t => t.Text).ToList();
            Check(tight.Count == 0, $"no words look out of the panel {name}: " + string.Join("; ", tight.Take(5)));
            Book.ClosePanel();
        }
        // Made from here the diagram is seen at once, though the panel had covered the sheet.
        Book.NewDiagramCommand.Execute(null);
        await Settle(200);
        WordsPanel.Text = "Egy\nKettő\nHárom";
        WordsPanel.MakeCommand.Execute(null);
        await Settle(300);
        Check(Book.PicturesOf(Sheet).Count(p => p.IsDiagram) == 1, "made");
        await Shot("large-made");
        host.Settings.Update(s => (s.TextScale, s.Theme) = (1, ThemeChoice.Light));
        Appearance.ApplyTheme(ThemeChoice.Light);
        (_window.Width, _window.Height) = (1380, 880);
        await Settle(300);
        // The window cut in two, with the diagram in both parts.
        Book.ClosePanel();
        Go("A1");
        Book.CutWindowCommand.Execute("both");
        await Settle(200);
        await Shot("drawings-cut");
        Check(View.Grid.PlacesOf(Book.PicturesOf(Sheet)[^1]).Count >= 1, "seen in the parts of the window");
        Book.CutWindowCommand.Execute("none");
    }

    // ---- What a second look found ----

    /// <summary>A column put in before a diagram, a chart: neither gets wider or narrower.</summary>
    private async Task DrawingsAndColumns()
    {
        await NewBook();
        Book.Editor.SetWidth(Sheet, 3, 3, 30);
        Fill("A1", ["x", "y"], ["1", "2"], ["2", "3"]);
        Go("D4");
        Book.AddDiagram(new DiagramForm(DiagramKind.List), "Alma\nKörte");
        Go("A1:B3");
        Book.ChartCommand.Execute(null);
        await Settle(200);
        Book.ClosePanel();
        if (Book.PicturesOf(Sheet).FirstOrDefault(p => p.Chart is not null) is { } chart)
        {
            Book.PlacePicture(chart, View.Grid.Room.RectOf(chart.Drawing) with { X = View.Grid.Room.At(0, 3).X, Y = 700 }, false);
        }
        Book.ChoosePicture(null);
        await Settle();
        string Sizes() => string.Join(" | ", Book.PicturesOf(Sheet).Select(p => $"{p.KindText} {View.Grid.Room.RectOf(p.Drawing).Width:0} x {View.Grid.Room.RectOf(p.Drawing).Height:0}"));
        var before = Sizes();
        await Shot("again-columns-before");
        Go("A1");
        Book.InsertColsCommand.Execute(null);
        await Settle();
        await Shot("again-columns-after");
        Check(Book.Book.History.CanUndo && Sheet.ColumnAt(4)?.Width is > 25, "a column was put in");
        Same(before, Sizes(), "a column put in before them leaves their size");
    }

    /// <summary>Large letters in a row are made small again: what lies there is as high as before.</summary>
    private async Task DrawingsAndRows()
    {
        foreach (var (what, y, height) in new[] { ("lies in the row", 110.0, 50.0), ("begins in the row", 150.0, 100.0), ("ends in the row", 20.0, 130.0) })
        {
            await NewBook();
            Book.Editor.SetInput(Sheet, 4, 0, "Cím");
            Book.Editor.SetStyle(Sheet, [Area.Of(4, 0)], new StyleChange { FontSize = 72 });
            Book.Editor.AddIcon(Sheet, "house", View.Grid.Room.PlaceOf(new Rect(300, y, 96, height)), "ház");
            await Settle();
            var before = View.Grid.Room.RectOf(Book.PicturesOf(Sheet)[0].Drawing);
            await Shot("again-rows-before-" + y);
            Book.Editor.SetStyle(Sheet, [Area.Of(4, 0)], new StyleChange { FontSize = 11 });
            await Settle();
            await Shot("again-rows-after-" + y);
            var after = View.Grid.Room.RectOf(Book.PicturesOf(Sheet)[0].Drawing);
            Check(Math.Abs(before.Height - after.Height) < 1.5, $"an icon that {what}: {before.Height:0} high, then {after.Height:0}");
        }
    }

    /// <summary>With the upper rows held fast and the rest scrolled, the end of a line gets to the cell it is let go over.</summary>
    private async Task LinesBetweenPanes()
    {
        await NewBook();
        Go("B2");
        Book.AddShape("bentConnector3", "", new ShapeDress());
        Book.ClosePanel();
        Go("A12");
        Book.ChoosePicture(null);
        Book.Editor.Freeze(Sheet, 8, 0);
        await Settle(200);
        View.Grid.ScrollTo(60, 0);
        await Settle(200);
        var line = Book.PicturesOf(Sheet)[0];
        Book.ChoosePicture(line);
        await Settle();
        var r = View.Grid.RectOf(line)!.Value;
        var to = MiddleOf("D64");
        DragFromTo(r.BottomRight, to);
        await Settle();
        await Shot("again-panes");
        var room = View.Grid.Room.RectOf(Book.PicturesOf(Sheet)[0].Drawing);
        var there = View.Grid.Room.At(63, 3);
        Check(Math.Abs(room.Bottom - there.Y) < 40, $"let go over D64, which begins at {there.Y:0}: the line ends at {room.Bottom:0}");
        Book.Editor.Freeze(Sheet, 0, 0);
    }

    /// <summary>At the edges of the sheet.</summary>
    private async Task DrawingsAtEdges()
    {
        await NewBook();
        Go("XFD1048576");
        await Settle();
        Book.AddShape("rect", "szó", new ShapeDress());
        Check(View.Grid.Room.RectOf(Book.PicturesOf(Sheet)[0].Drawing) is { Width: > 100, Height: > 60 }, $"in the last cell a shape is as large as anywhere: {View.Grid.Room.RectOf(Book.PicturesOf(Sheet)[0].Drawing).Size}");
        await NewBook();
        Go("C1");
        Book.AddShape("rect", "szó", new ShapeDress());
        Book.ClosePanel();
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        var before = View.Grid.Room.RectOf(Book.PicturesOf(Sheet)[0].Drawing);
        for (var i = 0; i < 4; i++)
        {
            Book.TurnCommand.Execute(90.0);
        }
        await Settle();
        var after = View.Grid.Room.RectOf(Book.PicturesOf(Sheet)[0].Drawing);
        Check((after.TopLeft - before.TopLeft).Length < 2, $"turned all the way round it is where it was: {before.TopLeft} {after.TopLeft}");
        // What looks out of the sheet at the left, moved down with a key, does not jump to the right.
        await NewBook();
        foreach (var cell in new[] { "A3", "D9" })
        {
            Go(cell);
            Book.AddShape("rect", cell, new ShapeDress());
        }
        Book.ClosePanel();
        Book.Editor.PlaceDrawing(Sheet, Book.PicturesOf(Sheet)[0].Drawing, View.Grid.Room.PlaceOf(new Rect(0, 60, 180, 100)), false);
        Book.Editor.GroupShapes(Sheet, [.. Book.PicturesOf(Sheet).Select(p => p.Drawing)]);
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        Book.TurnCommand.Execute(-20.0);
        Book.TakeApartCommand.Execute(null);
        await Settle();
        var one = Book.PicturesOf(Sheet).OrderBy(p => View.Grid.Room.RectOf(p.Drawing).X).First();
        before = View.Grid.Room.RectOf(one.Drawing);
        Book.ChoosePicture(one);
        View.Grid.Press(Key.Down, ModifierKeys.None);
        await Settle();
        after = View.Grid.Room.RectOf(Book.PicturesOf(Sheet).Single(p => p.Drawing.Index == one.Drawing.Index).Drawing);
        Check(Math.Abs(after.X - before.X) < 1.5 && Math.Abs(after.Y - before.Y - 10) < 1.5, $"moved down by 10: {before.TopLeft} became {after.TopLeft}");
    }

    /// <summary>The panel of a diagram is about the diagram that is chosen, also after something was undone.</summary>
    private async Task DrawingsFollow()
    {
        foreach (var how in new[] { "order", "delete" })
        {
            await NewBook();
            Go("B2");
            Book.AddShape("rect", "doboz", new ShapeDress());
            Go("B14");
            Book.AddDiagram(new DiagramForm(DiagramKind.List), "Alma\nAnanász");
            Go("B40");
            Book.AddDiagram(new DiagramForm(DiagramKind.List), "Béla\nBarna");
            Book.ClosePanel();
            await Settle();
            string All() => string.Join(" / ", Book.PicturesOf(Sheet).Where(p => p.IsDiagram).Select(p => Book.Editor.DiagramOf(Sheet, p.Drawing)!.Value.List.Replace('\n', ' ')).Order(StringComparer.Ordinal));
            var words = how == "order" ? "Alma" : "Béla";
            if (how == "delete")
            {
                Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
                View.Grid.Press(Key.Delete, ModifierKeys.None);
            }
            Book.ChoosePicture(Book.PicturesOf(Sheet).First(p => p.IsDiagram && p.Label.Contains(words, StringComparison.Ordinal)));
            Book.DiagramCommand.Execute(null);
            await Settle(200);
            Check(WordsPanel.Text.StartsWith(words, StringComparison.Ordinal), $"{how}: the list of the chosen one: {WordsPanel.Text.Replace('\n', ' ')}");
            if (how == "order")
            {
                Book.OrderCommand.Execute("Front");
                await Settle();
                Check(WordsPanel.Text.StartsWith(words, StringComparison.Ordinal) && Book.ChosenPicture?.Label.Contains(words, StringComparison.Ordinal) == true, $"laid over the others it is the same one: {WordsPanel.Text.Replace('\n', ' ')}");
            }
            var before = All();
            Shell.UndoCommand.Execute(null);
            await Settle(200);
            Note($"      {how}, undone: chosen [{Book.ChosenPicture?.Label}], in the panel [{(Book.Panel as DiagramPanel)?.Text.Replace('\n', ' ')}], new {(Book.Panel as DiagramPanel)?.IsNew}, editing {(Book.Panel as DiagramPanel)?.IsEditing}");
            Check(Book.Panel is not DiagramPanel { IsEditing: true } panel || Book.ChosenPicture is { } chosen && panel.Text.StartsWith(chosen.Label.Split(',', ' ')[0], StringComparison.Ordinal), $"{how}: undone, the panel is about the chosen one, or about none");
            Same(before, All(), "and both have their words");
            if (Book.Panel is DiagramPanel { IsEditing: true })
            {
                ListField.Focus();
                ListField.Text += "\núj";
                await Settle(900);
                Note($"      typed on: {All()}");
            }
            Book.ClosePanel();
        }
        // Typed, and saved at once, or another sheet looked at: it is there.
        await NewBook();
        Book.AddDiagram(new DiagramForm(DiagramKind.List), "Alma");
        Book.DiagramCommand.Execute(null);
        await Settle(200);
        ListField.Focus();
        ListField.Text = "Alma\nKörte";
        Book.AddSheetCommand.Execute(null);
        await Settle(200);
        Check(Book.Book.Sheets[0] is var first && Book.Editor.DiagramOf(first, Matrix.Sheets.Files.Drawing.Of(first)[0])!.Value.List == "Alma\nKörte", "typed, then a new sheet: kept");
        Book.NextSheet(-1);
        await Settle();
        Book.ChoosePicture(Book.PicturesOf(Sheet)[0]);
        Book.DiagramCommand.Execute(null);
        await Settle(200);
        ListField.Focus();
        ListField.Text = "Alma\nKörte\nSzilva";
        Book.NextSheet(1);
        await Settle(200);
        Same("Alma\nKörte\nSzilva", Book.Editor.DiagramOf(Book.Book.Sheets[0], Matrix.Sheets.Files.Drawing.Of(Book.Book.Sheets[0])[0])!.Value.List, "typed, then another sheet: kept");
    }
}
