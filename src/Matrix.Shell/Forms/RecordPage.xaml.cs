// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Common.Forms;

namespace Matrix.Shell.Forms;

/// <summary>Says beside a choice what it stands for: whose number it is. Only what is seen is looked up.</summary>
public sealed class MeaningConverter : IValueConverter
{
    /// <summary>Null when the choices speak for themselves.</summary>
    public Func<string, string>? Of { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
    {
        var (text, meaning) = (value as string ?? "", value is string v ? Of?.Invoke(v) ?? "" : "");
        return targetType == typeof(Visibility) ? meaning.Length > 0 ? Visibility.Visible : Visibility.Collapsed
            : parameter is null ? meaning : meaning.Length > 0 ? $"{text}, {meaning}" : text;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>
/// The form: one record on a page, in big letters. It knows only <see cref="IRecordSource"/>, so it works for whatever has
/// records. What is typed is taken when the field is left; what does not suit stays there with the reason below it, and
/// nothing else is shown until it has been put right.
/// </summary>
public partial class RecordPage : UserControl, IPage
{
    /// <summary>More fields than anybody would go through on a page; the settings of the form say which ones come first.</summary>
    private const int MostFields = 500;

    private readonly ShellViewModel _shell;
    private readonly List<FieldView> _views = [];
    private readonly List<RelatedView> _related = [];
    private readonly RecordPage? _from;
    private IReadOnlyList<RecordEntry> _shown = [];
    private (int Field, string Text)? _waiting;
    private SearchPage? _search;
    private FieldView? _choosing;
    private bool _isTight;
    private bool _isSetUp;

    /// <param name="shell">The window.</param>
    /// <param name="source">The records.</param>
    /// <param name="record">The one to begin with; the number of all records for a new one.</param>
    /// <param name="search">The page of results this one was opened from.</param>
    /// <param name="from">The form of another table this one was opened from.</param>
    public RecordPage(ShellViewModel shell, IRecordSource source, int record = 0, SearchPage? search = null, RecordPage? from = null)
    {
        InitializeComponent();
        (_shell, _search, IsFromSearch, _from) = (shell, search, search is not null, from);
        source.Rest();
        Session = new RecordSession(source, record);
        PreviousButton.Click += (_, _) => GoBy(-1);
        NextButton.Click += (_, _) => GoBy(1);
        NewButton.Click += (_, _) => New();
        SearchButton.Click += (_, _) => Search();
        DeleteButton.Click += (_, _) => ShellHost.Watch(DeleteAsync());
        FieldsButton.Click += (_, _) => Fields();
        UndoButton.Click += (_, _) => Step(false);
        RedoButton.Click += (_, _) => Step(true);
        ChoiceList.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(ChoiceList, d) is ListBoxItem { Content: string choice })
            {
                Choose(choice);
            }
        };
        Choices.Closed += (_, _) => EndChoosing();
        PreviewKeyDown += OnKey;
        SizeChanged += (_, _) => Arrange();
        Session.Changed += ShowRecord;
        Loaded += (_, _) =>
        {
            if (!_isSetUp)
            {
                Session.Resume();
            }
            _isSetUp = false;
            // Its fields may have been set up anew, or the language changed, while another page was shown.
            Session.Refresh(force: true);
            Arrange();
            if (!TryAgain())
            {
                Begin();
            }
        };
        Unloaded += (_, _) => Session.Rest();
        // Weakly: a page that was left does not live as long as the program.
        System.ComponentModel.PropertyChangedEventManager.AddHandler(Loc.Instance, OnLanguage, "Item[]");
        ShowRecord();
        Arrange();
    }

    public RecordSession Session { get; }

    /// <summary>The fields on the page.</summary>
    public IReadOnlyList<FieldView> Views => _views;

    /// <summary>The tables below them whose records refer to this one.</summary>
    public IReadOnlyList<RelatedView> Related => _related;

    /// <summary>The form of another table that was opened from here and is still open.</summary>
    public RecordPage? Next { get; private set; }

    public string Title => Loc.F("Form_Title", Session.Source.Name);

    /// <summary>Behind it stands the page it was found on.</summary>
    public bool IsFromSearch { get; }

    /// <summary>The page of results that was opened from here.</summary>
    public SearchPage? Results => _search;

    /// <summary>The user goes back; the number of the record that was shown.</summary>
    public event Action<RecordPage>? Left;

    public static string Say(FieldProblem problem) => problem.Title.Length > 0 ? $"{problem.Title.TrimEnd('.', ':')}: {problem.Text}" : problem.Text;

    public void Leave()
    {
        // Another command may lead away without asking.
        foreach (var entry in Session.Entries.Where(e => e.IsTouched).ToList())
        {
            if (!Take(entry))
            {
                _shell.ShowToast(Say(entry.Problem!));
            }
        }
        Left?.Invoke(this);
    }

    public bool MayLeave() => Complete();

    /// <summary>Escape first ends what is going on in a field; only then it leads back.</summary>
    public bool Escape()
    {
        if (Choices.IsOpen)
        {
            Choices.IsOpen = false;
            return true;
        }
        if (_views.FirstOrDefault(v => v.Box.IsFocused && v.Entry.IsTouched) is { } view)
        {
            Forget(view);
            return true;
        }
        return false;
    }

    private void OnLanguage(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // The workbook follows the language as well, and has to be first.
        Dispatcher.BeginInvoke(() => _shell.WhenBack(() =>
        {
            if (IsLoaded)
            {
                Session.Refresh(force: true);
            }
        }));
    }

    // ---- Showing ----

    /// <summary>Where the keyboard starts: on an empty page in its first field; otherwise nothing can be typed over by accident.</summary>
    private void Begin()
    {
        if (!Session.IsNew || !FocusFirst())
        {
            (Session.IsNew ? NewButton : NextButton).Focus();
        }
    }

    private bool FocusFirst()
    {
        var first = _views.FirstOrDefault(v => v.IsOpen);
        first?.Box.Focus();
        return first is not null;
    }

    private void ShowRecord()
    {
        if (!ReferenceEquals(_shown, Session.Entries))
        {
            _shown = Session.Entries;
            _views.Clear();
            List.Children.Clear();
            foreach (var e in _shown.Take(MostFields))
            {
                var view = new FieldView(this, e);
                _views.Add(view);
                List.Children.Add(view);
            }
            if (_shown.Count is 0 or > MostFields)
            {
                List.Children.Add(new TextBlock { Style = (Style)FindResource("Body"), Text = _shown.Count == 0 ? Loc.Get("Form_NoFields") : Loc.F("Form_MoreFields", MostFields, _shown.Count) });
            }
            Arrange();
        }
        foreach (var v in _views)
        {
            v.Read();
        }
        ShowRelated();
        var count = Session.Source.Count;
        Position.Text = Session.IsNew ? Loc.Get("Form_PositionNew") : Loc.F("Form_Position", Session.Record + 1, count);
        var title = Session.IsNew ? "" : RecordSession.TitleOf(Session.Source, Session.Record);
        RecordTitle.Text = title.Length > 0 ? title : Loc.Get(Session.IsNew ? "Form_NewTitle" : "Form_Nameless");
        Remark.Text = Loc.Get("Form_OutOfSight");
        Remark.Visibility = !Session.IsNew && Session.Source.IsOutOfSight(Session.Record) ? Visibility.Visible : Visibility.Collapsed;
        UndoButton.IsEnabled = Session.CanStep(false);
        RedoButton.IsEnabled = Session.CanStep(true);
        ShowRedo();
        DeleteButton.IsEnabled = !Session.IsNew;
    }

    private void ShowRelated()
    {
        var related = Session.IsNew ? [] : Session.Source.Related(Session.Record);
        if (related.Count != _related.Count)
        {
            _related.Clear();
            RelatedList.Children.Clear();
            foreach (var r in related)
            {
                var view = new RelatedView(this, r);
                _related.Add(view);
                RelatedList.Children.Add(view);
            }
        }
        foreach (var (view, r) in _related.Zip(related))
        {
            view.Read(r, Session.Record);
        }
    }

    /// <summary>With the largest letters there is no room for a button that cannot be used: it would need a row of its own.</summary>
    private void ShowRedo() => RedoButton.Visibility = _isTight && !RedoButton.IsEnabled ? Visibility.Collapsed : Visibility.Visible;

    private void Arrange()
    {
        if (ActualWidth <= 0)
        {
            return;
        }
        var (isLow, isNarrow) = (ActualHeight < 430, ActualWidth < 700);
        // Two rows of buttons with words where there is room for them, or else the signs alone.
        var words = ActualWidth >= 1130 || ActualHeight >= 560 && ActualWidth >= 560;
        _isTight = !words && ActualWidth < 600;
        foreach (var b in Bar.Children.OfType<object>().SelectMany(c => c is StackPanel p ? p.Children.OfType<Button>() : c is Button b ? [b] : []))
        {
            ((StackPanel)b.Content).Children.OfType<TextBlock>().Single().Visibility = words ? Visibility.Visible : Visibility.Collapsed;
            b.Margin = _isTight ? new Thickness(0, 0, 5, 6) : new Thickness(0, 0, 8, 8);
        }
        Position.MinWidth = _isTight ? 0 : 76;
        Position.Margin = _isTight ? new Thickness(3, 0, 8, 6) : new Thickness(2, 0, 10, 8);
        ShowRedo();
        All.Margin = isLow ? new Thickness(12, 8, 12, 0) : new Thickness(22, 14, 22, 0);
        RecordTitle.Visibility = isLow ? Visibility.Collapsed : Visibility.Visible;
        Head.Margin = isLow ? new Thickness(0) : new Thickness(0, 2, 0, 8);
        foreach (var v in _views)
        {
            v.Arrange(isNarrow, Math.Clamp(ActualWidth * 0.24, 180, 280));
        }
    }

    // ---- Filling in ----

    /// <summary>Takes everything that is typed. When something is wrong, the keyboard goes there.</summary>
    /// <returns>False when something is wrong.</returns>
    public bool Finish()
    {
        while (Session.Open is { } entry)
        {
            if (Take(entry))
            {
                continue;
            }
            if (_views.FirstOrDefault(v => v.Entry == entry) is { } view)
            {
                view.Box.Focus();
                view.BringIntoView();
            }
            return false;
        }
        return true;
    }

    /// <summary>
    /// Like <see cref="Finish"/>, and a record begun here has everything it needs. Only what leads to another record asks for
    /// this: saving, deleting and taking back must always be possible.
    /// </summary>
    private bool Complete()
    {
        if (!Finish())
        {
            return false;
        }
        if (Session.Missing is not { } entry)
        {
            return true;
        }
        Session.Blame(entry, new FieldProblem(ProblemLevel.Stop, "", Loc.F("Form_Missing", entry.Field.Label)));
        if (_views.FirstOrDefault(v => v.Entry == entry) is { } view)
        {
            view.Box.Focus();
            view.BringIntoView();
        }
        _shell.ShowToast(Loc.F("Form_Missing", entry.Field.Label));
        return false;
    }

    private bool Take(RecordEntry entry, bool accept = false)
    {
        var problem = Session.Take(entry, accept);
        if (problem is { Level: ProblemLevel.Tell })
        {
            _shell.ShowToast(Say(problem));
        }
        return problem is null or { Level: ProblemLevel.Tell };
    }

    internal void LeftField(FieldView view)
    {
        if (_shell.IsAway)
        {
            // The table is being changed by another thread: the field is looked at when that is through.
            _shell.WhenBack(() => LeftField(view));
            return;
        }
        if (_choosing == view || !Session.Entries.Contains(view.Entry))
        {
            return;
        }
        if (!view.Entry.IsTouched)
        {
            view.Read();
        }
        else if (view.Entry.Problem is null)
        {
            Take(view.Entry);
        }
    }

    internal void Accept(FieldView view)
    {
        if (Take(view.Entry, accept: true))
        {
            view.Box.Focus();
        }
    }

    internal void Forget(FieldView view)
    {
        view.Entry.Forget();
        view.Read();
        view.Box.Focus();
        view.Box.SelectAll();
    }

    /// <summary>Puts something into a field that was not typed.</summary>
    internal void Fill(FieldView view, string text)
    {
        view.Entry.Text = text;
        view.Read();
        Take(view.Entry);
        view.Box.Focus();
        view.Box.SelectAll();
    }

    // ---- Other tables ----

    /// <summary>The record of another table that is meant by what stands in a field, or is being typed into it; null when there is none.</summary>
    internal LinkedRecord? LinkedTo(FieldView view)
    {
        var (source, entry) = (Session.Source, view.Entry);
        var linked = source.Linked(Session.Record, entry.Index);
        return linked is null || (entry.IsTouched || Session.IsNew ? source.Meets(entry.Index, entry.Text) : linked.Record) is not (>= 0 and var record) ? null : linked with { Record = record };
    }

    internal bool CanAddTo(LinkedRecord linked) => !ReferenceEquals(linked.Source, Session.Source) && linked.Source.Read(linked.Source.Count, linked.Key).Lock == FieldLock.None;

    internal void OpenLinked(FieldView view)
    {
        if (Complete() && LinkedTo(view) is { } linked)
        {
            Open(linked.Source, linked.Record);
        }
    }

    internal void OpenRelated(IRecordSource source, int record)
    {
        if (Complete())
        {
            Open(source, record);
        }
    }

    /// <summary>A new record of another table that refers to the one on this page.</summary>
    internal void AddRelated(RelatedRecords related)
    {
        if (!Complete() || Session.IsNew)
        {
            return;
        }
        // What was typed until now may have been the very thing it refers to.
        var key = Session.Source.Related(Session.Record).FirstOrDefault(r => ReferenceEquals(r.Source, related.Source) && r.Field == related.Field)?.Key ?? "";
        if (key.Length > 0 && Open(related.Source, related.Source.Count) is { } page)
        {
            page.Session.New(related.Field, key);
        }
    }

    /// <summary>What is typed is not in the other table yet: it gets there first, and is tried again when the user is back.</summary>
    internal void AddLinked(FieldView view)
    {
        var text = view.Entry.Text.Trim();
        if (Session.Source.Linked(Session.Record, view.Entry.Index) is not { } linked || text.Length == 0)
        {
            return;
        }
        view.Entry.Forget();
        if (!Finish())
        {
            view.Entry.Text = text;
            view.Read();
            return;
        }
        view.Read();
        _waiting = (view.Entry.Index, text);
        if (Open(linked.Source, linked.Source.Count) is { } page && page.Session.Entries.FirstOrDefault(e => e.Index == linked.Key) is { } key)
        {
            key.Text = text;
            page.ShowRecord();
        }
    }

    /// <summary>Back from the other table: what had to wait for it.</summary>
    private bool TryAgain()
    {
        if (_waiting is not { } waiting)
        {
            return false;
        }
        _waiting = null;
        if (_views.FirstOrDefault(v => v.Entry.Index == waiting.Field) is not { } view)
        {
            return false;
        }
        Fill(view, waiting.Text);
        view.BringIntoView();
        return true;
    }

    /// <summary>Opens a record of another table. A form that is open already is gone back to; so nobody gets deeper and deeper from a customer to an invoice, to the customer…</summary>
    private RecordPage? Open(IRecordSource source, int record)
    {
        for (var page = this; page is not null; page = page._from)
        {
            if (ReferenceEquals(page.Session.Source, source))
            {
                while (!ReferenceEquals(_shell.Page, page))
                {
                    var before = _shell.Page;
                    _shell.Back();
                    if (ReferenceEquals(_shell.Page, before))
                    {
                        return null;
                    }
                }
                page._waiting = null;
                page.Session.Go(record);
                page.Scroll.ScrollToTop();
                page.Begin();
                return page;
            }
        }
        Next = new RecordPage(_shell, source, record, from: this);
        Next.Left += _ => Next = null;
        _shell.Show(Next);
        return Next;
    }

    // ---- Choices ----

    internal void OpenChoices(FieldView view)
    {
        var choices = Session.Source.Choices(Session.Record, view.Entry.Index);
        if (choices.Count == 0 || !view.IsOpen)
        {
            return;
        }
        _choosing = view;
        var (source, field) = (Session.Source, view.Entry.Index);
        ((MeaningConverter)Resources["Meaning"]).Of = source.Linked(Session.Record, field) is null ? null : text => RecordSession.MeaningOf(source, field, text);
        ChoiceList.ItemsSource = null;
        var typed = PlainText.Of(view.Entry.Text);
        ChoiceList.ItemsSource = choices;
        ChoiceList.SelectedIndex = Math.Max(0, choices.ToList().FindIndex(c => PlainText.Of(c) == typed) is var same && same >= 0 ? same
            : typed.Length == 0 ? 0 : choices.ToList().FindIndex(c => PlainText.Of(c).StartsWith(typed, StringComparison.Ordinal)));
        ChoiceList.MinWidth = view.Box.ActualWidth;
        ChoiceList.MaxWidth = Math.Max(view.Box.ActualWidth, 500);
        ChoiceList.MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height / Appearance.Scale * 0.55, 120, 420);
        Choices.PlacementTarget = view.Box;
        Choices.IsOpen = true;
        ChoiceList.UpdateLayout();
        ChoiceList.ScrollIntoView(ChoiceList.SelectedItem);
        Dispatcher.BeginInvoke(() =>
        {
            if (Choices.IsOpen && ChoiceList.ItemContainerGenerator.ContainerFromIndex(ChoiceList.SelectedIndex) is ListBoxItem item)
            {
                item.Focus();
            }
        }, DispatcherPriority.Input);
    }

