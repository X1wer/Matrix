// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>All ways to paste copied cells: what of them, what becomes of the numbers that are there, turned or not.</summary>
public sealed class PastePanel : PanelViewModel
{
    public override bool WorksTogether => true;

    private Option<PasteWhat>? _what;
    private Option<PasteSum>? _sum;
    private bool _skipBlanks;
    private bool _turned;

    public PastePanel(WorkbookViewModel book)
        : base(book, "Tool_PasteSpecial")
    {
        PasteCommand = new RelayCommand(() => book.PasteWith(new PasteHow(What!.Value) { Sum = HasSum ? Sum!.Value : PasteSum.None, SkipBlanks = SkipBlanks && HasBlanks, Turned = Turned && CanTurn }), () => book.CanPasteWith);
        LinkCommand = new RelayCommand(() => book.PasteWith(PasteLinked), () => book.CanPasteWith);
    }

    /// <summary>Formulas that show what stands in the copied cells; days stay days.</summary>
    internal static PasteHow PasteLinked { get; } = new(PasteWhat.ValuesAndNumbers) { Linked = true };

    /// <summary>What has been copied, or how to begin when nothing has.</summary>
    public string From => Book.CanPasteWith ? Loc.F("Paste_From", Book.CopiedText) : Loc.Get("Paste_CopyFirst");

    public string To => Loc.F("Paste_To", A1.Range(Book.Place.Area));

    public IReadOnlyList<Option<PasteWhat>> Whats => [.. new[]
    {
        PasteWhat.All, PasteWhat.Values, PasteWhat.ValuesAndNumbers, PasteWhat.Formulas, PasteWhat.FormulasAndNumbers, PasteWhat.Formats, PasteWhat.ButBorders, PasteWhat.WithWidths, PasteWhat.Widths, PasteWhat.Notes, PasteWhat.Checks,
    }.Select(w => new Option<PasteWhat>(w, Loc.Get("Paste_" + w)))];

    public Option<PasteWhat>? What
    {
        get => _what ??= Whats[0];
        set
        {
            if (value is not null && Set(ref _what, value))
            {
                Raise(nameof(HasSum));
                Raise(nameof(HasBlanks));
                Raise(nameof(CanTurn));
            }
        }
    }

    public IReadOnlyList<Option<PasteSum>> Sums => [.. Enum.GetValues<PasteSum>().Select(s => new Option<PasteSum>(s, Loc.Get("PasteSum_" + s)))];

    public Option<PasteSum>? Sum
    {
        get => _sum ??= Sums[0];
        set => Set(ref _sum, value ?? _sum);
    }

    /// <summary>There are numbers to add: not when only looks are pasted.</summary>
    public bool HasSum => What!.Value is not (PasteWhat.Formats or PasteWhat.Widths or PasteWhat.Notes or PasteWhat.Checks);

    public bool HasBlanks => What!.Value is not (PasteWhat.Widths or PasteWhat.Notes or PasteWhat.Checks);

    public bool CanTurn => What!.Value is not (PasteWhat.Widths or PasteWhat.WithWidths);

    public bool SkipBlanks
    {
        get => _skipBlanks;
        set => Set(ref _skipBlanks, value);
    }

    public bool Turned
    {
        get => _turned;
        set => Set(ref _turned, value);
    }

    public ICommand PasteCommand { get; }

    public ICommand LinkCommand { get; }

    public override ICommand? DefaultCommand => PasteCommand;

    public override void PlaceChanged()
    {
        Raise(nameof(From));
        Raise(nameof(To));
    }

    public override void ContentChanged() => PlaceChanged();

    public override void LanguageChanged()
    {
        (_what, _sum) = (Whats.First(w => w.Value == What!.Value), Sums.First(s => s.Value == Sum!.Value));
        base.LanguageChanged();
    }
}
