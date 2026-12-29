// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI;

/// <summary>Notes, links and pictures, and cells put in and taken out.</summary>
public sealed partial class WorkbookViewModel
{
    public ICommand InsertCellsCommand { get; private set; } = null!;

    public ICommand DeleteCellsCommand { get; private set; } = null!;

    public ICommand NoteCommand { get; private set; } = null!;

    public ICommand DeleteNoteCommand { get; private set; } = null!;

    public ICommand NextNoteCommand { get; private set; } = null!;

    public ICommand LinkCommand { get; private set; } = null!;

    public ICommand OpenLinkCommand { get; private set; } = null!;

    public ICommand DeleteLinkCommand { get; private set; } = null!;

    public ICommand PicturesCommand { get; private set; } = null!;

    public ICommand AddPictureCommand { get; private set; } = null!;

    public ICommand SizePictureCommand { get; private set; } = null!;

    public ICommand DeletePictureCommand { get; private set; } = null!;

    public ICommand CopyPictureCommand { get; private set; } = null!;

    /// <summary>Shows the chosen chart in the whole window.</summary>
    public ICommand EnlargeCommand { get; private set; } = null!;

    private void MakeObjectCommands()
    {
        RelayCommand On(Action a) => new(a, () => IsWorksheet);
        InsertCellsCommand = new RelayCommand(down => DoEach(sheet => Editor.InsertCells(sheet, Place.Area, (bool)down!)), _ => IsWorksheet);
        DeleteCellsCommand = new RelayCommand(up =>
        {
            if (IsOutOfSight(all: true))
            {
                return;
            }
            var a = Place.Area;
            if (a.IsWholeRows)
            {
                // That is what deleting rows is.
                DeleteRowsCommand.Execute(null);
                return;
            }
            ReplaceOnEach([a], sheet => Editor.DeleteCells(sheet, a, (bool)up!), loses: Loses.Contents | Loses.Notes | ((bool)up! && !a.IsWholeCols ? 0 : Loses.HiddenToo));
        }, _ => IsWorksheet);

        NoteCommand = On(() => Open(new NotePanel(this)));
        DeleteNoteCommand = new RelayCommand(() => Do(() => Editor.DeleteNotes(Sheet, Place.Areas)), () => CurrentNote is not null);
        NextNoteCommand = new RelayCommand(by => GoToNote((int)by!), _ => IsWorksheet && !_sheet.Notes.IsEmpty);

        LinkCommand = On(() => Open(new LinkPanel(this)));
        OpenLinkCommand = new AsyncCommand(FollowLinkAsync, () => CurrentLink is not null);
        DeleteLinkCommand = new RelayCommand(() => Do(() => Editor.DeleteLinks(Sheet, Place.Areas)), () => IsWorksheet && _sheet.Links.At(Place.Active.Row, Place.Active.Col) is not null);

        PicturesCommand = On(() => Open(new PicturesPanel(this)));
        AddPictureCommand = On(AddPictureFromFile);
        SizePictureCommand = new RelayCommand(by => SizePicture((int)by! > 0 ? 1.1 : 1 / 1.1), _ => ChosenPicture is not null);
        DeletePictureCommand = new RelayCommand(DeletePicture, () => ChosenPicture is not null);
        EnlargeCommand = new RelayCommand(() =>
        {
            if (FinishTyping() && ChosenPicture is { Chart: not null } chart)
            {
                Shell.Show(new Charts.ChartPage(this, chart));
            }
        }, () => ChosenPicture?.Chart is not null);
        CopyPictureCommand = new RelayCommand(cut => CopyPicture(ChosenPicture!, (bool)cut!), _ => ChosenPicture is { Image: not null } or { Chart: not null } or { IsShape: true });
        MakeShapeCommands();
        MakeWordCommands();
        MakeChartCommands();
    }

    // ---- Notes ----

    /// <summary>The note of the active cell.</summary>
    public Note? CurrentNote => IsWorksheet && Editor.Owner(_sheet, Place.Active) is var at ? _sheet.Notes.At(at.Row, at.Col) : null;

    /// <summary>Who wrote a part of a conversation, and when.</summary>
    internal string RemarkHead(Remark r) => string.Join(", ", ((string?[])[r.Author.Length > 0 ? r.Author : Loc.Get("Note_Someone"), r.Time?.ToString("d", Book.Culture)]).Where(t => t is not null));

    private void GoToNote(int by)
    {
        if (!FinishTyping())
        {
            return;
        }
        var all = _sheet.Notes.All.Select(n => n.At).ToList();
        if (all.Count == 0)
        {
            return;
        }
        var here = Editor.Owner(_sheet, Place.Active);
        var next = by > 0 ? all.FindIndex(p => (p.Row, p.Col).CompareTo((here.Row, here.Col)) > 0) : all.FindLastIndex(p => (p.Row, p.Col).CompareTo((here.Row, here.Col)) < 0);
        var at = all[next >= 0 ? next : by > 0 ? 0 : ^1];
        Place.Go(at.Row, at.Col);
        Reveal?.Invoke();
    }

