// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows.Input;
using Matrix.Common.Editing;
using Matrix.Common.Files;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files.Foreign;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>Another workbook this one takes numbers from.</summary>
public sealed class OtherItem : ObservableObject
{
    internal OtherItem(OtherBook other, (int Formulas, bool HasCharts) uses, LocalPlace? place, bool isChosen)
    {
        (Other, Place, IsChosen) = (other, place, isChosen);
        Name = place?.Path is { } path ? System.IO.Path.GetFileName(path) : other.Name.Length > 0 ? LinkTarget.Readable(other.Name, 120) : Loc.Get("Others_NoName");
        HasCharts = uses.HasCharts;
        Uses = uses.Formulas == 0 ? Loc.Get(uses.HasCharts ? "Others_UseCharts" : "Others_NoUse") : Loc.F(uses.HasCharts ? "Others_UsesCharts" : "Others_Uses", uses.Formulas);
        // The whole of it, however long: what is going to be read must not be hidden behind three dots.
        Path = place is null ? "" : place.Path ?? LinkTarget.Readable(place.Address, 2000);
        Really = place is { Real: { } real } && !string.Equals(real, place.Path, StringComparison.OrdinalIgnoreCase) ? real : null;
        State = other.IsDamaged ? Loc.Get("Others_Damaged") : !other.IsBook ? Loc.Get("Others_Program") : place is null ? Loc.Get("Others_Nowhere") : place.CanRead ? null : Loc.Get("Others_" + place.Problem);
    }

    internal OtherBook Other { get; }

    internal LocalPlace? Place { get; }

    /// <summary>The user has just chosen this file; so far nothing has been read, and nothing in the workbook says so.</summary>
    public bool IsChosen { get; }

    public string Name { get; }

    public string Uses { get; }

    /// <summary>Charts read it directly, without cells between.</summary>
    internal bool HasCharts { get; }

    /// <summary>What stands above the path: it is only read from there when it can be.</summary>
    public string PathTitle => Loc.Get(CanRead ? "Others_From" : "Others_Place");

    public string Path { get; }

    public bool HasPath => Path.Length > 0;

    /// <summary>Where the links on the way really lead; null when that is the same.</summary>
    public string? Really { get; }

    public bool HasReally => Really is not null;

    /// <summary>Why it cannot be read; null when it can.</summary>
    public string? State { get; }

    public bool CanRead => State is null;

    /// <summary>It is a workbook: another file can be chosen for it.</summary>
    public bool IsBook => Other.IsBook;

    /// <summary>What has come of the last reading.</summary>
    public string? Result
    {
        get;
        internal set => Set(ref field, value);
    }

    public string SpokenRead => Really is null ? Loc.F("Others_ReadSpoken", Name, Path) : Loc.F("Others_ReadSpokenReally", Name, Path, Really);

    public string SpokenChoose => Loc.F("Others_ChooseSpoken", Name);
}

/// <summary>
/// "Numbers out of other files": which files the formulas of this workbook read, and a button for each that reads it now. Nothing is read when the workbook is opened, or by itself later; before a button is
/// pressed the whole path stands above it; and what is not on a disk of this computer is not touched at all, not even to see whether it is there.
/// </summary>
public sealed class OthersPanel : PanelViewModel
{
    /// <summary>From this size on a file is read on the side.</summary>
    private const long Large = 400_000;

    private readonly IDisk _disk = Disk;
    private readonly Dictionary<string, string> _chosen = [];

    /// <summary>What was said of each, and about which reading: when that is taken back, it is not true any more.</summary>
    private readonly Dictionary<string, (OtherBook Other, string Said)> _results = [];

    private (object?, int, string?) _listed;

    /// <summary>The disks of this computer; tests watch what they are asked.</summary>
    internal static IDisk Disk { get; set; } = new LocalDisk();

    public OthersPanel(WorkbookViewModel book)
        : base(book, "Others_Title")
    {
        ReadCommand = new RelayCommand(i => Read((OtherItem)i!, false), i => i is OtherItem { CanRead: true });
        ReadAllCommand = new RelayCommand(ReadAll, () => HasSeveral);
        ChooseCommand = new RelayCommand(i => Choose((OtherItem)i!), i => i is OtherItem { IsBook: true });
        List();
    }

    public override bool IsEntered => true;

    public override bool StartsAtTop => true;

    /// <summary>What is read, and from where, is seen before the button.</summary>
    public override bool ShowsTop => true;

    public ICommand ReadCommand { get; }

    public ICommand ReadAllCommand { get; }

    public ICommand ChooseCommand { get; }