    private void Choose(string choice)
    {
        if (_choosing is { } view)
        {
            Choices.IsOpen = false;
            Fill(view, choice);
        }
    }

    private void EndChoosing()
    {
        var view = _choosing;
        _choosing = null;
        view?.Box.Focus();
    }

    // ---- From one to another ----

    /// <summary>Shows a record, if what is typed is right.</summary>
    public bool Go(int record)
    {
        if (!Complete())
        {
            return false;
        }
        Session.Go(record);
        return true;
    }

    private void GoBy(int by)
    {
        if (!Complete())
        {
            return;
        }
        var to = Session.Record + by;
        if (to < 0 || to >= Session.Source.Count)
        {
            _shell.ShowToast(Loc.Get(by < 0 ? "Form_First" : "Form_Last"));
            return;
        }
        Session.Go(to);
    }

    private void New()
    {
        if (!Complete())
        {
            return;
        }
        if (!Session.IsNew)
        {
            var before = Session.Record;
            Session.New();
            if (_views.TrueForAll(v => !v.IsOpen))
            {
                Session.Go(before);
                _shell.ShowToast(Loc.Get("Form_NoNew"));
                return;
            }
        }
        Scroll.ScrollToTop();
        FocusFirst();
    }

    /// <summary>To the next field that can be filled in; after the last one to the button that goes on.</summary>
    private void MoveOn(FieldView from, int by)
    {
        if (from.Entry.IsTouched && !Take(from.Entry))
        {
            return;
        }
        for (var i = _views.IndexOf(from) + by; i >= 0 && i < _views.Count; i += by)
        {
            if (_views[i].IsOpen)
            {
                _views[i].Box.Focus();
                _views[i].BringIntoView();
                return;
            }
        }
        if (by > 0)
        {
            (Session.Record >= Session.Source.Count - 1 ? NewButton : NextButton).Focus();
        }
    }

