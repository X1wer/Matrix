// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Common.Forms;

namespace Matrix.Shell.Forms;

/// <summary>
/// How the form looks: the order of its fields, what they are called there, which of them are shown and what can be chosen in
/// them. The table behind the form stays as it is. Every change counts at once; all of one visit are a single step to undo.
/// </summary>
public partial class FieldsPage : UserControl, IPage
{
    /// <summary>A longer list is not one to choose from; it would only have to be deleted.</summary>
    private const int MostValues = 60;

    private static readonly FieldList[] Lists = [FieldList.Auto, FieldList.None, FieldList.Values, FieldList.Own];

    private readonly ShellViewModel _shell;
    private readonly IRecordSource _source;
    private readonly long _since;
    private bool _reading;
    private int _at;

    public FieldsPage(ShellViewModel shell, IRecordSource source)
    {
        InitializeComponent();
        (_shell, _source, _since) = (shell, source, source.LastStep);
        source.Rest();
        List.SelectionChanged += (_, _) =>
        {
            if (!_reading && List.SelectedIndex >= 0)
            {
                // Taking what was typed reads the list anew.
                var to = List.SelectedIndex;
                TakeTexts();
                _at = to;
                Read();
            }
        };
        UpButton.Click += (_, _) => Move(-1);
        DownButton.Click += (_, _) => Move(1);
        ShownCheck.Click += (_, _) => Change(f => f with { IsHidden = ShownCheck.IsChecked != true });
        LabelBox.LostFocus += (_, _) => TakeTexts();
        OwnBox.LostFocus += (_, _) => TakeTexts();
        ListChoice.SelectionChanged += (_, _) =>
        {
            if (!_reading && ListChoice.SelectedIndex >= 0)
            {
                ChangeList(Lists[ListChoice.SelectedIndex]);
            }
        };
        ResetButton.Click += (_, _) => Apply(null);
        PreviewKeyDown += OnKey;
        SizeChanged += (_, _) => Arrange();
        Loaded += (_, _) =>
        {
            Read();
            Arrange();
            (List.SelectedItem as ListBoxItem)?.Focus();
        };
        System.ComponentModel.PropertyChangedEventManager.AddHandler(Loc.Instance, OnLanguage, "Item[]");
        Read();
    }

    public string Title => Loc.F("Form_FieldsTitle", _source.Name);

    public void Leave()
    {
        TakeTexts();
        _source.Rest();
    }

    /// <summary>What is typed here gets into the form.</summary>
    public bool Finish()
    {
        TakeTexts();
        return true;
    }

