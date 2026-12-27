// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Matrix.Sheets.Vba.Forms;

/// <summary>
/// Something on a window that is open while a macro runs: how it looks just now, and what is in it. It only holds that; what happens when it is pressed or typed into is up to the runner,
/// and showing it is up to whoever shows the window.
/// </summary>
public sealed class LiveControl
{
    /// <summary>Lines of a list at the most, also when they come from cells.</summary>
    public const int MostRows = 200_000;

    internal LiveControl(LiveForm form, VbaControl look, LiveControl? on)
    {
        (Form, Look, On) = (form, look, on);
        switch (look.Kind)
        {
            case VbaControlKind.TextBox or VbaControlKind.ComboBox:
                Text = look.Value;
                break;
            case VbaControlKind.CheckBox or VbaControlKind.OptionButton or VbaControlKind.ToggleButton:
                IsOn = look.Value switch { "1" => true, "0" => false, _ => null };
                break;
            case VbaControlKind.ScrollBar or VbaControlKind.SpinButton:
                Number = look.Position;
                break;
            case VbaControlKind.TabStrip or VbaControlKind.MultiPage:
                Number = look.SelectedTab;
                break;
        }
    }

    public LiveForm Form { get; }

    /// <summary>Its look, for this window alone. What the file says about its value is only what it began with.</summary>
    public VbaControl Look { get; }

    /// <summary>What it stands on; null for the window itself.</summary>
    public LiveControl? On { get; internal set; }

    internal List<LiveControl> Inside { get; } = [];

    /// <summary>What stands on it; for pages with tabs, the pages.</summary>
    public IReadOnlyList<LiveControl> Children => Inside;

    public VbaControlKind Kind => Look.Kind;

    public string Name => Look.Name;

    /// <summary>Another number whenever something about it that can be seen is not as it was.</summary>
    public long Version { get; private set; }

    internal void Touch() => Version = ++Form.Changes;

    // ---- What is in it ----

    /// <summary>What stands in a box for text.</summary>
    public string Text
    {
        get;
        internal set
        {
            field = value;
            // The marks never reach beyond the text, wherever it comes from.
            SelStart = Math.Min(SelStart, value.Length);
            SelLength = Math.Min(SelLength, value.Length - SelStart);
        }
    } = "";

    /// <summary>Which letters of it are marked; the mark for writing stands at their end.</summary>
    public int SelStart { get; internal set; }

    public int SelLength { get; internal set; }

    /// <summary>Another number whenever the macro has said which letters are marked.</summary>
    public long Marks { get; internal set; }

    /// <summary>Whether it is chosen; null when that is neither yes nor no.</summary>
    public bool? IsOn { get; internal set; }

    /// <summary>The number a bar stands at, or which of the pages or tabs is in front (-1 none).</summary>
    public int Number { get; internal set; }

    /// <summary>The lines of a list, each with its columns; null for a column nothing was put into.</summary>
    internal List<object?[]> Rows { get; set; } = [];

    public int RowCount => Rows.Count;

    /// <summary>Another number whenever the lines are not the same ones any more.</summary>
    public long RowsVersion { get; private set; }

    internal void TouchRows()
    {
        Touch();
        RowsVersion = Version;
    }

    /// <summary>The line that is chosen, or with several of them the one the keyboard is at; -1 none.</summary>
    public int Row { get; internal set; } = -1;

    /// <summary>Where several lines can be chosen: which of them are.</summary>
    internal List<bool> Chosen { get; } = [];

    /// <summary>More than one line can be chosen.</summary>
    public bool TakesSeveral => Kind == VbaControlKind.ListBox && Look.MultiSelect != 0;

    public bool IsChosen(int row) => TakesSeveral ? row >= 0 && row < Chosen.Count && Chosen[row] : row == Row && row >= 0;

    /// <summary>The line at the top, as the macro wants it; -1 when that is left to whoever shows it.</summary>
    public int TopRow { get; internal set; } = -1;

    /// <summary>The lines were added one by one: then everything in them is a text.</summary>
    internal bool HasTexts { get; set; } = true;

