// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Matrix.Sheets.UI.Printing;

/// <summary>Printing settings and preview.</summary>
public partial class PrintPage : UserControl, IPage
{
    public PrintPage(WorkbookViewModel book)
    {
        InitializeComponent();
        DataContext = ViewModel = new PrintViewModel(book);
        SizeChanged += (_, _) => Arrange();
        ScaleBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                ScaleBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                e.Handled = true;
            }
        };
    }

    public PrintViewModel ViewModel { get; }

    public string Title => Loc.Get("Menu_Print");

    public void Leave()
    {
    }

    /// <summary>In a narrow window the page is shown under the settings.</summary>
    private void Arrange()
    {
        var narrow = ActualWidth < 820;
        First.Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(430);
        Second.Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        // There everything scrolls together, and the page gets nearly the whole window.
        All.VerticalScrollBarVisibility = narrow ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        Options.VerticalScrollBarVisibility = narrow ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        Above.Height = narrow ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        Below.Height = narrow ? new GridLength(Math.Max(300, ActualHeight - 24)) : new GridLength(0);
        System.Windows.Controls.Grid.SetColumn(Right, narrow ? 0 : 1);
        System.Windows.Controls.Grid.SetRow(Right, narrow ? 1 : 0);
    }
}
