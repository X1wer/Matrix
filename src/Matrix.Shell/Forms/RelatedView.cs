// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Matrix.Common.Forms;

namespace Matrix.Shell.Forms;

/// <summary>Below the fields of a record: the records of another table that refer to it, such as the invoices of a customer. Each opens as a form of its own.</summary>
public sealed class RelatedView : StackPanel
{
    /// <summary>So many are shown at first, and so many more each time they are asked for.</summary>
    private const int Shown = 20;

    /// <summary>So many fields say which one it is.</summary>
    private const int MostFields = 4;

    private readonly RecordPage _page;
    private readonly TextBlock _heading;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _none;
    private RelatedRecords _related;
    private int _record = -1;
    private int _most = Shown;
    private string? _written;

    internal RelatedView(RecordPage page, RelatedRecords related)
    {
        (_page, _related) = (page, related);
        Margin = new Thickness(0, 14, 0, 6);
        Children.Add(new Border { Height = 2, Margin = new Thickness(0, 0, 0, 10) });
        ((Border)Children[0]).SetResourceReference(Border.BackgroundProperty, "MxSoftBorderBrush");
        _heading = new TextBlock { Style = Look("Body"), FontSize = 22, LineHeight = double.NaN, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 0, 8) };
        AutomationProperties.SetHeadingLevel(_heading, AutomationHeadingLevel.Level2);
        _none = new TextBlock { Style = Look("Body"), Margin = new Thickness(2, 0, 0, 8) };
        MoreButton = new Button { Style = Look("SecondaryButton"), MinHeight = 46, HorizontalAlignment = HorizontalAlignment.Left, Content = new TextBlock { TextWrapping = TextWrapping.Wrap } };
        NewButton = new Button { Style = Look("SecondaryButton"), MinHeight = 46, HorizontalAlignment = HorizontalAlignment.Left, Content = new TextBlock { TextWrapping = TextWrapping.Wrap } };
        MoreButton.Click += (_, _) =>
        {
            var first = _rows.Children.Count;
            _most += 5 * Shown;
            Read(_related, _record);
            (first < _rows.Children.Count ? _rows.Children[first] : NewButton).Focus();
        };
        NewButton.Click += (_, _) => _page.AddRelated(_related);
        foreach (var e in new UIElement[] { _heading, _none, _rows, MoreButton, NewButton })
        {
            Children.Add(e);
        }
    }

    /// <summary>One for each record that is shown.</summary>
    public IReadOnlyList<Button> Rows => [.. _rows.Children.OfType<Button>()];

    public Button MoreButton { get; }

    /// <summary>A new one that refers to the record on the page.</summary>
    public Button NewButton { get; }

    public string Heading => _heading.Text;

    private Style Look(string key) => (Style)_page.FindResource(key);

    internal static string Summary(RelatedRecords related, int record)
    {
        var (source, parts) = (related.Source, new List<string>());
        for (var i = 0; i < source.Fields.Count && parts.Count < MostFields; i++)
        {
            // That it refers to the one on the page is known.
            if (i != related.Field && !source.Fields[i].IsHidden && FieldLayout.OneLine(source.Read(record, i).Shown) is { Length: > 0 } shown)
            {
                parts.Add($"{source.Fields[i].Label}: {shown}");
            }
        }
        return parts.Count > 0 ? string.Join("   ·   ", parts) : Loc.Get("Form_Nameless");
    }

    /// <summary>Shows what there is now. What has stayed the same stays the same buttons: one of them may be pressed at this moment.</summary>
    internal void Read(RelatedRecords related, int record)
    {
        if (record != _record)
        {
            _most = Shown;
        }
        (_related, _record) = (related, record);
        var texts = related.Records.Take(_most).Select(r => Summary(related, r)).ToList();
        _heading.Text = Loc.F("Form_Related", related.Source.Name, related.Records.Count);
        _none.Text = Loc.Get("Form_RelatedNone");
        _none.Visibility = texts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var written = string.Join('\n', texts.Zip(related.Records).Select(x => x.Second + "\t" + x.First));
        if (written != _written)
        {
            _written = written;
            _rows.Children.Clear();
            foreach (var (text, at) in texts.Zip(related.Records))
            {
                var row = new Button
                {
                    Style = Look("SecondaryButton"),
                    MinHeight = 48,
                    Margin = new Thickness(0, 0, 0, 6),
                    Padding = new Thickness(14, 5, 14, 5),
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Content = new TextBlock { Text = text, FontSize = 18, TextWrapping = TextWrapping.Wrap },
                };
                AutomationProperties.SetName(row, text);
                row.Click += (_, _) => _page.OpenRelated(_related.Source, at);
                _rows.Children.Add(row);
            }
        }
        Set(MoreButton, Loc.F("Form_RelatedMore", related.Records.Count - texts.Count), related.Records.Count > texts.Count);
        Set(NewButton, Loc.F("Form_RelatedNew", related.Source.Name), related.Key.Length > 0 && related.Source.Read(related.Source.Count, related.Field).Lock == FieldLock.None);

        static void Set(Button button, string text, bool isShown)
        {
            ((TextBlock)button.Content).Text = text;
            AutomationProperties.SetName(button, text);
            button.Visibility = isShown ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
