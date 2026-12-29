// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using GridPanel = System.Windows.Controls.Grid;

namespace Matrix.Sheets.UI.Writing;

/// <summary>Lies over a workbook while a macro of another one uses it: nothing can be done there meanwhile, except putting an end to that macro.</summary>
internal sealed class LentCover : UserControl, ICover
{
    /// <param name="text">Whose macro it is.</param>
    /// <param name="stop">Puts an end to it.</param>
    public LentCover(string text, Action stop)
    {
        Focusable = false;
        Text = text;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(this, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
        var says = new TextBlock { Text = text, FontSize = 22, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        says.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        Live.SetSetting(says, AutomationLiveSetting.Polite);
        StopButton = new Button { Content = new TextBlock { Text = Loc.Get("Vba_Stop"), FontSize = 20 }, MinHeight = 56, MinWidth = 260, Margin = new Thickness(0, 22, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        StopButton.SetResourceReference(StyleProperty, "SecondaryButton");
        AutomationProperties.SetName(StopButton, Loc.Get("Vba_Stop"));
        AutomationProperties.SetHelpText(StopButton, text);
        StopButton.Click += (_, _) => stop();
        var card = new Border { Child = new StackPanel { Children = { says, StopButton } }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(36, 26, 36, 26), Margin = new Thickness(16), MaxWidth = 760 };
        card.SetResourceReference(StyleProperty, "Card");
        var room = new GridPanel { Children = { card } };
        room.SetResourceReference(Panel.BackgroundProperty, "MxOverlayBrush");
        Content = room;
    }

    private readonly long _shownAt = Environment.TickCount64;

    public string Text { get; }

    public Button StopButton { get; }

    public void OnKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt || key is Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LWin or Key.RWin)
        {
            return;
        }
        e.Handled = true;
        if (key == Key.Tab)
        {
            StopButton.Focus();
        }
        else if (StopButton.IsKeyboardFocused && key is Key.Enter or Key.Space && !e.IsRepeat && Environment.TickCount64 - _shownAt > 700)
        {
            e.Handled = false;
        }
        // Whatever else is pressed was meant for the sheet behind, and must not put an end to anything.
    }

    /// <summary>Closed now, the macro would lose the workbook in the middle of it.</summary>
    public void AskToClose() => StopButton.Focus();
}
