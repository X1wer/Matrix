// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Matrix.Common.Settings;

/// <summary>Neon: black with glowing cyan lines, after the user's wish for a hint of Tron.</summary>
public enum ThemeChoice { System, Light, Dark, Neon }

public enum TextWeight { Normal, SemiBold, Bold }

public enum IconSize { Small, Medium, Large, ExtraLarge }

/// <summary>The settings all modules share, with safe defaults.</summary>
public sealed class AppSettings
{
    public const double MinTextScale = 0.7;
    public const double MaxTextScale = 2.5;
    public const int MaxRecentFiles = 12;

    /// <summary>Zoom of texts and buttons, 0.7–2.5.</summary>
    public double TextScale { get; set; } = 1.0;

    public TextWeight TextWeight { get; set; } = TextWeight.Normal;

    public IconSize IconSize { get; set; } = IconSize.Medium;

    public ThemeChoice Theme { get; set; } = ThemeChoice.System;

    /// <summary>"system", "hu" or "en".</summary>
    public string Language { get; set; } = "system";

    /// <summary>Seconds between recovery copies of unsaved work.</summary>
    public int RecoverySeconds { get; set; } = 30;

    /// <summary>Keep a copy of a file as it was before the program first writes over it.</summary>
    public bool KeepOriginals { get; set; } = true;

    public List<string> RecentFiles { get; set; } = [];

    /// <summary>Settings of the modules, each under its own name.</summary>
    public Dictionary<string, JsonNode?> Modules { get; set; } = [];

    [JsonIgnore]
    public double ClampedTextScale => double.IsFinite(TextScale) ? Math.Clamp(Math.Round(TextScale, 1), MinTextScale, MaxTextScale) : 1;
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
        Current.RecentFiles ??= [];
        Current.Modules ??= [];
        Current.Language ??= "system";
    }

    public AppSettings Current { get; }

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
            // The setting still applies while the program runs.
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public T Module<T>(string name) where T : new()
    {
        try
        {
            return Current.Modules.TryGetValue(name, out var node) && node is not null ? node.Deserialize<T>(Options) ?? new T() : new T();
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            return new T();
        }
    }

    public void UpdateModule<T>(string name, T value) => Update(s => s.Modules[name] = JsonSerializer.SerializeToNode(value, Options));

    public void AddRecent(string path) => Update(s =>
    {
        s.RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        s.RecentFiles.Insert(0, path);
        if (s.RecentFiles.Count > AppSettings.MaxRecentFiles)
        {
            s.RecentFiles.RemoveRange(AppSettings.MaxRecentFiles, s.RecentFiles.Count - AppSettings.MaxRecentFiles);
        }
    });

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