    private void Step(bool forward)
    {
        if (!Finish() || !Session.Step(forward))
        {
            return;
        }
        if ((forward ? RedoButton : UndoButton) is { IsFocused: true, IsEnabled: false })
        {
            // A button that cannot be pressed any more does not hold the keyboard.
            NextButton.Focus();
        }
    }

    private async Task DeleteAsync()
    {
        if (Session.IsNew || _shell.HasDialog || _shell.IsBusy)
        {
            return;
        }
        var (record, version) = (Session.Record, Session.Source.Version);
        var title = RecordSession.TitleOf(Session.Source, record);
        var answer = await _shell.AskAsync(Loc.Get("Form_DeleteTitle"), Loc.F("Form_DeleteText", title.Length > 0 ? title : Loc.Get("Form_Nameless"), record + 1), [Loc.Get("Form_Delete")]);
        if (answer == 0 && (record, version) == (Session.Record, Session.Source.Version))
        {
            var problem = Session.Delete();
            _shell.ShowToast(problem is null ? Loc.Get("Form_Deleted") : Say(problem));
        }
        Begin();
    }

    private void Search()
    {
        if (!Complete())
        {
            return;
        }
        if (IsFromSearch)
        {
            _shell.Back();
            return;
        }
        if (_search is null)
        {
            _search = new SearchPage(_shell, Session.Source);
            _search.Chosen += record =>
            {
                _shell.Back();
                Session.Go(record);
            };
        }
        _shell.Show(_search);
    }

