// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PdfEzermester.Core.Settings;

public enum ThemeChoice { System, Light, Dark }

public enum TextWeight { Normal, SemiBold, Bold }

/// <summary>Size of the tool symbols on the home page and of the page pictures in the tools.</summary>
public enum IconSize { Small, Medium, Large, ExtraLarge }

/// <summary>The settings, with safe defaults.</summary>
public sealed class AppSettings
{
    public const double MinTextScale = 0.7;
    public const double MaxTextScale = 2.5;
    public const double TextScaleStep = 0.1;

    /// <summary>Text and controls zoom, 0.7–2.5 (smaller for big screens, larger for low vision).</summary>
    public double TextScale { get; set; } = 1.0;

    public TextWeight TextWeight { get; set; } = TextWeight.Normal;

    public IconSize IconSize { get; set; } = IconSize.Medium;

    public ThemeChoice Theme { get; set; } = ThemeChoice.System;

    /// <summary>"system", "hu" or "en".</summary>
    public string Language { get; set; } = "system";

    /// <summary>Ask where to save every result (otherwise: Downloads › PDF Ezermester).</summary>
    public bool AskWhereToSave { get; set; }

    /// <summary>Offer PDF Ezermester in Windows' "Open with" menu of PDF, Word, Excel, PowerPoint and picture files.</summary>
    public bool OpenWithMenu { get; set; } = true;

    public double ClampedTextScale => Math.Clamp(Math.Round(TextScale, 1), MinTextScale, MaxTextScale);
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _path;

    public SettingsStore(string dataDir)
    {
        _path = Path.Combine(dataDir, "settings.json");
        Current = Read(_path) ?? new AppSettings();
    }

    public AppSettings Current { get; private set; }

    public event EventHandler? Changed;

    public void Update(Action<AppSettings> change)
    {
        change(Current);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, Options));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The setting still applies while the app runs.
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static AppSettings? Read(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }
}
