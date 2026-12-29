// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>There or back, larger or smaller; for the buttons.</summary>
public static class Way
{
    public static readonly object On = 1;

    public static readonly object Back = -1;
}

/// <summary>A part of a conversation, ready to be read.</summary>
public sealed record RemarkText(string Head, string Text);

/// <summary>
/// The note of the active cell. There is nothing to be pressed: what is written is kept when one goes on to another
/// cell, closes the panel or saves the workbook. Conversations of newer Excels are only read.
/// </summary>
public sealed class NotePanel : PanelViewModel
{
    public override bool IsEntered => true;

    private readonly Action _changed;
    private (Sheet Sheet, CellPos At) _cell;
    private string _text = "";
    private string _kept = "";

    public NotePanel(WorkbookViewModel book)
        : base(book, "Note_Title")
    {
        DoneCommand = new RelayCommand(book.ClosePanel);
        DeleteCommand = new RelayCommand(Delete, () => HasNote);
        _cell = Now;
        // Undo and redo can change the note with the selection staying where it is.
        _changed = () =>
        {
            if (!IsDirty && book.Book.Sheets.Contains(_cell.Sheet))
            {
                Read();
            }
        };
        book.ContentChanged += _changed;
        Read();
    }

    private (Sheet, CellPos) Now => (Book.Sheet, Editor.Owner(Book.Sheet, Book.Place.Active));

    private Note? Note => _cell.Sheet.IsWorksheet ? _cell.Sheet.Notes.At(_cell.At.Row, _cell.At.Col) : null;

    private bool IsDirty => _text != _kept;

    public ICommand DoneCommand { get; }

    public ICommand DeleteCommand { get; }

    public ObservableCollection<RemarkText> Remarks { get; } = [];

    public bool IsThread => Note is { IsThread: true };

    public bool HasNote => Note is not null;

    public string Where => Loc.F(IsThread ? "Note_ThreadAt" : HasNote ? "Note_At" : "Note_NewAt", _cell.At.ToString());

    /// <summary>The name at the beginning of the note; it stays when the text is changed.</summary>
    public string? Author => Note is { IsThread: false, Prefix.Length: > 0 } n ? Loc.F("Note_By", n.Author) : null;

    public bool HasMany => _cell.Sheet.Notes.Count > (HasNote ? 1 : 0);

    public string Text { get => _text; set => Set(ref _text, value); }

    /// <summary>Why nothing can be written here: that is said before somebody has written for minutes.</summary>
    public string? Locked => Book.IsWorksheet && Editor.ObjectRefusal(_cell.Sheet) is { } e ? WorkbookViewModel.Said(e) : null;

    public bool IsLocked => Locked is not null;

    private void Read()
    {
        _kept = _text = Note is { IsThread: false } n ? n.Body : "";
        Remarks.Clear();
        foreach (var r in Note?.Thread ?? [])
        {
            Remarks.Add(new RemarkText(Book.RemarkHead(r), r.Text));
        }
        RaiseAll();
    }

    public override void Commit()
    {
        if (!IsDirty)
        {
            return;
        }
        // From now on it counts as kept: writing it tells everybody that something has changed, this panel as well.
        // Meanwhile the panel may come to another cell already: what belongs together is held here.
        var ((sheet, at), text, before) = (_cell, _text, _kept);
        _kept = _text;
        if (!Book.Book.Sheets.Contains(sheet))
        {
            return;
        }
        try
        {
            Editor.SetNote(sheet, at, text);
            if (sheet.Notes.At(at.Row, at.Col) is { IsThread: false } written)
            {
                Book.CorrectNote(sheet, at, written.Body, before);
            }
        }
        catch (EditRefusedException e)
        {
            Book.Refuse(e);
            // What has been written stays there, to be copied or put somewhere else.
            _kept = before;
            RaiseAll();
            return;
        }
        Read();
    }

    private void Delete()
    {
        _text = _kept;
        if (Book.Do(() => Editor.DeleteNotes(_cell.Sheet, [Area.Of(_cell.At.Row, _cell.At.Col)])))
        {
            Book.Shell.ShowToast(Loc.Get("Note_Deleted"));
        }
    }

    public override void PlaceChanged()
    {
        if (Now == _cell || !Book.IsWorksheet)
        {
            return;
        }
        Commit();
        _cell = Now;
        Read();
    }

    public override void Closed()
    {
        Commit();
        Book.ContentChanged -= _changed;
    }
}