    /// <summary>Another number whenever the macro wants the list of a box to be opened.</summary>
    public long Drops { get; internal set; }

    /// <summary>What stands above the columns, from the cells above the list.</summary>
    public IReadOnlyList<string>? Heads { get; internal set; }

    /// <summary>The words in a column of a line, as they are shown.</summary>
    public string Shown(int row, int column) => row >= 0 && row < Rows.Count && column >= 0 && column < Rows[row].Length ? Words(Rows[row][column]) : "";

    /// <summary>The column whose words are shown when a line is chosen: the one that is said, or the first that can be seen.</summary>
    public int ShownColumn
    {
        get
        {
            if (Look.TextColumn > 0)
            {
                return Look.TextColumn - 1;
            }
            for (var i = 0; i < Math.Max(1, Look.ColumnCount); i++)
            {
                if (i >= Look.ColumnWidths.Count || Look.ColumnWidths[i] != 0)
                {
                    return i;
                }
            }
            return 0;
        }
    }

    /// <summary>The columns that are shown.</summary>
    public int Columns => Look.ColumnCount >= 0 ? Look.ColumnCount : Rows.Count > 0 ? Math.Min(Rows[0].Length, 100) : 1;

    /// <summary>
    /// A value as the controls write it. They do that in their own way, whatever the language of Windows is (measured in a Hungarian Excel): 1.5 with a point, and dates as in America.
    /// </summary>
    internal static string Words(object? value) => value switch
    {
        null or Run.VbaNull or Run.VbaMissing => "",
        string s => s,
        bool b => b ? "TRUE" : "FALSE",
        Run.VbaDate d => InDays(d),
        Run.VbaCurrency c => c.Amount.ToString("0.####", CultureInfo.InvariantCulture),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        double d => d.ToString("G15", CultureInfo.InvariantCulture),
        float f => f.ToString("G7", CultureInfo.InvariantCulture),
        Run.VbaErrorValue => "",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => "",
    };

    private static string InDays(Run.VbaDate d)
    {
        var t = Run.VbaConvert.Moment(d);
        var (day, time) = (t.ToString("M/d/yyyy", CultureInfo.InvariantCulture), t.ToString("h:mm:ss tt", CultureInfo.InvariantCulture));
        return Math.Truncate(d.Days) == d.Days ? day : Math.Truncate(d.Days) == 0 ? time : day + " " + time;
    }

    // ---- The keyboard ----

    /// <summary>For what has others on it: which of them the keyboard is at, or was at last.</summary>
    internal LiveControl? Active { get; set; }

    /// <summary>Somebody has changed it, and the macros have not been told yet ("AfterUpdate").</summary>
    internal bool IsTouched { get; set; }

    /// <summary>What stood in it when the keyboard came to it: Esc brings it back.</summary>
    internal string Before { get; set; } = "";

    /// <summary>The macro has put it there while the window was open.</summary>
    internal bool IsAdded { get; init; }

    /// <summary>What the macros can set although it changes nothing here: the shape of the pointer, how a list matches…</summary>
    internal Dictionary<string, object?> Kept { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>It as a thing of the macros; there is only one of each.</summary>
    internal Run.VbaObject? Thing { get; set; }

    /// <summary>For cells it is bound to: what stood in them when it was looked last.</summary>
    internal string? Bound { get; set; }

    /// <summary>When it was given its cell, counted: the last one hears first of a change.</summary>
    internal long BoundAs { get; set; }

    /// <summary>When the cells its list is made of were read last.</summary>
    internal long RowsRead { get; set; } = -1;

    /// <summary>The macro has taken it off the window.</summary>
    internal bool IsRemoved { get; set; }

    public bool IsHolder => Kind is VbaControlKind.Form or VbaControlKind.Frame or VbaControlKind.MultiPage or VbaControlKind.Page;

    /// <summary>It can be seen as far as the macros have a say in it: it, and everything it stands on, with its page in front.</summary>
    public bool IsShown
    {
        get
        {
            for (var c = this; c.On is { } on; c = on)
            {
                if (!c.Look.IsVisible || c.IsRemoved || on.Kind == VbaControlKind.MultiPage && on.Inside.IndexOf(c) != on.Number)
                {
                    return false;
                }
            }
            return true;
        }
    }

    /// <summary>It can be used: it, and everything it stands on.</summary>
    public bool IsUsable
    {
        get
        {
            for (var c = this; c is not null; c = c.On)
            {
                if (!c.Look.IsEnabled)
                {
                    return false;
                }
            }
            return IsShown;
        }
    }

    /// <summary>The keyboard can be at it.</summary>
    public bool TakesKeys => Kind is not (VbaControlKind.Label or VbaControlKind.Image or VbaControlKind.Other or VbaControlKind.Form or VbaControlKind.Page) && IsUsable && (Kind != VbaControlKind.Frame || Inside.Exists(c => c.TakesKeys));
}

/// <summary>A window a macro has loaded: its controls as they are just now. It may be open or not.</summary>
public sealed class LiveForm
{
    private readonly Dictionary<string, LiveControl> _byName = new(StringComparer.OrdinalIgnoreCase);

