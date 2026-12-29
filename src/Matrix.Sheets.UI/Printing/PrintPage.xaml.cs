// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Matrix.Sheets.UI.Panels;

namespace Matrix.Sheets.UI.Printing;

/// <summary>Printing settings and preview.</summary>
public partial class PrintPage : UserControl, IPage
{
    /// <param name="book">The workbook.</param>
    /// <param name="pdf">The keyboard begins on the button that makes a PDF.</param>
    public PrintPage(WorkbookViewModel book, bool pdf = false)
    {
        InitializeComponent();
        DataContext = ViewModel = new PrintViewModel(book);
        SizeChanged += (_, _) => Arrange();
        Loaded += (_, _) => ViewModel.Follow(true);
        Unloaded += (_, _) => ViewModel.Follow(false);
        // A button that takes away all breaks takes itself away with them.
        _keys = new KeyKeeper(Options, () => IsVisible);
        if (pdf)
        {
            Loaded += (_, _) => Dispatcher.BeginInvoke(PdfButton.Focus, System.Windows.Threading.DispatcherPriority.ContextIdle);
        }
        foreach (var box in new[] { ScaleBox, WideBox, TallBox })
        {
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                    e.Handled = true;
                }
            };
        }
    }

    private readonly KeyKeeper _keys;

    /// <summary>The field for words above or below the page that was used last.</summary>
    private TextBox? _field;

    private void OnField(object sender, RoutedEventArgs e) => _field = (TextBox)sender;

    /// <summary>Puts the number of the page or the like where the words are being written; at first in the middle of the footer.</summary>
    private void OnPiece(object sender, RoutedEventArgs e)
    {
        var piece = ((Option<string>)((FrameworkElement)sender).DataContext).Value;
        if (_field is not { IsVisible: true })
        {
            var usual = ViewModel.Ends[4];
            usual.Text += (usual.Text.Length > 0 ? " " : "") + piece;
            return;
        }
        var at = _field.SelectionStart;
        _field.SelectedText = piece;
        _field.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        _field.Focus();
        _field.Select(Math.Min(at + piece.Length, _field.Text.Length), 0);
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
