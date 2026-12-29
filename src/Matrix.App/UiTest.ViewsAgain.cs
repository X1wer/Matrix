// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using System.Xml.Linq;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;
using Matrix.Sheets.UI.Printing;

namespace Matrix.App;

/// <summary>Views in unusual places: nobody writes where nothing is seen, however one gets there. With a random walk (piece 2: MATRIX_SEEDS=&lt;from&gt;-&lt;to&gt;x&lt;steps&gt;).</summary>
internal sealed partial class UiTest
{
    private async Task ViewsAgain()
    {
        var only = Environment.GetEnvironmentVariable("MATRIX_UI_ONLY");
        var all = new[] { AgainUnseen, AgainFuzz, AgainCases, AgainLong, AgainPaper, AgainParts, AgainSmall };
        for (var i = 0; i < all.Length; i++)
        {
            if (only is null || only == (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture))
            {
                await all[i]();
            }
        }
    }

    // ---- 1: commands that write into cells nobody sees ----

    private async Task AgainUnseen()
    {
        foreach (var how in new[] { "paper", "frozen" })
        {
            string one, many;
            async Task Prepare()
            {
                await LongList(60, 8);
                if (how == "paper")
                {
                    Print("A1:C20");
                    Go("A1");
                    Book.LookAtCommand.Execute(ViewKind.Pages);
                }
                else
                {
                    ChangeXml("sheetViews", v =>
                    {
                        var view = v.Elements().First();
                        view.SetAttributeValue("topLeftCell", "A31");
                        view.AddFirst(new XElement(Sheet.Xml.Name.Namespace + "pane", new XAttribute("ySplit", 2), new XAttribute("topLeftCell", "A40"), new XAttribute("activePane", "bottomLeft"), new XAttribute("state", "frozen")));
                    });
                }
                await Settle(200);
            }
            (one, many) = how == "paper" ? ("E40", "E40:F41") : ("E10", "E10:F11");
            void Boxes()
            {
                Do2(() => Book.Editor.Clear(Sheet, [Range(one)]));
                Do2(() => Book.Editor.SetBoxes(Sheet, [Range(one)], true));
                Do2(() => Book.Editor.Tick(Sheet, [Range(one)], true));
                Book.GoTo(one);
            }
            var acts = new (string Name, string At, bool IsBox, Action Do)[]
            {
                ("Delete, one", one, false, () => Grid.Press(Key.Delete, ModifierKeys.None)),
                ("Delete, several", many, false, () => Grid.Press(Key.Delete, ModifierKeys.None)),
                ("Ctrl+D", one, false, () => Grid.Press(Key.D, ModifierKeys.Control)),
                ("Ctrl+R", one, false, () => Grid.Press(Key.R, ModifierKeys.Control)),
                ("Delete all of it", one, false, () => Book.ClearAllCommand.Execute(null)),
                ("Ctrl+minus, the row", one, false, () => Grid.Press(Key.OemMinus, ModifierKeys.Control)),
                ("Alt+=", one, false, () => Grid.Press(Key.OemPlus, ModifierKeys.Alt)),
                ("typing", one, false, () => { Grid.Editor.Begin("x", enterMode: true); }),
                ("paste one into several", many, false, () => { Go("A2"); Book.CopyCommand.Execute(null); Go(many); Book.PasteCommand.Execute(null); }),
                ("Space on a box", one, true, () => Grid.Press(Key.Space, ModifierKeys.None)),
                ("Delete on a box", one, true, () => Grid.Press(Key.Delete, ModifierKeys.None)),
            };
            foreach (var (name, at, isBox, act) in acts)
            {
                await Prepare();
                Book.GoTo(at);
                if (isBox)
                {
                    Boxes();
                }
                await Settle(60);
                Check(!IsActiveSeen, $"{how}: {at} is not seen");
                var before = Cells2();
                Shell.ShowToast("-");
                act();
                await Settle(100);
                Check(Cells2() == before, $"{how}, {name} at {at}: nothing changes where nobody sees it; toast: {Shell.Toast}");
                if (Grid.Editor.Session is not null)
                {
                    Grid.Editor.Cancel();
                }
            }
        }
    }

    private string Cells2() => string.Join('|', Sheet.Cells.In(Area.Whole).Select(c => $"{c.Row},{c.Col}={c.Cell.Constant}{c.Cell.Formula?.ToString()}"));

    // ---- 2: anything in any order ----

    private async Task AgainFuzz()
    {
        var spec = Environment.GetEnvironmentVariable("MATRIX_SEEDS") ?? "1-3x60";
        var steps = int.Parse(spec.Split('x')[1]);
        var (from, to) = (int.Parse(spec.Split('x')[0].Split('-')[0]), int.Parse(spec.Split('x')[0].Split('-')[1]));
        for (var seed = from; seed <= to; seed++)
        {
            await AgainRun(seed, steps);
        }
    }

