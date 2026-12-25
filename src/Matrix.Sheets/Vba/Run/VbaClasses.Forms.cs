// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Vba.Forms;

namespace Matrix.Sheets.Vba.Run;

/// <summary>A control on a window of the macros, as a thing they can hold.</summary>
internal sealed class VbaWidget(LiveControl of) : VbaObject, IVbaTeller
{
    public LiveControl Of => of;

    public List<VbaEar> Heard { get; } = [];

    public override VbaClass Class => VbaClasses.OfKind(of.Kind);

    /// <summary>There is one thing for each control, so that whoever asks for it gets the same.</summary>
    public static VbaObject For(LiveControl c) => c.Thing ??= new VbaWidget(c);
}

/// <summary>What a macro is given to answer with: a key it can change, or "Cancel".</summary>
internal sealed class VbaReturn(VbaClass of, object value) : VbaObject
{
    public override VbaClass Class => of;

    public object Value { get; set; } = value;
}

/// <summary>What can happen on a window, and what the macros are given with it.</summary>
internal static class VbaFormEvents
{
    // For each value a letter: b "Cancel" as a thing, i a key as a thing, s Integer, S Integer that can be changed, f Single, l Long.
    private const string Keys = "KeyDown is KeyPress i KeyUp is ", Mouse = "MouseDown ssff MouseUp ssff MouseMove ssff ", Moves = "Enter - Exit b BeforeUpdate b AfterUpdate - ";

    private static readonly Dictionary<VbaControlKind, Dictionary<string, string>> All = new()
    {
        [VbaControlKind.Form] = Of("Initialize - Activate - Deactivate - QueryClose SS Terminate - Click - DblClick b " + Keys + Mouse),
        [VbaControlKind.Label] = Of("Click - DblClick b " + Mouse),
        [VbaControlKind.Image] = Of("Click - DblClick b " + Mouse),
        [VbaControlKind.TextBox] = Of("Change - DblClick b DropButtonClick - " + Keys + Mouse + Moves),
        [VbaControlKind.ComboBox] = Of("Change - Click - DblClick b DropButtonClick - " + Keys + Mouse + Moves),
        [VbaControlKind.ListBox] = Of("Change - Click - DblClick b " + Keys + Mouse + Moves),
        [VbaControlKind.CheckBox] = Of("Change - Click - DblClick b " + Keys + Mouse + Moves),
        [VbaControlKind.OptionButton] = Of("Change - Click - DblClick b " + Keys + Mouse + Moves),
        [VbaControlKind.ToggleButton] = Of("Change - Click - DblClick b " + Keys + Mouse + Moves),
        [VbaControlKind.CommandButton] = Of("Click - DblClick b " + Keys + Mouse + Moves),
        [VbaControlKind.Frame] = Of("Click - DblClick b " + Keys + Mouse + Moves),
        [VbaControlKind.ScrollBar] = Of("Change - Scroll - " + Keys + Moves),
        [VbaControlKind.SpinButton] = Of("Change - SpinUp - SpinDown - " + Keys + Moves),
        [VbaControlKind.TabStrip] = Of("Change - Click l DblClick lb " + Keys + "MouseDown lssff MouseUp lssff MouseMove lssff " + Moves),
        [VbaControlKind.MultiPage] = Of("Change - Click l DblClick lb " + Keys + "MouseDown lssff MouseUp lssff MouseMove lssff " + Moves),
    };

    /// <summary>What can happen in Excel as well, but is not told here: a macro that waits for it does not start.</summary>
    private static readonly HashSet<string> LeftOut = new(["BeforeDragOver", "BeforeDropOrPaste", "Error", "AddControl", "RemoveControl", "Layout", "Resize", "Scroll", "Zoom"], StringComparer.OrdinalIgnoreCase);

    // What the window tells about a control, and not the control itself: a variable "WithEvents" does not hear it.
    private static readonly HashSet<string> OfWindow = new(["Enter", "Exit", "BeforeUpdate", "AfterUpdate"], StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, string> Of(string all)
    {
        var made = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var words = all.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i += 2)
        {
            made.Add(words[i], words[i + 1] == "-" ? "" : words[i + 1]);
        }
        return made;
    }

    public static IReadOnlyDictionary<string, string> For(VbaControlKind kind) => All.TryGetValue(kind, out var known) ? known : Of("");

    public static bool IsLeftOut(VbaControlKind kind, string name) => LeftOut.Contains(name) && !For(kind).ContainsKey(name);

    public static bool IsOfWindow(string name) => OfWindow.Contains(name);