/// <summary>Makes the active cell a link, changes it, or takes it away.</summary>
public sealed class LinkPanel : PanelViewModel
{
    private readonly Action _changed;
    private CellPos _at;
    private Sheet _sheet;
    private Link? _link;
    private Option<bool> _kind = null!;
    private Option<string> _target = null!;
    private string _address = "";
    private string _cell = "A1";
    private string _text = "";
    private string _oldText = "";
    private (bool Kind, string Address, string Target, string Cell)? _asRead;
    private string? _problem;

    public LinkPanel(WorkbookViewModel book)
        : base(book, "Link_Title")
    {
        _sheet = book.Sheet;
        SaveCommand = new RelayCommand(Save);
        OpenCommand = new AsyncCommand(book.FollowLinkAsync, () => _link is not null);
        DeleteCommand = new RelayCommand(() => book.DeleteLinkCommand.Execute(null), () => book.DeleteLinkCommand.CanExecute(null));
        _changed = () =>
        {
            if (Editor.LinkAt(_sheet, _at) != _link)
            {
                Read();
            }
        };
        book.ContentChanged += _changed;
        Read();
    }

    public ICommand SaveCommand { get; }

    public ICommand OpenCommand { get; }

    public ICommand DeleteCommand { get; }

    public override ICommand? DefaultCommand => SaveCommand;

    public ObservableCollection<Option<bool>> Kinds { get; } = [];

    /// <summary>The sheets, then the names and tables of the workbook.</summary>
    public ObservableCollection<Option<string>> Targets { get; } = [];

    public bool HasLink => _link is not null;

    public bool CanDelete => _link is not null && !IsFormula;

    /// <summary>The link is made by a formula; it can be followed, but is changed in the cell.</summary>
    public bool IsFormula => _link is not null && _sheet.Links.At(_at.Row, _at.Col) is null;

    public string Where => Loc.F(HasLink ? "Link_At" : "Link_NewAt", _at.ToString());

    /// <summary>Where the present link leads, in full.</summary>
    public string? Leads => _link is null ? null : LinkTarget.Readable(_link.Target, 2100);

    public bool IsPlace => _kind.Value;

    public Option<bool> Kind
    {
        get => _kind;
        set
        {
            if (value is not null && Set(ref _kind, value))
            {
                Problem = null;
                Raise(nameof(IsPlace));
            }
        }
    }

    public string Address { get => _address; set => Set(ref _address, value); }

    public Option<string> Target
    {
        get => _target;
        set
        {
            if (value is not null && Set(ref _target, value))
            {
                Raise(nameof(IsSheet));
            }
        }
    }

    /// <summary>A sheet has been chosen, so the cell on it can be given.</summary>
    public bool IsSheet => _target is { } t && Book.Book.FindSheet(t.Value) is not null;

    public string Cell { get => _cell; set => Set(ref _cell, value); }

    /// <summary>What the cell shows. Numbers and formulas stay what they are.</summary>
    public string Text { get => _text; set => Set(ref _text, value); }

    public bool HasText { get; private set; }

    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    /// <param name="keep">What has been typed and not saved yet stays, unless there is another link in the cell gone to.</param>
    private void Read(bool keep = false)
    {
        var typed = keep && _asRead is { } r && (_kind.Value, _address, _target.Value, _cell) != r ? (Kind: _kind.Value, Address: _address, Target: _target.Value, Cell: _cell) : ((bool Kind, string Address, string Target, string Cell)?)null;
        var before = (_sheet, _at);
        _sheet = Book.Sheet;
        _at = Editor.Owner(_sheet, Book.Place.Active);
        _link = _sheet.IsWorksheet ? Editor.LinkAt(_sheet, _at) : null;
        Fill();
        _kind = Kinds[_link is { Address: null } ? 1 : 0];
        _address = _link?.Address is { } a ? LinkTarget.From(_link.Target) is { IsMail: true } mail && !mail.Address.Contains('?') ? Uri.UnescapeDataString(mail.Host) : a + (_link.Place is { } part ? "#" + part : "") : "";
        _target = Targets.FirstOrDefault(t => t.Value == _sheet.Name) ?? Targets[0];
        _cell = "A1";
        if (_link is { Address: null, Place: { } place })
        {
            _target = Targets.FirstOrDefault(t => t.Value.Equals(place, StringComparison.OrdinalIgnoreCase)) ?? _target;
            if (!IsSheet || Editor.FindPlace(place, _sheet) is not { } there)
            {
                _cell = IsSheet ? place : _cell;
            }
            else
            {
                (_target, _cell) = (Targets.FirstOrDefault(t => t.Value == there.Sheet.Name) ?? _target, A1.Range(there.Area));
            }
        }
        _asRead = (_kind.Value, _address, _target.Value, _cell);
        if (typed is { } t && (_link is null || before == (_sheet, _at)))
        {
            (_kind, _address, _cell) = (Kinds[t.Kind ? 1 : 0], t.Address, t.Cell);
            _target = Targets.FirstOrDefault(x => x.Value == t.Target) ?? _target;
        }
        var cell = _sheet.Cells.Get(_at.Row, _at.Col);
        HasText = cell is null || cell.Formula is null && (cell.Constant.IsEmpty || cell.Constant.IsText);
        _oldText = _text = cell is { Formula: null, Constant.IsText: true } ? cell.Constant.Text : "";
        _problem = null;
        RaiseAll();
    }