    // ---- Links ----

    /// <summary>The link of the active cell, its own or that of its formula.</summary>
    public Link? CurrentLink => IsWorksheet ? Editor.LinkAt(_sheet, Place.Active) : null;

    /// <summary>
    /// Goes where the link of the active cell leads. A place in the workbook is shown at once. For an address outside the
    /// whole of it is shown, and the user decides; files and programs are never opened.
    /// </summary>
    public async Task FollowLinkAsync()
    {
        if (!FinishTyping() || CurrentLink is not { } link || Shell.HasDialog)
        {
            return;
        }
        if (link.Address is null)
        {
            if (Editor.FindPlace(link.Place ?? "", _sheet) is { } there)
            {
                GoTo(there.Sheet, there.Area);
            }
            else
            {
                Shell.ShowToast(Loc.F("Link_NoPlace", LinkTarget.Readable(link.Place ?? "", 80)));
            }
            return;
        }
        await FollowAsync(link.Target);
    }

    /// <summary>Shows a whole address outside of the workbook and asks before the browser or the mail program opens it.</summary>
    private async Task FollowAsync(string address)
    {
        if (LinkTarget.From(address) is not { } target)
        {
            await Shell.TellAsync(Loc.Get("Link_RefusedTitle"), Loc.F("Link_RefusedText", LinkTarget.Readable(address, 400)));
            return;
        }
        var answer = await Shell.AskAsync(Loc.Get(target.IsMail ? "Link_MailTitle" : "Link_WebTitle"), Loc.F(target.IsMail ? "Link_MailText" : "Link_WebText", target.Address, target.Host), [Loc.Get(target.IsMail ? "Link_MailGo" : "Link_WebGo")]);
        if (answer == 0 && !Shell.Host.Opener.Open(target.Address))
        {
            Shell.ShowToast(Loc.Get("Link_Failed"));
        }
    }

    // ---- Pictures ----

    private (Sheet Sheet, int Index, string Name)? _chosen;
    private Area _chosenAt;