    private void OnLanguage(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (IsLoaded)
            {
                Read();
            }
        });
    }

    private void Arrange()
    {
        if (ActualWidth <= 0)
        {
            return;
        }
        // Side by side, or one below the other where there is no room: then all of it moves together.
        var isWide = ActualWidth >= 820 && ActualHeight >= 430;
        Grid.SetRow(Details, isWide ? 1 : 2);
        Grid.SetColumn(Details, isWide ? 1 : 0);
        Grid.SetColumnSpan(Details, isWide ? 1 : 2);
        Grid.SetColumnSpan(ListSide, isWide ? 1 : 2);
        Grid.SetRow((UIElement)ResetButton.Parent, isWide ? 2 : 3);
        while (All.RowDefinitions.Count < 4)
        {
            All.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        ListSide.Margin = isWide ? new Thickness(0, 0, 18, 0) : new Thickness(0, 0, 0, 14);
        List.MaxHeight = isWide ? Math.Max(160, ActualHeight - 270) : Math.Clamp(ActualHeight * 0.55, 120, 320);
        All.Margin = isWide ? new Thickness(22, 14, 22, 14) : new Thickness(12, 8, 12, 8);
    }

    // ---- Reading ----

    private void Read()
    {
        _reading = true;
        var fields = _source.Fields;
        _at = Math.Clamp(_at, 0, Math.Max(0, fields.Count - 1));
        var lines = fields.Select(f => (f.Label == f.Name ? f.Name : Loc.F("Form_FieldRenamed", f.Label, f.Name)) + (f.IsHidden ? " " + Loc.Get("Form_FieldHidden") : "")).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            // Only what is different: the keyboard stays where it is.
            if (i >= List.Items.Count)
            {
                List.Items.Add(new ListBoxItem { Content = lines[i] });
            }
            else if (List.Items[i] is ListBoxItem item && (string)item.Content != lines[i])
            {
                item.Content = lines[i];
            }
        }
        while (List.Items.Count > lines.Count)
        {
            List.Items.RemoveAt(List.Items.Count - 1);
        }
        List.SelectedIndex = fields.Count > 0 ? _at : -1;
        _reading = false;
        ReadDetails();
    }

    private void ReadDetails()
    {
        if (_source.Fields.ElementAtOrDefault(_at) is not { } field)
        {
            return;
        }
        _reading = true;
        FieldName.Text = field.Name;
        ShownCheck.IsChecked = !field.IsHidden;
        Put(LabelBox, field.Label);
        ListChoice.ItemsSource = Lists.Select(l => Loc.Get("FormList_" + l)).ToList();
        ListChoice.SelectedIndex = Array.IndexOf(Lists, field.Layout.List);
        ListChoice.IsEnabled = !field.HasRuleList;
        ListNote.Text = Loc.Get(field.HasRuleList ? "Form_ListByRule" : field.Layout.List == FieldList.Own ? "Form_OwnList" : "Form_ListNote");
        OwnBox.Visibility = field.Layout.List == FieldList.Own && !field.HasRuleList ? Visibility.Visible : Visibility.Collapsed;
        Put(OwnBox, string.Join("\r\n", field.Layout.Choices));
        UpButton.IsEnabled = _at > 0;
        DownButton.IsEnabled = _at < _source.Fields.Count - 1;
        ResetButton.IsEnabled = _source.IsArranged;
        _reading = false;
    }

    private static void Put(TextBox box, string text)
    {
        if (box.Text != text)
        {
            // Ctrl+Z must not bring back what stood there for another field.
            box.IsUndoEnabled = false;
            box.Text = text;
            box.IsUndoEnabled = true;
        }
    }

    // ---- Changing ----

    private void Change(Func<FieldLayout, FieldLayout> change)
    {
        if (_reading)
        {
            return;
        }
        var fields = _source.Fields.Select(f => f.Layout).ToList();
        if (_at < fields.Count && change(fields[_at]) is var now && now != fields[_at])
        {
            fields[_at] = now;
            Apply(fields);
        }
    }

    private void Apply(IReadOnlyList<FieldLayout>? fields)
    {
        if (_source.Arrange(fields) is { } problem)
        {
            _shell.ShowToast(RecordPage.Say(problem));
        }
        Read();
    }

    private void TakeTexts()
    {
        if (_reading)
        {
            return;
        }
        Change(f =>
        {
            var label = FieldLayout.OneLine(LabelBox.Text);
            var isOwn = f.List == FieldList.Own;
            return (f with { Label = label == f.Column ? "" : label, Choices = isOwn ? OwnBox.Text.Split('\n') : f.Choices }).Tidy();
        });
    }

    private void ChangeList(FieldList list)
    {
        // One's own list begins with what is there already: that is easier to change than nothing.
        var values = _source.Fields[_at].Layout.Choices.Count == 0 && list == FieldList.Own ? _source.Values(_at) : [];
        Change(f => (f with { List = list, Choices = values.Count is > 0 and <= MostValues ? values : f.Choices }).Tidy());
    }

    private void Move(int by)
    {
        TakeTexts();
        var fields = _source.Fields.Select(f => f.Layout).ToList();
        var to = _at + by;
        if (to < 0 || to >= fields.Count)
        {
            return;
        }
        (fields[_at], fields[to]) = (fields[to], fields[_at]);
        _at = to;
        Apply(fields);
        List.ScrollIntoView(List.SelectedItem);
        if ((by < 0 ? UpButton : DownButton) is { IsEnabled: false })
        {
            (by < 0 ? DownButton : UpButton).Focus();
        }
    }

    private void Step(bool forward)
    {
        TakeTexts();
        if (_source.CanStep(forward, _since))
        {
            _source.Step(forward, _since);
            Read();
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var isTyping = LabelBox.IsFocused && LabelBox.CanUndo || OwnBox.IsFocused && OwnBox.CanUndo;
        if (Keyboard.Modifiers == ModifierKeys.Control && !isTyping && e.Key is (Key.Z or Key.Y))
        {
            Step(e.Key == Key.Y);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && LabelBox.IsFocused)
        {
            TakeTexts();
            e.Handled = true;
        }
    }
}
