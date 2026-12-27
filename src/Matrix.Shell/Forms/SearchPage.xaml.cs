// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Common.Forms;

namespace Matrix.Shell.Forms;

/// <summary>A line in the list of what was found.</summary>
public sealed record FoundRecord(int Record, IReadOnlyList<TextPiece> Title, IReadOnlyList<FoundField> Fields)
{
    /// <summary>What a screen reader says.</summary>
    public override string ToString() => string.Join(", ", Fields.Select(f => $"{f.Label}: {string.Concat(f.Text.Select(p => p.Text))}").Prepend(string.Concat(Title.Select(p => p.Text))));
}

/// <summary>A text in which what was searched stands out: thicker and underlined, so it does not depend on colours.</summary>
public sealed class PiecesText : TextBlock
{
    public static readonly DependencyProperty PiecesProperty = DependencyProperty.Register(nameof(Pieces), typeof(IReadOnlyList<TextPiece>), typeof(PiecesText), new PropertyMetadata(null, (o, _) => ((PiecesText)o).Make()));
    public static readonly DependencyProperty FieldsProperty = DependencyProperty.Register(nameof(Fields), typeof(IReadOnlyList<FoundField>), typeof(PiecesText), new PropertyMetadata(null, (o, _) => ((PiecesText)o).Make()));

    public IReadOnlyList<TextPiece>? Pieces { get => (IReadOnlyList<TextPiece>?)GetValue(PiecesProperty); set => SetValue(PiecesProperty, value); }

    public IReadOnlyList<FoundField>? Fields { get => (IReadOnlyList<FoundField>?)GetValue(FieldsProperty); set => SetValue(FieldsProperty, value); }

    private void Make()
    {
        Inlines.Clear();
        Add(Pieces ?? []);
        foreach (var f in Fields ?? [])
        {
            Inlines.Add(new Run((Inlines.Count > 0 ? "   ·   " : "") + f.Label + ": "));
            Add(f.Text);
        }
        Visibility = Inlines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Add(IEnumerable<TextPiece> pieces)
    {
        foreach (var p in pieces)
        {
            Inlines.Add(p.IsHit ? new Run(p.Text) { FontWeight = FontWeights.Bold, TextDecorations = System.Windows.TextDecorations.Underline } : new Run(p.Text));
        }
    }
}

/// <summary>
/// One field for everything: whatever is typed is searched in all fields of all records while one is typing, and what is found
/// opens as a form.
/// </summary>
public partial class SearchPage : UserControl, IPage
{
    /// <summary>A longer list is not read by anybody; another letter makes it shorter.</summary>
    public const int Most = 200;

    private readonly RecordSearch _search;
    private readonly ObservableCollection<FoundRecord> _found = [];
    private long _version = -1;
    private bool _goesOn;

    public SearchPage(ShellViewModel shell, IRecordSource source)
    {
        InitializeComponent();
        Shell = shell;
        _search = new RecordSearch(source);
        List.ItemsSource = _found;
        Box.TextChanged += (_, _) => Search();
        ClearButton.Click += (_, _) =>
        {
            Box.Clear();
            Box.Focus();
        };
        List.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(List, d) is ListBoxItem { Content: FoundRecord found })
            {
                Choose(found);
            }
        };
        PreviewKeyDown += OnKey;
        SizeChanged += (_, _) => All.Margin = ActualHeight < 430 ? new Thickness(12, 8, 12, 8) : new Thickness(22, 14, 22, 14);
        Loaded += (_, _) =>
        {
            // Something may have been changed on the form meanwhile.
            Search();
            Box.Focus();
            Box.SelectAll();
        };
        System.ComponentModel.PropertyChangedEventManager.AddHandler(Loc.Instance, OnLanguage, "Item[]");
        Say();
    }

    public string Title => Loc.F("Form_SearchTitle", _search.Source.Name);

    private ShellViewModel Shell { get; }

    public TextBox Field => Box;

    public ListBox Results => List;

    /// <summary>What is said above the list.</summary>
    public string Summary => Said.Text;

    public bool IsDone => !_goesOn;

    /// <summary>One of the records found was chosen.</summary>
    public event Action<int>? Chosen;

    public void Leave()
    {
    }

    private void OnLanguage(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(() => Shell.WhenBack(() =>
        {
            if (IsLoaded)
            {
                Search();
            }
        }));
    }

    // ---- Searching ----

    private void Search()
    {
        var isSame = _search.Query == Box.Text && _version == _search.Source.Version;
        _search.Query = Box.Text;
        if (!isSame || _search.IsEmpty)
        {
            _version = _search.Source.Version;
            _found.Clear();
        }
        ClearButton.IsEnabled = Box.Text.Length > 0;
        if (!_goesOn)
        {
            GoOn();
        }
    }

    /// <summary>A little at a time: typing goes on meanwhile, and what has been found so far is there at once.</summary>
    private void GoOn()
    {
        if (Shell.IsAway)
        {
            // Another thread is changing what is searched.
            _goesOn = true;
            Shell.WhenBack(GoOn);
            return;
        }
        if (_version != _search.Source.Version)
        {
            _version = _search.Source.Version;
            _found.Clear();
        }
        _goesOn = _search.Go(25);
        for (var i = _found.Count; i < Math.Min(_search.Hits.Count, Most); i++)
        {
            var record = _search.Hits[i];
            var title = RecordSession.TitleOf(_search.Source, record);
            _found.Add(new FoundRecord(record, _search.Mark(title.Length > 0 ? title : Loc.Get("Form_Nameless")), _search.Describe(record, title)));
        }
        if (List.SelectedIndex < 0 && _found.Count > 0)
        {
            List.SelectedIndex = 0;
        }
        Say();
        if (_goesOn)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (IsLoaded)
                {
                    GoOn();
                }
                else
                {
                    _goesOn = false;
                }
            }, DispatcherPriority.Background);
        }
    }

    private void Say()
    {
        var n = _search.Hits.Count;
        Said.Text = _search.IsEmpty ? Loc.Get("Form_SearchHelp")
            : _goesOn ? Loc.F("Form_Searching", n)
            : n == 0 ? Loc.Get("Form_FoundNone")
            : n > Most ? Loc.F("Form_FoundMany", n, Most)
            : Loc.F("Form_Found", n);
        List.Visibility = _found.Count > 0 ? Visibility.Visible : Visibility.Hidden;
    }

    private void Choose(FoundRecord found)
    {
        if (!Shell.HasDialog && !Shell.IsBusy && found.Record < _search.Source.Count)
        {
            Chosen?.Invoke(found.Record);
        }
    }

    // ---- Keys ----

    /// <summary>The arrows go through the list while one stays in the field.</summary>
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || ClearButton.IsFocused)
        {
            return;
        }
        switch (e.Key)
        {
            case Key.Enter when List.SelectedItem is FoundRecord found:
                Choose(found);
                break;
            case Key.Down when Box.IsFocused:
                Move(1);
                break;
            case Key.Up when Box.IsFocused:
                Move(-1);
                break;
            case Key.PageDown when Box.IsFocused:
                Move(5);
                break;
            case Key.PageUp when Box.IsFocused:
                Move(-5);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Move(int by)
    {
        if (_found.Count > 0)
        {
            List.SelectedIndex = Math.Clamp(List.SelectedIndex + by, 0, _found.Count - 1);
            List.ScrollIntoView(List.SelectedItem);
        }
    }
}
