// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Matrix.Shell.Views;

public partial class MainWindow : Window
{
    private static readonly IntPtr HwndBottom = new(1);

    private bool _mayClose;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct Box
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Box Whole, Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    public MainWindow(ShellViewModel vm)
    {
        Spoken.Begin();
        InitializeComponent();
        ViewModel = vm;
        Ahead = new KeysAhead(this);
        DataContext = vm;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        ApplyText();
        vm.Host.Settings.Changed += OnSettingsChanged;
        vm.PropertyChanged += OnViewModelChanged;
        vm.CloseWindow = Close;
        vm.Stopped = Ahead.Drop;
        vm.PageShown += () => Dispatcher.BeginInvoke(FindKeyboardAPlace, DispatcherPriority.Input);
        Header = new KeyWalk(HeaderBar, () =>
        {
            if (ViewModel.IsDocumentShown)
            {
                LeaveHeader?.Invoke();
            }
        }) { JoinsIn = true };
        HeaderBar.SizeChanged += (_, _) => ArrangeHeader();
        Root.SizeChanged += (_, _) => ArrangeHeader();
        PreviewKeyDown += OnPreviewKey;
        PreviewMouseDown += (_, _) => vm.LastInput = DateTime.UtcNow;
        PreviewMouseDown += OnPreviewPress;
        Closed += (_, _) =>
        {
            vm.Host.Settings.Changed -= OnSettingsChanged;
            vm.WindowClosed(agreed: _mayClose);
        };
    }

    public ShellViewModel ViewModel { get; }

    /// <summary>What was typed before anybody could know that the window is busy.</summary>
    internal KeysAhead Ahead { get; }

    /// <summary>The bar at the top, for going about with the keys.</summary>
    public KeyWalk Header { get; }

    /// <summary>Gives the keyboard back to the document.</summary>
    public Action? LeaveHeader { get; set; }

    /// <summary>Takes the keyboard to the next part of the document's view (or, with true, to the one before).</summary>
    public Action<bool>? NextFromHeader { get; set; }

    /// <summary>The zoomed content (tests take pictures of it).</summary>
    public FrameworkElement Content100 => Root;

