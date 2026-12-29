// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Matrix.Sheets.UI.Grid;
using Matrix.Shell;

namespace Matrix.Sheets.UI.Charts;

/// <summary>The buttons of a chart that stands for itself, enlarged or on a sheet of its own: what the pivot table behind it is to show.</summary>
public sealed class LeverRow : WrapPanel
{
    private IReadOnlyList<LeverItem> _items = [];

    /// <param name="isPlain">So little room is left that they stay away.</param>
    public void Show(IReadOnlyList<LeverItem> items, bool isPlain = false)
    {
        Visibility = items.Count == 0 || isPlain ? Visibility.Collapsed : Visibility.Visible;
        if (items.Count == _items.Count && items.Zip(_items).All(p => p.First.Spoken == p.Second.Spoken))
        {
            // The keyboard stays where it is; but what they do may be about another chart by now.
            foreach (var (button, item) in Children.OfType<Button>().Zip(items))
            {
                button.Command = item.Command;
            }
            _items = items;
            return;
        }
        _items = items;
        Children.Clear();
        foreach (var item in items)
        {
            var button = new Button { Command = item.Command, Margin = new Thickness(0, 6, 10, 0), MaxWidth = 420, ToolTip = item.Spoken };
            button.SetResourceReference(StyleProperty, item.IsFiltered ? "BigButton" : "SecondaryButton");
            if (item.IsFiltered)
            {
                // The colour of the big ones, the size of the others.
                (button.FontSize, button.MinHeight, button.MinWidth, button.Padding) = (18, 52, 0, new Thickness(20, 8, 20, 8));
            }
            AutomationProperties.SetName(button, item.Spoken);
            var text = new TextBlock { Text = item.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var sign = new Symbol { Glyph = item.Glyph, Size = 18, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel();
            DockPanel.SetDock(sign, Dock.Right);
            row.Children.Add(sign);
            row.Children.Add(text);
            button.Content = row;
            Children.Add(button);
        }
    }

    /// <summary>To the first button; false when there is none.</summary>
    public bool Press()
    {
        if (_items is not [var first, ..] || !IsVisible)
        {
            return false;
        }
        first.Command.Execute(null);
        return true;
    }
}
