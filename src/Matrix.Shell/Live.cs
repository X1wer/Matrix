// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;

namespace Matrix.Shell;

/// <summary>
/// Texts that screen readers say as soon as they change: messages, what is wrong with a field, how many were found. The mark for
/// them (<see cref="AutomationProperties.LiveSettingProperty"/>) alone does nothing in WPF; somebody has to tell that there is something new.
/// </summary>
public static class Live
{
    /// <summary>In the place of AutomationProperties.LiveSetting.</summary>
    public static readonly DependencyProperty SettingProperty = DependencyProperty.RegisterAttached("Setting", typeof(AutomationLiveSetting), typeof(Live), new PropertyMetadata(AutomationLiveSetting.Off, OnSetting));

    // The text of the element itself, watched by a binding: unlike a listener, that keeps nothing alive.
    private static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Live), new PropertyMetadata("", (d, _) => Tell(d)));

    public static AutomationLiveSetting GetSetting(DependencyObject element) => (AutomationLiveSetting)element.GetValue(SettingProperty);

    public static void SetSetting(DependencyObject element, AutomationLiveSetting value) => element.SetValue(SettingProperty, value);

    /// <summary>A text that appears far from where the user is looking, such as the reason for a refusal: the page is moved so that it is seen.</summary>
    public static readonly DependencyProperty IsShownAtOnceProperty = DependencyProperty.RegisterAttached("IsShownAtOnce", typeof(bool), typeof(Live), new PropertyMetadata(false, (d, e) =>
    {
        if (d is FrameworkElement element && e.NewValue is true)
        {
            element.IsVisibleChanged += (_, _) =>
            {
                if (element.IsVisible)
                {
                    element.Dispatcher.BeginInvoke(() => element.BringIntoView(), System.Windows.Threading.DispatcherPriority.Input);
                }
            };
        }
    }));

    public static bool GetIsShownAtOnce(DependencyObject element) => (bool)element.GetValue(IsShownAtOnceProperty);

    public static void SetIsShownAtOnce(DependencyObject element, bool value) => element.SetValue(IsShownAtOnceProperty, value);

    /// <summary>A text whose numbers go on all the time ("page 12 of 80"): it is told when something else in it changes. Otherwise nobody would hear the end of it.</summary>
    public static readonly DependencyProperty IsCountingProperty = DependencyProperty.RegisterAttached("IsCounting", typeof(bool), typeof(Live), new PropertyMetadata(false));

    public static bool GetIsCounting(DependencyObject element) => (bool)element.GetValue(IsCountingProperty);

    public static void SetIsCounting(DependencyObject element, bool value) => element.SetValue(IsCountingProperty, value);

    private static readonly DependencyProperty ToldProperty = DependencyProperty.RegisterAttached("Told", typeof(string), typeof(Live), new PropertyMetadata(""));

    /// <summary>What was told last, for the automated tests.</summary>
    public static string LastTold { get; private set; } = "";

    private static void OnSetting(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        AutomationProperties.SetLiveSetting(d, (AutomationLiveSetting)e.NewValue);
        if (d is not UIElement element || (AutomationLiveSetting)e.OldValue != AutomationLiveSetting.Off)
        {
            return;
        }
        if (d is TextBlock)
        {
            BindingOperations.SetBinding(d, TextProperty, new Binding(nameof(TextBlock.Text)) { RelativeSource = RelativeSource.Self, Mode = BindingMode.OneWay });
        }
        element.IsVisibleChanged += (_, _) => Tell(d);
    }

    private static void Tell(DependencyObject d)
    {
        if (d is not UIElement { IsVisible: true } element || d is TextBlock { Text.Length: 0 })
        {
            // Shown again, it is told again.
            d.SetValue(ToldProperty, "");
            return;
        }
        if (GetIsCounting(d) && d is TextBlock { Text: var words })
        {
            var plain = string.Concat(words.Where(c => !char.IsAsciiDigit(c)));
            if ((string)d.GetValue(ToldProperty) == plain)
            {
                return;
            }
            d.SetValue(ToldProperty, plain);
        }
        LastTold = d is TextBlock t ? t.Text : AutomationProperties.GetName(d);
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            UIElementAutomationPeer.CreatePeerForElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
