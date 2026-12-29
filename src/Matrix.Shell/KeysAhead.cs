// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Shell.Views;

namespace Matrix.Shell;

/// <summary>
/// Whoever types quickly goes on while the program is still busy with what was entered last. For a moment that is not said, so nobody could know that the keys do not count: those pressed
/// before the notice came are kept, and come when the window listens again. What is pressed under the notice is not.
/// </summary>
internal sealed class KeysAhead(MainWindow window)
{
    private const int Most = 200;

    /// <summary>For the document to be free again after the notice is gone.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    private readonly List<(Key Key, string Text)> _keys = [];

    /// <summary>Something was pressed that cannot be done later in the same way: what follows it would get to another place.</summary>
    private bool _isShut;

    /// <summary>A letter or a number has not been kept.</summary>
    private bool _isMissed;

    private DateTime _since;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState([Out] byte[] state);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] state);

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(int thread);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint key, uint scan, byte[] state, [Out] char[] text, int size, uint flags, IntPtr layout);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyEx(uint code, uint kind, IntPtr layout);

    /// <summary>For tests: how many wait.</summary>
    public int Count => _keys.Count;

    /// <summary>A key comes while the window is busy.</summary>
    public void Take(KeyEventArgs e, int busySince)
    {
        if (e.Timestamp == 0 || unchecked(e.Timestamp - busySince) >= 0 || e.Key is Key.LeftShift or Key.RightShift or Key.CapsLock or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.System)
        {
            return;
        }
        var text = e.KeyboardDevice.Modifiers is ModifierKeys.None or ModifierKeys.Shift or (ModifierKeys.Control | ModifierKeys.Alt) ? TextOf(e.Key) : "";
        if (_isShut)
        {
            _isMissed |= text.Length > 0;
            return;
        }
        if (_keys.Count >= Most || text.Length == 0 && (e.KeyboardDevice.Modifiers != ModifierKeys.None
            || e.Key is not (Key.Enter or Key.Tab or Key.Back or Key.Delete or Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown or Key.F2 or Key.Escape)))
        {
            (_isShut, _isMissed) = (true, _isMissed || text.Length > 0);
            return;
        }
        _keys.Add((e.Key, text));
    }

    /// <summary>What is being done has been called off: the entry before is open again, or a cell is not where it was meant to be. What was typed after it would get to a wrong place.</summary>
    public void Drop()
    {
        _isMissed |= _keys.Exists(k => k.Text.Length > 0);
        _keys.Clear();
        _isShut = true;
    }

    /// <summary>What the key writes on this keyboard.</summary>
    private static string TextOf(Key key)
    {
        var state = new byte[256];
        var text = new char[8];
        var layout = GetKeyboardLayout(0);
        var code = (uint)KeyInterop.VirtualKeyFromKey(key);
        // 4: the state of the keyboard stays as it is.
        return GetKeyboardState(state) && ToUnicodeEx(code, MapVirtualKeyEx(code, 0, layout), state, text, text.Length, 4, layout) is > 0 and var n && !char.IsControl(text[0]) ? new string(text, 0, n) : "";
    }

    /// <summary>The notice is gone.</summary>
    public void GiveBack()
    {
        _since = DateTime.UtcNow;
        if (_keys.Count > 0 || _isShut)
        {
            // Not before the command that has been waited for is through: it may wait once more, and lets everything in that is more urgent than this (ShellViewModel.Settle).
            window.Dispatcher.BeginInvoke(DispatcherPriority.Input, Go);
        }
    }

    private void Go()
    {
        var shell = window.ViewModel;
        if (shell.IsBusy)
        {
            // It goes on: they come after that.
            return;
        }
        // The user is in another window of the program by now: what comes to its cells or this window to the front would surprise him.
        var isElsewhere = Keyboard.FocusedElement is Visual now && Window.GetWindow(now) is MainWindow other && other != window;
        var isLost = shell.HasDialog || shell.IsCovered || isElsewhere || DateTime.UtcNow - _since > Patience;
        var canPress = !isLost;
        if (!isLost && (shell.IsAway || shell.Document?.History.IsRunning == true))
        {
            var clock = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(20) };
            clock.Tick += (_, _) =>
            {
                clock.Stop();
                Go();
            };
            clock.Start();
            return;
        }
        var keys = _keys.ToList();
        _keys.Clear();
        isLost |= _isShut;
        var isMissed = _isMissed;
        (_isShut, _isMissed) = (false, false);
        if (canPress)
        {
            // What is held down by now (Ctrl, to save) was not when these were pressed: "z" is no Ctrl+Z.
            var held = new byte[256];
            var isHeld = keys.Count > 0 && Keyboard.Modifiers != ModifierKeys.None && GetKeyboardState(held);
            if (isHeld)
            {
                SetKeyboardState(new byte[256]);
            }
            try
            {
                isLost |= !Press(keys);
            }
            finally
            {
                if (isHeld)
                {
                    SetKeyboardState(held);
                }
            }
        }
        if (isMissed || isLost && keys.Exists(k => k.Text.Length > 0))
        {
            shell.ShowToast(Loc.Get("Keys_Lost"));
        }
    }

    /// <summary>False when not all of them could be pressed.</summary>
    private bool Press(List<(Key Key, string Text)> keys)
    {
        var shell = window.ViewModel;
        foreach (var (key, text) in keys)
        {
            if ((Keyboard.FocusedElement ?? FocusManager.GetFocusedElement(window)) is not UIElement at || PresentationSource.FromVisual(at) is not { } source || shell.IsBusy || shell.HasDialog)
            {
                return false;
            }
            if (!Press(at, source, key) && text.Length > 0)
            {
                Write(at, text);
            }
        }
        return true;
    }

    /// <summary>True when the key has done something: then it writes nothing any more.</summary>
    private static bool Press(UIElement at, PresentationSource source, Key key)
    {
        bool Raise(RoutedEvent of)
        {
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = of };
            at.RaiseEvent(e);
            return e.Handled;
        }
        var isDone = Raise(Keyboard.PreviewKeyDownEvent) || Raise(Keyboard.KeyDownEvent);
        // A button does its work when the space bar is let go, and holds the mouse until then.
        _ = Raise(Keyboard.PreviewKeyUpEvent) || Raise(Keyboard.KeyUpEvent);
        if (!isDone && key == Key.Tab)
        {
            // WPF does that for keys that come from the keyboard only.
            isDone = at.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }
        return isDone;
    }

    private static void Write(UIElement at, string text)
    {
        TextCompositionEventArgs Args(RoutedEvent of) => new(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, at, text)) { RoutedEvent = of };
        var first = Args(TextCompositionManager.PreviewTextInputEvent);
        at.RaiseEvent(first);
        if (!first.Handled)
        {
            at.RaiseEvent(Args(TextCompositionManager.TextInputEvent));
        }
    }
}