    private void Fill()
    {
        Kinds.Clear();
        Kinds.Add(new Option<bool>(false, Loc.Get("Link_Outside")));
        Kinds.Add(new Option<bool>(true, Loc.Get("Link_Inside")));
        Targets.Clear();
        foreach (var s in Book.Book.Sheets.Where(s => s.IsWorksheet && s.State == SheetState.Visible))
        {
            Targets.Add(new Option<string>(s.Name, s.Name));
        }
        foreach (var name in Book.Book.Names.Where(n => !n.IsBuiltIn && !n.IsHidden && Editor.FindPlace(n.Name, _sheet) is not null).Select(n => n.Name).Concat(Book.Book.Tables.Select(t => t.Name)).Distinct(StringComparer.OrdinalIgnoreCase).Take(500))
        {
            Targets.Add(new Option<string>(name, name));
        }
        if (Targets.Count == 0)
        {
            Targets.Add(new Option<string>(_sheet.Name, _sheet.Name));
        }
    }

    private void Save()
    {
        Problem = null;
        string? place = null;
        LinkTarget? target = null;
        if (IsPlace)
        {
            var cell = Cell.Trim();
            if (IsSheet && !A1.TryRange(cell.Replace("$", "").ToUpperInvariant(), out _))
            {
                Problem = Loc.F("Link_WrongCell", cell);
                return;
            }
            place = IsSheet ? Formulas.Printer.SheetPrefix(new Formulas.SheetSpec(Target.Value)) + cell.ToUpperInvariant() : Target.Value;
        }
        else if ((target = LinkTarget.FromTyped(Address)) is null)
        {
            Problem = Loc.Get(string.IsNullOrWhiteSpace(Address) ? "Link_NoAddress" : "Link_WrongAddress");
            return;
        }
        var text = HasText && Text != _oldText ? Text.Trim() : null;
        string? wrong = null;
        var done = Book.Do(() =>
        {
            try
            {
                if (target is not null)
                {
                    Editor.SetLink(_sheet, _at, target, text);
                }
                else
                {
                    Editor.SetLink(_sheet, _at, place!, text);
                }
            }
            catch (EditRefusedException e)
            {
                wrong = Loc.F(e.Key, e.Args);
            }
        });
        if (wrong is not null)
        {
            Problem = wrong;
        }
        else if (done)
        {
            Read();
            Book.Shell.ShowToast(Loc.Get("Link_Saved"));
            Book.BackToSheet();
        }
    }

    public override void PlaceChanged()
    {
        if (Book.IsWorksheet && (Book.Sheet != _sheet || Editor.Owner(Book.Sheet, Book.Place.Active) != _at))
        {
            Read(keep: true);
        }
    }

    public override void LanguageChanged() => Read(keep: true);

    public override void Closed() => Book.ContentChanged -= _changed;
}

/// <summary>A picture, chart or shape in the list of what lies on the sheet.</summary>
public sealed class PictureItem : ObservableObject
{
    public required PictureInfo Info { get; set; }

    public required string Name { get; set => Set(ref field, value); }

    public required string About { get; set => Set(ref field, value); }

    public override string ToString() => Name;
}

/// <summary>What lies on the sheet, to be chosen, moved, sized, described and deleted without a mouse as well.</summary>
public sealed class PicturesPanel : PanelViewModel
{
    public override bool IsEntered => true;

    private readonly Action _changed;
    private readonly Action _chosen;
    private Sheet _sheet;
    private PictureItem? _selected;
    private string _description = "";
    private bool _reading;