    internal LiveForm(string name, VbaForm design, Run.VbaObject thing)
    {
        (Name, Design) = (name, design);
        Window = new LiveControl(this, design.Window.Copy(), null) { Thing = thing };
        (Width, Height, StartPosition) = (design.Window.Width + VbaForm.FrameWidth, design.Window.Height + VbaForm.FrameHeight, design.StartPosition);
        Put(design.Window, Window);
    }

    private void Put(VbaControl from, LiveControl on)
    {
        foreach (var c in from.Children)
        {
            var made = new LiveControl(this, c.Copy(), on);
            on.Inside.Add(made);
            _byName.TryAdd(made.Name, made);
            Put(c, made);
        }
    }

    /// <summary>What it is called in the macros.</summary>
    public string Name { get; }

    public VbaForm Design { get; }

    /// <summary>The window itself.</summary>
    public LiveControl Window { get; }

    /// <summary>Counts what has changed on it.</summary>
    public long Changes { get; internal set; }

    /// <summary>It is open.</summary>
    public bool IsOpen { get; internal set; }

    /// <summary>The macro waits until it is closed.</summary>
    public bool IsModal { get; internal set; }

    /// <summary>It has been unloaded: nothing on it is there any more.</summary>
    internal bool IsGone { get; set; }

    /// <summary>It is being asked whether it may be closed.</summary>
    internal bool IsLeaving { get; set; }

    /// <summary>Its size and place with the frame, in points, as the macros count. Where it really stands is up to this program.</summary>
    internal double Left { get; set; }

    internal double Top { get; set; }

    internal double Width { get; set; }

    internal double Height { get; set; }

    internal int StartPosition { get; set; }

    /// <summary>What the keyboard is at; null when nothing on it can have it.</summary>
    public LiveControl? Focus
    {
        get
        {
            LiveControl? found = null;
            for (var c = Window; c is not null;)
            {
                c = c.Kind == VbaControlKind.MultiPage ? c.Active is { } page && c.Inside.IndexOf(page) == c.Number ? page : null : c.Active;
                found = c is null || c.Kind == VbaControlKind.Page ? found : c;
            }
            return found;
        }
    }

    /// <summary>Everything on it, in the order in which Excel lists it; without the pages, which are no controls of their own there.</summary>
    public IEnumerable<LiveControl> All => Of(Window);

    internal static IEnumerable<LiveControl> Of(LiveControl on)
    {
        var open = new Stack<LiveControl>(on.Inside.AsEnumerable().Reverse());
        while (open.TryPop(out var c))
        {
            if (c.Kind != VbaControlKind.Page)
            {
                yield return c;
            }
            for (var i = c.Inside.Count - 1; i >= 0; i--)
            {
                open.Push(c.Inside[i]);
            }
        }
    }

    public LiveControl? Find(string name) => _byName.TryGetValue(name, out var c) ? c : null;

    internal void Add(LiveControl made, LiveControl on)
    {
        on.Inside.Add(made);
        _byName.TryAdd(made.Name, made);
        on.Touch();
    }

