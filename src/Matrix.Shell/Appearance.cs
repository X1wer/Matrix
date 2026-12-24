// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Matrix.Common.Settings;
using Microsoft.Win32;

namespace Matrix.Shell;

/// <summary>
/// Applies the visual settings: text size (the whole content is zoomed, so buttons grow with their text), text
/// thickness, symbol size, and the colours: light, dark, or "neon", black with glowing cyan lines.
/// </summary>
public static class Appearance
{
    private static Color C(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static Color C(byte alpha, int rgb) => Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static readonly Dictionary<string, (Color Light, Color Dark, Color Neon)> Palette = new()
    {
        ["MxWindowBrush"] = (C(0xEFF3F4), C(0x1B1D20), C(0x04070A)),
        ["MxHeaderBrush"] = (C(0x0B4F5C), C(0x0F343C), C(0x02090C)),
        ["MxOnHeaderBrush"] = (Colors.White, C(0xF5F5F7), C(0x7DF9FF)),
        ["MxCardBrush"] = (Colors.White, C(0x2A2C30), C(0x0A1217)),
        ["MxBorderBrush"] = (C(0x5C686D), C(0x8A8F96), C(0x00A9C2)),
        ["MxSoftBorderBrush"] = (C(0xBFC9CD), C(0x4A4E55), C(0x0F4753)),
        ["MxTextBrush"] = (C(0x101416), C(0xF5F5F7), C(0xE6FDFF)),
        ["MxSubtleTextBrush"] = (C(0x3B464B), C(0xC6CAD0), C(0x9FDDE6)),
        ["MxAccentBrush"] = (C(0x0B6373), C(0x6FD3E3), C(0x00E5FF)),
        ["MxAccentHoverBrush"] = (C(0x084B57), C(0x97E2EE), C(0x7DF9FF)),
        ["MxOnAccentBrush"] = (Colors.White, C(0x06191D), C(0x001014)),
        ["MxSelectedBrush"] = (C(0xD5ECF1), C(0x17414A), C(0x06303A)),
        ["MxGoodBrush"] = (C(0x17623A), C(0x7BD3A2), C(0x5CFFB0)),
        ["MxCautionBrush"] = (C(0x7A4B00), C(0xFFC857), C(0xFFC857)),
        ["MxCriticalBrush"] = (C(0xB01C1C), C(0xFF8A80), C(0xFF7A7A)),
        ["MxCautionBackBrush"] = (C(0xFFF4D6), C(0x423616), C(0x2E2408)),
        ["MxCriticalBackBrush"] = (C(0xFDE6E4), C(0x4A1D1D), C(0x2E0C10)),
        ["MxDisabledBrush"] = (C(0xB8BEC8), C(0x55555B), C(0x24424A)),
        ["MxOverlayBrush"] = (C(0x99, 0), C(0xB3, 0), C(0xC4, 0)),
        // The sheet itself.
        ["MxSheetBrush"] = (Colors.White, C(0x1E2023), C(0x000000)),
        ["MxSheetTextBrush"] = (Colors.Black, C(0xF1F2F4), C(0xE0FCFF)),
        ["MxGridLineBrush"] = (C(0xCBD4D8), C(0x3D4248), C(0x0B4C59)),
        ["MxHeadBrush"] = (C(0xE4EBEE), C(0x2A2D31), C(0x03141A)),
        ["MxHeadTextBrush"] = (C(0x28343A), C(0xD5DADF), C(0x4FE3F5)),
        ["MxHeadSelectedBrush"] = (C(0xA9D6DF), C(0x24606D), C(0x0A5566)),
        ["MxSelectionBrush"] = (C(0x2E, 0x0B6373), C(0x3A, 0x6FD3E3), C(0x3A, 0x00E5FF)),
        ["MxOutsideBrush"] = (C(0xDDE4E7), C(0x151719), C(0x020405)),
    };

    public static ThemeChoice Current { get; private set; }

    /// <summary>The sheet is dark: colours of a file, chosen for white paper, may have to be made readable.</summary>
    public static bool IsDark => Current != ThemeChoice.Light;

    /// <summary>The colours or the text size are different now.</summary>
    public static event Action? Changed;

    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    public static Color ColorOf(string key) => ((SolidColorBrush)Application.Current.Resources[key]).Color;

    /// <summary>How much texts and buttons are enlarged.</summary>
    public static double Scale { get; private set; } = 1;

    /// <summary>
    /// The sizes and weights the settings change. They are in the program's own resources only: a view that uses
    /// Styles.xaml has a copy of all that is in there, and a copy would hide what the user has set.
    /// </summary>
    public static void Prepare()
    {
        var resources = Application.Current.Resources;
        resources["MxHeadingWeight"] = FontWeights.SemiBold;
        resources["MxBodyWeight"] = FontWeights.Normal;
        resources["MxPopupScale"] = Transform.Identity;
        ApplyIconSize(IconSize.Medium);
    }

    public static void ApplyTheme(ThemeChoice choice)
    {
        Current = choice == ThemeChoice.System ? SystemUsesDarkTheme() ? ThemeChoice.Dark : ThemeChoice.Light : choice;
        var app = Application.Current;
        app.ThemeMode = IsDark ? ThemeMode.Dark : ThemeMode.Light;
        foreach (var (key, (light, dark, neon)) in Palette)
        {
            var brush = new SolidColorBrush(Current switch { ThemeChoice.Neon => neon, ThemeChoice.Dark => dark, _ => light });
            brush.Freeze();
            app.Resources[key] = brush;
        }
        Changed?.Invoke();
    }

    public static void ApplyText(FrameworkElement root, Window window, AppSettings settings)
    {
        var scale = settings.ClampedTextScale;
        Scale = scale;
        root.LayoutTransform = new ScaleTransform(scale, scale);
        var weight = settings.TextWeight switch
        {
            TextWeight.Bold => FontWeights.Bold,
            TextWeight.SemiBold => FontWeights.SemiBold,
            _ => FontWeights.Normal,
        };
        TextElement.SetFontWeight(window, weight);
        var resources = Application.Current.Resources;
        resources["MxHeadingWeight"] = settings.TextWeight == TextWeight.Normal ? FontWeights.SemiBold : FontWeights.Bold;
        resources["MxBodyWeight"] = weight;
        // Menus, lists that open and hints are windows of their own: they are not inside the zoomed content.
        var popup = new ScaleTransform(scale, scale);
        popup.Freeze();
        resources["MxPopupScale"] = popup;
        ApplyIconSize(settings.IconSize);
        Changed?.Invoke();
    }

    /// <summary>The symbols on the buttons.</summary>
    private static void ApplyIconSize(IconSize size)
    {
        var (small, big) = size switch
        {
            IconSize.Small => (18.0, 26.0),
            IconSize.Large => (28.0, 40.0),
            IconSize.ExtraLarge => (36.0, 52.0),
            _ => (22.0, 32.0),
        };
        Application.Current.Resources["MxIconSize"] = small;
        Application.Current.Resources["MxBigIconSize"] = big;
    }

    private static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
    }
}
