// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Common.Files;

namespace Matrix.Shell;

/// <summary>
/// A field for a password: dots, or the letters themselves when the user wants to see them. It says when Caps Lock is on, for with dots
/// nobody would notice.
/// </summary>
public sealed class SecretField : StackPanel
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(SecretField),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((SecretField)d).ShowText()));

    public static readonly DependencyProperty IsShownProperty = DependencyProperty.Register(nameof(IsShown), typeof(bool), typeof(SecretField), new PropertyMetadata(false, (d, _) => ((SecretField)d).Swap()));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(nameof(Label), typeof(string), typeof(SecretField), new PropertyMetadata("", (d, _) => ((SecretField)d).Name()));

    private readonly PasswordBox _dots = new() { MaxLength = ProtectedFile.LongestPassword };
    private readonly TextBox _letters = new() { MaxLength = ProtectedFile.LongestPassword, Visibility = Visibility.Collapsed };
    private readonly TextBlock _caps = new() { Margin = new Thickness(2, 4, 0, 0), Visibility = Visibility.Collapsed };

    public SecretField()
    {
        _dots.SetResourceReference(StyleProperty, "SecretBox");
        _letters.SetResourceReference(StyleProperty, "Field");
        _caps.SetResourceReference(StyleProperty, "ErrorText");
        Live.SetSetting(_caps, AutomationLiveSetting.Polite);
        Children.Add(_dots);
        Children.Add(_letters);
        Children.Add(_caps);
        _dots.PasswordChanged += (_, _) => SetCurrentValue(TextProperty, _dots.Password);
        _letters.TextChanged += (_, _) => SetCurrentValue(TextProperty, _letters.Text);
        PreviewKeyUp += (_, _) => LookAtCaps();
        IsKeyboardFocusWithinChanged += (_, _) => LookAtCaps();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>The letters can be read.</summary>
    public bool IsShown
    {
        get => (bool)GetValue(IsShownProperty);
        set => SetValue(IsShownProperty, value);
    }

    /// <summary>What it is called for screen readers.</summary>
    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>The box the user types into at the moment.</summary>
    public Control Box => IsShown ? _letters : _dots;

    /// <summary>Takes the keyboard there; what stands in it is chosen, so that typing replaces it.</summary>
    public void Begin()
    {
        Box.Focus();
        _dots.SelectAll();
        _letters.SelectAll();
    }

    private void ShowText()
    {
        // Setting it moves the place where the user is typing, so only when it says something else.
        if (_dots.Password != Text)
        {
            _dots.Password = Text;
        }
        if (_letters.Text != Text)
        {
            _letters.Text = Text;
        }
    }

    private void Swap()
    {
        var hadKeyboard = _dots.IsFocused || _letters.IsFocused;
        _dots.Visibility = IsShown ? Visibility.Collapsed : Visibility.Visible;
        _letters.Visibility = IsShown ? Visibility.Visible : Visibility.Collapsed;
        if (hadKeyboard)
        {
            Box.Focus();
        }
    }

    private new void Name()
    {
        AutomationProperties.SetName(_dots, Label);
        AutomationProperties.SetName(_letters, Label);
    }

    private void LookAtCaps()
    {
        _caps.Text = Loc.Get("Password_Caps");
        _caps.Visibility = IsKeyboardFocusWithin && Keyboard.IsKeyToggled(Key.CapsLock) ? Visibility.Visible : Visibility.Collapsed;
    }
}