    private void Fields()
    {
        if (Finish())
        {
            // What is changed there is about this form, and to be seen on it: it can be taken back from here, too.
            _isSetUp = true;
            _shell.Show(new FieldsPage(_shell, Session.Source));
        }
    }

    // ---- Keys ----

    private void OnKey(object sender, KeyEventArgs e)
    {
        var keys = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (Choices.IsOpen)
        {
            if (key is Key.Enter or Key.Tab && ChoiceList.SelectedItem is string choice)
            {
                Choose(choice);
                e.Handled = true;
            }
            return;
        }
        e.Handled = Press(key, keys);
    }

    /// <summary>Does what a key stands for on this page.</summary>
    /// <returns>False when it stands for nothing here.</returns>
    public bool Press(Key key, ModifierKeys keys)
    {
        var view = _views.FirstOrDefault(v => v.Box.IsFocused);
        switch (key)
        {
            case Key.PageDown when keys == ModifierKeys.None:
                GoBy(1);
                return true;
            case Key.PageUp when keys == ModifierKeys.None:
                GoBy(-1);
                return true;
            case Key.PageDown when keys == ModifierKeys.Control:
                Go(Math.Max(0, Session.Source.Count - 1));
                return true;
            case Key.PageUp when keys == ModifierKeys.Control:
                Go(0);
                return true;
            case Key.F when keys == ModifierKeys.Control:
                Search();
                return true;
            case Key.N when keys == ModifierKeys.Control:
                New();
                return true;
            case Key.Z when keys == ModifierKeys.Control && view?.Entry.IsTouched != true:
                Step(false);
                return true;
            case Key.Y when keys == ModifierKeys.Control && view?.Entry.IsTouched != true:
            case Key.Z when keys == (ModifierKeys.Control | ModifierKeys.Shift) && view?.Entry.IsTouched != true:
                Step(true);
                return true;
            case Key.Down when view is null && keys == ModifierKeys.None && FocusManager.GetFocusedElement(FocusManager.GetFocusScope(this)) is ButtonBase button && !List.IsAncestorOf(button) && !RelatedList.IsAncestorOf(button):
                // From the buttons at the top.
                FocusFirst();
                return true;
        }
        if (view is null)
        {
            return false;
        }
        switch (key)
        {
            case Key.Enter when keys == ModifierKeys.Alt && view.IsOpen:
                view.Box.SelectedText = "\r\n";
                view.Box.CaretIndex = view.Box.SelectionStart + view.Box.SelectionLength;
                return true;
            case Key.Enter when keys is ModifierKeys.None or ModifierKeys.Shift:
                MoveOn(view, keys == ModifierKeys.Shift ? -1 : 1);
                return true;
            case Key.Down when keys == ModifierKeys.Alt:
            case Key.F4 when keys == ModifierKeys.None:
                OpenChoices(view);
                return true;
            case Key.Down when keys == ModifierKeys.None && view.Box.GetLineIndexFromCharacterIndex(view.Box.CaretIndex) >= view.Box.LineCount - 1:
                MoveOn(view, 1);
                return true;
            case Key.Up when keys == ModifierKeys.None && view.Box.GetLineIndexFromCharacterIndex(view.Box.CaretIndex) <= 0:
                MoveOn(view, -1);
                return true;
        }
        return false;
    }
}
