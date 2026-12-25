// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Vba.Forms;

public enum VbaControlKind
{
    /// <summary>The window itself.</summary>
    Form,
    Label,
    TextBox,
    CommandButton,
    CheckBox,
    OptionButton,
    ToggleButton,
    ListBox,
    ComboBox,
    Frame,

    /// <summary>Pages with tabs; its children are the pages.</summary>
    MultiPage,
    Page,

    /// <summary>Tabs without pages: what they do is up to the macros.</summary>
    TabStrip,
    ScrollBar,
    SpinButton,
    Image,

    /// <summary>One of another program, which is not known here.</summary>
    Other,
}

/// <summary>Letters, as they are kept with a control.</summary>
public sealed record VbaFont(string Name, double Size, bool IsBold = false, bool IsItalic = false, bool IsUnderlined = false, bool IsStruck = false)
{
    public static readonly VbaFont Usual = new("Tahoma", 8.25);
}

/// <summary>One of the tabs of a <see cref="VbaControlKind.TabStrip"/> or a <see cref="VbaControlKind.MultiPage"/>.</summary>
public sealed record VbaTab(string Name, string Caption, string Tip, string Accelerator)
{
    public bool IsVisible { get; init; } = true;

    public bool IsEnabled { get; init; } = true;
}

/// <summary>What stands on a window made by the author of the macros, or the window itself. Sizes are in points, as in the macros.</summary>
public sealed class VbaControl
{
    public const uint WindowColor = 0x80000005, WindowText = 0x80000008, ButtonFace = 0x8000000F, ButtonText = 0x80000012, FrameColor = 0x80000006;

    public required VbaControlKind Kind { get; init; }

    public required string Name { get; init; }

    public double Left { get; set; }

