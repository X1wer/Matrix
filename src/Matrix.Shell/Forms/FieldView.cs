// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Common.Forms;

namespace Matrix.Shell.Forms;

/// <summary>
/// One field of the form: what it is called, what stands in it, and beside it what helps to fill it in. While nobody types
/// into it, it shows the value as the table does ("1 250 Ft"); for typing it becomes what one would type ("1250").
/// </summary>
public sealed class FieldView : Grid
{
    private readonly RecordPage _page;
    private readonly TextBlock _label;
    private readonly StackPanel _tools = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _hint;
    private readonly StackPanel _wrong = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _wrongText;
    private readonly Symbol _lock = new() { Size = 20, Margin = new Thickness(10, 0, 2, 0) };
    private readonly WrapPanel _answers = new();
    private bool _showing;

    internal FieldView(RecordPage page, RecordEntry entry)
    {
        (_page, Entry) = (page, entry);
        Margin = new Thickness(0, 0, 0, 12);
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < 5; i++)
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        _label = new TextBlock { Style = Look("Body"), FontSize = 20, LineHeight = double.NaN };
        Box = new TextBox { Style = Look("Field"), FontSize = 22, MinHeight = 50, MaxHeight = 220, MaxLength = 32_767, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        ChoicesButton = Button("Form_Choices", new Symbol { Glyph = ((char)0xE70D).ToString(), Size = 18 });
        NowButton = Button("Form_Today", null);
        _tools.Children.Add(ChoicesButton);
        _tools.Children.Add(NowButton);
        _tools.Children.Add(_lock);
        var line = new DockPanel();
        DockPanel.SetDock(_tools, Dock.Right);
        line.Children.Add(_tools);
        line.Children.Add(Box);
        _hint = new TextBlock { Style = Look("Subtle"), Margin = new Thickness(2, 4, 0, 0) };
        _wrongText = new TextBlock { Style = Look("ErrorText"), Margin = new Thickness(2, 6, 0, 6) };
        Live.SetSetting(_wrongText, AutomationLiveSetting.Assertive);
        AcceptButton = Button("Form_Accept", null);
        ForgetButton = Button("Form_Forget", null);
        AddButton = Button("Form_AddTo", new TextBlock { TextWrapping = TextWrapping.Wrap });
        AcceptButton.Margin = ForgetButton.Margin = AddButton.Margin = new Thickness(0, 0, 10, 4);
        _answers.Children.Add(AddButton);
        _answers.Children.Add(AcceptButton);
        _answers.Children.Add(ForgetButton);
        _wrong.Children.Add(_wrongText);
        _wrong.Children.Add(_answers);
        OpenButton = Button("Form_OpenPlain", new TextBlock { TextWrapping = TextWrapping.Wrap });
        OpenButton.HorizontalAlignment = HorizontalAlignment.Left;
        OpenButton.Margin = new Thickness(0, 6, 0, 0);
        SetRow(line, 1);
        SetRow(OpenButton, 2);
        SetRow(_hint, 3);
        SetRow(_wrong, 4);
        foreach (var e in new FrameworkElement[] { line, OpenButton, _hint, _wrong })
        {
            SetColumn(e, 1);
        }
        foreach (var e in new UIElement[] { _label, line, OpenButton, _hint, _wrong })
        {
            Children.Add(e);
        }

        Box.GotFocus += (_, _) => Begin();
        Box.LostFocus += (_, _) => _page.LeftField(this);
        Box.TextChanged += (_, _) =>
        {
            if (!_showing)
            {
                Entry.Text = Box.Text;
                ShowProblem();
                ShowLinked();
            }
        };
        Box.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!Box.IsFocused)
            {
                // All of it is chosen by the first click; the next one goes between the letters.
                Box.Focus();
                e.Handled = true;
            }
        };
        _label.MouseLeftButtonDown += (_, _) => Box.Focus();
        ChoicesButton.Click += (_, _) => _page.OpenChoices(this);
        NowButton.Click += (_, _) => _page.Fill(this, Entry.Field.Sample);
        AcceptButton.Click += (_, _) => _page.Accept(this);
        ForgetButton.Click += (_, _) => _page.Forget(this);
        OpenButton.Click += (_, _) => _page.OpenLinked(this);
        AddButton.Click += (_, _) => _page.AddLinked(this);
    }

    public RecordEntry Entry { get; }

    public TextBox Box { get; }

    public Button ChoicesButton { get; }

    public Button NowButton { get; }

    /// <summary>What does not suit the field is wanted all the same.</summary>
    public Button AcceptButton { get; }

    public Button ForgetButton { get; }

    /// <summary>Opens the record of the other table that is meant; it says whose it is.</summary>
    public Button OpenButton { get; }

    /// <summary>What is typed gets into the other table first.</summary>
    public Button AddButton { get; }

    /// <summary>What is said to be wrong; empty when nothing is.</summary>
    public string Wrong => _wrong.Visibility == Visibility.Visible ? _wrongText.Text : "";

    internal bool IsOpen => Entry.Value.Lock == FieldLock.None;

    private Style Look(string key) => (Style)_page.FindResource(key);

    private Button Button(string key, object? content)
    {
        var button = new Button { Style = Look("SecondaryButton"), MinHeight = 46, MinWidth = 50, Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(8, 0, 0, 0), Content = content, Tag = key };
        return button;
    }

    /// <summary>Beside the field where there is room, or else above it.</summary>
    internal void Arrange(bool above, double label)
    {
        ColumnDefinitions[0].Width = above ? new GridLength(0) : new GridLength(label);
        SetRow(_label, above ? 0 : 1);
        SetColumn(_label, above ? 1 : 0);
        _label.Margin = above ? new Thickness(2, 0, 0, 3) : new Thickness(0, 11, 14, 0);
    }

    /// <summary>Shows what there is now: texts, value, buttons, problem.</summary>
    internal void Read()
    {
        var (field, value) = (Entry.Field, Entry.Value);
        _label.Text = field.IsRequired ? Loc.F("Form_RequiredLabel", field.Label) : field.Label;
        _hint.Text = field.Hint;
        _hint.Visibility = field.Hint.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(Box, _label.Text);
        // The first thing typed into an empty column says what the column is for.
        NowButton.Tag = field.Kind == FieldKind.Time ? "Form_Now" : "Form_Today";
        foreach (var b in new[] { ChoicesButton, NowButton, AcceptButton, ForgetButton })
        {
            var text = Loc.Get((string)b.Tag);
            if (b.Content is not Symbol)
            {
                b.Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            }
            else
            {
                b.ToolTip = text;
            }
            AutomationProperties.SetName(b, b == ChoicesButton || b == NowButton ? $"{field.Label}: {text}" : text);
        }
        var isOpen = IsOpen;
        Box.IsReadOnly = !isOpen;
        Box.SetResourceReference(Control.BackgroundProperty, isOpen ? "MxCardBrush" : "MxWindowBrush");
        Box.SetResourceReference(Control.BorderBrushProperty, isOpen ? "MxBorderBrush" : "MxSoftBorderBrush");
        ChoicesButton.Visibility = isOpen && _page.Session.Source.Choices(_page.Session.Record, Entry.Index).Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NowButton.Visibility = isOpen && field.Sample.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _lock.Visibility = isOpen ? Visibility.Collapsed : Visibility.Visible;
        var why = value.Lock switch { FieldLock.Calculated => Loc.Get("Form_Calculated"), FieldLock.Protected => Loc.Get("Form_Protected"), _ => null };
        _lock.Glyph = ((char)(value.Lock == FieldLock.Calculated ? 0xE8EF : 0xE72E)).ToString();
        _lock.ToolTip = why;
        Box.ToolTip = why;
        AutomationProperties.SetHelpText(Box, why ?? field.Hint);
        ShowText();
        ShowProblem();
        ShowLinked();
    }

    private void Begin()
    {
        ShowText();
        // What was there before is not undone letter by letter.
        Box.IsUndoEnabled = false;
        Box.IsUndoEnabled = true;
        Box.SelectAll();
    }

    private void ShowText()
    {
        var text = Entry.IsTouched || Box.IsFocused && IsOpen ? Entry.Text : Entry.Value.Shown;
        if (text != Box.Text.Replace("\r\n", "\n", StringComparison.Ordinal))
        {
            _showing = true;
            Box.Text = text.Replace("\n", "\r\n", StringComparison.Ordinal);
            _showing = false;
            if (Box.IsFocused)
            {
                Box.SelectAll();
            }
        }
    }

    private void ShowProblem()
    {
        var (problem, session) = (Entry.Problem, _page.Session);
        // What was typed is not there yet; what stands on the sheet may be wrong without anybody having been told.
        var flaw = Entry.IsTouched || session.IsNew ? FlawKind.None : session.Source.Flaw(session.Record, Entry.Index);
        var linked = problem is not null || flaw == FlawKind.Orphan ? session.Source.Linked(session.Record, Entry.Index) : null;
        _wrongText.Text = problem is not null ? RecordPage.Say(problem) : flaw switch
        {
            FlawKind.Missing => Loc.Get("Form_FlawMissing"),
            FlawKind.Twice => Loc.Get("Form_FlawTwice"),
            FlawKind.Orphan => Loc.F("Form_FlawOrphan", linked!.Source.Name),
            _ => "",
        };
        _wrong.Visibility = _wrongText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AcceptButton.Visibility = problem is { Level: ProblemLevel.Ask } ? Visibility.Visible : Visibility.Collapsed;
        ForgetButton.Visibility = Entry.IsTouched ? Visibility.Visible : Visibility.Collapsed;
        var canAdd = linked is not null && IsOpen && Entry.Text.Trim().Length > 0 && session.Source.Meets(Entry.Index, Entry.Text) < 0 && _page.CanAddTo(linked);
        AddButton.Visibility = canAdd ? Visibility.Visible : Visibility.Collapsed;
        if (canAdd)
        {
            var text = Loc.F("Form_AddTo", linked!.Source.Name);
            ((TextBlock)AddButton.Content).Text = text;
            AutomationProperties.SetName(AddButton, text);
        }
    }

    /// <summary>While a code is typed, one sees at once whose it is.</summary>
    private void ShowLinked()
    {
        var linked = _page.LinkedTo(this);
        OpenButton.Visibility = linked is not null ? Visibility.Visible : Visibility.Collapsed;
        if (linked is not null)
        {
            var name = RecordSession.TitleOf(linked.Source, linked.Record, named: true);
            var text = name.Length > 0 ? Loc.F("Form_Open", name) : Loc.Get("Form_OpenPlain");
            ((TextBlock)OpenButton.Content).Text = text;
            AutomationProperties.SetName(OpenButton, $"{Entry.Field.Label}: {text}");
        }
    }
}
