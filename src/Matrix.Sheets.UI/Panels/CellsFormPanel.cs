// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Common;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>
/// A form whose first step is where: a rule or a check for the cells selected in the sheet. One that is being changed
/// stays with its own sheet, also while the user looks at another one.
/// </summary>
public abstract class CellsFormPanel : PanelViewModel, IPicksCells
{
    private readonly Sheet? _home;
    private IReadOnlyList<Area>? _before;

    /// <param name="book">The workbook.</param>
    /// <param name="titleKey">Key of the title.</param>
    /// <param name="home">The sheet of what is changed; null for something new, which goes to the sheet in front.</param>
    protected CellsFormPanel(WorkbookViewModel book, string titleKey, Sheet? home)
        : base(book, titleKey)
    {
        _home = home;
        ColumnCommand = new RelayCommand(WholeColumn);
        PlaceCommand = new RelayCommand(StartPlacing);
        PickCommand = new RelayCommand(Pick);
    }

    public ICommand ColumnCommand { get; }

    /// <summary>Where the panel covers the sheet: brings the sheet to the front, for its cells to be selected.</summary>
    public ICommand PlaceCommand { get; }

    public ICommand PickCommand { get; }

    /// <summary>The sheet it is for.</summary>
    protected Sheet Home => _home ?? Book.Sheet;

    /// <summary>The cells it is for: those selected in the sheet.</summary>
    protected virtual (Sheet Sheet, IReadOnlyList<Area> Areas) Target => (Home, Book.PlaceOf(Home).Areas);

    public string Where
    {
        get
        {
            var (sheet, areas) = Target;
            return !sheet.IsWorksheet ? "" : (sheet == Book.Sheet ? "" : sheet.Name + ": ") + RuleText.Where(areas);
        }
    }

    public virtual bool IsSingle => Home == Book.Sheet && Home.IsWorksheet && Book.Place.Areas is [var only] && (only.IsSingle || only == Home.MergeAt(only.Row1, only.Col1));

    private void WholeColumn()
    {
        if (Book.FinishTyping() && Book.IsWorksheet)
        {
            var a = Book.Place.Area;
            Book.Place.Select(new Area(0, a.Col1, A1.MaxRows - 1, a.Col2), a.TopLeft);
        }
    }

    // ---- Selecting cells where the panel covers the sheet ----

    protected bool IsPlacing => _before is not null;

    public virtual bool IsPicking => IsPlacing;

    public virtual string PickHint => Loc.Get("Rules_Picking");

    public string PickText => Loc.Get(IsPicking ? "Check_PickDone" : "Check_Pick");

    public virtual string Picked => Where;

    protected virtual void Pick() => EndPicking(true);

    private void StartPlacing()
    {
        if (!Book.FinishTyping() || !Home.IsWorksheet)
        {
            return;
        }
        EndPicking(true);
        Book.Show(Home);
        Book.ChoosePicture(null);
        _before = [.. Book.Place.Areas];
        RaiseAll();
        Book.SheetView.Arrange();
        Book.SheetView.UpdateLayout();
        Book.SheetView.Grid.BringIntoView(_before[0].Row1, _before[0].Col1);
        Book.SheetView.FocusSheet();
    }

    public virtual void EndPicking(bool keep)
    {
        if (_before is not { } before)
        {
            return;
        }
        _before = null;
        if (!keep && Home.IsWorksheet && Book.Book.Sheets.Contains(Home))
        {
            Book.Show(Home);
            RulesPanel.Select(Book, before);
        }
        RaiseAll();
        Book.SheetView.Arrange();
    }

    // ---- The sheet changes under the panel ----

    public override void PlaceChanged()
    {
        Raise(nameof(Where));
        Raise(nameof(IsSingle));
        Raise(nameof(Picked));
    }

    public override void SheetChanged()
    {
        ContentChanged();
        PlaceChanged();
    }
}
