// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Matrix.App;

/// <summary>
/// The window test opens window after window, which nobody who is working on the computer can put up with. So it only runs on
/// a desktop of its own that is not on the screen, unless it is asked for in so many words with <c>MATRIX_SHOW=1</c>.
/// </summary>
internal static class TestDesktop
{
    /// <summary>What the program ends with when it was started where its windows would be seen.</summary>
    public const int Refused = 3;

    /// <summary>The name every desktop on the screen of somebody signed in has.</summary>
    private const string OnTheScreen = "Default";

    public static bool IsAllowed => Environment.GetEnvironmentVariable("MATRIX_SHOW") == "1"
        || (NameOfThis() is { Length: > 0 } name && !name.Equals(OnTheScreen, StringComparison.OrdinalIgnoreCase));

    /// <summary>To be asked before any window is there. Says why it does not go on, also where the results of the test are looked for.</summary>
    public static void Refuse(string[] args)
    {
        var said = "FAIL  the window test was not run: its windows would open on the screen (desktop: " + (NameOfThis() ?? "not known")
            + "). Start it with local-tools/hidden_run.py, or with MATRIX_SHOW=1 when somebody wants to watch.";
        Console.Error.WriteLine(said);
        if (Array.IndexOf(args, "--data-dir") is >= 0 and var i && i + 1 < args.Length)
        {
            try
            {
                var folder = Directory.CreateDirectory(Path.Combine(args[i + 1], "ui-test")).FullName;
                File.WriteAllText(Path.Combine(folder, "report.txt"), said + Environment.NewLine);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Console.Error.WriteLine(e.Message);
            }
        }
    }

    /// <summary>The desktop the windows of this thread open on; null when Windows does not tell.</summary>
    public static string? NameOfThis()
    {
        const int name = 2;
        var text = new StringBuilder(256);
        return GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), name, text, text.Capacity * sizeof(char), out _) ? text.ToString() : null;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern nint GetThreadDesktop(uint thread);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetUserObjectInformationW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetUserObjectInformation(nint what, int which, StringBuilder text, int bytes, out int needed);
}