    private async Task AgainRun(int seed, int steps)
    {
        var random = new Random(seed);
        await LongList(random.Next(3) switch { 0 => 30, 1 => 120, _ => 300 }, random.Next(3, 16));
        var log = new List<string>();
        var bad = 0;
        string State2() => Sheet.Xml + "\n" + Cells2() + "\n" + string.Join(";", Sheet.Merges.Select(m => A1.Range(m))) + string.Join(";", Sheet.Cells.Rows().Where(r => r.Data.Props.Hidden || r.Data.Props.Height is not null).Select(r => $"{r.Row}:{r.Data.Props.Height}{r.Data.Props.Hidden}")) + string.Join(";", Sheet.Columns.Select(c => $"{c.First}-{c.Last}:{c.Width}{c.Hidden}")) + string.Join(";", Book.Book.Names.Select(n => n.Name + n.Text));
        var first = State2();
        void Wrong(string what)
        {
            if (bad++ < 4)
            {
                Check(false, $"seed {seed}, step {log.Count}: {what}\n         last: {string.Join(" > ", log.TakeLast(14))}");
            }
        }
        int R(int n) => random.Next(n);
        T Any<T>(params T[] of) => of[random.Next(of.Length)];
        string Rows(int most = 130) => R(most) is var a && a + 1 is var first ? $"{first}:{first + R(6)}" : "";
        var keys = new[] { Key.Up, Key.Down, Key.Left, Key.Right, Key.PageDown, Key.PageUp, Key.Home, Key.End, Key.Enter, Key.Tab };
        for (var i = 0; i < steps && bad < 4; i++)
        {
            var watch = Stopwatch.StartNew();
            var isKey = false;
            string what;
            try
            {
                switch (R(34))
                {
                    case 0: { var k = Any(ViewKind.Normal, ViewKind.Breaks, ViewKind.Pages, ViewKind.Pages); what = "look " + k; Book.LookAtCommand.Execute(k); break; }
                    case 1: { var k = Any("rows", "cols", "both", "none"); what = "cut " + k; Book.CutWindowCommand.Execute(k); break; }
                    case 2: { var k = Any("up", "down", "left", "right"); what = "move cut " + k; if (Book.IsWindowCut) { Book.CutWindowCommand.Execute(k); } break; }
                    case 3: { var k = Any("row", "col", "here", "none"); what = "freeze " + k; Book.FreezeCommand.Execute(k); break; }
                    case 4: { var r = Rows(); what = "hide rows " + r; var at = Book.Place.Active; Go("A" + r.Replace(":", ":B")); Book.HideCommand.Execute("hideRows"); Book.Place.Go(at.Row, at.Col); break; }
                    case 5: { var c = R(12); what = "hide col " + A1.Col(c); var at = Book.Place.Active; Go(A1.Col(c) + "1"); Book.HideCommand.Execute("hideCols"); Book.Place.Go(at.Row, at.Col); break; }
                    case 6: { what = "show all rows"; var at = Book.Place.Active; Book.Place.Select(Area.Whole); Book.HideCommand.Execute("showRows"); Book.HideCommand.Execute("showCols"); Book.Place.Go(at.Row, at.Col); break; }
                    case 7: { var r = R(100); what = "insert rows at " + (r + 1); Do2(() => Book.Editor.InsertRows(Sheet, r, 1 + R(3))); break; }
                    case 8: { var r = R(100); what = "delete rows at " + (r + 1); Do2(() => Book.Editor.DeleteRows(Sheet, r, 1 + R(3))); break; }
                    case 9: what = "undo"; if (Book.Book.History.CanUndo && Book.Book.History.UndoName != "undo.type") { Shell.UndoCommand.Execute(null); } break;
                    case 10: what = "redo"; if (Book.Book.History.CanRedo) { Shell.RedoCommand.Execute(null); } break;
                    case 11: { var a = Any("A1:C20", "B5:E60", "A1:H200", "C3:D9"); what = "print area " + a; if (R(3) == 0) { Print("A1:C20", "E70:G90"); what += "+"; } else { Print(a); } break; }
                    case 12: { what = "no print area"; Book.PrintAreaCommand.Execute(false); break; }
                    case 13: { var p = PageSettings.Of(Sheet); var q = R(7) switch { 0 => p with { TitleRows = (0, R(4)) }, 1 => p with { TitleCols = (0, R(2)) }, 2 => p with { Center = !p.Center, CenterDown = !p.CenterDown }, 3 => p with { Headings = !p.Headings }, 4 => p with { Scale = Any(50, 100, 150) }, 5 => p with { TitleRows = null, TitleCols = null }, _ => p with { Landscape = !p.Landscape } }; what = "page"; Do2(() => Book.Editor.SetPage(Sheet, q)); break; }
                    case 14: { var z = Any(0.5, 0.75, 1, 1.5, 2.5); what = "zoom " + z; Book.Zoom = z; break; }
                    case 15: { (_window.Width, _window.Height) = Any((1380.0, 880.0), (700.0, 520.0), (1000.0, 640.0)); what = $"window {_window.Width}"; break; }
                    case 16: { what = "next part"; View.FocusSheet(); View.NextPart(R(2) == 0); View.FocusSheet(); break; }
                    case 17: { var edges = Book.PagesNow(Sheet); var rows = R(2) == 0; var all = (rows ? edges?.MovableRows : edges?.MovableCols)?.ToList() ?? []; what = "break"; if (all.Count > 0) { var f = all[R(all.Count)]; var t = Math.Max(1, f + R(20) - 10); what = $"break {(rows ? "row" : "col")} {f}->{t}"; Book.MoveBreak(rows, f, t); } break; }
                    case 18: { var r = R(80); what = "scroll " + r; Grid.ScrollPart(true, R(2), r); break; }
                    case 20: { var p = PageSettings.Of(Sheet); var q = R(8) switch { 0 => p with { FitWidth = true, Wide = 1 + R(2), FitHeight = false }, 1 => p with { FitWidth = false, FitHeight = true, Tall = 1 + R(3) }, 2 => p with { FitWidth = true, FitHeight = true, Wide = 1, Tall = 1 }, 3 => p with { FitWidth = false, FitHeight = false }, 4 => p with { Top = R(4), Bottom = R(3) }, 5 => p with { Left = R(3), Right = R(2) }, 6 => p with { OverThenDown = !p.OverThenDown }, _ => p with { Paper = Any(9, 11, 8), TitleRows = (2, 3) } }; what = "page2 " + (q.FitWidth, q.FitHeight, q.Top, q.Left, q.OverThenDown, q.Paper); Do2(() => Book.Editor.SetPage(Sheet, q)); break; }
                    case 21: { var r = R(60); var h = Any(5.0, 60, 200, 409); what = $"height {r + 1}={h}"; Book.SetHeight((r, r), h); break; }
                    case 22: { var c = R(10); var w = Any(1.0, 30, 90, 200); what = $"width {A1.Col(c)}={w}"; Book.SetWidth((c, c), w); break; }
                    case 23: { var a = new Area(R(60), R(6), 0, 0); a = a with { Row2 = a.Row1 + R(12), Col2 = a.Col1 + R(4) }; what = "merge " + A1.Range(a); Do2(() => { if (Sheet.FilterArea is null) { Book.Editor.Merge(Sheet, a, false); } }); break; }
                    case 24: { var k = keys[R(4)]; what = "Shift " + k; Grid.Press(k, ModifierKeys.Shift); break; }
                    case 25: { what = "group rows"; Do2(() => Book.Editor.HideRows(Sheet, 200, 210, true)); break; }
                    case 19: { var on = Sheet.FilterArea is null; what = "filter " + on; Do2(() => Book.Editor.ToggleFilter(Sheet, Range("A1:C20"))); break; }
                    default: { var k = keys[R(keys.Length)]; var m = Any(ModifierKeys.None, ModifierKeys.None, ModifierKeys.None, ModifierKeys.Control); if (m == ModifierKeys.Control && k is Key.PageDown or Key.PageUp or Key.Enter or Key.Tab) { m = ModifierKeys.None; } what = $"{m} {k}"; Grid.Press(k, m); isKey = true; break; }
                }
            }
            catch (Exception e)
            {
                Wrong("exception " + e);
                break;
            }
            log.Add(what);
            var ms = watch.ElapsedMilliseconds;
            await Settle(5);
            log[^1] += "[" + Name(Book.Place.Active) + "]";
            if (ms > 1500)
            {
                Wrong($"took {ms} ms");
            }
            if (host.UnexpectedErrors > 0)
            {
                Wrong("an unexpected error");
                break;
            }
            // The sheet can be seen at all.
            if (Grid.PlacesSeen == 0)
            {
                await Task.Delay(500);
                await Settle(50);
            }
            if (Grid.PlacesSeen == 0)
            {
                if (!(Grid.PlaceOf(true, 1) is var (f3, t3) && t3 - f3 < 60 || Grid.PlaceOf(false, 1) is var (f4, t4) && t4 - f4 < 120))
                {
                    Wrong($"nothing is seen; view {Book.ShownAs}, area {PageSettings.Of(Sheet).PrintArea}, top {Book.Place.Top} left {Book.Place.Left}, pages {Book.EdgesOf(Sheet).Pages?.Count}; rows {Grid.PlaceOf(true, 1)} cols {Grid.PlaceOf(false, 1)} size {Grid.RenderSize} zoom {Book.Zoom} cell zoom {Grid.CellZoom} papers {string.Join(" ", Grid.PapersInParts.Take(3))} cut {Sheet.Cut} row1 {Grid.Metrics.RowHeight(0)} colB {Grid.Metrics.ColWidth(1)} colA {Grid.Metrics.ColWidth(0)} {PageSettings.Of(Sheet)}");
                }
                continue;
            }
            var held = Grid.PlaceOf(true, 1) is var (f1, t1) && t1 - f1 < 60 || Grid.PlaceOf(false, 1) is var (f2, t2) && t2 - f2 < 120;
            if (isKey && !held && !IsActiveSeen && Book.Place.Area.Count == 1)
            {
                Wrong($"after a key the active cell {Name(Book.Place.Active)} is not seen; view {Book.ShownAs}, cut {Sheet.Cut}, frozen {Sheet.FrozenRows},{Sheet.FrozenCols}, zoom {Book.Zoom}, area {PageSettings.Of(Sheet).PrintArea}, top {Book.Place.Top} left {Book.Place.Left}, hidden {Sheet.Cells.Props(Book.Place.Active.Row).Hidden}");
            }
            if (Book.ShownAs == ViewKind.Pages)
            {
                var wrong = AgainPapers();
                if (wrong.Count > 0)
                {
                    await Task.Delay(500);
                    await Settle(50);
                    wrong = AgainPapers();
                    if (wrong.Count > 0)
                    {
                        Wrong("not as printed: " + string.Join("; ", wrong.Take(3)) + $" zoom {Book.Zoom}, cut {Sheet.Cut}, {PageSettings.Of(Sheet)}");
                    }
                }
            }
            if (isKey && IsActiveSeen && R(3) == 0)
            {
                var at = Book.Place.Active;
                var text = "t" + i;
                if (Grid.Editor.Begin(text, enterMode: true))
                {
                    if (!Grid.Editor.OnKey(Any(Key.Enter, Key.Tab), ModifierKeys.None) || Grid.Editor.Session is not null)
                    {
                        Grid.Editor.Cancel();
                    }
                    else if (Book.Editor.Shown(Sheet, at.Row, at.Col) != text)
                    {
                        Wrong($"typed into {Name(at)}: {Book.Editor.Shown(Sheet, at.Row, at.Col)}");
                    }
                    log.Add("type");
                    await Settle(5);
                }
                else
                {
                    Wrong($"nothing could be typed into {Name(at)}, which is seen: {Shell.Toast}");
                }
            }
            if (i % 7 == 0)
            {
                var again = XlsxReader.Read(Book.Write(Path.Combine(OutDir, "x.xlsx")), Book.Book.Culture).Sheets[0];
                var s = Sheet;
                string Of(Sheet x) => $"{x.ViewAs} {x.FrozenRows},{x.FrozenCols} from {x.FrozenFrom} breaks {string.Join(",", PageBreaks.Of(x).Rows)}|{string.Join(",", PageBreaks.Of(x).Cols)} {x.Cut is null}";
                if (Of(s) != Of(again) || PageSettings.Of(s) != PageSettings.Of(again))
                {
                    Wrong($"saved and opened: {Of(s)} became {Of(again)}");
                }
                if (s.Cut is { } a && again.Cut is { } b && (Math.Abs(a.Down - b.Down) > 6 || Math.Abs(a.Across - b.Across) > 6))
                {
                    Wrong($"the cut moved in the file: {a} {b}");
                }
                var place = new SheetPlace(again);
                if (s.Cut is not null && (place.First(true, 1), place.First(false, 1), s.Cut.Down > 0 ? place.First(true, 0) : 0, s.Cut.Across > 0 ? place.First(false, 0) : 0) != (Book.Place.First(true, 1), Book.Place.First(false, 1), s.Cut.Down > 0 ? Book.Place.First(true, 0) : 0, s.Cut.Across > 0 ? Book.Place.First(false, 0) : 0))
                {
                    Wrong($"the parts begin elsewhere: {place.First(true, 0)},{place.First(false, 0)} {place.First(true, 1)},{place.First(false, 1)} instead of {Book.Place.First(true, 0)},{Book.Place.First(false, 0)} {Book.Place.First(true, 1)},{Book.Place.First(false, 1)}");
                }
                if (place.Active != Book.Place.Active || Math.Abs(place.Zoom - Book.Place.Zoom) > 0.006 || !(s.Cut is not null) && (place.Top, place.Left) != (Book.Place.Top, Book.Place.Left))
                {
                    Wrong($"another place: {place.Active} {place.Top},{place.Left} {place.Zoom} instead of {Book.Place.Active} {Book.Place.Top},{Book.Place.Left} {Book.Place.Zoom}");
                }
            }
        }
        var last = State2();
        var undone = 0;
        while (Book.Book.History.CanUndo && State2() != first && undone < 400)
        {
            Shell.UndoCommand.Execute(null);
            undone++;
        }
        await Settle(20);
        if (State2() != first)
        {
            Wrong("undone it is not what it was");
        }
        for (; undone > 0; undone--)
        {
            Shell.RedoCommand.Execute(null);
        }
        await Settle(20);
        if (State2() != last)
        {
            var (x, y) = (State2(), last);
            var d = Enumerable.Range(0, Math.Min(x.Length, y.Length)).FirstOrDefault(i => x[i] != y[i]);
            Wrong($"done again it is not what it was: {x.Substring(Math.Max(0, d - 80), Math.Min(200, x.Length - Math.Max(0, d - 80)))} ///// {y.Substring(Math.Max(0, d - 80), Math.Min(200, y.Length - Math.Max(0, d - 80)))}");
        }
        Check(host.UnexpectedErrors == 0, $"seed {seed} went through");
    }