    /// <summary>Puts the window behind all other windows without activating it (automated window tests only).</summary>
    public void SendToBottom() => SetWindowPos(new WindowInteropHelper(this).Handle, HwndBottom, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // NOSIZE | NOMOVE | NOACTIVATE

    public void BringForward()
    {
        if (ViewModel.Host.NoActivate)
        {
            return;
        }
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
    }

    // ---- The whole screen ----

    /// <summary>What the window was like before it covered the screen.</summary>
    private (WindowState State, double Left, double Top, double Width, double Height)? _window;

    /// <summary>
    /// Without its frame, and as large as the screen it is on: Windows takes its own bar away from such a window by itself. The screen stays as it is, only this window is another one. It is not
    /// maximized for that: a window comes to the front then, and it would leave room for the bar.
    /// </summary>
    private void CoverScreen(bool on)
    {
        if (on == _window is not null)
        {
            return;
        }
        if (on)
        {
            var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
            _window = (WindowState, bounds.Left, bounds.Top, bounds.Width, bounds.Height);
            WindowState = WindowState.Normal;
            (WindowStyle, ResizeMode) = (WindowStyle.None, ResizeMode.NoResize);
            FitScreen();
            return;
        }
        var before = _window!.Value;
        _window = null;
        (WindowStyle, ResizeMode) = (WindowStyle.SingleBorderWindow, ResizeMode.CanResize);
        (Left, Top, Width, Height) = (before.Left, before.Top, before.Width, before.Height);
        if (before.State == WindowState.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void FitScreen()
    {
        const uint Nearest = 2, NoZOrder = 0x0004, NoActivate = 0x0010, FrameChanged = 0x0020;
        var handle = new WindowInteropHelper(this).Handle;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (_window is not null && handle != IntPtr.Zero && GetMonitorInfo(MonitorFromWindow(handle, Nearest), ref info))
        {
            var r = info.Whole;
            SetWindowPos(handle, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, NoZOrder | NoActivate | FrameChanged);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        (PresentationSource.FromVisual(this) as HwndSource)?.AddHook((IntPtr _, int message, IntPtr _, IntPtr _, ref bool _) =>
        {
            const int DisplayChange = 0x007E, DpiChanged = 0x02E0;
            if (_window is not null && message is DisplayChange or DpiChanged)
            {
                // Another screen, or one of another size: it covers that one now.
                Dispatcher.BeginInvoke(FitScreen, DispatcherPriority.Background);
            }
            return IntPtr.Zero;
        });
    }

    /// <summary>Whatever has not used the key itself lets it lead out of the whole screen.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape && ViewModel is { IsFullScreen: true, HasDialog: false, IsBusy: false, IsCovered: false })
        {
            ViewModel.IsFullScreen = false;
            e.Handled = true;
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(ApplyText);

    private void ApplyText() => Appearance.ApplyText(Root, this, ViewModel.Host.Settings.Current);

    private void OnPreviewKey(object sender, KeyEventArgs e)
    {
        ViewModel.LastInput = DateTime.UtcNow;
        if (ViewModel.IsBusy)
        {
            if (e.Key == Key.Escape && ViewModel.StopCommand is { } stop)
            {
                stop.Execute(null);
            }
            else
            {
                Ahead.Take(e, ViewModel.BusySince);
            }
            e.Handled = true;
            return;
        }
        if (ViewModel.Dialog is { } dialog)
        {
            // Behind a question nothing may happen.
            if (e.Key == Key.Escape)
            {
                dialog.CloseCommand.Execute(null);
                e.Handled = true;
            }
            else if ((e.IsRepeat || IsTooSoon && dialog.Field == _asked) && e.Key is (Key.Enter or Key.Space))
            {
                // The key that led to the question is still held down, or was pressed twice: that is no answer.
                e.Handled = true;
            }
            else if (ReferenceEquals(e.OriginalSource, DialogField) || e.OriginalSource is Visual typed && DialogSecret.IsAncestorOf(typed))
            {
                if (e.Key == Key.Enter)
                {
                    // Whatever is typed is there by now; the first answer is "OK".
                    dialog.Choices[0].Command.Execute(null);
                    e.Handled = true;
                }
                else
                {
                    // Typing, and what belongs to it; the commands of the window behind stay where they are.
                    e.Handled = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) && e.Key is not (Key.A or Key.C or Key.V or Key.X or Key.Left or Key.Right or Key.Home or Key.End or Key.Back or Key.Delete or Key.LeftCtrl or Key.RightCtrl)
                        || e.Key is >= Key.F1 and <= Key.F24;
                }
            }
            else if (e.Key is not (Key.Tab or Key.Enter or Key.Space or Key.Up or Key.Down or Key.Left or Key.Right or Key.PageUp or Key.PageDown or Key.System))
            {
                e.Handled = true;
            }
            return;
        }
        if (ViewModel.Cover is { } cover)
        {
            cover.OnKey(e);
            return;
        }
        if (e.Key == Key.F6 && Header.HasKeyboard && ViewModel.IsDocumentShown && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift && NextFromHeader is { } next)
        {
            next(Keyboard.Modifiers == ModifierKeys.Shift);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && FocusManager.GetFocusedElement(this) is ComboBox { IsDropDownOpen: true } or ComboBoxItem)
        {
            // First the open list closes.
            return;
        }
        if ((e.Key == Key.Escape && !ViewModel.IsDocumentShown || e.SystemKey == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt) && ViewModel.BackCommand.CanExecute(null))
        {
            if (e.Key != Key.Escape || (ViewModel.Page as IPage)?.Escape() != true)
            {
                ViewModel.BackCommand.Execute(null);
            }
            e.Handled = true;
        }
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && !ViewModel.HasDialog && !ViewModel.IsBusy && !ViewModel.IsCovered ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && !ViewModel.HasDialog && !ViewModel.IsBusy && !ViewModel.IsCovered)
        {
            ShellHost.Watch(OpenAllAsync([.. files.Take(8)]));
        }
    }

    /// <summary>One after the other: each may have something to ask, and all but the first get a window of their own.</summary>
    internal async Task OpenAllAsync(IReadOnlyList<string> files)
    {
        foreach (var f in files)
        {
            await ViewModel.OpenAsync(f);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_mayClose || e.Cancel)
        {
            return;
        }
        if (ViewModel.HasDialog)
        {
            e.Cancel = true;
            return;
        }
        if (ViewModel.Cover is { } cover)
        {
            // First what lies over the document, as with a window of its own.
            e.Cancel = true;
            cover.AskToClose();
            return;
        }
        var asked = ViewModel.MayCloseAsync();
        if (asked.IsCompletedSuccessfully)
        {
            // Nothing had to be asked. (A window that is closing must not be closed once more from here.)
            _mayClose = asked.Result;
            e.Cancel = !_mayClose;
            return;
        }
        e.Cancel = true;
        _ = CloseAfterAsync(asked);
    }

    private async Task CloseAfterAsync(Task<bool> asked)
    {
        try
        {
            if (await asked)
            {
                _mayClose = true;
                Close();
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ShellHost.ReportUnexpected(e);
        }
    }

    /// <summary>With large letters the name of the file needs the room of the help button; the menu has one as well, and F1 is there.</summary>
    private void ArrangeHeader()
    {
        var full = ViewModel.IsFullScreen;
        HelpButton.Visibility = ViewModel.IsHelpShown || ViewModel.IsDocumentShown && HeaderBar.ActualWidth < (full ? 1000 : 700) ? Visibility.Collapsed : Visibility.Visible;
        // The way out of the whole screen comes before the menu and the name of the file; undoing and saving stay.
        var tight = full && HeaderBar.ActualWidth < 1000;
        MenuRoom.Visibility = full && HeaderBar.ActualWidth < 800 ? Visibility.Collapsed : Visibility.Visible;
        RedoButton.Visibility = full && HeaderBar.ActualWidth < 620 ? Visibility.Collapsed : Visibility.Visible;
        LeaveFullText.Visibility = tight ? Visibility.Collapsed : Visibility.Visible;
        LeaveFullShort.Visibility = tight ? Visibility.Visible : Visibility.Collapsed;
        // With the largest letters in a small window, what is empty here is a row less of the document.
        HeaderBar.Padding = Root.ActualHeight is > 0 and < 290 ? new Thickness(10, 0, 10, 0) : new Thickness(10, 6, 10, 6);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or "" or nameof(ShellViewModel.IsDocumentShown) or nameof(ShellViewModel.IsHelpShown) or nameof(ShellViewModel.IsFullScreen))
        {
            ArrangeHeader();
        }
        if (e.PropertyName == nameof(ShellViewModel.IsFullScreen))
        {
            CoverScreen(ViewModel.IsFullScreen);
        }
        if (e.PropertyName == nameof(ShellViewModel.IsBusy) && !ViewModel.IsBusy)
        {
            Ahead.GiveBack();
        }
        if (e.PropertyName == nameof(ShellViewModel.IsCovered) && !ViewModel.IsCovered && !HasFocus(PageHost) && !HasFocus(HeaderBar))
        {
            // What had the keyboard is gone; the sheet gets it next, also when this is not the active window.
            FocusManager.SetFocusedElement(this, null);
            if (!ViewModel.IsDocumentShown && !ViewModel.HasDialog)
            {
                FocusFirst(PageHost);
            }
        }
        if (e.PropertyName == nameof(ShellViewModel.Dialog) && ViewModel.HasDialog)
        {
            (_askedAt, _asked) = (Environment.TickCount64, ViewModel.Dialog!.Field);
            if (ViewModel.Dialog is { HasSecret: true, Wrong: null })
            {
                // The dots are what the next question begins with; the user asks for the letters again.
                DialogShow.IsChecked = false;
            }
        }
        if (e.PropertyName == nameof(ShellViewModel.HasDialog))
        {
            if (ViewModel.HasDialog)
            {
                _before = FocusManager.GetFocusedElement(this) is Visual focused && !DialogScroll.IsAncestorOf(focused) ? (IInputElement)focused : _before;
                Dispatcher.BeginInvoke(BeginDialog, DispatcherPriority.Input);
            }
            else
            {
                if ((!ViewModel.IsDocumentShown || ViewModel.IsCovered) && _before is UIElement { IsVisible: true, IsEnabled: true } back)
                {
                    // The page behind the question goes on where it was, or its keys would reach nobody.
                    Give(back);
                }
                _before = null;
            }
        }
    }

    private long _askedAt;
    private string _asked = "";
    private IInputElement? _before;

    /// <summary>
    /// Many people press everything twice. A question that has just come up under the pointer cannot have been read yet, so the
    /// second press is not taken for its answer.
    /// </summary>
    public bool IsTooSoon => Environment.TickCount64 - _askedAt < 450;

    private void OnPreviewPress(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel.HasDialog && (IsTooSoon || e.ClickCount > 1 && Environment.TickCount64 - _askedAt < 1500))
        {
            e.Handled = true;
        }
    }

    /// <summary>A question is read from its beginning; the keyboard starts on its usual answer.</summary>
    private void BeginDialog()
    {
        DialogScroll.Focusable = false;
        DialogScroll.ScrollToTop();
        DialogScroll.UpdateLayout();
        if (ViewModel.Dialog is not { } dialog)
        {
            return;
        }
        if (dialog.HasSecret)
        {
            DialogSecret.Begin();
            DialogSecret.BringIntoView();
            ShowReason();
            return;
        }
        if (dialog.HasField)
        {
            Give(DialogField);
            DialogField.SelectAll();
            DialogField.BringIntoView();
            ShowReason();
            return;
        }
        var usual = dialog.Usual < 0 ? DialogClose
            : dialog.Usual > 0 && DialogChoices.ItemContainerGenerator.ContainerFromIndex(dialog.Usual) is { } container ? FindFirstFocusable(container)
            : FindFirstFocusable(DialogChoices);
        var button = usual ?? DialogClose;
        if (DialogScroll.ScrollableHeight > 0 && button.TransformToAncestor(DialogScroll).Transform(new Point(0, button.RenderSize.Height)).Y > DialogScroll.ViewportHeight + 1)
        {
            // It does not fit: the arrows move the text first, and Tab goes on to the buttons. Enter must not answer what has not been seen.
            DialogScroll.Focusable = true;
            DialogScroll.Focus();
            return;
        }
        button.Focus();
    }

    /// <summary>With large letters the question does not fit into the window. Why it is asked again has to be seen, together with the field below it.</summary>
    private void ShowReason()
    {
        if (DialogWrong.IsVisible)
        {
            DialogScroll.UpdateLayout();
            DialogWrong.BringIntoView();
        }
    }

    /// <summary>The keyboard is on the page that has come: where the page wants it, or else on its first button.</summary>
    public void FindKeyboardAPlace()
    {
        // While the page before it is still drawn, its button would seem to be on this one.
        PageHost.UpdateLayout();
        if (FocusManager.GetFocusedElement(this) is Visual gone && PresentationSource.FromVisual(gone) is null)
        {
            // As long as it is held to have the keyboard, a page cannot give it to anything in a window that is not the active one.
            FocusManager.SetFocusedElement(this, null);
        }
        // A page may choose something better itself, which it does when it is loaded: under load that comes after this, and what is found here would be left as it is.
        Dispatcher.BeginInvoke(() =>
        {
            if (!ViewModel.IsDocumentShown && !ViewModel.HasDialog && !ViewModel.IsCovered && !HasFocus(PageHost))
            {
                FocusFirst(PageHost);
                // A page is read from its beginning, even if its first button stands at the end.
                ScrollerOf(PageHost)?.ScrollToTop();
            }
        }, DispatcherPriority.Input);
    }

    /// <summary>
    /// The keyboard is there, or will be as soon as the window is the active one again. (IsKeyboardFocusWithin still says yes for a moment after the
    /// button that had it is gone; a page that believed that was left without the keyboard.)
    /// </summary>
    private bool HasFocus(UIElement within) =>
        Keyboard.FocusedElement is Visual now && within.IsAncestorOf(now) || FocusManager.GetFocusedElement(this) is Visual later && within.IsAncestorOf(later);

    /// <summary>The keyboard starts on the first button, or field for a password, of a new page or question (Tab moves on from there).</summary>
    private static bool FocusFirst(UIElement within)
    {
        within.UpdateLayout();
        if (FindFirstFocusable(within) is not { } first)
        {
            return false;
        }
        Give(first);
        return true;
    }

    /// <summary>
    /// Gives the keyboard to something. When this is not the active window, it gets there as soon as it is again; and when the user is working in another window of the program, it is not
    /// taken away from there, which would bring this one to the front in the middle of a word.
    /// </summary>
    private static void Give(UIElement element)
    {
        if (Application.Current.Windows.OfType<MainWindow>().Any(w => w.IsActive && !w.IsAncestorOf(element)) || !element.Focus())
        {
            FocusManager.SetFocusedElement(FocusManager.GetFocusScope(element), element);
        }
    }

    private static ScrollViewer? ScrollerOf(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as ScrollViewer ?? ScrollerOf(child)) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    private static UIElement? FindFirstFocusable(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is SecretField { IsVisible: true } secret)
            {
                // A page with a password is there for typing it.
                return secret.Box;
            }
            if (child is ButtonBase { Focusable: true, IsVisible: true, IsEnabled: true } button and not RepeatButton)
            {
                return button;
            }
            if (FindFirstFocusable(child) is { } found)
            {
                return found;
            }
        }
        return null;
    }
}