    internal void Remove(LiveControl c)
    {
        foreach (var inside in c.Inside.ToList())
        {
            Remove(inside);
        }
        c.On!.Inside.Remove(c);
        c.IsRemoved = true;
        if (_byName.TryGetValue(c.Name, out var known) && known == c)
        {
            _byName.Remove(c.Name);
        }
        if (c.On.Active == c)
        {
            c.On.Active = null;
        }
        c.On.Touch();
    }

    // ---- From one to the next with the keyboard ----

    /// <summary>In the order of the keyboard: what stands on something, one after the other.</summary>
    internal static IEnumerable<LiveControl> Ordered(LiveControl on) => on.Kind == VbaControlKind.MultiPage ? on.Inside.Skip(on.Number).Take(on.Number < 0 ? 0 : 1).SelectMany(Ordered) : on.Inside.Select((c, i) => (c, i)).OrderBy(x => x.c.Look.TabIndex).ThenBy(x => x.i).Select(x => x.c);

    /// <summary>Everything the keyboard comes to, one after the other. A frame is only gone through; pages with tabs are something to stop at themselves.</summary>
    private static IEnumerable<LiveControl> Stops(LiveControl on)
    {
        foreach (var c in Ordered(on))
        {
            Formulas.WorkGuard.Tick(8);
            if (!c.TakesKeys || !c.Look.IsTabStop)
            {
                continue;
            }
            if (c.Kind != VbaControlKind.Frame)
            {
                yield return c;
            }
            if (c.IsHolder)
            {
                foreach (var inside in Stops(c))
                {
                    yield return inside;
                }
            }
        }
    }

    /// <summary>Where Tab leads to; behind the last one it begins again. Null when there is nothing to go to.</summary>
    /// <param name="from">Where it is; null for the beginning.</param>
    /// <param name="back">With Shift: to the one before.</param>
    /// <param name="turned">It went past the end, or past the beginning.</param>
    public LiveControl? Next(LiveControl? from, bool back, out bool turned)
    {
        var all = Stops(Window).ToList();
        turned = false;
        if (all.Count == 0)
        {
            return null;
        }
        var at = from is null ? -1 : all.IndexOf(from);
        if (from is not null && at < 0)
        {
            // One that Tab passes over: the next one behind it.
            var order = Everything(Window).ToList();
            var here = order.IndexOf(from);
            at = back ? all.FindIndex(c => order.IndexOf(c) > here) is >= 0 and var n ? n : all.Count : all.FindLastIndex(c => order.IndexOf(c) < here);
        }
        var to = from is null ? back ? all.Count - 1 : 0 : back ? at - 1 : at + 1;
        turned = to < 0 || to >= all.Count;
        return all[(to + all.Count) % all.Count];
    }

    public LiveControl? Next(LiveControl? from, bool back = false) => Next(from, back, out _);

    private static IEnumerable<LiveControl> Everything(LiveControl on) => Ordered(on).SelectMany(c => Everything(c).Prepend(c));

    /// <summary>The button Enter stands for (or Esc), when there is one that can be pressed.</summary>
    internal LiveControl? Button(bool esc) => All.FirstOrDefault(c => c.Kind == VbaControlKind.CommandButton && (esc ? c.Look.IsCancel : c.Look.IsDefault) && c.IsUsable);

    /// <summary>Enter stands for a button.</summary>
    public bool HasDefault => Button(false) is not null;

    /// <summary>What the letter with Alt leads to; behind words that is what comes next.</summary>
    public LiveControl? ByLetter(string letter)
    {
        foreach (var c in Everything(Window))
        {
            if (c.Look.Accelerator.Length > 0 && c.IsUsable && string.Equals(c.Look.Accelerator, letter, StringComparison.OrdinalIgnoreCase))
            {
                return c.Kind is VbaControlKind.Label or VbaControlKind.Frame ? c.Kind == VbaControlKind.Frame ? Stops(c).FirstOrDefault() : Next(c) : c;
            }
        }
        return null;
    }
}