    private void Do2(Action act) => Book.Do(act);

    /// <summary>As <see cref="PapersAreRight"/>, for every part of the window.</summary>
    private List<string> AgainPapers()
    {
        var pages = new SheetPages(Sheet, PageSettings.Of(Sheet), Book.PicturesOf(Sheet), "", DateTime.Now);
        var wrong = new List<string>();
        foreach (var (number, paper, part) in Grid.PapersInParts.Where(p => p.Number is not null))
        {
            var seenPart = Rect.Inflate(part, -3, -3);
            if (number!.Value >= pages.Pages.Count)
            {
                wrong.Add($"page {number + 1} is not printed");
                continue;
            }
            foreach (var (row, col, at) in pages.CornersOn(number!.Value))
            {
                var there = new Point(paper.X + (at.X * Book.Zoom), paper.Y + (at.Y * Book.Zoom));
                if (seenPart.IsEmpty || !seenPart.Contains(there))
                {
                    continue;
                }
                if (!Grid.PlacesOf(row, col).Any(r => Rect.Inflate(r, 9, 9).Contains(there)))
                {
                    if (wrong.Count == 0 && Environment.GetEnvironmentVariable("MATRIX_DUMP") is not null)
                    {
                        var seenAt = string.Join(" ", Enumerable.Range(0, 60).Select(i => there.Y - 40 + i).Select(y => $"{y:0}:{Grid.CellAt(new Point(there.X, y))}"));
                        var plan = Book.EdgesOf(Sheet).Plan!;
                        Note($"      DUMP number {number} pages here {string.Join(" ", pages.Pages.Select(q => $"{q.Row1 + 1}-{q.Row2 + 1}x{q.Col1}-{q.Col2}"))} plan {string.Join(" ", Enumerable.Range(0, 4).Select(i => plan.Rows.At(i)))} cols {string.Join(" ", Enumerable.Range(0, 4).Select(i => plan.Cols.At(i)))} edges {string.Join(" ", Book.EdgesOf(Sheet).Pages!.Select(q => $"{q.Row1 + 1}-{q.Row2 + 1}x{q.Col1}-{q.Col2}"))} scale {pages.Scale} {Book.EdgesOf(Sheet).Source!.Scale} extent {pages.Extent.Area} {Book.EdgesOf(Sheet).Source!.Extent.Area}; {seenAt}");
                    }
                    wrong.Add($"page {number + 1}: {A1.Cell(row, col)} expected, {Grid.CellAt(there)?.ToString() ?? "nothing"} seen at {there.X:0},{there.Y:0} paper {paper} part {part}");
                }
            }
        }
        return wrong;
    }