    public IReadOnlyList<OtherItem> Items { get; private set; } = [];

    public bool HasItems => Items.Count > 0;

    public bool HasNone => Items.Count == 0;

    /// <summary>There is more than one that can be read.</summary>
    public bool HasSeveral => Items.Count(i => i.CanRead) > 1;

    /// <summary>Not after every number that is typed: only when it is about others.</summary>
    public override void ContentChanged()
    {
        if (_listed != Now)
        {
            List();
        }
    }

    private (object?, int, string?) Now => (Editor.Book.Others, Editor.Book.Calculator.OutsideVersion, Book.OwnFolder);

    public override void LanguageChanged() => List();

    /// <summary>Which files they are, and where. Only names of files on the disks of this computer are looked up; none is opened.</summary>
    private void List()
    {
        _listed = Now;
        var (folder, uses) = (Editor.Book.HomeFolder, OtherReading.UsersIn(Editor.Book));
        Items =
        [
            .. Editor.Book.Others.All.OfType<OtherBook>().DistinctBy(o => o.Part).Take(200).Select(o =>
            {
                var isChosen = _chosen.TryGetValue(o.Part, out var chosen);
                return new OtherItem(o, uses.GetValueOrDefault(o), isChosen ? LocalPlaces.Find(chosen!, null, _disk) : PlaceOf(o, folder), isChosen) { Result = _results.TryGetValue(o.Part, out var result) && result.Other == o ? result.Said : null };
            }),
        ];
        RaiseAll();
    }

    /// <summary>A file may say in several ways where the other one is: beside it, and with all its folders. The first that is there is meant.</summary>
    private LocalPlace? PlaceOf(OtherBook other, string? folder)
    {
        var all = new List<LocalPlace>();
        foreach (var a in other.Addresses)
        {
            all.Add(LocalPlaces.Find(a, folder, _disk));
            if (all[^1].CanRead)
            {
                return all[^1];
            }
        }
        return all.Find(p => p.Problem is PlaceProblem.OnlyInCloud or PlaceProblem.NoAccess) ?? all.FirstOrDefault();
    }

    // ---- Another file ----

    private void Choose(OtherItem item)
    {
        if (!Book.FinishTyping())
        {
            return;
        }
        // The window of Windows looks into the folder it is given: only one that is certainly here.
        var folder = item.Place is { CanRead: true, Real: { } real } ? Path.GetDirectoryName(real) : Book.OwnFolder is { } own && LocalPlaces.Find(Path.Combine(own, "x"), null, _disk).Problem is PlaceProblem.None or PlaceProblem.Missing ? own : null;
        var ends = string.Join(';', new[] { ".xlsx", ".xlsm", ".xltx", ".xltm", ".xlsb", ".xls", ".ods" }.Select(e => "*" + e));
        if (Book.Shell.Host.Picker.Open($"{Loc.Get("Others_Files")}|{ends}", folder) is not { } path)
        {
            return;
        }
        _chosen[item.Other.Part] = LocalPlaces.AddressOf(path);
        _results.Remove(item.Other.Part);
        List();
        if (Items.FirstOrDefault(i => i.Other.Part == item.Other.Part) is { } now)
        {
            now.Result = Loc.Get(now.CanRead ? "Others_Chosen" : "Others_ChosenNot");
            _results[item.Other.Part] = (now.Other, now.Result);
        }
    }

    // ---- Reading ----

    private void ReadAll()
    {
        var parts = Items.Where(i => i.CanRead).Select(i => i.Other.Part).ToList();
        foreach (var part in parts)
        {
            if (Items.FirstOrDefault(i => i.Other.Part == part) is not { CanRead: true } item || !Read(item, part != parts[^1]))
            {
                return;
            }
        }
    }

    /// <summary>What came out of a file, or why nothing did.</summary>
    private sealed record Taken(OtherReading? Content, string? Problem);

