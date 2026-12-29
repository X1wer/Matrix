// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Matrix.Sheets.UI.Grid;

/// <summary>
/// The bar between two parts of a window. It is as thick as a button, so that it can be taken hold of without aiming; and what one needs who has got here by accident stands on it: a button that
/// makes the window whole again, and two that move the bar.
/// </summary>
internal sealed class CutBar : Border
{
    private readonly SheetGrid _grid;
    private readonly bool _rows;
    private readonly TextBlock _words = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 8, 0), FontSize = 16 };
    private readonly TextBlock _whole = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0), FontSize = 16, FontWeight = FontWeights.SemiBold };
    private readonly List<Button> _buttons = [];

    /// <param name="grid">The sheet it lies on.</param>
    /// <param name="rows">It lies between rows, not between columns.</param>
    public CutBar(SheetGrid grid, bool rows)
    {
        (_grid, _rows) = (grid, rows);
        SetResourceReference(BackgroundProperty, "MxWindowBrush");
        SetResourceReference(BorderBrushProperty, "MxAccentBrush");
        BorderThickness = rows ? new Thickness(0, 2, 0, 2) : new Thickness(2, 0, 2, 0);
        Cursor = rows ? Cursors.SizeNS : Cursors.SizeWE;
        var all = new DockPanel { LastChildFill = true };
        var dock = rows ? Dock.Right : Dock.Top;
        _words.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        _words.SetBinding(TextBlock.TextProperty, Ui.Text("Cut_Bar"));
        _whole.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        _whole.SetBinding(TextBlock.TextProperty, Ui.Text("Cut_None"));
        var close = Make("Cut_NoneHint", 0xE711, () => grid.ViewModel.CutWindowCommand.Execute(rows && grid.IsCut(false) ? "cols" : !rows && grid.IsCut(true) ? "rows" : "none"), rows ? _whole : null);
        if (rows)
        {
            close.SetResourceReference(Control.BorderBrushProperty, "MxBorderBrush");
        }
        DockPanel.SetDock(close, dock);
        all.Children.Add(close);
        foreach (var (key, sign, by) in rows ? new[] { ("Cut_Down", 0xE74B, 3), ("Cut_Up", 0xE74A, -3) } : [("Cut_Left", 0xE72B, -1), ("Cut_Right", 0xE72A, 1)])
        {
            var b = Make(key, sign, () => grid.ViewModel.MoveCut(rows, by), null);
            DockPanel.SetDock(b, dock);
            all.Children.Add(b);
        }
        all.Children.Add(rows ? _words : Grip());
        Child = all;
        ToolTip = Ui.Hint(rows ? "Cut_DragRows" : "Cut_DragCols", null);
        Walk = new KeyWalk(this, () => grid.Focus());
        SizeChanged += (_, _) => Fit();
    }

    /// <summary>For going about on the bar with the keys.</summary>
    public KeyWalk Walk { get; }

    public IReadOnlyList<Button> Buttons => _buttons;

    private Button Make(string key, int sign, Action act, TextBlock? words)
    {
        var icon = Ui.Glyph(sign);
        icon.Size = 16;
        var inside = new StackPanel { Orientation = Orientation.Horizontal };
        inside.Children.Add(icon);
        if (words is not null)
        {
            inside.Children.Add(words);
        }
        var b = new Button { Content = inside, MinHeight = 0, MinWidth = 34, Padding = new Thickness(7, 0, 7, 0), Margin = new Thickness(1), Cursor = Cursors.Hand, ToolTip = Ui.Hint(key, null) };
        b.SetResourceReference(StyleProperty, "Tool");
        b.SetBinding(AutomationProperties.NameProperty, Ui.Text(key));
        b.Click += (_, e) =>
        {
            // It may be pressed several times: the keyboard stays on it, unless the bar goes away with it.
            act();
            e.Handled = IsVisible && _grid.IsCut(_rows);
            if (!e.Handled)
            {
                Walk.End();
                _grid.Focus();
            }
        };
        _buttons.Add(b);
        return b;
    }

    /// <summary>A few lines that say: here it can be taken hold of.</summary>
    private static UniformGrid Grip()
    {
        var grip = new UniformGrid { Columns = 3, Width = 16, Height = 34, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 0, 0) };
        for (var i = 0; i < 3; i++)
        {
            var line = new Border { Width = 2, Margin = new Thickness(1, 0, 1, 0) };
            line.SetResourceReference(BackgroundProperty, "MxBorderBrush");
            grip.Children.Add(line);
        }
        return grip;
    }

    /// <summary>In a narrow window the buttons stay, and the words go.</summary>
    internal void Fit()
    {
        if (_rows)
        {
            // Where the other bar crosses this one, its words would be cut in two.
            _whole.Visibility = ActualWidth < 230 ? Visibility.Collapsed : Visibility.Visible;
            _words.Visibility = ActualWidth < 420 || _grid.IsCut(false) ? Visibility.Hidden : Visibility.Visible;
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        // Nothing below the bar is meant.
        e.Handled = true;
        if (_grid.ViewModel.Shell.IsBusy || !_grid.ViewModel.FinishTyping())
        {
            return;
        }
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            // Something was asked about what had been typed, and the button was let go meanwhile.
            return;
        }
        _grid.Focus();
        _grid.BeginCutDrag(_rows, Along(e));
        CaptureMouse();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        e.Handled = true;
    }

    private double Along(MouseEventArgs e) => _rows ? e.GetPosition(_grid).Y : e.GetPosition(_grid).X;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsMouseCaptured)
        {
            _grid.DragCut(Along(e));
        }
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        e.Handled = true;
        if (IsMouseCaptured)
        {
            _grid.EndCutDrag(true);
            ReleaseMouseCapture();
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _grid.EndCutDrag(false);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        e.Handled = true;
    }
}