    // ---- 3: single cases ----

    private string AgainState => $"view {Book.ShownAs}, active {Name(Book.Place.Active)}, top {Book.Place.Top + 1}, left {Book.Place.Left + 1}, panes {Grid.PlacesSeen}, seen {IsActiveSeen}";

    private async Task AgainCases()
    {
        // H: the active cell hides.
        await LongList(60, 8);
        Go("B5");
        Book.HideCommand.Execute("hideRows");
        await Settle();
        Note("      after hiding its row: " + AgainState);
        Type("vak");
        await Settle();
        Note($"      typed: B5={Shown("B5")}, B4={Shown("B4")}, B6={Shown("B6")}, {AgainState}");
        await LongList(60, 8);
        Go("B5");
        Book.HideCommand.Execute("hideRows");
        Go("B6");
        Book.GoTo("B5");
        await Settle();
        Type("vak");
        Note($"      by its name: B5={Shown("B5")} {Shell.Toast}");

        // H2: a whole column that has just been hidden, and Enter; and the same with something typed.
        await LongList(60, 8);
        Go("E1");
        Grid.Press(Key.Space, ModifierKeys.Control);
        Book.HideCommand.Execute("hideCols");
        await Settle();
        await Key1(Key.Enter);
        Check(Book.Place.Active.Row < 60, "Enter in a hidden column does not run away: " + AgainState);
        await LongList(60, 8);
        Go("E1");
        Grid.Press(Key.Space, ModifierKeys.Control);
        Book.HideCommand.Execute("hideCols");
        await Settle();
        Type("vakon");
        await Settle();
        Check(Shown("E1") == "Oszlop 5", $"what is typed after hiding a column does not go into it: E1 is {Shown("E1")}; {AgainState}");
        await LongList(60, 8);
        Go("A5");
        Grid.Press(Key.Space, ModifierKeys.Shift);
        Book.HideCommand.Execute("hideRows");
        await Settle();
        Type("vakon");
        await Settle();
        Check(Shown("A5") == "400", $"nor with a row: A5 is {Shown("A5")}; {AgainState}");

        // T1: breaks of both kinds taken away together.
        await LongList(60, 8);
        Go("C20");
        Book.BreakCommand.Execute("row");
        Book.BreakCommand.Execute("col");
        Same("20|C", BreaksNow, "two breaks");
        Go("A1:H60");
        Book.BreakCommand.Execute("none");
        Same("|", BreaksNow, "both are gone");
        Shell.UndoCommand.Execute(null);
        await Settle();
        Same("20|C", BreaksNow, "one undo brings back what one press has taken away");

        // T21: the print area changes while something else is in sight.
        await LongList(200, 8);
        Go("A1:C20");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(200);
        Grid.ScrollPart(true, 1, 120);
        await Settle();
        Book.PrintAreaCommand.Execute(true);
        await Settle(600);
        Check(Grid.PlacesSeen > 0, "with a print area set further up something is still seen: " + AgainState);
        await Shot("r2-area");
        Shell.UndoCommand.Execute(null);
        await Settle(200);
        Grid.ScrollPart(true, 1, 120);
        await Settle();
        Shell.RedoCommand.Execute(null);
        await Settle(600);
        Check(Grid.PlacesSeen > 0, "done again: " + AgainState);
        Grid.ScrollRows(3, 1);
        await Settle();
        Note("      wheel down: " + AgainState);
        Grid.ScrollRows(-3, 1);
        await Settle();
        Note("      wheel up: " + AgainState);
        await Key1(Key.Down);
        Note("      arrow: " + AgainState);

        // Rows deleted below, and columns hidden, so that the part in sight is empty.
        await LongList(200, 8);
        Print("A1:C20", "A150:C200");
        Go("A150");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(200);
        await At("A199");
        Do2(() => Book.Editor.DeleteRows(Sheet, 100, 100));
        await Settle(600);
        Check(Grid.PlacesSeen > 0, "after the rows in sight have gone: " + AgainState + " " + PageSettings.Of(Sheet).PrintArea);

        // T3: everything hidden.
        await LongList(60, 8);
        foreach (var kind in Enum.GetValues<ViewKind>())
        {
            if (Sheet.ViewAs != kind)
            {
                Book.LookAtCommand.Execute(kind);
            }
            await Settle(200);
            Book.Place.Select(Area.Whole, new CellPos(3, 3));
            var w = Stopwatch.StartNew();
            Book.HideCommand.Execute("hideRows");
            await Settle(300);
            Note($"      all rows hidden, {kind}: {w.ElapsedMilliseconds} ms, {AgainState}, zeroHeight {Sheet.RowsHiddenByDefault}");
            foreach (var k in new[] { Key.Down, Key.Up, Key.PageDown, Key.PageUp, Key.End, Key.Home, Key.Enter, Key.Tab })
            {
                w.Restart();
                Grid.Press(k, k is Key.Home or Key.End ? ModifierKeys.Control : ModifierKeys.None);
                await Settle(20);
                if (w.ElapsedMilliseconds > 500)
                {
                    Note($"      {k}: {w.ElapsedMilliseconds} ms");
                }
            }
            Check(host.UnexpectedErrors == 0, "no error");
            Note("      afterwards " + AgainState);
            Shell.ShowToast("-");
            var before = Cells2();
            Grid.Editor.Begin("vak", enterMode: true);
            if (Grid.Editor.Session is not null)
            {
                Grid.Editor.OnKey(Key.Enter, ModifierKeys.None);
            }
            Note($"      typed with everything hidden: {(before == Cells2() ? "same" : "CHANGED")}, toast {Shell.Toast}");
            foreach (var what in new[] { "rows", "cols", "both", "none" })
            {
                Book.CutWindowCommand.Execute(what);
                await Settle(20);
            }
            Book.BreaksCommand.Execute(null);
            await Settle(100);
            Book.ClosePanel();
            Check(host.UnexpectedErrors == 0, "no error with a cut and the panel");
            while (Sheet.Cells.Props(3).Hidden && Book.Book.History.CanUndo)
            {
                Shell.UndoCommand.Execute(null);
            }
            await Settle(100);
            Book.Place.Select(Area.Whole, new CellPos(3, 3));
            Book.HideCommand.Execute("hideCols");
            await Settle(300);
            Note($"      all columns hidden, {kind}: {AgainState}");
            foreach (var k in new[] { Key.Down, Key.Right, Key.PageDown, Key.End, Key.Home, Key.Tab })
            {
                Grid.Press(k, ModifierKeys.None);
                await Settle(10);
            }
            Check(host.UnexpectedErrors == 0, "no error");
            Shell.UndoCommand.Execute(null);
            await Settle(100);
        }

        // T6: a protected sheet.
        await LongList(120, 12);
        Do2(() => Book.Editor.Protect(Sheet, Permissions.None));
        await Settle();
        foreach (var kind in new[] { ViewKind.Breaks, ViewKind.Pages, ViewKind.Normal })
        {
            Book.LookAtCommand.Execute(kind);
            await Settle(100);
            Note($"      protected: {AgainState} toast {Shell.Toast}");
        }
    }