    /// <param name="item">Which one.</param>
    /// <param name="hasMore">Others are read after it.</param>
    /// <returns>False when the user has called it off, or the workbook could not be changed.</returns>
    private bool Read(OtherItem item, bool hasMore)
    {
        if (!Book.FinishTyping() || item is not { CanRead: true, Place: { Real: { } real } place })
        {
            return false;
        }
        var (book, other) = (Editor.Book, item.Other);
        // The way is gone once more: what is read is what has been shown, and nothing that has come into its place since.
        var address = _chosen.TryGetValue(other.Part, out var chosen) ? chosen : null;
        var now = address is not null ? LocalPlaces.Find(address, null, _disk) : PlaceOf(other, book.HomeFolder);
        if (!book.Others.All.Contains(other) || now is not { CanRead: true } || !string.Equals(now.Real, real, StringComparison.OrdinalIgnoreCase) || !string.Equals(now.Path, place.Path, StringComparison.OrdinalIgnoreCase))
        {
            _results.Remove(other.Part);
            List();
            return true;
        }
        long size;
        try
        {
            size = new FileInfo(real).Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            size = 0;
        }
        var culture = book.Culture;
        var taken = Book.FindOut(() => Take(real, item.Name, culture, book, other), cells: size > Large ? long.MaxValue : 0);
        if (taken is null)
        {
            return false;
        }
        if (taken.Content is not { } content)
        {
            Tell(other.Part, taken.Problem!);
            return true;
        }
        OthersReport? report = null;
        if (!Book.Do(() => report = Editor.SetOther(other, content, Book.Sheet, address is null ? null : ForFile(address, now.Path!))) || report is null)
        {
            return false;
        }
        _chosen.Remove(other.Part);
        Book.WidenOthers();
        var said = report.Changed == 0 ? Loc.Get("Others_DoneSame") : Loc.F("Others_Done", report.Changed);
        said += item.HasCharts ? " " + Loc.Get("Others_DoneCharts") : "";
        said += content.Missing.Count > 0 ? " " + Loc.F("Others_Gone", string.Join(", ", content.Missing.Take(5).Select(m => LinkTarget.Readable(m, 40))) + (content.Missing.Count > 5 ? "…" : "")) : "";
        said += report.Kept > 0 ? " " + Loc.F("Others_Kept", report.Kept) : "";
        said += report.Waiting > 0 && !hasMore ? " " + Loc.F("Others_Waiting", report.Waiting) : "";
        said += content.HasOtherDays ? " " + Loc.Get("Others_Days") : "";
        if (Book.Shell.Host.FindWindow(real) is { ViewModel: { IsDirty: true } open } && open != Book.Shell)
        {
            said += " " + Loc.Get("Others_Unsaved");
        }
        Tell(other.Part, said);
        Book.Shell.ShowToast(Loc.F("Others_DoneToast", item.Name));
        return true;
    }

    /// <summary>In the same folder it is called by its name alone: then the two can be moved together.</summary>
    private string ForFile(string address, string path) => Editor.Book.HomeFolder is { } own && string.Equals(Path.GetDirectoryName(path), own.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? LocalPlaces.AddressOf(Path.GetFileName(path))["file:///".Length..] : address;

    private void Tell(string part, string said)
    {
        if (Editor.Book.Others.All.FirstOrDefault(o => o?.Part == part) is { } now)
        {
            _results[part] = (now, said);
        }
        List();
    }

    /// <summary>Reads the file and takes the values out of it. Runs where nobody waits; it touches neither the window nor the other file.</summary>
    private static Taken Take(string path, string name, System.Globalization.CultureInfo culture, Workbook book, OtherBook other)
    {
        Taken Not(string why) => new(null, Loc.Get(why) + " " + Loc.Get("Others_Stay"));
        try
        {
            var bytes = LocalDisk.Read(path, StopSign.Look);
            if (ProtectedFile.IsOne(bytes))
            {
                if (ProtectedFile.Read(bytes) is not { IsSlow: false } shut || shut.OpenWithout() is not { } open)
                {
                    return Not("Others_NotPassword");
                }
                bytes = open;
            }
            StopSign.Look();
            var (from, import) = ForeignFile.Open(bytes, culture, SheetsModule.SheetNameFor(name));
            if (import is not null || from.Source is BookSource.Web or BookSource.Text)
            {
                return Not("Others_NotBook");
            }
            return new Taken(OtherReading.Take(from, other, OtherReading.WishesFor(book, other), book.Date1904), null);
        }
        catch (EditRefusedException)
        {
            return Not("Others_NotLarge");
        }
        catch (FileOpenException e)
        {
            return Not(e.Problem switch { OpenProblem.Encrypted => "Others_NotPassword", OpenProblem.TooLarge => "Others_NotLarge", OpenProblem.NotKnown or OpenProblem.NoTable or OpenProblem.Empty or OpenProblem.OldFormat => "Others_NotBook", _ => "Others_NotDamaged" });
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return Not("Others_NotThere");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Not("Others_NotAccess");
        }
        catch (OutOfMemoryException)
        {
            return Not("Others_NotLarge");
        }
        catch (Exception e) when (!StopSign.IsStop(e) && e is not CalledOffException)
        {
            // Whatever is in it: this workbook is as it was.
            ShellHost.Log(e.ToString());
            return Not("Others_NotDamaged");
        }
    }
}
