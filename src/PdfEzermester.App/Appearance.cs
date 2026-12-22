// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;
using PdfEzermester.Core.Settings;

namespace PdfEzermester.App;

/// <summary>
/// Applies the visual settings: text size (the whole content is zoomed, so buttons grow with their text), text
/// thickness, symbol size, and light or dark colours. The colours follow the Android app (dark teal title bar, warm
/// white background, white cards with strong borders) and are chosen for strong contrast.
/// </summary>
public static class Appearance
{
    private static readonly Dictionary<string, (Color Light, Color Dark)> Palette = new()
    {
        ["PeWindowBrush"] = (Color.FromRgb(0xF3, 0xF0, 0xEA), Color.FromRgb(0x1C, 0x1C, 0x1E)),
        ["PeHeaderBrush"] = (Color.FromRgb(0x0B, 0x4F, 0x6C), Color.FromRgb(0x0E, 0x34, 0x47)),
        ["PeOnHeaderBrush"] = (Colors.White, Color.FromRgb(0xF5, 0xF5, 0xF7)),
        ["PeCardBrush"] = (Colors.White, Color.FromRgb(0x2B, 0x2B, 0x2E)),
        ["PeBorderBrush"] = (Color.FromRgb(0x5E, 0x66, 0x6B), Color.FromRgb(0x8A, 0x8A, 0x90)),
        ["PeSoftBorderBrush"] = (Color.FromRgb(0xC9, 0xC4, 0xBA), Color.FromRgb(0x4A, 0x4A, 0x50)),
        ["PeTextBrush"] = (Color.FromRgb(0x11, 0x11, 0x14), Color.FromRgb(0xF5, 0xF5, 0xF7)),
        ["PeSubtleTextBrush"] = (Color.FromRgb(0x3C, 0x44, 0x4A), Color.FromRgb(0xC6, 0xCA, 0xD0)),
        ["PeAccentBrush"] = (Color.FromRgb(0x0B, 0x4F, 0x6C), Color.FromRgb(0x5B, 0xB8, 0xDC)),
        ["PeAccentHoverBrush"] = (Color.FromRgb(0x08, 0x3B, 0x52), Color.FromRgb(0x7A, 0xC8, 0xE6)),
        ["PeOnAccentBrush"] = (Colors.White, Color.FromRgb(0x08, 0x14, 0x1A)),
        ["PeSelectedBrush"] = (Color.FromRgb(0xD5, 0xE8, 0xF1), Color.FromRgb(0x1D, 0x46, 0x5A)),
        ["PeSelectionBrush"] = (Color.FromRgb(0xE0, 0x7A, 0x00), Color.FromRgb(0xFF, 0xA9, 0x3A)),
        ["PeCriticalBrush"] = (Color.FromRgb(0xB0, 0x1C, 0x1C), Color.FromRgb(0xFF, 0x8A, 0x80)),
        ["PeCriticalBackBrush"] = (Color.FromRgb(0xFD, 0xE7, 0xE7), Color.FromRgb(0x44, 0x1E, 0x1E)),
        ["PeCautionBackBrush"] = (Color.FromRgb(0xFF, 0xF4, 0xD6), Color.FromRgb(0x42, 0x36, 0x16)),
        ["PeDisabledBrush"] = (Color.FromRgb(0xB8, 0xBE, 0xC8), Color.FromRgb(0x55, 0x55, 0x5B)),
        ["PeOverlayBrush"] = (Color.FromArgb(0x99, 0, 0, 0), Color.FromArgb(0xB3, 0, 0, 0)),
        ["PePageAreaBrush"] = (Color.FromRgb(0x6B, 0x6B, 0x6B), Color.FromRgb(0x3A, 0x3A, 0x3C)),
        // The format labels keep their colours in both themes (white letters on them).
        ["PeBadgePdfBrush"] = (Color.FromRgb(0xC6, 0x28, 0x28), Color.FromRgb(0xC6, 0x28, 0x28)),
        ["PeBadgeWordBrush"] = (Color.FromRgb(0x1E, 0x5A, 0xA8), Color.FromRgb(0x1E, 0x5A, 0xA8)),
        ["PeBadgeExcelBrush"] = (Color.FromRgb(0x1D, 0x6F, 0x42), Color.FromRgb(0x1D, 0x6F, 0x42)),
        ["PeBadgePptBrush"] = (Color.FromRgb(0xB7, 0x47, 0x2A), Color.FromRgb(0xB7, 0x47, 0x2A)),
        ["PeBadgeImageBrush"] = (Color.FromRgb(0x6A, 0x3D, 0x9A), Color.FromRgb(0x6A, 0x3D, 0x9A)),
        ["PeBadgeToolBrush"] = (Color.FromRgb(0x0B, 0x4F, 0x6C), Color.FromRgb(0x1F, 0x6E, 0x90)),
    };

    public static bool IsDark { get; private set; }

    public static void ApplyTheme(ThemeChoice choice)
    {
        IsDark = choice switch
        {
            ThemeChoice.Dark => true,
            ThemeChoice.Light => false,
            _ => SystemUsesDarkTheme(),
        };
        var app = Application.Current;
        app.ThemeMode = IsDark ? ThemeMode.Dark : ThemeMode.Light;
        foreach (var (key, (light, dark)) in Palette)
        {
            var brush = new SolidColorBrush(IsDark ? dark : light);
            brush.Freeze();
            app.Resources[key] = brush;
        }
    }

    public static void ApplyText(FrameworkElement root, Window window, AppSettings settings)
    {
        var scale = settings.ClampedTextScale;
        root.LayoutTransform = new ScaleTransform(scale, scale);
        var weight = settings.TextWeight switch
        {
            TextWeight.Bold => FontWeights.Bold,
            TextWeight.SemiBold => FontWeights.SemiBold,
            _ => FontWeights.Normal,
        };
        TextElement.SetFontWeight(window, weight);
        var resources = Application.Current.Resources;
        resources["PeHeadingWeight"] = settings.TextWeight == TextWeight.Normal ? FontWeights.SemiBold : FontWeights.Bold;
        resources["PeBodyWeight"] = weight;
        ApplyIconSize(settings.IconSize);
    }

    /// <summary>The format labels and symbols of the tools, and the page pictures.</summary>
    public static void ApplyIconSize(IconSize size)
    {
        var k = size switch
        {
            IconSize.Small => 0.8,
            IconSize.Large => 1.3,
            IconSize.ExtraLarge => 1.65,
            _ => 1.0,
        };
        var resources = Application.Current.Resources;
        resources["PeBadgeFontSize"] = Math.Round(17 * k);
        resources["PeBadgeWidth"] = Math.Round(62 * k);
        resources["PeBadgeHeight"] = Math.Round(42 * k);
        resources["PeToolGlyphSize"] = Math.Round(40 * k);
        resources["PeTileWidth"] = Math.Round(440 + 120 * (k - 1));
        resources["PeThumbWidth"] = ThumbWidth(size);
        resources["PeThumbCellWidth"] = ThumbWidth(size) + 24;
    }

    /// <summary>Width of the page pictures in the tools, in pixels before text zoom.</summary>
    public static double ThumbWidth(IconSize size) => size switch
    {
        IconSize.Small => 110,
        IconSize.Large => 200,
        IconSize.ExtraLarge => 260,
        _ => 150,
    };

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