    private async Task AgainLong()
    {
        async Task Timed(string what, Action act)
        {
            var w = Stopwatch.StartNew();
            act();
            var one = w.ElapsedMilliseconds;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Note($"      {what}: {one} ms, drawn after {w.ElapsedMilliseconds} ms; {AgainState}");
        }
        foreach (var kind in Enum.GetValues<ViewKind>())
        {
            await LongList(100, 8);
            if (kind != ViewKind.Normal)
            {
                Book.LookAtCommand.Execute(kind);
            }
            Go("J1");
            await Settle(500);
            await Timed(kind + " Ctrl+Down to the end", () => Grid.Press(Key.Down, ModifierKeys.Control));
            await Timed("Up", () => Grid.Press(Key.Up, ModifierKeys.None));
            await Timed("typed", () => Type("alul"));
            await Timed("typed again", () => Type("alul"));
            await Settle(700);
            await Timed("view after the pages are found anew", () => Grid.Redraw());
            Note($"      used {Sheet.UsedArea}, {Book.ViewText}");
            Shell.UndoCommand.Execute(null);
            Shell.UndoCommand.Execute(null);
            await Settle(700);
            await Timed("Ctrl+Up", () => Grid.Press(Key.Up, ModifierKeys.Control));
            await Timed("Ctrl+Right", () => Grid.Press(Key.Right, ModifierKeys.Control));
            await Timed("Ctrl+Down again", () => Grid.Press(Key.Down, ModifierKeys.Control));
            await Timed("Page Up", () => Grid.Press(Key.PageUp, ModifierKeys.None));
            await Timed("cut in four", () => Book.CutWindowCommand.Execute("both"));
            await Timed("next part", () => { View.FocusSheet(); View.NextPart(true); });
            await Timed("whole", () => Book.CutWindowCommand.Execute("none"));
        }
        // A list right below the most that can be shown as pages, areas and titles.
        await LongList(59_000, 3);
        await Timed("59 000 rows as paper", () => Book.LookAtCommand.Execute(ViewKind.Pages));
        await Settle(300);
        Go("A58000");
        await Timed("to 58 000", () => Grid.BringIntoView(57_999, 0));
        await Timed("typed", () => Type("x"));
        await Settle(800);
        await Timed("moved", () => Grid.Press(Key.Down, ModifierKeys.None));
        await Timed("breaks", () => Book.LookAtCommand.Execute(ViewKind.Breaks));
        await Timed("panel", () => Book.BreaksCommand.Execute(null));
        await Timed("typed", () => Type("x"));
        await Settle(800);
        await Timed("moved", () => Grid.Press(Key.Down, ModifierKeys.None));
        Book.ClosePanel();
        Go("A1:A5");
        Print("A1:C20", "A50000:C50010");
        await Timed("paper with two areas far apart", () => Book.LookAtCommand.Execute(ViewKind.Pages));
        await At("A20");
        await Timed("Down over the gap", () => Grid.Press(Key.Down, ModifierKeys.None));
        await Timed("Up over the gap", () => Grid.Press(Key.Up, ModifierKeys.None));
        await At("A50000");
        await Timed("wheel up over the gap", () => { for (var i = 0; i < 10; i++) { Grid.ScrollRows(-3, 1); } });
        await Timed("wheel down over the gap", () => { for (var i = 0; i < 10; i++) { Grid.ScrollRows(3, 1); } });
    }