    public PicturesPanel(WorkbookViewModel book)
        : base(book, "Picture_Title")
    {
        MoveCommand = new RelayCommand(way =>
        {
            var (x, y) = (string)way! switch { "left" => (-10, 0), "right" => (10, 0), "up" => (0, -10), _ => (0, 10) };
            book.MovePicture(x, y);
        }, _ => CanChange);
        SizeCommand = new RelayCommand(by => book.SizePictureCommand.Execute(by), _ => CanChange);
        DeleteCommand = new RelayCommand(() => book.DeletePictureCommand.Execute(null), () => CanChange);
        _sheet = book.Sheet;
        _changed = Read;
        _chosen = Read;
        book.ContentChanged += _changed;
        book.PictureChosen += _chosen;
        if (book.ChosenPicture is null && book.PicturesOf(book.Sheet) is [var first, ..])
        {
            book.ChoosePicture(first);
        }
        Read();
    }

    public ICommand AddCommand => Book.AddPictureCommand;

    public ICommand MoveCommand { get; }

    public ICommand SizeCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand EnlargeCommand => Book.EnlargeCommand;

    public ICommand ChangeCommand => Book.EditChartCommand;

    public bool IsChart => _selected is { Info.Chart: not null };

    public ICommand PressCommand => Book.PressButtonCommand;

    public ICommand StepsCommand => Book.ButtonStepsCommand;

    public bool IsButton => _selected is { Info.IsButton: true };

    public override bool StartsAtTop => true;

    public ObservableCollection<PictureItem> Items { get; } = [];

    public bool IsEmpty => Items.Count == 0;

    public bool HasSelected => _selected is not null;

    public bool CanChange => _selected is { Info.Drawing.CanChange: true };

    public PictureItem? Selected
    {
        get => _selected;
        set
        {
            if (_reading || value is null || value == _selected)
            {
                return;
            }
            Commit();
            Book.ChoosePicture(value.Info);
            Book.RevealPicture();
        }
    }

    public string Description { get => _description; set => Set(ref _description, value); }

    private void Read()
    {
        if (_reading)
        {
            return;
        }
        var typed = _selected is not null && _description != _selected.Info.Drawing.Description ? _description : null;
        var before = _selected is null ? default : (_selected.Info.Drawing.Index, _selected.Name);
        _reading = true;
        try
        {
            _sheet = Book.Sheet;
            var n = 0;
            foreach (var p in Book.IsWorksheet ? Book.PicturesOf(Book.Sheet) : [])
            {
                var size = Book.SizeOf(p);
                string Centimetres(double v) => (v / 96 * 2.54).ToString("0.0", Book.Book.Culture);
                var about = Loc.F("Picture_About", p.KindText, Centimetres(size.Width), Centimetres(size.Height));
                if (n < Items.Count)
                {
                    // The lines stay the same objects: the keyboard would be lost with the one it is on.
                    (Items[n].Info, Items[n].Name, Items[n].About) = (p, p.Label, about);
                }
                else
                {
                    Items.Add(new PictureItem { Info = p, Name = p.Label, About = about });
                }
                n++;
            }
            while (Items.Count > n)
            {
                Items.RemoveAt(n);
            }
            var now = Book.ChosenPicture;
            _selected = Items.FirstOrDefault(i => i.Info.Drawing.Index == now?.Drawing.Index);
            // What has been typed about a picture stays while the picture is moved.
            _description = typed is not null && _selected is { } same && before == (same.Info.Drawing.Index, same.Name) ? typed : _selected?.Info.Drawing.Description ?? "";
            RaiseAll();
        }
        finally
        {
            _reading = false;
        }
    }

    public override void Commit()
    {
        if (_selected is not { Info.Drawing: { CanChange: true } d } || _description.Trim() == d.Description
            || !Book.Book.Sheets.Contains(_sheet) || !Book.PicturesOf(_sheet).Any(p => p.Drawing.Index == d.Index && Editor.IsSameName(p.Name, _selected.Info.Name)))
        {
            return;
        }
        var text = _description;
        _description = d.Description;
        try
        {
            Editor.DescribeDrawing(_sheet, d, text);
        }
        catch (EditRefusedException e)
        {
            Book.Refuse(e);
        }
    }

    public override void SheetChanged() => Read();

    public override void LanguageChanged() => Read();

    public override void Closed()
    {
        Commit();
        Book.ContentChanged -= _changed;
        Book.PictureChosen -= _chosen;
    }
}
