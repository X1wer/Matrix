// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Matrix.Shell;

/// <summary>Knows which words are written wrongly. Nothing leaves the computer, and nothing is ever added to the dictionary of Windows.</summary>
public interface ISpelling
{
    /// <summary>There is a dictionary for this language ("hu-HU").</summary>
    bool Knows(string language);

    /// <summary>The places in a text that are wrong, in their order.</summary>
    IReadOnlyList<(int Start, int Length)> Check(string language, string text);

    /// <summary>What a word may have been meant to be, the likeliest first.</summary>
    IReadOnlyList<string> Suggest(string language, string word);
}

/// <summary>
/// The spelling of Windows itself. Which languages it has depends on the language features the user has installed; this program installs none. It only asks:
/// neither the user's own words of Windows nor anything else is changed. It can be asked from any thread, each of which gets a checker of its own.
/// </summary>
public sealed class WindowsSpelling : ISpelling
{
    private const int Most = 8;

    private readonly ThreadLocal<Dictionary<string, ISpellChecker?>> _ofThread = new(() => new Dictionary<string, ISpellChecker?>(StringComparer.OrdinalIgnoreCase));

    private Dictionary<string, ISpellChecker?> Checkers => _ofThread.Value!;

    private ISpellChecker? Of(string language)
    {
        if (Checkers.TryGetValue(language, out var known))
        {
            return known;
        }
        ISpellChecker? checker = null;
        try
        {
            if (Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")) is { } type && Activator.CreateInstance(type) is ISpellCheckerFactory factory && factory.IsSupported(language) != 0)
            {
                checker = factory.CreateSpellChecker(language);
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or FileNotFoundException or UnauthorizedAccessException or ArgumentException)
        {
            // A Windows without this part has no dictionaries.
        }
        return Checkers[language] = checker;
    }

    public bool Knows(string language)
    {
        if (Of(language) is not null)
        {
            return true;
        }
        // The user may have installed it a moment ago.
        Checkers.Remove(language);
        return false;
    }

    public IReadOnlyList<(int Start, int Length)> Check(string language, string text)
    {
        for (var tries = 0; ; tries++)
        {
            var all = new List<(int, int)>();
            try
            {
                if (Of(language)?.Check(text) is { } errors)
                {
                    while (errors.Next(out var error) == 0 && error is not null)
                    {
                        // A word said twice is no wrong word.
                        if (error.CorrectiveAction is 1 or 2 && error.StartIndex + error.Length <= text.Length)
                        {
                            all.Add(((int)error.StartIndex, (int)error.Length));
                        }
                    }
                }
                return all;
            }
            catch (COMException)
            {
                // The service of Windows may have been started anew: it is asked once more.
                Checkers.Remove(language);
                if (tries > 0)
                {
                    return all;
                }
            }
        }
    }

    public IReadOnlyList<string> Suggest(string language, string word)
    {
        var all = new List<string>();
        try
        {
            if (Of(language)?.Suggest(word) is { } words)
            {
                while (all.Count < Most && words.Next(1, out var s, IntPtr.Zero) == 0)
                {
                    all.Add(s);
                }
            }
        }
        catch (COMException)
        {
            Checkers.Remove(language);
        }
        return all;
    }

    // The parts of spellcheck.h that are asked; the order of the members is that of Windows. What would write is there because of the order only.

    [ComImport]
    [Guid("8E018A9D-2415-4677-BF08-794EA61F94BB")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellCheckerFactory
    {
        IEnumString SupportedLanguages { get; }

        int IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag);

        ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
    }

    [ComImport]
    [Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellChecker
    {
        string LanguageTag { [return: MarshalAs(UnmanagedType.LPWStr)] get; }

        IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);

        IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
    }

    [ComImport]
    [Guid("803E3BD4-2828-4410-8290-418D1D73C762")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumSpellingError
    {
        [PreserveSig]
        int Next([MarshalAs(UnmanagedType.Interface)] out ISpellingError? value);
    }

    [ComImport]
    [Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellingError
    {
        uint StartIndex { get; }

        uint Length { get; }

        /// <summary>0 nothing, 1 ask for suggestions, 2 replace, 3 take out.</summary>
        int CorrectiveAction { get; }
    }

    [ComImport]
    [Guid("00000101-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumString
    {
        [PreserveSig]
        int Next(uint count, [MarshalAs(UnmanagedType.LPWStr)] out string value, IntPtr fetched);
    }
}

/// <summary>For tests: a small dictionary of its own.</summary>
public sealed class TestSpelling : ISpelling
{
    /// <summary>By language, the words that are right.</summary>
    public ConcurrentDictionary<string, HashSet<string>> Words { get; } = [];

    public bool Knows(string language) => Words.ContainsKey(language);

    public IReadOnlyList<(int Start, int Length)> Check(string language, string text)
    {
        var all = new List<(int, int)>();
        for (var i = 0; i < text.Length;)
        {
            var end = i;
            while (end < text.Length && char.IsLetter(text[end]))
            {
                end++;
            }
            if (end > i && Words.TryGetValue(language, out var words) && !words.Contains(text[i..end]) && !(IsOrdinary(text[i..end]) && words.Contains(text[i..end].ToLowerInvariant())))
            {
                all.Add((i, end - i));
            }
            i = Math.Max(end, i + 1);
        }
        return all;
    }

    /// <summary>Alma and ALMA are right where alma is, ALma is not.</summary>
    private static bool IsOrdinary(string word) => word.Skip(1).All(char.IsLower) || word.All(char.IsUpper);

    public IReadOnlyList<string> Suggest(string language, string word) => Words.TryGetValue(language, out var words) ? [.. words.Where(w => w.Length > 1 && w[0] == char.ToLowerInvariant(word[0]) && Math.Abs(w.Length - word.Length) < 2).OrderByDescending(w => w.Zip(word.ToLowerInvariant()).TakeWhile(p => p.First == p.Second).Count()).ThenBy(w => w, StringComparer.Ordinal).Take(5)] : [];
}
