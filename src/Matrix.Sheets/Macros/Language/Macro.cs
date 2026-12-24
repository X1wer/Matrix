// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Macros;

/// <summary>
/// A macro as it was written. What it says is understood by <see cref="MacroProgram"/> and done by <see cref="MacroRunner"/>;
/// it may be wrong or half finished and is kept all the same.
/// </summary>
/// <param name="Id">Buttons name it by this.</param>
/// <param name="Name">What the user calls it.</param>
/// <param name="Language">"hu" or "en": how its formulas are written. The words of the language are understood in both.</param>
/// <param name="Text">The lines.</param>
public sealed record Macro(string Id, string Name, string Language, string Text)
{
    /// <summary>A few thousand lines; more can only be meant badly.</summary>
    public const int MaxText = 200_000;

    /// <summary>Known by this once the user has agreed to it: any change of what it does gives another one. The name does not matter.</summary>
    public string Digest => Recording.DigestOf("macro:" + Language + "\n" + Text);

    /// <summary>Text from anywhere as the editor writes it: line ends of one kind, and no character that cannot be seen or kept in a file.</summary>
    public static string Clean(string text)
    {
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        char[]? changed = null;
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
            }
            else if (IsBad(text[i]))
            {
                changed ??= text.ToCharArray();
                changed[i] = ' ';
            }
        }
        return changed is null ? text : new string(changed);
    }

    // Marks that turn the direction of writing, or that are not seen at all, would show another text than the one that is run.
    private static bool IsBad(char c) => c is < ' ' and not ('\n' or '\t') || char.IsSurrogate(c)
        || c is (>= (char)0x7F and <= (char)0x9F) or (>= (char)0x200B and <= (char)0x200F) or (>= (char)0x2028 and <= (char)0x202E) or (>= (char)0x2060 and <= (char)0x206F) or (char)0xFEFF or >= (char)0xFFFE;

    /// <summary>Whether what a file holds can be one at all.</summary>
    public static bool IsSound(string language, string text) => language is "hu" or "en" && text.Length <= MaxText && Clean(text) == text;
}

/// <summary>Something wrong in a macro, or a reason why it was stopped.</summary>
/// <param name="Line">From 0.</param>
/// <param name="Start">Where in the line.</param>
/// <param name="Length">How many characters; 0 for one place.</param>
/// <param name="Key">The name of the message in the texts of the program.</param>
/// <param name="Args">What goes into it.</param>
public sealed record MacroProblem(int Line, int Start, int Length, string Key, params object[] Args);

/// <summary>The macro could not go on; everything it had done has been taken back.</summary>
public sealed class MacroStoppedException(MacroProblem problem, Exception? cause = null) : Exception(problem.Key, cause)
{
    public MacroProblem Problem { get; } = problem;
}
