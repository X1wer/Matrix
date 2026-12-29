// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;

namespace Matrix.Common.Files;

/// <summary>Unsaved work found after a crash or power cut, and the process it was left by.</summary>
public sealed record RecoveredWork(string Id, string File, string? OriginalPath, string Title, DateTime SavedAt, int Process = 0);

/// <summary>
/// Copies of unsaved work. Each open document has one copy, renewed while it has unsaved changes and removed when it is
/// saved or closed. A copy that is left over and whose program is no longer running is work to offer back to the user.
/// </summary>
public sealed class RecoveryStore(string folder)
{
    private sealed record Info(string Extension, string? OriginalPath, string Title, DateTime SavedAt, int Process, long ProcessStart);

    private static readonly long MyStart = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks;

    public static string NewId() => Guid.NewGuid().ToString("N");

    public void Save(string id, string extension, byte[] content, string? originalPath, string title)
    {
        Directory.CreateDirectory(folder);
        SafeFile.Write(Path.Combine(folder, id + extension), content);
        var info = new Info(extension, originalPath, title, DateTime.Now, Environment.ProcessId, MyStart);
        SafeFile.Write(Path.Combine(folder, id + ".json"), JsonSerializer.SerializeToUtf8Bytes(info));
    }

    public void Remove(string id)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }
        foreach (var f in Directory.GetFiles(folder, id + ".*"))
        {
            try
            {
                File.Delete(f);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    public IReadOnlyList<RecoveredWork> Find()
    {
        var found = new List<RecoveredWork>();
        if (!Directory.Exists(folder))
        {
            return found;
        }
        foreach (var f in Directory.GetFiles(folder, "*.json"))
        {
            try
            {
                var info = JsonSerializer.Deserialize<Info>(File.ReadAllBytes(f));
                var id = Path.GetFileNameWithoutExtension(f);
                if (info is null || IsRunning(info))
                {
                    continue;
                }
                var file = Path.Combine(folder, id + info.Extension);
                if (File.Exists(file))
                {
                    found.Add(new RecoveredWork(id, file, info.OriginalPath, info.Title, info.SavedAt, info.Process));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
            }
        }
        return [.. found.OrderByDescending(w => w.SavedAt)];
    }

    private static bool IsRunning(Info info)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(info.Process);
            return Math.Abs(p.StartTime.ToUniversalTime().Ticks - info.ProcessStart) < TimeSpan.TicksPerSecond;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