    public double Top { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    public string Caption { get; set; } = "";

    /// <summary>The text in it, the choice that is made, or the number of a bar; as it is written in the file.</summary>
    public string Value { get; set; } = "";

    public string Tip { get; set; } = "";

    public string Tag { get; set; } = "";

    /// <summary>Only one of the option buttons with the same name here can be chosen.</summary>
    public string GroupName { get; set; } = "";

    /// <summary>The cell it is bound to.</summary>
    public string ControlSource { get; set; } = "";

    /// <summary>The cells its list is made of.</summary>
    public string RowSource { get; set; } = "";

    /// <summary>The letter that leads to it together with Alt.</summary>
    public string Accelerator { get; set; } = "";

    public int TabIndex { get; set; }

    public bool IsTabStop { get; set; } = true;

    public bool IsVisible { get; set; } = true;

    public bool IsEnabled { get; set; } = true;

    /// <summary>Enter presses it.</summary>
    public bool IsDefault { get; set; }

    /// <summary>Esc presses it.</summary>
    public bool IsCancel { get; set; }

    /// <summary>What is in it can be read, but not changed.</summary>
    public bool IsLocked { get; set; }

    // ---- How it looks ----

    /// <summary>Colours as Windows keeps them: red in the lowest byte, or 0x800000xx for one of its own.</summary>
    public uint BackColor { get; set; } = ButtonFace;

    public uint ForeColor { get; set; } = ButtonText;

    public uint BorderColor { get; set; } = FrameColor;

    /// <summary>What is behind it can be seen.</summary>
    public bool IsTransparent { get; set; }

    public bool HasBorder { get; set; }

    /// <summary>0 flat, 1 raised, 2 sunken, 3 etched, 6 a bump.</summary>
    public int SpecialEffect { get; set; }

    public VbaFont Font { get; set; } = VbaFont.Usual;

    /// <summary>1 left, 2 in the middle, 3 right.</summary>
    public int TextAlign { get; set; } = 1;

    /// <summary>For boxes that are ticked: the text stands before the box.</summary>
    public bool TextComesFirst { get; set; }

    public bool WrapsWords { get; set; } = true;

    public bool SizesItself { get; set; }

    public byte[]? Picture { get; set; }

    /// <summary>Where the picture stands beside the text: 0 to 12, as in the macros.</summary>
    public int PicturePosition { get; set; } = 7;

    /// <summary>0 as it is, 1 made to fit, 3 as large as it fits without being bent.</summary>
    public int PictureSizeMode { get; set; }

    /// <summary>0 at the top left, 1 at the top right, 2 in the middle, 3 at the bottom left, 4 at the bottom right.</summary>
    public int PictureAlignment { get; set; } = 2;

    public bool TilesPicture { get; set; }

    // ---- Texts and lists ----

    public bool HasLines { get; set; }

    public string PasswordChar { get; set; } = "";

    public int MaxLength { get; set; }

    /// <summary>1 across, 2 upright, 3 both.</summary>
    public int ScrollBars { get; set; }

    public bool TakesEnter { get; set; }

    public bool TakesTab { get; set; }

    public bool MovesOnWhenFull { get; set; }

    /// <summary>Nothing can be typed, only chosen.</summary>
    public bool OnlyChooses { get; set; }

    public int ColumnCount { get; set; } = 1;

    /// <summary>The widths of the columns, as far as they are given; below 0 for one that is not.</summary>
    public IReadOnlyList<double> ColumnWidths { get; set; } = [];

    public int BoundColumn { get; set; } = 1;

    public int TextColumn { get; set; } = -1;

    public bool HasColumnHeads { get; set; }

    public int ListRows { get; set; } = 8;

    /// <summary>0 as wide as the box.</summary>
    public double ListWidth { get; set; }

    /// <summary>The lines have boxes to tick, or round ones to choose.</summary>
    public bool ShowsOptions { get; set; }

    /// <summary>0 one, 1 several, 2 several with Shift and Ctrl.</summary>
    public int MultiSelect { get; set; }

    /// <summary>1 by the first letter, 0 by all that is typed, 2 not at all.</summary>
    public int MatchEntry { get; set; } = 1;

    /// <summary>0 never, 1 when it is being used, 2 always.</summary>
    public int ShowDropButton { get; set; }

    /// <summary>It can also be neither yes nor no.</summary>
    public bool HasThreeStates { get; set; }

    /// <summary>Only what is in the list can stay in the box.</summary>
    public bool NeedsMatch { get; set; }

    /// <summary>Pressing it takes the keyboard away from where it was.</summary>
    public bool TakesFocus { get; set; } = true;

    // ---- Bars ----

    public int Min { get; set; }

    public int Max { get; set; }

    public int Position { get; set; }

    public int SmallChange { get; set; } = 1;

    public int LargeChange { get; set; } = 1;

    /// <summary>-1 as its shape is, 0 upright, 1 across.</summary>
    public int Orientation { get; set; } = -1;

    // ---- What has others on it ----

    public IReadOnlyList<VbaControl> Children { get; set; } = [];

    public IReadOnlyList<VbaTab> Tabs { get; set; } = [];

    /// <summary>The tab in front, from 0.</summary>
    public int SelectedTab { get; set; }

    /// <summary>0 at the top, 1 at the bottom, 2 at the left, 3 at the right.</summary>
    public int TabOrientation { get; set; }

    /// <summary>0 tabs, 1 buttons, 2 nothing is seen of them.</summary>
    public int TabStyle { get; set; }

    public bool HasRowsOfTabs { get; set; }

    public double TabWidth { get; set; }

    public double TabHeight { get; set; }

    /// <summary>What there is to be scrolled to.</summary>
    public double ScrollWidth { get; set; }

    public double ScrollHeight { get; set; }

    public double ScrollLeft { get; set; }

    public double ScrollTop { get; set; }

    /// <summary>In percent.</summary>
    public int Zoom { get; set; } = 100;

    /// <summary>The same once more, with nothing on it: what a macro does to it leaves this one as it is.</summary>
    internal VbaControl Copy()
    {
        var made = (VbaControl)MemberwiseClone();
        made.Children = [];
        return made;
    }

    /// <summary>It and everything on it, one after the other as they are kept: what has others on it comes before them.</summary>
    public IEnumerable<VbaControl> All
    {
        get
        {
            var open = new Stack<VbaControl>([this]);
            while (open.TryPop(out var c))
            {
                yield return c;
                for (var i = c.Children.Count - 1; i >= 0; i--)
                {
                    open.Push(c.Children[i]);
                }
            }
        }
    }
}

/// <summary>A window made by the author of the macros (a "UserForm"): how it looks before any macro has done something to it.</summary>
public sealed class VbaForm
{
    /// <summary>The window; its size is that of the inside.</summary>
    public required VbaControl Window { get; init; }

    /// <summary>False when a part of it could not be read.</summary>
    public required bool IsWhole { get; init; }

    /// <summary>0 where the macro says, 1 in the middle of the program, 2 in the middle of the screen, 3 where Windows puts it.</summary>
    public int StartPosition { get; init; } = 1;

    /// <summary>While it is open, nothing else can be done.</summary>
    public bool IsModal { get; init; } = true;

    public bool IsRightToLeft { get; init; }

    /// <summary>Changes with every byte of the look: the macros of a window do something else when something else stands on it.</summary>
    public string Mark { get; init; } = "";

    /// <summary>What the frame of the window adds to its inside, in points, as Excel says it.</summary>
    public const double FrameWidth = 12, FrameHeight = 29.25;
}
