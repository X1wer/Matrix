// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Forms;

namespace Matrix.Sheets.UI.Writing;

/// <summary>Something on a window, told in words.</summary>
public sealed record FormItem(VbaControl Control, int Depth, string Title, string About)
{
    public Thickness Indent => new(Math.Min(Depth, 6) * 16, 0, 0, 0);

    /// <summary>What is read aloud.</summary>
    public override string ToString() => Title + ", " + About;
}

/// <summary>What of the look is seen: where there is little room, only one of the two.</summary>
public enum FormPart { Both, Picture, Items }

/// <summary>
/// How a window of the macros looks: a picture of it, and everything on it as a list, for those who hear the page or want to know more than can be seen. What is
/// chosen in one of them is marked in the other, and the way to its macros is beside it.
/// </summary>
public sealed class FormLook : UserControl
{
    private readonly VbaModule _module;
    private readonly FormPicture _picture;
    private readonly ScrollViewer _frame = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = true, FocusVisualStyle = null, Padding = new Thickness(6) };
    private readonly TextBlock _note = new() { TextWrapping = TextWrapping.Wrap, FontSize = 17, Margin = new Thickness(0, 0, 0, 8) };
    private readonly WrapPanel _ways = new() { Margin = new Thickness(0, 4, 0, 4) };
    private readonly ListBox _list = new();
    private readonly System.Windows.Controls.Grid _all = new();
    private FormPart _part = FormPart.Both;
    private bool _choosing;

    public FormLook(VbaModule module)
    {
        (_module, Form) = (module, module.Form!);
        _picture = new FormPicture(Form);
        _picture.Pressed += c => Choose(c, reveal: true);
        _frame.Content = _picture;
        _frame.SizeChanged += (_, _) => Fit();
        _note.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        _list.SetResourceReference(StyleProperty, "BigList");
        _list.ItemTemplate = Line();
        _list.SelectionChanged += (_, _) =>
        {
            if (!_choosing && _list.SelectedItem is FormItem item)
            {
                Choose(item.Control, reveal: false);
            }
        };
        _list.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _ways.Children.OfType<Button>().FirstOrDefault() is { } first)
            {
                e.Handled = true;
                first.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }
        };
        var card = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(6), Child = _frame };
        card.SetResourceReference(Border.BackgroundProperty, "MxCardBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "MxBorderBrush");
        // The keyboard can be at it, to scroll it: that has to be seen.
        _frame.GotKeyboardFocus += (_, _) => card.SetResourceReference(Border.BorderBrushProperty, "MxAccentBrush");
        _frame.LostKeyboardFocus += (_, _) => card.SetResourceReference(Border.BorderBrushProperty, "MxBorderBrush");
        foreach (var (element, row) in new (UIElement, int)[] { (_note, 0), (card, 1), (_ways, 2), (_list, 3) })
        {
            _all.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            System.Windows.Controls.Grid.SetRow(element, row);
            _all.Children.Add(element);
        }
        Card = card;
        Content = _all;
        Tell();
        Show();
    }

    public VbaForm Form { get; }

    public FormPicture Picture => _picture;

    public ListBox List => _list;

    public ScrollViewer Frame => _frame;

    /// <summary>The buttons that lead to the macros of what is chosen.</summary>
    public WrapPanel Ways => _ways;

    private Border Card { get; }

    /// <summary>Somebody wants to see a macro of something on the window.</summary>
    public event Action<VbaProcedure>? Wanted;

    public FormPart Part
    {
        get => _part;
        set
        {
            if (_part != value)
            {
                _part = value;
                Show();
            }
        }
    }

    /// <summary>All of it in words, line by line; also what is copied.</summary>
    public IReadOnlyList<string> Said => [Loc.F("VbaLook_Window", _module.Name, Form.Window.Caption), .. _list.Items.Cast<FormItem>().Skip(1).Select(i => new string(' ', Math.Min(i.Depth, 20) * 2) + i.Title + " (" + i.About + ")")];

    private void Show()
    {
        var picture = _part != FormPart.Items;
        var items = _part != FormPart.Picture;
        Card.Visibility = picture ? Visibility.Visible : Visibility.Collapsed;
        // Where there is little room the picture gets all of it; what the note says is told with the picture then.
        _note.Visibility = _part == FormPart.Both ? Visibility.Visible : Visibility.Collapsed;
        _list.Visibility = items ? Visibility.Visible : Visibility.Collapsed;
        _all.RowDefinitions[1].Height = picture ? new GridLength(3, GridUnitType.Star) : GridLength.Auto;
        _all.RowDefinitions[3].Height = items ? new GridLength(2, GridUnitType.Star) : GridLength.Auto;
        ShowWays();
    }

    /// <summary>The texts, again after a change of the language.</summary>
    public void Tell()
    {
        _note.Text = Loc.Get("VbaLook_Note") + (Form.IsWhole ? "" : " " + Loc.Get("VbaLook_Broken"));
        AutomationProperties.SetName(_picture, Loc.F("VbaLook_Picture", Form.Window.Caption.Length > 0 ? Form.Window.Caption : _module.Name, Form.Window.All.Count() - 1));
        AutomationProperties.SetName(_frame, AutomationProperties.GetName(_picture));
        AutomationProperties.SetHelpText(_frame, _note.Text);
        _frame.ToolTip = _note.Text;
        AutomationProperties.SetName(_list, Loc.Get("VbaLook_List"));
        var items = new List<FormItem>();
        void Add(VbaControl c, int depth)
        {
            items.Add(new FormItem(c, depth, TitleOf(c), string.Join("; ", Facts(c))));
            foreach (var inside in c.Children)
            {
                Add(inside, depth + 1);
            }
        }
        Add(Form.Window, 0);
        var before = (_list.SelectedItem as FormItem)?.Control;
        _choosing = true;
        _list.ItemsSource = items;
        _list.SelectedItem = items.Find(i => i.Control == before);
        _choosing = false;
        ShowWays();
    }

    /// <summary>Marks something, on the picture and in the list.</summary>
    public void Choose(VbaControl c, bool reveal)
    {
        _choosing = true;
        _list.SelectedItem = _list.Items.Cast<FormItem>().FirstOrDefault(i => i.Control == c);
        _choosing = false;
        if (reveal && _list.SelectedItem is { } item && _list.IsVisible)
        {
            _list.ScrollIntoView(item);
        }
        _picture.Marked = c.Kind == VbaControlKind.Form ? null : c;
        if (_picture.Marked is not null && _picture.PlaceOf(c) is { } place)
        {
            place.Inflate(20, 20);
            _picture.BringIntoView(place);
        }
        ShowWays();
    }

    /// <summary>The macros that belong to something: Button1_Click, Button1_Enter…</summary>
    public IReadOnlyList<VbaProcedure> MacrosOf(VbaControl c)
    {
        var name = (c.Kind == VbaControlKind.Form ? "UserForm" : c.Name) + "_";
        return [.. _module.Procedures.Where(p => p.Name.Length > name.Length && p.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase) && !p.Name.AsSpan(name.Length).Contains('_'))];
    }

    private void ShowWays()
    {
        _ways.Children.Clear();
        if (_list.SelectedItem is not FormItem { Control: { } c })
        {
            _ways.Visibility = Visibility.Collapsed;
            return;
        }
        _ways.Visibility = Visibility.Visible;
        var macros = MacrosOf(c);
        var words = new TextBlock { Text = (_part == FormPart.Picture ? TitleOf(c) + ". " : "") + Loc.Get(macros.Count == 0 ? "VbaLook_NoCode" : "VbaLook_Ways"), FontSize = 17, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 4, 10, 4) };
        words.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        _ways.Children.Add(words);
        foreach (var p in macros)
        {
            var way = new Button { Content = new TextBlock { Text = p.Name, FontSize = 17 }, MinHeight = 40, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 2, 8, 2), ToolTip = Loc.F("VbaLook_WayHint", p.Name) };
            way.SetResourceReference(StyleProperty, "SecondaryButton");
            AutomationProperties.SetName(way, Loc.F("VbaLook_WayHint", p.Name));
            way.Click += (_, _) => Wanted?.Invoke(p);
            _ways.Children.Add(way);
        }
    }

    /// <summary>As large as there is room for, but never so small that nothing could be read: then it is scrolled.</summary>
    private void Fit()
    {
        if (_frame.ActualWidth < 40 || _frame.ActualHeight < 40)
        {
            return;
        }
        var (natural, room) = (_picture.Natural, new Size(_frame.ActualWidth - 16, _frame.ActualHeight - 16));
        _picture.Scale = Math.Clamp(Math.Min(room.Width / natural.Width, room.Height / natural.Height), 1, 3);
    }

    // ---- In words ----

    private static string Short(string text)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        return text.Length > 80 ? text[..80] + "…" : text;
    }

    public static string TitleOf(VbaControl c)
    {
        var kind = Loc.Get("VbaControl_" + c.Kind);
        var text = c.Caption.Length > 0 ? c.Caption : c.Kind is VbaControlKind.TextBox or VbaControlKind.ComboBox && c.PasswordChar.Length == 0 ? c.Value : "";
        return text.Length > 0 ? Loc.F("VbaLook_Title", kind, Short(text)) : kind;
    }

    /// <summary>What is worth knowing about it, its name first.</summary>
    private IEnumerable<string> Facts(VbaControl c)
    {
        yield return c.Name;
        if (!c.IsVisible)
        {
            yield return Loc.Get("VbaFact_Hidden");
        }
        if (!c.IsEnabled)
        {
            yield return Loc.Get("VbaFact_Off");
        }
        if (c.Kind is VbaControlKind.CheckBox or VbaControlKind.OptionButton or VbaControlKind.ToggleButton && c.Value == "1")
        {
            yield return Loc.Get("VbaFact_Chosen");
        }
        if (c.Kind == VbaControlKind.OptionButton && c.GroupName.Length > 0)
        {
            yield return Loc.F("VbaFact_Group", Short(c.GroupName));
        }
        if (c.IsLocked && c.Kind is VbaControlKind.TextBox or VbaControlKind.ComboBox)
        {
            yield return Loc.Get("VbaFact_Locked");
        }
        if (c.PasswordChar.Length > 0)
        {
            yield return Loc.F("VbaFact_Password", c.PasswordChar);
        }
        if (c.MaxLength > 0)
        {
            yield return Loc.F("VbaFact_MaxLength", c.MaxLength);
        }
        if (c.Kind == VbaControlKind.ListBox && c.MultiSelect > 0)
        {
            yield return Loc.Get("VbaFact_Several");
        }
        if (c.RowSource.Length > 0)
        {
            yield return Loc.F("VbaFact_Rows", Short(c.RowSource));
        }
        if (c.ControlSource.Length > 0)
        {
            yield return Loc.F("VbaFact_Cell", Short(c.ControlSource));
        }
        if (c.Kind is VbaControlKind.ScrollBar or VbaControlKind.SpinButton)
        {
            yield return Loc.F("VbaFact_Range", c.Min.ToString(CultureInfo.CurrentCulture), c.Max.ToString(CultureInfo.CurrentCulture), c.Position.ToString(CultureInfo.CurrentCulture));
        }
        if (c.IsDefault)
        {
            yield return Loc.Get("VbaFact_Enter");
        }
        if (c.IsCancel)
        {
            yield return Loc.Get("VbaFact_Esc");
        }
        if (c.Accelerator.Length > 0)
        {
            yield return Loc.F("VbaFact_Key", c.Accelerator.ToUpper(CultureInfo.CurrentCulture));
        }
        if (c.Picture is not null)
        {
            yield return Loc.Get(_picture.Shows(c) ? "VbaFact_Picture" : "VbaFact_NoPicture");
        }
        if (c.Tip.Length > 0)
        {
            yield return Loc.F("VbaFact_Tip", Short(c.Tip));
        }
    }

    private static DataTemplate Line() => (DataTemplate)System.Windows.Markup.XamlReader.Parse("""
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
          <StackPanel Margin="{Binding Indent}">
            <TextBlock Text="{Binding Title}" FontSize="18" FontWeight="SemiBold" TextWrapping="Wrap" />
            <TextBlock Text="{Binding About}" FontSize="15" TextWrapping="Wrap" />
          </StackPanel>
        </DataTemplate>
        """);
}
