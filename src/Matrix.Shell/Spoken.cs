// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace Matrix.Shell;

/// <summary>
/// To a screen reader WPF gives a button the name of its text, but only when there is nothing in it beside the text. Those of this program
/// have a symbol as well: they get the name of the words that are read on them, unless they have been given one.
/// </summary>
public static class Spoken
{
    private static bool _isOn;

    public static void Begin()
    {
        if (!_isOn)
        {
            _isOn = true;
            // When it gets a size, what is in it is there. (Of being loaded only those hear who have asked for it one by one.)
            EventManager.RegisterClassHandler(typeof(ButtonBase), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) => Name((ButtonBase)s)));
        }
    }

    private static void Name(ButtonBase button)
    {
        var own = BindingOperations.GetMultiBinding(button, AutomationProperties.NameProperty) is { Converter: Joined } known ? known : null;
        if (button.Content is null or string || own is null && (AutomationProperties.GetName(button).Length > 0 || BindingOperations.IsDataBound(button, AutomationProperties.NameProperty)))
        {
            return;
        }
        var words = Words(button).ToList();
        if (words.Count == 0 || own is not null && own.Bindings.OfType<Binding>().Where((_, i) => i % 2 == 0).Select(b => b.Source).SequenceEqual(words))
        {
            return;
        }
        var name = new MultiBinding { Converter = Joined.Instance, Mode = BindingMode.OneWay };
        foreach (var w in words)
        {
            name.Bindings.Add(new Binding(nameof(TextBlock.Text)) { Source = w, Mode = BindingMode.OneWay });
            name.Bindings.Add(new Binding(nameof(UIElement.IsVisible)) { Source = w, Mode = BindingMode.OneWay });
        }
        button.SetBinding(AutomationProperties.NameProperty, name);
    }

    private static IEnumerable<TextBlock> Words(DependencyObject at)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            var child = VisualTreeHelper.GetChild(at, i);
            if (child is TextBlock text)
            {
                yield return text;
                continue;
            }
            foreach (var below in Words(child))
            {
                yield return below;
            }
        }
    }

    private sealed class Joined : IMultiValueConverter
    {
        public static readonly Joined Instance = new();

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
            string.Join(", ", values.Chunk(2).Where(v => v is [string { Length: > 0 }, true]).Select(v => ((string)v[0]).Trim()));

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
