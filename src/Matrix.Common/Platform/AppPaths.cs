// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Common.Platform;

/// <summary>
/// Where the program keeps its own things: settings, recovery copies, backups and the error log, in
/// %LOCALAPPDATA%\Matrix. In test mode (<c>--data-dir</c>) everything stays in that folder, and the clipboard is left alone.
/// </summary>
public sealed class AppPaths
{
    private AppPaths(string dataDir, string documents, bool testMode)
    {
        DataDir = dataDir;
        Documents = documents;
        IsTestMode = testMode;
    }

    public string DataDir { get; }

    /// <summary>The folder offered first for new files.</summary>
    public string Documents { get; }

    public bool IsTestMode { get; }

    public string LogsDir => Path.Combine(DataDir, "logs");

    public string RecoveryDir => Path.Combine(DataDir, "recovery");

    public string BackupDir => Path.Combine(DataDir, "backups");

    public static AppPaths Default(string? dataDirOverride)
    {
        if (!string.IsNullOrEmpty(dataDirOverride))
        {
            var root = Path.GetFullPath(dataDirOverride);
            return new AppPaths(root, Path.Combine(root, "Documents"), testMode: true);
        }
        return new AppPaths(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Matrix"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), testMode: false);
    }

    /// <summary>A file name that does not exist yet in the folder: "name.xlsx", "name (2).xlsx"…</summary>
    public static string FreeName(string folder, string name, string extension)
    {
        var bad = Path.GetInvalidFileNameChars();
        var safe = string.Concat(name.Select(c => bad.Contains(c) ? '-' : c));
        var path = Path.Combine(folder, safe + extension);
        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{safe} ({i}){extension}");
        }
        return path;
    }
}