    /// <summary>What a procedure for it has to take: Excel starts none that takes something else.</summary>
    public static bool Fits(string takes, IReadOnlyList<VbaGiven> given)
    {
        if (given.Count != takes.Length)
        {
            return false;
        }
        for (var i = 0; i < takes.Length; i++)
        {
            var (type, c, byVal) = takes[i] switch
            {
                'b' => (VbaType.Object, VbaClasses.ReturnBoolean, true),
                'i' => (VbaType.Object, VbaClasses.ReturnInteger, true),
                's' => (VbaType.Integer, null, true),
                'S' => (VbaType.Integer, null, false),
                'l' => (VbaType.Long, null, true),
                _ => (VbaType.Single, (VbaClass?)null, true),
            };
            if (given[i].Slot is not { Bounds: null } slot || slot.Type != type || slot.Kind.Class != c || given[i].ByVal != byVal || given[i].Optional || given[i].Rest)
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>Windows the author of the macros has made, and what can stand on them (the library "MSForms"). Names, types and usual members are those of that library.</summary>
internal static partial class VbaClasses
{
    private static LiveControl C(VbaObject o)
    {
        var c = o switch { VbaWidget w => w.Of, VbaInstance { Window: { } f } => f.Window, VbaPart p => p.Control, _ => throw new VbaError(438) };
        // Excel makes some of it anew when it is asked for something after "Unload", and some not.
        return c.Form.IsGone ? throw VbaRunner.Unsupported("Unload " + c.Form.Name + ", " + c.Name) : c;
    }

    private static LiveForm F(VbaObject o) => C(o).Form;

    /// <summary>What can be set, and says in words of the language what is wrong with a value.</summary>
    private static VbaMember OfControl(string name, VbaType type, Func<LiveControl, object?> get, Action<VbaRunner, LiveControl, object?>? put) =>
        put is null ? Get(name, (_, o) => get(C(o)), type) : Property(name, (_, o) => get(C(o)), (r, o, v) =>
        {
            var c = C(o);
            put(r, c, v);
            c.Touch();
        }, type);

    private static VbaMember YesNo(string name, Func<VbaControl, bool> get, Action<VbaControl, bool> put) => OfControl(name, VbaType.Boolean, c => get(c.Look), (r, c, v) => put(c.Look, r.Convert.ToBool(v)));

    private static VbaMember Whole(string name, int low, int high, Func<VbaControl, int> get, Action<VbaControl, int> put) => OfControl(name, VbaType.Long, c => get(c.Look), (r, c, v) => put(c.Look, Within(r, v, low, high)));

    private static int Within(VbaRunner r, object? v, int low, int high) => r.Convert.ToInt(v) is var n && n >= low && n <= high ? n : throw new VbaError(380);

    private static VbaMember Color(string name, Func<VbaControl, uint> get, Action<VbaControl, uint> put) => OfControl(name, VbaType.Long, c => (int)get(c.Look), (r, c, v) => put(c.Look, (uint)r.Convert.ToInt(v)));

    private static VbaMember InWords(string name, Func<VbaControl, string> get, Action<VbaControl, string> put) => OfControl(name, VbaType.String, c => get(c.Look), (r, c, v) => put(c.Look, Held(r.Convert.ToText(v))));

    /// <summary>What stays on a window counts as memory of the macro.</summary>
    private static string Held(string text)
    {
        Room(text.Length);
        return text;
    }

    private static double InPoints(VbaRunner r, object? v, bool mayBeLess = false) => r.Convert.ToDouble(v) is var d && d is >= -100_000 and <= 100_000 && (d >= 0 || mayBeLess) ? Math.Round(d * 4, MidpointRounding.AwayFromZero) / 4 : throw new VbaError(380);

    private static VbaMember Size(string name, Func<LiveControl, double> get, Action<LiveControl, double> put, bool mayBeLess = false) => OfControl(name, VbaType.Single, c => (float)get(c), (r, c, v) => put(c, InPoints(r, v, mayBeLess)));

    /// <summary>It is remembered, but nothing here depends on it.</summary>
    private static VbaMember Remembered(string name, object? usual, VbaType type) => OfControl(name, type, c => c.Kept.TryGetValue(name, out var v) ? v : usual, (r, c, v) => c.Kept[name] = r.Convert.To(v, type));

    private static VbaObject Holder(LiveControl? c) => c is null ? VbaObject.Nothing : c.Kind == VbaControlKind.Form ? c.Thing! : VbaWidget.For(c);

    // ---- What every control has ----

    private static VbaMember[] Everywhere(VbaControlKind kind) =>
    [
        OfControl("Name", VbaType.String, c => c.Name, null),
        Size("Left", c => c.Look.Left, (c, v) => c.Look.Left = v, true), Size("Top", c => c.Look.Top, (c, v) => c.Look.Top = v, true), Size("Width", c => c.Look.Width, (c, v) => c.Look.Width = v), Size("Height", c => c.Look.Height, (c, v) => c.Look.Height = v),
        OfControl("Visible", VbaType.Boolean, c => c.Look.IsVisible, (r, c, v) =>
        {
            c.Look.IsVisible = r.Convert.ToBool(v);
            r.Unseat(c.Form);
        }),
        OfControl("TabIndex", VbaType.Integer, c => (short)Math.Min((int)short.MaxValue, LiveForm.Ordered(c.On!).ToList().IndexOf(c)), (r, c, v) =>
        {
            var all = LiveForm.Ordered(c.On!).ToList();
            all.Remove(c);
            all.Insert(Math.Min(Within(r, v, 0, short.MaxValue), all.Count), c);
            for (var i = 0; i < all.Count; i++)
            {
                all[i].Look.TabIndex = i;
            }
        }),
        YesNo("TabStop", c => c.IsTabStop, (c, v) => c.IsTabStop = v),
        InWords("Tag", c => c.Tag, (c, v) => c.Tag = v), InWords("ControlTipText", c => c.Tip, (c, v) => c.Tip = v), Remembered("HelpContextID", 0, VbaType.Long),
        Get("Parent", (_, o) => Holder(C(o).On), VbaType.Object), Get("Object", (_, o) => o, VbaType.Object),
        Do("SetFocus", (r, o, _) => r.GoTo(C(o))),
        Do("Move Left? Top? Width? Height? Layout?", (r, o, a) =>
        {
            var c = C(o);
            var look = c.Look;
            (look.Left, look.Top, look.Width, look.Height) = (IsLeft(a[0]) ? look.Left : InPoints(r, r.Plain(a[0]), true), IsLeft(a[1]) ? look.Top : InPoints(r, r.Plain(a[1]), true), IsLeft(a[2]) ? look.Width : InPoints(r, r.Plain(a[2])), IsLeft(a[3]) ? look.Height : InPoints(r, r.Plain(a[3])));
            c.Touch();
        }),
        Do("ZOrder zPosition?", (r, o, a) =>
        {
            var c = C(o);
            var on = c.On!;
            // The order of the keyboard is written down first, for that stays.
            foreach (var (x, i) in LiveForm.Ordered(on).ToList().Select((x, i) => (x, i)))
            {
                x.Look.TabIndex = i;
            }
            on.Inside.Remove(c);
            on.Inside.Insert(Or(r, a[0], 0) == 0 ? on.Inside.Count : 0, c);
            on.Touch();
        }),
        .. kind is VbaControlKind.TextBox or VbaControlKind.ComboBox or VbaControlKind.ListBox or VbaControlKind.CheckBox or VbaControlKind.OptionButton or VbaControlKind.ToggleButton or VbaControlKind.ScrollBar or VbaControlKind.SpinButton
            ? new[] { OfControl("ControlSource", VbaType.String, c => c.Look.ControlSource, (r, c, v) => r.Bind(c, r.Convert.ToText(v))) } : [],
    ];

    private static readonly string[] OldFont = ["FontName", "FontSize", "FontBold", "FontItalic", "FontUnderline", "FontStrikethru"];

    private static VbaMember[] Letters() =>
    [
        Get("Font", (_, o) => new VbaPart(NewFont!, C(o)), gives: "MSForms.NewFont"),
        .. new[] { "Name", "Size", "Bold", "Italic", "Underline", "Strikethrough" }.Select((name, i) => OfFont(OldFont[i], name)),
    ];

    private static VbaMember OfFont(string called, string part) => OfControl(called, part switch { "Name" => VbaType.String, "Size" => VbaType.Currency, _ => VbaType.Boolean },
        c => c.Look.Font is var f ? part switch { "Name" => f.Name, "Size" => new VbaCurrency((decimal)f.Size), "Bold" => f.IsBold, "Italic" => f.IsItalic, "Underline" => f.IsUnderlined, _ => (object)f.IsStruck } : null,
        (r, c, v) => c.Look.Font = part switch
        {
            "Name" => c.Look.Font with { Name = r.Convert.ToText(v) is { Length: > 0 and < 100 } n ? n : throw new VbaError(380) },
            "Size" => c.Look.Font with { Size = r.Convert.ToDouble(v) is >= 1 and <= 400 and var n ? n : throw new VbaError(380) },
            "Bold" => c.Look.Font with { IsBold = r.Convert.ToBool(v) },
            "Italic" => c.Look.Font with { IsItalic = r.Convert.ToBool(v) },
            "Underline" => c.Look.Font with { IsUnderlined = r.Convert.ToBool(v) },
            _ => c.Look.Font with { IsStruck = r.Convert.ToBool(v) },
        });

    private static VbaMember[] Looks() =>
    [
        OfControl("Enabled", VbaType.Boolean, c => c.Look.IsEnabled, (r, c, v) =>
        {
            c.Look.IsEnabled = r.Convert.ToBool(v);
            r.Unseat(c.Form);
        }),
        Color("BackColor", c => c.BackColor, (c, v) => c.BackColor = v), Color("ForeColor", c => c.ForeColor, (c, v) => c.ForeColor = v),
        Remembered("MousePointer", 0, VbaType.Long),
    ];

    private static VbaMember Behind() => Whole("BackStyle", 0, 1, c => c.IsTransparent ? 0 : 1, (c, v) => c.IsTransparent = v == 0);

    /// <summary>A line around it and an edge exclude each other: whoever sets one takes the other away.</summary>
    private static VbaMember[] Edged() =>
    [
        Color("BorderColor", c => c.BorderColor, (c, v) => c.BorderColor = v),
        Whole("BorderStyle", 0, 1, c => c.HasBorder ? 1 : 0, (c, v) => (c.HasBorder, c.SpecialEffect) = (v == 1, v == 1 ? 0 : c.SpecialEffect)),
        Effect(),
    ];

    private static VbaMember Effect() => Whole("SpecialEffect", 0, 6, c => c.SpecialEffect, (c, v) => (c.SpecialEffect, c.HasBorder) = (v is 4 or 5 ? throw new VbaError(380) : v, v == 0 && c.HasBorder));

    private static VbaMember Caption() => InWords("Caption", c => c.Caption, (c, v) => c.Caption = v);

    private static VbaMember[] InsideWords() => [Caption(), Letter(), YesNo("WordWrap", c => c.WrapsWords, (c, v) => c.WrapsWords = v), YesNo("AutoSize", c => c.SizesItself, (c, v) => c.SizesItself = v), Whole("PicturePosition", 0, 12, c => c.PicturePosition, (c, v) => c.PicturePosition = v), Picture()];

    private static VbaMember Letter() => InWords("Accelerator", c => c.Accelerator, (c, v) => c.Accelerator = v.Length > 0 ? v[..1] : "");

    private static VbaMember Align() => Whole("TextAlign", 1, 3, c => c.TextAlign, (c, v) => c.TextAlign = v);

    /// <summary>Only a picture that is on a window already, or none: no file is opened for it.</summary>
    private static VbaMember Picture() => new()
    {
        Name = "Picture", Type = VbaType.Object, Gives = "MSForms.StdPicture", TakesThing = true,
        Get = (_, o, _) => C(o).Look.Picture is { } p ? new VbaImage(p) : VbaObject.Nothing,
        Put = (_, o, _, v) =>
        {
            var c = C(o);
            c.Look.Picture = VbaRunner.Thing(v) is VbaImage i ? i.Bytes : VbaRunner.Thing(v).IsNothing ? null : throw new VbaError(13);
            c.Touch();
        },
    };

    private static VbaMember[] InsidePicture() =>
    [
        Picture(), Whole("PictureAlignment", 0, 4, c => c.PictureAlignment, (c, v) => c.PictureAlignment = v), YesNo("PictureTiling", c => c.TilesPicture, (c, v) => c.TilesPicture = v),
        Whole("PictureSizeMode", 0, 3, c => c.PictureSizeMode, (c, v) => c.PictureSizeMode = v == 2 ? throw new VbaError(380) : v),
    ];

    // ---- What has others on it ----

    private static VbaMember[] Holds() =>
    [
        Get("Controls", (_, o) => new VbaPart(Controls!, C(o)), gives: "MSForms.Controls"),
        Get("ActiveControl", (_, o) => Holder(C(o).Active), VbaType.Object),
        Get("InsideWidth", (_, o) => (float)InsideOf(C(o)).Width, VbaType.Single), Get("InsideHeight", (_, o) => (float)InsideOf(C(o)).Height, VbaType.Single),
        Whole("ScrollBars", 0, 3, c => c.ScrollBars, (c, v) => c.ScrollBars = v), Whole("KeepScrollBarsVisible", 0, 3, _ => 3, (_, _) => { }),
        Size("ScrollWidth", c => c.Look.ScrollWidth, (c, v) => c.Look.ScrollWidth = v), Size("ScrollHeight", c => c.Look.ScrollHeight, (c, v) => c.Look.ScrollHeight = v),
        Size("ScrollLeft", c => c.Look.ScrollLeft, (c, v) => c.Look.ScrollLeft = v), Size("ScrollTop", c => c.Look.ScrollTop, (c, v) => c.Look.ScrollTop = v),
        OfControl("Zoom", VbaType.Integer, c => (short)c.Look.Zoom, (r, c, v) => c.Look.Zoom = Within(r, v, 10, 400)), Remembered("Cycle", 0, VbaType.Long),
        Do("Repaint", (_, _, _) => { }),
    ];

    /// <summary>The room on a window or a frame. That of a frame is what its edge leaves (measured), without its bars.</summary>
    private static (double Width, double Height) InsideOf(LiveControl c)
    {
        var look = c.Look;
        if (c.Kind == VbaControlKind.Form)
        {
            return (Math.Max(0, c.Form.Width - VbaForm.FrameWidth), Math.Max(0, c.Form.Height - VbaForm.FrameHeight));
        }
        if (c.Kind == VbaControlKind.Page || look.ScrollBars != 0 || look.Caption.Length > 0)
        {
            // It depends on the height of the letters there.
            throw VbaRunner.Unsupported(c.Kind + ".InsideHeight");
        }
        var edge = look.SpecialEffect != 0 ? 3 : look.HasBorder ? 1.5 : 0;
        return (Math.Max(0, look.Width - edge), Math.Max(0, look.Height - edge));
    }

    public static readonly VbaClass ReturnInteger = new VbaClass("ReturnInteger").With(Property("Value", (_, o) => ((VbaReturn)o).Value, (r, o, v) => ((VbaReturn)o).Value = r.Convert.To(v, VbaType.Integer)!, VbaType.Integer)).Stands("Value");

    public static readonly VbaClass ReturnBoolean = new VbaClass("ReturnBoolean").With(Property("Value", (_, o) => ((VbaReturn)o).Value, (r, o, v) => ((VbaReturn)o).Value = r.Convert.ToBool(v), VbaType.Boolean)).Stands("Value");

    public static readonly VbaClass StdPicture = new("Picture");

    public static readonly VbaClass NewFont = new VbaClass("NewFont").With(
        OfFont("Name", "Name"), OfFont("Size", "Size"), OfFont("Bold", "Bold"), OfFont("Italic", "Italic"), OfFont("Underline", "Underline"), OfFont("Strikethrough", "Strikethrough"),
        OfControl("Weight", VbaType.Integer, c => (short)(c.Look.Font.IsBold ? 700 : 400), (r, c, v) => c.Look.Font = c.Look.Font with { IsBold = r.Convert.ToInt(v) >= 600 }), Remembered("Charset", (short)1, VbaType.Integer)).Stands("Name");

    /// <summary>The window itself: what its author has written comes on top of this, and everything on it.</summary>
    public static readonly VbaClass UserForm = new VbaClass("UserForm").With(
    [
        .. Holds(), .. Letters(), .. Looks(), .. Edged(), .. InsidePicture(), Caption(),
        Get("Name", (_, o) => F(o).Name, VbaType.String), InWords("Tag", c => c.Tag, (c, v) => c.Tag = v), Remembered("HelpContextID", 0, VbaType.Long), Remembered("WhatsThisButton", false, VbaType.Boolean), Remembered("WhatsThisHelp", false, VbaType.Boolean), Remembered("DrawBuffer", 32000, VbaType.Long),
        Size("Left", c => c.Form.Left, (c, v) => c.Form.Left = v, true), Size("Top", c => c.Form.Top, (c, v) => c.Form.Top = v, true),
        Size("Width", c => c.Form.Width, (c, v) => (c.Form.Width, c.Look.Width) = (v, Math.Max(0, v - VbaForm.FrameWidth))), Size("Height", c => c.Form.Height, (c, v) => (c.Form.Height, c.Look.Height) = (v, Math.Max(0, v - VbaForm.FrameHeight))),
        OfControl("StartUpPosition", VbaType.Integer, c => (short)c.Form.StartPosition, (r, c, v) => c.Form.StartPosition = Within(r, v, 0, 3)),
        Get("Visible", (_, o) => F(o).IsOpen, VbaType.Boolean),
        Get("ShowModal", (_, o) => F(o).Design.IsModal, VbaType.Boolean),
        Do("Show Modal?", (r, o, a) => r.Show(F(o), IsLeft(a[0]) ? null : r.Int(a[0]) != 0)),
        Do("Hide", (r, o, _) => r.Hide(F(o))),
        Do("Move Left? Top? Width? Height?", (r, o, a) =>
        {
            var f = F(o);
            (f.Left, f.Top) = (IsLeft(a[0]) ? f.Left : InPoints(r, r.Plain(a[0]), true), IsLeft(a[1]) ? f.Top : InPoints(r, r.Plain(a[1]), true));
            (f.Width, f.Height) = (IsLeft(a[2]) ? f.Width : InPoints(r, r.Plain(a[2])), IsLeft(a[3]) ? f.Height : InPoints(r, r.Plain(a[3])));
            (f.Window.Look.Width, f.Window.Look.Height) = (Math.Max(0, f.Width - VbaForm.FrameWidth), Math.Max(0, f.Height - VbaForm.FrameHeight));
            f.Window.Touch();
        }),
    ]).Items(Call("Item Index", (r, o, a) => ControlOf(r, C(o), a[0]), VbaType.Object));

    // ---- Lists of controls, pages and tabs ----

    private static VbaObject ControlOf(VbaRunner r, LiveControl on, object? index)
    {
        var plain = r.Plain(index);
        if (plain is string name)
        {
            return on.Form.Find(name) is { } found && IsOn(found, on) ? VbaWidget.For(found) : throw new VbaError(-2147024809, "Could not find the specified object.");
        }
        return r.Convert.ToInt(plain) is >= 0 and var n && LiveForm.Of(on).ElementAtOrDefault(n) is { } c ? VbaWidget.For(c) : throw new VbaError(-2147024809, "Invalid argument.");
    }

    private static bool IsOn(LiveControl c, LiveControl on)
    {
        for (var x = c.On; x is not null; x = x.On)
        {
            if (x == on)
            {
                return true;
            }
        }
        return false;
    }

    private static readonly (string Word, VbaControlKind Kind, double Width, double Height)[] New =
    [
        ("Label", VbaControlKind.Label, 72, 18), ("TextBox", VbaControlKind.TextBox, 72, 18), ("CommandButton", VbaControlKind.CommandButton, 72, 24), ("CheckBox", VbaControlKind.CheckBox, 108, 18), ("OptionButton", VbaControlKind.OptionButton, 108, 18), ("ToggleButton", VbaControlKind.ToggleButton, 36, 40),
        ("ListBox", VbaControlKind.ListBox, 72, 72), ("ComboBox", VbaControlKind.ComboBox, 72, 18), ("Frame", VbaControlKind.Frame, 216, 144), ("MultiPage", VbaControlKind.MultiPage, 144, 108), ("TabStrip", VbaControlKind.TabStrip, 144, 108), ("ScrollBar", VbaControlKind.ScrollBar, 12.75, 63.75),
        ("SpinButton", VbaControlKind.SpinButton, 12.75, 25.5), ("Image", VbaControlKind.Image, 72, 72),
    ];

    /// <summary>What a control is like when it has just been made, as Excel makes it.</summary>
    internal static VbaControl Usual(VbaControlKind kind, string name)
    {
        var (_, _, width, height) = Array.Find(New, n => n.Kind == kind);
        var isBox = kind is VbaControlKind.TextBox or VbaControlKind.ListBox or VbaControlKind.ComboBox;
        return new VbaControl
        {
            Kind = kind, Name = name, Width = width, Height = height, BackColor = isBox ? VbaControl.WindowColor : VbaControl.ButtonFace, ForeColor = isBox ? VbaControl.WindowText : VbaControl.ButtonText, Value = kind is VbaControlKind.CheckBox or VbaControlKind.OptionButton or VbaControlKind.ToggleButton ? "0" : "",
            SpecialEffect = isBox || kind is VbaControlKind.CheckBox or VbaControlKind.OptionButton ? 2 : kind == VbaControlKind.Frame ? 3 : 0, HasBorder = kind == VbaControlKind.Image, IsTabStop = kind is not (VbaControlKind.Label or VbaControlKind.Image), Max = kind == VbaControlKind.SpinButton ? 100 : 32767,
            MatchEntry = kind == VbaControlKind.ListBox ? 0 : 1, ShowDropButton = kind == VbaControlKind.ComboBox ? 2 : 0, TextAlign = kind is VbaControlKind.CommandButton or VbaControlKind.ToggleButton ? 2 : 1,
        };
    }

    private static string FreeName(LiveForm f, string word)
    {
        var n = 1;
        while (f.Find(word + n) is not null)
        {
            n++;
            Formulas.WorkGuard.Tick();
        }
        return word + n;
    }

    public static readonly VbaClass Controls = new VbaClass("Controls").With(
        Get("Count", (_, o) => LiveForm.Of(C(o)).Count(), VbaType.Long),
        Call("Item Index", (r, o, a) => ControlOf(r, C(o), a[0]), VbaType.Object),
        Call("Add ProgID Name? Visible?", (r, o, a) =>
        {
            var on = C(o);
            var words = r.Text(a[0]).Split('.');
            var i = words is ["Forms", var word, "1"] ? Array.FindIndex(New, n => n.Word.Equals(word, StringComparison.OrdinalIgnoreCase)) : -1;
            if (i < 0)
            {
                // A control of another program would be started by its name.
                throw new Macros.MacroRefusedException("macro.vba.outside", Shortened(r.Text(a[0]), 100));
            }
            var deep = 0;
            for (var c = on; c.On is not null; c = c.On)
            {
                deep++;
            }
            if (on.Kind == VbaControlKind.MultiPage || on.Form.All.Count() >= VbaFormReader.MostControls || deep >= VbaFormReader.MostDeep)
            {
                throw new VbaError(on.Kind == VbaControlKind.MultiPage ? 438 : 7);
            }
            var name = IsLeft(a[1]) ? FreeName(on.Form, New[i].Word) : r.Text(a[1]);
            if (name.Length == 0 || on.Form.Find(name) is not null)
            {
                throw VbaRunner.Unsupported("Controls.Add " + Shortened(name, 100));
            }
            Formulas.WorkGuard.Need(1_100_000);
            var look = Usual(New[i].Kind, name);
            look.IsVisible = IsLeft(a[2]) || r.Bool(a[2]);
            look.TabIndex = on.Inside.Count == 0 ? 0 : on.Inside.Max(x => x.Look.TabIndex) + 1;
            var made = new LiveControl(on.Form, look, on) { IsAdded = true };
            on.Form.Add(made, on);
            if (look.Kind is VbaControlKind.MultiPage or VbaControlKind.TabStrip)
            {
                AddPage(made, null, null, 0);
                AddPage(made, null, null, 1);
            }
            return VbaWidget.For(made);
        }, VbaType.Object),
        Do("Remove Index", (r, o, a) =>
        {
            var c = ((VbaWidget)ControlOf(r, C(o), a[0])).Of;
            if (!c.IsAdded)
            {
                throw new VbaError(444);
            }
            var form = c.Form;
            form.Remove(c);
            r.Unseat(form);
        }),
        Get("_NewEnum", (_, o) => new VbaSequence(o), VbaType.Object));

    /// <summary>A page, or a tab without one.</summary>
    private static void AddPage(LiveControl c, string? name, string? caption, int at)
    {
        if (c.Look.Tabs.Count >= 500)
        {
            throw new VbaError(7);
        }
        var word = c.Kind == VbaControlKind.MultiPage ? "Page" : "Tab";
        for (var n = 1; name is null; n++)
        {
            name = c.Look.Tabs.Any(t => t.Name.Equals(word + n, StringComparison.OrdinalIgnoreCase)) || c.Kind == VbaControlKind.MultiPage && c.Form.Find(word + n) is not null ? null : word + n;
        }
        if (c.Look.Tabs.Any(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new VbaError(380);
        }
        if (c.Kind == VbaControlKind.MultiPage)
        {
            var page = new LiveControl(c.Form, new VbaControl { Kind = VbaControlKind.Page, Name = name, Caption = caption ?? name, Width = c.Look.Width, Height = c.Look.Height }, c) { IsAdded = true };
            c.Form.Add(page, c);
            c.Inside.Remove(page);
            c.Inside.Insert(at, page);
        }
        c.Look.Tabs = [.. c.Look.Tabs.Take(at), new VbaTab(name, caption ?? name, "", ""), .. c.Look.Tabs.Skip(at)];
        // The one that was in front stays there.
        c.Number = c.Number < 0 ? 0 : c.Look.Tabs.Count > 1 && at <= c.Number ? c.Number + 1 : c.Number;
        c.Touch();
    }

    private static int PageOf(VbaRunner r, LiveControl c, object? index)
    {
        var plain = r.Plain(index);
        var n = plain is string name ? c.Look.Tabs.ToList().FindIndex(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) : r.Convert.ToInt(plain);
        return n >= 0 && n < c.Look.Tabs.Count ? n : throw new VbaError(-2147024809, "Invalid argument.");
    }

    private static VbaObject PageAt(LiveControl c, int n) => c.Kind == VbaControlKind.MultiPage ? VbaWidget.For(c.Inside[n]) : new VbaPart(FormTab!, c, n);

    private static VbaClass ListOfPages(string name) => new VbaClass(name).With(
        Get("Count", (_, o) => C(o).Look.Tabs.Count, VbaType.Long),
        Call("Item Index", (r, o, a) => PageAt(C(o), PageOf(r, C(o), a[0])), VbaType.Object, gives: name == "Pages" ? "MSForms.Page" : "MSForms.Tab"),
        Call("Add Name? Caption? Index?", (r, o, a) =>
        {
            var c = C(o);
            var at = IsLeft(a[2]) ? c.Look.Tabs.Count : Within(r, r.Plain(a[2]), 0, c.Look.Tabs.Count);
            Formulas.WorkGuard.Need(1_100_000);
            AddPage(c, IsLeft(a[0]) ? null : r.Text(a[0]), IsLeft(a[1]) ? null : r.Text(a[1]), at);
            return PageAt(c, at);
        }, VbaType.Object, gives: name == "Pages" ? "MSForms.Page" : "MSForms.Tab"),
        Do("Remove Index", (r, o, a) => r.RemovePage(C(o), PageOf(r, C(o), a[0]))),
        Do("Clear", (r, o, _) =>
        {
            for (var c = C(o); c.Look.Tabs.Count > 0;)
            {
                r.RemovePage(c, c.Look.Tabs.Count - 1);
            }
        }),
        Get("_NewEnum", (_, o) => new VbaSequence(o), VbaType.Object));

    public static readonly VbaClass Pages = ListOfPages("Pages"), Tabs = ListOfPages("Tabs");

    private static VbaTab TabOf(VbaObject o) => C(o).Look.Tabs.ElementAtOrDefault(((VbaPart)o).Number) ?? throw new VbaError(424);

    private static void PutTab(LiveControl c, int at, Func<VbaTab, VbaTab> change)
    {
        c.Look.Tabs = [.. c.Look.Tabs.Select((t, i) => i == at ? change(t) : t)];
        c.Touch();
    }

    private static VbaMember OfTab(string name, VbaType type, Func<VbaTab, object?> get, Func<VbaRunner, VbaTab, object?, VbaTab>? put) => put is null ? Get(name, (_, o) => get(TabOf(o)), type)
        : Property(name, (_, o) => get(TabOf(o)), (r, o, v) => PutTab(C(o), ((VbaPart)o).Number, t => put(r, t, v)), type);

    public static readonly VbaClass FormTab = new VbaClass("Tab").With(
        OfTab("Name", VbaType.String, t => t.Name, null), OfTab("Caption", VbaType.String, t => t.Caption, (r, t, v) => t with { Caption = Held(r.Convert.ToText(v)) }), OfTab("ControlTipText", VbaType.String, t => t.Tip, (r, t, v) => t with { Tip = Held(r.Convert.ToText(v)) }),
        OfTab("Accelerator", VbaType.String, t => t.Accelerator, (r, t, v) => t with { Accelerator = r.Convert.ToText(v) is { Length: > 0 } s ? s[..1] : "" }), OfTab("Enabled", VbaType.Boolean, t => t.IsEnabled, (r, t, v) => t with { IsEnabled = r.Convert.ToBool(v) }),
        OfTab("Visible", VbaType.Boolean, t => t.IsVisible, (r, t, v) => t with { IsVisible = r.Convert.ToBool(v) }), Get("Index", (_, o) => TabOf(o) is not null ? ((VbaPart)o).Number : 0, VbaType.Long));

    /// <summary>What a page has besides what stands on it is kept with its tab.</summary>
    private static VbaMember OfPage(string name, VbaType type, Func<VbaTab, object?> get, Action<VbaRunner, LiveControl, object?>? put) => OfControl(name, type, c => get(c.On!.Look.Tabs[c.On.Inside.IndexOf(c) is >= 0 and var i ? i : throw new VbaError(91)]), put);

    private static void PutPage(LiveControl page, Func<VbaTab, VbaTab> change) => PutTab(page.On!, page.On!.Inside.IndexOf(page) is >= 0 and var i ? i : throw new VbaError(91), change);

    public static readonly VbaClass Page = new VbaClass("Page").With(
    [
        .. Holds(), .. InsidePicture(), OfControl("Name", VbaType.String, c => c.Name, null), InWords("Tag", c => c.Tag, (c, v) => c.Tag = v), Get("Parent", (_, o) => Holder(C(o).On), VbaType.Object), Get("Index", (_, o) => C(o).On!.Inside.IndexOf(C(o)), VbaType.Long),
        OfPage("Caption", VbaType.String, t => t.Caption, (r, c, v) =>
        {
            c.Look.Caption = Held(r.Convert.ToText(v));
            PutPage(c, t => t with { Caption = c.Look.Caption });
        }),
        OfPage("ControlTipText", VbaType.String, t => t.Tip, (r, c, v) => PutPage(c, t => t with { Tip = Held(r.Convert.ToText(v)) })), OfPage("Accelerator", VbaType.String, t => t.Accelerator, (r, c, v) => PutPage(c, t => t with { Accelerator = r.Convert.ToText(v) is { Length: > 0 } s ? s[..1] : "" })),
        OfPage("Enabled", VbaType.Boolean, t => t.IsEnabled, (r, c, v) =>
        {
            c.Look.IsEnabled = r.Convert.ToBool(v);
            PutPage(c, t => t with { IsEnabled = c.Look.IsEnabled });
        }),
        OfPage("Visible", VbaType.Boolean, t => t.IsVisible, (r, c, v) =>
        {
            c.Look.IsVisible = r.Convert.ToBool(v);
            PutPage(c, t => t with { IsVisible = c.Look.IsVisible });
            r.LeavePage(c.On!);
        }),
    ]).Items(Call("Item Index", (r, o, a) => ControlOf(r, C(o), a[0]), VbaType.Object));

    private static VbaMember[] InsideTabs() =>
    [
        Property("Value", (_, o) => C(o).Number, (r, o, v) => r.Turn(C(o), Within(r, v, -1, C(o).Look.Tabs.Count - 1)), VbaType.Long),
        Get("SelectedItem", (_, o) => C(o) is { Number: >= 0 } c ? PageAt(c, c.Number) : VbaObject.Nothing, VbaType.Object),
        Whole("TabOrientation", 0, 3, c => c.TabOrientation, (c, v) => c.TabOrientation = v), Whole("Style", 0, 2, c => c.TabStyle, (c, v) => c.TabStyle = v), YesNo("MultiRow", c => c.HasRowsOfTabs, (c, v) => c.HasRowsOfTabs = v),
        Size("TabFixedWidth", c => c.Look.TabWidth, (c, v) => c.Look.TabWidth = v), Size("TabFixedHeight", c => c.Look.TabHeight, (c, v) => c.Look.TabHeight = v),
    ];

    // ---- One by one ----

    public static readonly VbaClass FormLabel = new VbaClass("Label").With([.. Everywhere(VbaControlKind.Label), .. Letters(), .. Looks(), .. Edged(), .. InsideWords(), Behind(), Align()]).Stands("Caption");

    public static readonly VbaClass FormImage = new VbaClass("Image").With([.. Everywhere(VbaControlKind.Image), .. Looks().Where(m => m.Name != "ForeColor"), .. Edged(), .. InsidePicture(), Behind(), YesNo("AutoSize", c => c.SizesItself, (c, v) => c.SizesItself = v)]);

    public static readonly VbaClass CommandButton = new VbaClass("CommandButton").With(
    [
        .. Everywhere(VbaControlKind.CommandButton), .. Letters(), .. Looks(), .. InsideWords(), Behind(), YesNo("Locked", c => c.IsLocked, (c, v) => c.IsLocked = v), YesNo("TakeFocusOnClick", c => c.TakesFocus, (c, v) => c.TakesFocus = v),
        Property("Value", (_, _) => false, (r, o, v) =>
        {
            // Yes presses it.
            if (r.Convert.ToBool(v))
            {
                r.Click(C(o));
            }
        }, VbaType.Boolean),
        OfControl("Default", VbaType.Boolean, c => c.Look.IsDefault, (r, c, v) => Only(c, r.Convert.ToBool(v), (x, on) => x.Look.IsDefault = on)), OfControl("Cancel", VbaType.Boolean, c => c.Look.IsCancel, (r, c, v) => Only(c, r.Convert.ToBool(v), (x, on) => x.Look.IsCancel = on)),
    ]).Stands("Value");

    /// <summary>On a window it is only one of them.</summary>
    private static void Only(LiveControl c, bool value, Action<LiveControl, bool> put)
    {
        foreach (var other in value ? c.Form.All.Where(x => x.Kind == VbaControlKind.CommandButton) : [])
        {
            put(other, false);
            other.Touch();
        }
        put(c, value);
    }

    private static VbaClass Ticked(string name, VbaControlKind kind) => new VbaClass(name).With(
    [
        .. Everywhere(kind), .. Letters(), .. Looks(), .. InsideWords(), Behind(), Align(), YesNo("Locked", c => c.IsLocked, (c, v) => c.IsLocked = v), YesNo("TripleState", c => c.HasThreeStates, (c, v) => c.HasThreeStates = v),
        Property("Value", (_, o) => C(o).IsOn is { } on ? on : VbaNull.Value, (r, o, v) => r.Switch(C(o), Ticks(r, v)), VbaType.Variant),
        .. kind == VbaControlKind.ToggleButton ? [] : new[] { Effect(), InWords("GroupName", c => c.GroupName, (c, v) => c.GroupName = v), Whole("Alignment", 0, 1, c => c.TextComesFirst ? 0 : 1, (c, v) => c.TextComesFirst = v == 0) },
    ]).Stands("Value");

    /// <summary>What a box makes of a value (measured): everything that is neither yes nor no in its eyes is neither of them.</summary>
    private static bool? Ticks(VbaRunner r, object? v) => v switch
    {
        bool b => b,
        null or VbaNull => null,
        string s => s.Trim().ToUpperInvariant() switch { "TRUE" or "1" => true, "FALSE" or "0" => false, _ => null },
        _ => VbaConvert.IsNumber(v) ? r.Convert.ToDouble(v) switch { 1 or -1 => true, 0 => false, _ => null } : null,
    };

    public static readonly VbaClass CheckBox = Ticked("CheckBox", VbaControlKind.CheckBox), OptionButton = Ticked("OptionButton", VbaControlKind.OptionButton), ToggleButton = Ticked("ToggleButton", VbaControlKind.ToggleButton);

    /// <summary>What the place for writing in a box has.</summary>
    private static VbaMember[] Written() =>
    [
        Property("Text", (r, o) => r.Followed(C(o)).Text, (r, o, v) => r.PutText(C(o), r.Convert.ToText(v), "Text"), VbaType.String),
        Get("TextLength", (_, o) => C(o).Text.Length, VbaType.Long),
        OfControl("SelStart", VbaType.Long, c => c.SelStart, (r, c, v) => (c.SelStart, c.SelLength, c.Marks) = (Math.Min(Within(r, v, 0, int.MaxValue), c.Text.Length), 0, c.Marks + 1)),
        OfControl("SelLength", VbaType.Long, c => c.SelLength, (r, c, v) => (c.SelLength, c.Marks) = (Math.Min(Within(r, v, 0, int.MaxValue), c.Text.Length - c.SelStart), c.Marks + 1)),
        Property("SelText", (_, o) => C(o) is var c ? c.Text.Substring(c.SelStart, c.SelLength) : "", (r, o, v) =>
        {
            var c = C(o);
            r.PutText(c, string.Concat(c.Text.AsSpan(0, c.SelStart), Held(r.Convert.ToText(v)), c.Text.AsSpan(c.SelStart + c.SelLength)), "SelText", c.SelStart + r.Convert.ToText(v).Length);
        }, VbaType.String),
        Whole("MaxLength", 0, int.MaxValue, c => c.MaxLength, (c, v) => c.MaxLength = v), YesNo("Locked", c => c.IsLocked, (c, v) => c.IsLocked = v), YesNo("AutoSize", c => c.SizesItself, (c, v) => c.SizesItself = v), YesNo("AutoTab", c => c.MovesOnWhenFull, (c, v) => c.MovesOnWhenFull = v),
        Remembered("HideSelection", true, VbaType.Boolean), Remembered("SelectionMargin", true, VbaType.Boolean), Remembered("AutoWordSelect", true, VbaType.Boolean), Remembered("EnterFieldBehavior", 0, VbaType.Long), Remembered("DragBehavior", 0, VbaType.Long), Remembered("IMEMode", 0, VbaType.Long),
    ];

    public static readonly VbaClass TextBox = new VbaClass("TextBox").With(
    [
        .. Everywhere(VbaControlKind.TextBox), .. Letters(), .. Looks(), .. Edged(), .. Written(), Behind(), Align(),
        Property("Value", (r, o) => r.Followed(C(o)).Text, (r, o, v) => r.PutText(C(o), Held(LiveControl.Words(v)), "Value"), VbaType.Variant),
        YesNo("MultiLine", c => c.HasLines, (c, v) => c.HasLines = v), YesNo("WordWrap", c => c.WrapsWords, (c, v) => c.WrapsWords = v), YesNo("EnterKeyBehavior", c => c.TakesEnter, (c, v) => c.TakesEnter = v), YesNo("TabKeyBehavior", c => c.TakesTab, (c, v) => c.TakesTab = v),
        InWords("PasswordChar", c => c.PasswordChar, (c, v) => c.PasswordChar = v.Length > 0 ? v[..1] : ""), Whole("ScrollBars", 0, 3, c => c.ScrollBars, (c, v) => c.ScrollBars = v), Remembered("IntegralHeight", true, VbaType.Boolean),
    ]).Stands("Value");

    // ---- Lists ----

    private static VbaMember[] Listed(VbaControlKind kind) =>
    [
        Get("ListCount", (r, o) => r.Listed(C(o)).Rows.Count, VbaType.Long),
        Property("ListIndex", (_, o) => C(o).Row, (r, o, v) => r.ChooseRow(C(o), v is VbaNull ? -1 : Within(r, v, -1, r.Listed(C(o)).Rows.Count - 1)), VbaType.Variant),
        Property("Value", (r, o) => r.ValueOf(C(o)), (r, o, v) => r.PutValue(C(o), v), VbaType.Variant),
        Do("AddItem Item? Index?", (r, o, a) => r.AddRow(C(o), IsLeft(a[0]) ? null : r.Plain(a[0]), IsLeft(a[1]) ? null : r.Int(a[1]))),
        Do("RemoveItem Index", (r, o, a) => r.RemoveRow(C(o), r.Int(a[0]))),
        Do("Clear", (r, o, _) => r.ClearRows(C(o))),
        Make("List Row? Column?", (r, o, a) => r.CellsOf(C(o), a[0], a[1], false), (r, o, a, v) => r.PutCells(C(o), a[0], a[1], v, false), VbaType.Variant, null),
        Make("Column Column? Row?", (r, o, a) => r.CellsOf(C(o), a[1], a[0], true), (r, o, a, v) => r.PutCells(C(o), a[1], a[0], v, true), VbaType.Variant, null),
        OfControl("BoundColumn", VbaType.Variant, c => c.Look.BoundColumn, (r, c, v) => c.Look.BoundColumn = Within(r, v, 0, 1000)), OfControl("TextColumn", VbaType.Variant, c => c.Look.TextColumn, (r, c, v) => c.Look.TextColumn = Within(r, v, -1, 1000)),
        OfControl("ColumnCount", VbaType.Long, c => c.Look.ColumnCount, (r, c, v) => c.Look.ColumnCount = Within(r, v, -1, 1000)), YesNo("ColumnHeads", c => c.HasColumnHeads, (c, v) => c.HasColumnHeads = v),
        OfControl("ColumnWidths", VbaType.String, c => string.Join(';', c.Look.ColumnWidths.Select(w => w < 0 ? "" : w.ToString("0.##", CultureInfo.InvariantCulture) + " pt")), (r, c, v) => c.Look.ColumnWidths = Widths(r.Convert.ToText(v))),
        OfControl("ListWidth", VbaType.Variant, c => c.Look.ListWidth.ToString("0.##", CultureInfo.InvariantCulture) + " pt", (r, c, v) => c.Look.ListWidth = v is string s ? Widths(s) is [>= 0 and var w] ? w : throw new VbaError(380) : InPoints(r, v)),
        OfControl("RowSource", VbaType.String, c => c.Look.RowSource, (r, c, v) => r.TakeRows(c, r.Convert.ToText(v))),
        Whole("ListStyle", 0, 1, c => c.ShowsOptions ? 1 : 0, (c, v) => c.ShowsOptions = v == 1), Whole("MatchEntry", 0, 2, c => c.MatchEntry, (c, v) => c.MatchEntry = v),
        // Where the list is scrolled to is seen by the user only.
        OfControl("TopIndex", VbaType.Variant, c => c.TopRow >= 0 ? c.TopRow : c.Rows.Count > 0 ? 0 : -1, (r, c, v) => c.TopRow = c.Rows.Count == 0 ? -1 : Within(r, v, 0, int.MaxValue) is var n ? Math.Min(n, c.Rows.Count - 1) : 0),
    ];

    /// <summary>"20;0;30 pt", in points unless it says something else; nothing between two signs leaves the width open.</summary>
    private static List<double> Widths(string text)
    {
        var all = new List<double>();
        foreach (var part in text.Length == 0 ? [] : text.Split(';').Take(1000))
        {
            var word = part.Trim();
            var number = word.TrimEnd([.. "abcdefghijklmnopqrstuvwxyz\" "]);
            var unit = word[number.Length..].Trim().ToLowerInvariant() switch { "" or "pt" => 1, "cm" => 28.35, "in" or "\"" => 72, _ => 0 };
            if (word.Length == 0)
            {
                all.Add(-1);
                continue;
            }
            all.Add(unit > 0 && double.TryParse(number.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n is >= -1 and <= 100_000 ? n < 0 ? -1 : Math.Round(n * unit, 2) : throw new VbaError(380));
        }
        return all;
    }

    public static readonly VbaClass ListBox = new VbaClass("ListBox").With(
    [
        .. Everywhere(VbaControlKind.ListBox), .. Letters(), .. Looks(), .. Edged(), .. Listed(VbaControlKind.ListBox), Align(), YesNo("Locked", c => c.IsLocked, (c, v) => c.IsLocked = v), Remembered("IntegralHeight", true, VbaType.Boolean), Remembered("IMEMode", 0, VbaType.Long),
        Property("Text", (r, o) => r.TextOf(C(o)), (r, o, v) => r.PutRowText(C(o), r.Convert.ToText(v)), VbaType.String),
        Make("Selected Row", (r, o, a) => r.Listed(C(o)).IsChosen(r.Int(a[0])), (r, o, a, v) => r.Mark(C(o), r.Int(a[0]), r.Convert.ToBool(v)), VbaType.Boolean, null),
        Property("MultiSelect", (_, o) => C(o).Look.MultiSelect, (r, o, v) => r.TakeSeveral(C(o), Within(r, v, 0, 2)), VbaType.Long),
    ]).Stands("Value");

    public static readonly VbaClass ComboBox = new VbaClass("ComboBox").With(
    [
        .. Everywhere(VbaControlKind.ComboBox), .. Letters(), .. Looks(), .. Edged(), .. Listed(VbaControlKind.ComboBox), .. Written(), Behind(), Align(),
        Whole("Style", 0, 2, c => c.OnlyChooses ? 2 : 0, (c, v) => c.OnlyChooses = v == 1 ? throw new VbaError(380) : v == 2), Whole("ListRows", 1, 32767, c => c.ListRows, (c, v) => c.ListRows = v), Whole("ShowDropButtonWhen", 0, 2, c => c.ShowDropButton, (c, v) => c.ShowDropButton = v),
        Remembered("DropButtonStyle", 1, VbaType.Long), YesNo("MatchRequired", c => c.NeedsMatch, (c, v) => c.NeedsMatch = v), OfControl("MatchFound", VbaType.Boolean, c => c.Row >= 0, null), Do("DropDown", (r, o, _) => r.DropDown(C(o))),
    ]).Stands("Value");

    // ---- Bars ----

    private static VbaMember[] Bar(bool isSpin) =>
    [
        .. Everywhere(isSpin ? VbaControlKind.SpinButton : VbaControlKind.ScrollBar), .. Looks(),
        Property("Value", (r, o) => r.Followed(C(o)).Number, (r, o, v) =>
        {
            var look = C(o).Look;
            r.Slide(C(o), Within(r, v, Math.Min(look.Min, look.Max), Math.Max(look.Min, look.Max)));
        }, VbaType.Long),
        Property("Min", (_, o) => C(o).Look.Min, (r, o, v) =>
        {
            C(o).Look.Min = r.Convert.ToInt(v);
            C(o).Touch();
        }, VbaType.Long),
        Property("Max", (_, o) => C(o).Look.Max, (r, o, v) =>
        {
            var c = C(o);
            c.Look.Max = r.Convert.ToInt(v);
            c.Touch();
            // What lies behind the new end comes back to it.
            if (c.Look.Max >= c.Look.Min && c.Number > c.Look.Max)
            {
                r.Slide(c, c.Look.Max);
            }
        }, VbaType.Long),
        Whole("SmallChange", int.MinValue, int.MaxValue, c => c.SmallChange, (c, v) => c.SmallChange = v), .. isSpin ? [] : new[] { Whole("LargeChange", int.MinValue, int.MaxValue, c => c.LargeChange, (c, v) => c.LargeChange = v), Remembered("ProportionalThumb", true, VbaType.Boolean) },
        Whole("Orientation", -1, 1, c => c.Orientation, (c, v) => c.Orientation = v), Remembered("Delay", 50, VbaType.Long),
    ];

    public static readonly VbaClass ScrollBar = new VbaClass("ScrollBar").With(Bar(false)).Stands("Value"), SpinButton = new VbaClass("SpinButton").With(Bar(true)).Stands("Value");

    public static readonly VbaClass FormFrame = new VbaClass("Frame").With([.. Everywhere(VbaControlKind.Frame), .. Holds(), .. Letters(), .. Looks(), .. Edged(), .. InsidePicture(), Caption()]).Items(Call("Item Index", (r, o, a) => ControlOf(r, C(o), a[0]), VbaType.Object));

    public static readonly VbaClass MultiPage = new VbaClass("MultiPage").With([.. Everywhere(VbaControlKind.MultiPage), .. Letters(), .. Looks(), .. InsideTabs(), Get("Pages", (_, o) => new VbaPart(Pages!, C(o)), gives: "MSForms.Pages")]).Stands("Value");

    public static readonly VbaClass TabStrip = new VbaClass("TabStrip").With([.. Everywhere(VbaControlKind.TabStrip), .. Letters(), .. Looks(), .. InsideTabs(), Get("Tabs", (_, o) => new VbaPart(Tabs!, C(o)), gives: "MSForms.Tabs")]).Stands("Value");

    /// <summary>"As Control": one of any kind. What it has depends on which it is, so it is only looked for when the macro runs.</summary>
    public static readonly VbaClass Control = new("Control");

    /// <summary>The windows that are loaded just now.</summary>
    public static readonly VbaClass UserForms = new VbaClass("UserForms").With(
        Get("Count", (r, _) => r.Loaded.Count, VbaType.Long),
        Call("Item Index", (r, _, a) => r.Int(a[0]) is >= 0 and var n && n < r.Loaded.Count ? r.Loaded[n].Window.Thing : throw new VbaError(9), VbaType.Object));

    internal static VbaClass OfKind(VbaControlKind kind) => kind switch
    {
        VbaControlKind.Form => UserForm, VbaControlKind.Label => FormLabel, VbaControlKind.TextBox => TextBox, VbaControlKind.CommandButton => CommandButton, VbaControlKind.CheckBox => CheckBox, VbaControlKind.OptionButton => OptionButton, VbaControlKind.ToggleButton => ToggleButton,
        VbaControlKind.ListBox => ListBox, VbaControlKind.ComboBox => ComboBox, VbaControlKind.Frame => FormFrame, VbaControlKind.MultiPage => MultiPage, VbaControlKind.Page => Page, VbaControlKind.TabStrip => TabStrip, VbaControlKind.ScrollBar => ScrollBar, VbaControlKind.SpinButton => SpinButton,
        VbaControlKind.Image => FormImage, _ => Control,
    };

    /// <summary>The classes of that library. Those with a name Excel has as well are only meant with the name of the library before them: "As TextBox" is something else there.</summary>
    private static readonly Dictionary<string, VbaClass> OfForms = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> OfExcelToo = new(["Label", "TextBox", "CheckBox", "OptionButton", "ListBox", "ScrollBar", "Page", "Pages", "Tab"], StringComparer.OrdinalIgnoreCase);

    private static void NameForms()
    {
        foreach (var c in new[]
        {
            FormLabel, TextBox, CommandButton, CheckBox, OptionButton, ToggleButton, ListBox, ComboBox, FormFrame, MultiPage, Page, Pages, TabStrip, FormTab, Tabs, ScrollBar, SpinButton, FormImage, UserForm, Controls, Control, NewFont, ReturnInteger, ReturnBoolean,
        })
        {
            OfForms.Add(c.Name, c);
        }
        OfForms.Add("StdPicture", StdPicture);
        OfForms.Add("UserForms", UserForms);
    }

    /// <summary>What a window has: what all of them have, and what stands on it, by its name.</summary>
    internal static void Dress(VbaUserClass made, VbaForm design)
    {
        made.With(UserForm.Members.Values).Items(UserForm.Item!);
        foreach (var c in design.Window.All.Where(c => c.Kind is not (VbaControlKind.Form or VbaControlKind.Page)))
        {
            var name = c.Name;
            made.Members[name] = Get(name, (_, o) => F(o).Find(name) is { } found ? VbaWidget.For(found) : throw new VbaError(438), gives: "MSForms." + OfKind(c.Kind).Name);
        }
    }

    /// <summary>Which control a class is for; null when it is not one that tells anything.</summary>
    internal static VbaControlKind? ControlOf(VbaClass c) => Enum.GetValues<VbaControlKind>().Where(k => k is not (VbaControlKind.Form or VbaControlKind.Page or VbaControlKind.Other) && OfKind(k) == c).Select(k => (VbaControlKind?)k).FirstOrDefault();

    /// <summary>"MSForms.TextBox", or its name alone when nothing else is called so.</summary>
    private static VbaClass? InForms(string name) => name.StartsWith("MSForms.", StringComparison.OrdinalIgnoreCase) ? OfForms.GetValueOrDefault(name[8..]) : OfExcelToo.Contains(name) ? null : OfForms.GetValueOrDefault(name);

    internal static bool IsOfExcelToo(string name) => OfExcelToo.Contains(name);

    internal static IEnumerable<VbaClass> KindsOfForms => OfForms.Values;
}

/// <summary>A picture out of a window.</summary>
internal sealed class VbaImage(byte[] bytes) : VbaObject
{
    public override VbaClass Class => VbaClasses.StdPicture;

    public byte[] Bytes => bytes;
}