    // ---- 5: paper with areas, titles and hidden lines ----

    private async Task AgainPaper()
    {
        // E: a title row that is repeated above the second area.
        await LongList(130, 10);
        Print("A1:C20", "E70:G90");
        Do2(() => Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { TitleRows = (0, 1) }));
        Go("E70");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(300);
        await At("E70");
        Note("      before: " + AgainState);
        await Shot("r2-titles");
        await Key1(Key.Up);
        await Shot("r2-titles-up");
        Note("      Up from E70: " + AgainState);
        var at = Name(Book.Place.Active);
        var (before, seen) = (Shown(at), IsActiveSeen);
        Check(IsActiveSeen, "the arrow leads to a cell that is seen: " + at);
        Type("vakon");
        await Settle();
        Note($"      afterwards {AgainState}, toast {Shell.Toast}");
        Check(seen || Shown(at) == before, $"nothing is written where nothing is seen: {at} was {before}, is {Shown(at)}");

        // The mouse on the repeated row above the second area, and typing.
        await LongList(130, 10);
        Print("A1:C20", "E70:G90");
        Do2(() => Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { TitleRows = (0, 1) }));
        Go("E70");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(300);
        await At("E70");
        Tap(MiddleOf(Grid.PlacesOf(1, 4)[0]));
        await Settle();
        Note("      a click on E2 above E70: " + AgainState);
        Shell.ShowToast("-");
        if (Grid.Editor.Begin("felul", enterMode: true))
        {
            await Settle();
            Check(IsActiveSeen, "what is typed into a repeated row is seen while it is typed: " + AgainState);
            Grid.Editor.Cancel();
        }
        else
        {
            Note("      refused: " + Shell.Toast);
        }

        // Whole columns are printed, and the list is to go on.
        await LongList(60, 8);
        Go("A:C");
        Book.PrintAreaCommand.Execute(true);
        Go("B60");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(300);
        await At("B60");
        Shell.ShowToast("-");
        Type("1");
        await Settle();
        Note($"      printed: {PageSettings.Of(Sheet).PrintArea}; Enter after the last filled row: {AgainState}, toast {Shell.Toast}");

        // The same with columns repeated at the left.
        await LongList(130, 30);
        Print("A1:C20", "L30:N50");
        Do2(() => Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { TitleCols = (0, 0) }));
        Go("L30");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(300);
        await At("L35");
        await Key1(Key.Left);
        Note("      Left from L35: " + AgainState);
        at = Name(Book.Place.Active);
        (before, seen) = (Shown(at), IsActiveSeen);
        Type("vakon");
        await Settle();
        Check(seen || Shown(at) == before, $"the same sideways: {at} was {before}, is {Shown(at)}");

        // C: the last column of what is printed is hidden.
        await LongList(60, 8);
        Print("C3:D9");
        Go("D4");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(300);
        Go("D4");
        Book.HideCommand.Execute("hideCols");
        await Settle(600);
        await Key1(Key.Right);
        Note("      Right from the hidden D4: " + AgainState);
        Check(IsActiveSeen, "the arrow leads to a cell that is seen: " + Name(Book.Place.Active));
        await LongList(60, 8);
        Print("C3:D9");
        Go("C9");
        Book.LookAtCommand.Execute(ViewKind.Pages);
        await Settle(300);
        Go("C9");
        Book.HideCommand.Execute("hideRows");
        await Settle(600);
        await Key1(Key.Enter);
        Note("      Enter from the hidden C9: " + AgainState);
        Check(IsActiveSeen, "the same with rows and Enter: " + Name(Book.Place.Active));

        // Everything at once by a name, and the keyboard.
        foreach (var (key, mods) in new[] { (Key.Home, ModifierKeys.None), (Key.End, ModifierKeys.None), (Key.Home, ModifierKeys.Control), (Key.End, ModifierKeys.Control), (Key.PageDown, ModifierKeys.None), (Key.PageUp, ModifierKeys.None), (Key.PageDown, ModifierKeys.Alt), (Key.PageUp, ModifierKeys.Alt), (Key.Left, ModifierKeys.None), (Key.Right, ModifierKeys.None), (Key.Up, ModifierKeys.None), (Key.Down, ModifierKeys.None), (Key.Down, ModifierKeys.Control), (Key.Up, ModifierKeys.Control), (Key.Enter, ModifierKeys.None), (Key.Tab, ModifierKeys.None) })
        {
            await LongList(60, 8);
            Print("C3:D9");
            Book.LookAtCommand.Execute(ViewKind.Pages);
            await Settle(200);
            Book.GoTo("G40");
            await Settle(50);
            await Key1(key, mods);
            Check(IsActiveSeen, $"{mods} {key} from an unseen cell leads to {Name(Book.Place.Active)}");
        }
    }

    // ---- 6: two parts of the window, and what is drawn in both ----

    private byte[] AgainPiece(Rect r)
    {
        var picture = Seen(Grid);
        var s = picture.DpiX / 96;
        var (w, h) = ((int)(r.Width * s), (int)(r.Height * s));
        var all = new byte[w * h * 4];
        picture.CopyPixels(new Int32Rect((int)(r.X * s), (int)(r.Y * s), w, h), all, w * 4, 0);
        return all;
    }

    private async Task AgainParts()
    {
        await LongList(120, 6);
        Go("A3:A6");
        Book.GroupCommand.Execute(null);
        await Settle(300);
        Note($"      groups {Sheet.RowOutline.Depth}, panel {Book.Panel?.GetType().Name}");
        if (Sheet.RowOutline.Depth == 0)
        {
            Do2(() => Book.Editor.Group(Sheet, true, 2, 5));
            await Settle();
        }
        Book.ClosePanel();
        Go("A1");
        Book.CutWindowCommand.Execute("rows");
        await Settle(200);
        Grid.ScrollPart(true, 1, 0);
        await Settle(200);
        await Shot("r2-groups");
        var g = Sheet.RowOutline.Groups.First();
        var first = Grid.FoldButton(g)!.Value;
        var places = Grid.PlacesOf(g.Summary, 0);
        Check(places.Count == 2, "the row with the button is seen in both parts");
        var second = first with { Y = places[1].Y + (first.Y - places[0].Y) };
        Check(AgainPiece(Rect.Inflate(first, -3, -3)).SequenceEqual(AgainPiece(Rect.Inflate(second, -3, -3))), "the button that folds a group is drawn in the lower part as well");

        // Several sheets together: what is about the window is refused, and nothing is left half done.
        await LongList(120, 12);
        Book.AddSheetCommand.Execute(null);
        await Settle();
        Book.Show(Book.Book.Sheets[0]);
        Book.ToggleTogether(Book.Book.Sheets[1]);
        await Settle(200);
        Check(Book.IsTogether, "two sheets together");
        var (xml, at) = (string.Join("", Book.Book.Sheets.Select(s => s.Xml)), Book.Book.History.Position);
        foreach (var (what, act) in new (string, Action)[] { ("breaks", () => Book.LookAtCommand.Execute(ViewKind.Breaks)), ("paper", () => Book.LookAtCommand.Execute(ViewKind.Pages)), ("cut", () => Book.CutWindowCommand.Execute("both")), ("move", () => Book.MoveBreak(true, Book.PagesNow(Sheet)!.MovableRows.Min(), 20)), ("panel", () => Book.BreaksCommand.Execute(null)) })
        {
            Shell.ShowToast("-");
            act();
            await Settle(150);
            Check(xml == string.Join("", Book.Book.Sheets.Select(s => s.Xml)) && at == Book.Book.History.Position && Shell.Toast != "-" && host.UnexpectedErrors == 0, $"together, {what}: refused and said: {Shell.Toast}, zoom {Book.Zoom}, {AgainState}");
        }
    }

    // ---- 7: paper that is printed smaller ----

    private async Task AgainSmall()
    {
        foreach (var scale in new[] { 100, 85, 70, 60, 50, 45, 40, 35, 30, 25, 20 })
        {
            await LongList(400, 6);
            Book.Editor.SetPage(Sheet, PageSettings.Of(Sheet) with { Scale = scale });
            Book.LookAtCommand.Execute(ViewKind.Pages);
            Book.Zoom = 1;
            await Settle(500);
            var pages = new SheetPages(Sheet, PageSettings.Of(Sheet), Book.PicturesOf(Sheet), "", DateTime.Now);
            var last = pages.Pages[0].Row2;
            Grid.ScrollTo(Math.Max(0, last - 12), 0);
            await Settle();
            var at = pages.CornersOn(0).Last(c => c.Row == last);
            var paper = Grid.PapersSeen.First(p => p.Number == 0).Paper;
            var there = paper.Y + at.At.Y;
            var seen = Grid.PlacesOf(at.Row, 0)[0];
            var off = seen.Y + (seen.Height / 2) - there;
            Check(Math.Abs(off) < Math.Max(2, seen.Height / 2), $"printed at {scale}%: row {last + 1}, the last of the first page, lies {off:0.0} pixels from where it is printed; a row is {seen.Height:0.0} high");
        }
    }
}
