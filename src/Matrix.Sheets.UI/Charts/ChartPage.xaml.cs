// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Matrix.Sheets.UI.Charts;

/// <summary>One chart of the sheet, enlarged to the whole window.</summary>
public partial class ChartPage : UserControl, IPage
{
    private readonly WorkbookViewModel _book;
    private readonly Model.Sheet _sheet;
    private readonly int _index;

    public ChartPage(WorkbookViewModel book, PictureInfo picture)
    {
        InitializeComponent();
        (_book, _sheet, _index) = (book, book.Sheet, picture.Drawing.Index);
        Title = picture.Label;
        Show();
        book.ContentChanged += Show;
        Loaded += (_, _) => View.Focus();
        Save.Click += (_, _) =>
        {
            if (_book.PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == _index) is { Chart: not null } p)
            {
                _book.SaveChart(p);
            }
        };
        View.KeyDown += (_, e) =>
        {
            if (e.SystemKey == Key.Down && e.KeyboardDevice.Modifiers == ModifierKeys.Alt)
            {
                e.Handled = Levers.Press();
            }
        };
        // With very large letters the chart needs all the room.
        SizeChanged += (_, _) =>
        {
            Hint.Visibility = ActualHeight < 420 ? Visibility.Collapsed : Visibility.Visible;
            Show();
        };
    }

    public string Title { get; }

    public ChartView Chart => View;

    private void Show()
    {
        if (_book.PicturesOf(_sheet).FirstOrDefault(p => p.Drawing.Index == _index) is { Chart: not null } p)
        {
            View.Show(p.Chart, _book.SizeOf(p));
            // What is chosen is chosen beside the sheet, where the table can be seen as well.
            Levers.Show(_book.LeversOf(p, () => _book.Shell.BackCommand.Execute(null)), ActualHeight is > 0 and < 300);
        }
    }

    public void Leave() => _book.ContentChanged -= Show;
}