    /// <summary>The drawing that has been clicked and can be moved.</summary>
    public PictureInfo? ChosenPicture => _chosen is { } c && c.Sheet == _sheet ? PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == c.Index && Editor.IsSameName(p.Name, c.Name)) : null;

    /// <param name="picture">The drawing, or null for none.</param>
    /// <param name="gone">The one chosen so far is no longer there, so nothing that was typed about it can be kept.</param>
    public void ChoosePicture(PictureInfo? picture, bool gone = false)
    {
        var now = picture is null ? ((Sheet, int, string)?)null : (_sheet, picture.Drawing.Index, picture.Name);
        if (now == _chosen)
        {
            return;
        }
        if (!gone)
        {
            if (Panel is PicturesPanel or ChartPanel or SlicerPanel or ShapePanel or DiagramPanel)
            {
                Panel.Commit();
            }
        }
        _chosen = now;
        _chosenAt = Place.Area;
        _view?.Grid.RedrawOverlay();
        PictureChosen?.Invoke();
    }

    public event Action? PictureChosen;

    /// <summary>Scrolls to the chosen drawing when it cannot be seen.</summary>
    public void RevealPicture()
    {
        if (ChosenPicture is { } p && _view is not null && _view.Grid.RectOf(p) is null)
        {
            var at = p.Drawing.IsAbsolute ? _view.Grid.Room.PlaceOf(_view.Grid.Room.RectOf(p.Drawing)).From : p.Drawing.From;
            _view.Grid.ScrollTo(at.Row, at.Col);
        }
    }

    internal void PlacePicture(PictureInfo picture, Rect to, bool resized)
    {
        // A turned shape may look out of the sheet already: it is not pushed back sideways when it is moved down.
        var room = SheetView.Grid.Room;
        var place = room.PlaceOf(to, mayLookOut: to.X < 0 || to.Y < 0);
        if (Do(() => Editor.PlaceDrawing(Sheet, picture.Drawing, place, resized)))
        {
            _view?.Grid.RedrawOverlay();
        }
    }

    internal void MovePicture(double right, double down)
    {
        if (ChosenPicture is not { } p)
        {
            return;
        }
        var r = SheetView.Grid.Room.RectOf(p.Drawing);
        var to = r with { X = Math.Max(Math.Min(0, r.X), r.X + right), Y = Math.Max(Math.Min(0, r.Y), r.Y + down) };
        if (to != r)
        {
            PlacePicture(p, to, false);
            RevealPicture();
        }
    }

    private void SizePicture(double by)
    {
        if (ChosenPicture is { Shape.Part.IsLine: true } line && SheetView.Grid.Room.RectOf(line.Drawing) is var l && Math.Max(l.Width, l.Height) * by is >= 8 and <= 10_000)
        {
            // A line may have no height at all.
            PlacePicture(line, l with { Width = l.Width * by, Height = l.Height * by }, true);
            return;
        }
        if (ChosenPicture is { } p && SheetView.Grid.Room.RectOf(p.Drawing) is { Width: > 0, Height: > 0 } r && r.Width * by is >= 8 and <= 10_000 && r.Height * by is >= 8 and <= 10_000)
        {
            PlacePicture(p, r with { Width = r.Width * by, Height = r.Height * by }, true);
        }
    }

    private void DeletePicture()
    {
        if (ChosenPicture is { } p && Do(() => Editor.DeleteDrawing(Sheet, p.Drawing)))
        {
            ChoosePicture(null);
        }
    }

    /// <summary>Lays a picture at the active cell, no larger than what can be overlooked, and chooses it.</summary>
    private bool AddPicture(byte[]? bytes)
    {
        const double Widest = 520, Highest = 400;
        if (bytes is null || PictureFile.Read(bytes) is not { } picture)
        {
            Shell.ShowToast(Loc.Get("Picture_Unreadable"));
            return false;
        }
        var by = Math.Min(1, Math.Min(Widest / picture.Size.Width, Highest / picture.Size.Height));
        var room = SheetView.Grid.Room;
        var at = Place.Area.TopLeft;
        var index = -1;
        if (!Do(() => index = Editor.AddPicture(Sheet, picture.Bytes, room.PlaceOf(new Rect(room.At(at.Row, at.Col), new Size(Math.Max(8, picture.Size.Width * by), Math.Max(8, picture.Size.Height * by)))))))
        {
            return false;
        }
        ChoosePicture(PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == index));
        Shell.ShowToast(Loc.Get("Picture_Added"));
        return true;
    }

    private void AddPictureFromFile()
    {
        if (!FinishTyping() || IsOnlyForOne() || Shell.Host.Picker.Open(Loc.Get("Picture_Filter") + "|" + string.Join(';', PictureFile.Endings.Select(e => "*" + e)), null) is not { } path)
        {
            return;
        }
        byte[]? bytes = null;
        try
        {
            bytes = new FileInfo(path).Length <= PictureFile.MaxLength ? File.ReadAllBytes(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        if (AddPicture(bytes))
        {
            BackToSheet();
        }
    }

    internal void CopyPicture(PictureInfo picture, bool cut)
    {
        if (picture.Chart is not null)
        {
            if (FinishTyping())
            {
                CopyChart(ChosenPicture is { Chart: not null } now ? now : picture, cut);
            }
            return;
        }
        if (picture.IsShape)
        {
            if (FinishTyping())
            {
                CopyShape(ChosenPicture is { IsShape: true } shape ? shape : picture, cut);
            }
            return;
        }
        if (picture.Image is not BitmapSource image || !FinishTyping())
        {
            Shell.ShowToast(Loc.Get("Picture_NoCopy"));
            return;
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = new MemoryStream();
        encoder.Save(file);
        if (!Shell.Host.Clipboard.SetPicture(file.ToArray()))
        {
            Shell.ShowToast(Loc.Get("Copy_Held"));
            return;
        }
        ForgetCopy();
        if (cut)
        {
            DeletePicture();
        }
    }

    public void ShowPictureMenu(SheetGrid grid)
    {
        var menu = Ribbon.PictureMenu(this);
        if (ChosenPicture is { } p && grid.RectOf(p) is { } r && !grid.IsMouseOver)
        {
            menu.PlacementRectangle = r;
            WorkbookView.Open(menu, grid, System.Windows.Controls.Primitives.PlacementMode.Bottom);
            return;
        }
        WorkbookView.Open(menu, grid, System.Windows.Controls.Primitives.PlacementMode.MousePoint);
    }

    /// <summary>For the drawing itself; its size is what it takes up at normal zoom.</summary>
    internal Size SizeOf(PictureInfo picture) => _view?.Grid.Room.RectOf(picture.Drawing).Size ?? default;

    // ---- What came from another program ----

    /// <summary>Pastes a table with its formats, or a plain text; null when there is neither.</summary>
    /// <summary>What another program has put onto the clipboard as cells, and how many they are; null when there are none.</summary>
    private static (HtmlTable? Table, int Rows, int Cols)? ReadForeign(byte[]? html, string? text)
    {
        if (html is not null && Common.Files.ClipboardHtml.Read(html) is { } page && HtmlTable.Read(page) is { } table)
        {
            return (table, table.Rows, table.Cols);
        }
        return text is { Length: > 0 } && Csv.Split(text, '\t') is { Count: > 0 } rows ? (null, rows.Count, Math.Max(1, rows.Max(r => r.Count))) : null;
    }

    private Area? PasteForeign(byte[]? html, string? text)
    {
        if (html is not null && Common.Files.ClipboardHtml.Read(html) is { } page && HtmlTable.Read(page) is { } table)
        {
            return Editor.PasteTable(Sheet, Place.Area.TopLeft, table);
        }
        return text is { Length: > 0 } ? Editor.PasteText(Sheet, Place.Area.TopLeft, text) : null;
    }
}
