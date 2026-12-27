// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Matrix.Shell;

/// <summary>
/// Keeps the keyboard in a part of the window. What is used there often takes itself away: a button that has done its work is gone, a list is made anew. Windows gives the keyboard to
/// the window itself then, where no key does anything; it goes on instead with what stands nearest to the place where it was.
/// </summary>
public sealed class KeyKeeper
{
    private readonly FrameworkElement _part;
    private readonly Func<bool> _isWanted;
    private Type? _kind;
    private object? _about;
    private Point _at;

    /// <param name="part">What the keyboard is to stay in.</param>
    /// <param name="isWanted">Whether it still is to be there: the part may have been closed by what was pressed.</param>
    public KeyKeeper(FrameworkElement part, Func<bool> isWanted)
    {
        (_part, _isWanted) = (part, isWanted);
        part.AddHandler(UIElement.GotFocusEvent, new RoutedEventHandler((_, e) => Remember(e.OriginalSource)));
        part.IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (e.NewValue is false)
            {
                // After it has been laid out again: what takes the place of the old things is there by then.
                part.Dispatcher.BeginInvoke(() =>
                {
                    if (Keyboard.FocusedElement is null or Window && Window.GetWindow(part)?.IsActive == true)
                    {
                        Restore();
                    }
                }, DispatcherPriority.Input);
            }
        };
    }

    private void Remember(object? what)
    {
        if (what is FrameworkElement { IsVisible: true } e && _part.IsAncestorOf(e))
        {
            (_kind, _about, _at) = (e.GetType(), About(e), Middle(e));
        }
    }

    /// <summary>The thing in a list it stands for; null for what belongs to the whole part.</summary>
    private object? About(FrameworkElement e) => (e is ListBoxItem item ? item.Content : e.DataContext) is { } about && !ReferenceEquals(about, _part.DataContext) && !ReferenceEquals(about, (_part as ContentControl)?.Content) ? about : null;

    /// <summary>A list that is made anew may have new things in it that are called like the old ones.</summary>
    private bool IsSame(FrameworkElement e) => _about is not null && About(e) is { } now && (Equals(now, _about) || now.GetType() == _about.GetType() && now.ToString() == _about.ToString() && now.ToString() != now.GetType().ToString());

    private Point Middle(FrameworkElement e) => e.TranslatePoint(new Point(e.ActualWidth / 2, e.ActualHeight / 2), _part);

    /// <summary>Goes on with what is nearest to the last place; false when there was none, or there is nothing.</summary>
    public bool Restore()
    {
        if (_kind is null || !_part.IsVisible || !_isWanted())
        {
            return false;
        }
        var all = new List<FrameworkElement>();
        Collect(_part, all);
        // The same thing in a list that has been made anew; otherwise one of the same kind, which may stand a little further away than something else.
        var next = all.MinBy(e => (Middle(e) - _at).Length + (e.GetType() == _kind ? IsSame(e) ? -1e6 : 0 : 60));
        return next?.Focus() == true || next is not null && ReferenceEquals(FocusManager.GetFocusedElement(FocusManager.GetFocusScope(next)), next);
    }

    private static void Collect(DependencyObject root, List<FrameworkElement> all)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { IsVisible: false })
            {
                continue;
            }
            if (child is Control { IsEnabled: true, Focusable: true } c and (ButtonBase and not RepeatButton or TextBoxBase or PasswordBox or ComboBox or ListBoxItem))
            {
                all.Add(c);
                continue;
            }
            Collect(child, all);
        }
    }
}
