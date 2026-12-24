// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Matrix.Shell;

/// <summary>
/// A part of the window with buttons that do not take the keyboard away from the document when they are clicked. Only while one goes
/// about among them with the keys can they have it.
/// </summary>
public sealed class KeyWalk
{
    private readonly FrameworkElement _part;
    private readonly Action _leave;

    /// <param name="part">What the buttons are in.</param>
    /// <param name="leave">Gives the keyboard back to the document.</param>
    public KeyWalk(FrameworkElement part, Action leave)
    {
        (_part, _leave) = (part, leave);
        part.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClick));
        part.PreviewKeyDown += (_, e) =>
        {
            if (IsOn && e.Key == Key.Escape && e.OriginalSource is ButtonBase)
            {
                _leave();
                e.Handled = true;
            }
        };
        // Not when a menu of one of them has the keyboard for a while, or another program.
        part.AddHandler(UIElement.LostFocusEvent, new RoutedEventHandler((_, _) =>
        {
            if (IsOn && !HasKeyboard)
            {
                Set(false);
            }
        }));
    }

    /// <summary>The keyboard may come here by itself, with Tab: then one goes about here, too.</summary>
    public bool JoinsIn
    {
        init
        {
            if (value)
            {
                _part.AddHandler(UIElement.GotFocusEvent, new RoutedEventHandler((_, _) =>
                {
                    if (!IsOn)
                    {
                        Set(true);
                    }
                }));
            }
        }
    }

    public bool IsOn { get; private set; }

    /// <summary>Something else begins: the buttons keep off the keyboard again.</summary>
    public void End()
    {
        if (IsOn)
        {
            Set(false);
        }
    }

    /// <summary>The keyboard is in this part of the window, or comes back to it when a menu closes or the window is used again.</summary>
    public bool HasKeyboard => Holds(_part);

    /// <summary>The keyboard is in a part of the window, or in what one of its buttons has opened over the window.</summary>
    public static bool Holds(FrameworkElement part)
    {
        var now = FocusManager.GetFocusScope(part) is { } scope ? FocusManager.GetFocusedElement(scope) as Visual : null;
        while (now is not null)
        {
            if (part.IsAncestorOf(now))
            {
                return true;
            }
            DependencyObject top = now;
            while (VisualTreeHelper.GetParent(top) is { } up)
            {
                top = up;
            }
            now = (LogicalTreeHelper.GetParent(top) as Popup)?.PlacementTarget;
        }
        return false;
    }

    /// <summary>The keyboard comes here; Tab and the arrow keys go on from there, and Escape goes back.</summary>
    /// <param name="first">Where it begins; without it on the first button that can be used.</param>
    public bool Begin(UIElement? first = null)
    {
        Set(true);
        if ((first ?? Buttons().FirstOrDefault(b => b.IsVisible && b.IsEnabled))?.Focus() == true)
        {
            return true;
        }
        Set(false);
        return false;
    }

    /// <summary>Buttons that have only just come have to join in.</summary>
    public void Refresh()
    {
        if (IsOn)
        {
            Set(true);
        }
    }

    private void Set(bool on)
    {
        IsOn = on;
        foreach (var b in Buttons().Where(b => b is not RepeatButton))
        {
            if (on)
            {
                b.Focusable = true;
            }
            else
            {
                b.ClearValue(UIElement.FocusableProperty);
            }
        }
    }

    private IEnumerable<ButtonBase> Buttons() => Below(_part);

    /// <summary>All buttons in a part of the window, in their order.</summary>
    public static IEnumerable<ButtonBase> Below(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ButtonBase b)
            {
                yield return b;
                continue;
            }
            foreach (var below in Below(child))
            {
                yield return below;
            }
        }
    }

    /// <summary>One goes on in the document after a button has been pressed with the keyboard, too.</summary>
    private void OnClick(object sender, RoutedEventArgs e)
    {
        if (IsOn && e.OriginalSource is ButtonBase and not DropButton)
        {
            _part.Dispatcher.BeginInvoke(() =>
            {
                if (HasKeyboard)
                {
                    _leave();
                }
            }, DispatcherPriority.Input);
        }
    }
}
