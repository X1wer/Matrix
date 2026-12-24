// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Matrix.Common.Localization;

/// <summary>
/// The texts of the program in one language, and how that language writes numbers and dates. Every module brings its own
/// texts as embedded files named "Strings.hu.json" and "Strings.en.json" and announces them with <see cref="AddFrom"/>.
/// </summary>
public sealed partial class Texts
{
    private static readonly Texts Hu = new("hu");
    private static readonly Texts En = new("en");
    private static readonly HashSet<string> Added = [];

    private readonly Dictionary<string, string> _texts = [];

    private Texts(string language)
    {
        Language = language;
        Culture = CultureInfo.GetCultureInfo(language == "hu" ? "hu-HU" : "en-US");
    }

    public string Language { get; }

    public CultureInfo Culture { get; }

    public IReadOnlyCollection<string> Keys => _texts.Keys;

    public static void AddFrom(Assembly assembly)
    {
        lock (Added)
        {
            if (!Added.Add(assembly.FullName ?? ""))
            {
                return;
            }
            foreach (var t in new[] { Hu, En })
            {
                var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith($"Strings.{t.Language}.json", StringComparison.Ordinal))
                    ?? throw new InvalidOperationException($"no texts ({t.Language}) in {assembly.GetName().Name}");
                using var stream = assembly.GetManifestResourceStream(name)!;
                foreach (var (key, value) in JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [])
                {
                    t._texts[key] = value;
                }
            }
        }
    }

    /// <summary>"hu" or "en"; anything else means the language of Windows.</summary>
    public static Texts For(string choice) => choice switch
    {
        "hu" => Hu,
        "en" => En,
        _ => CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "hu" || CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "hu" ? Hu : En,
    };

    public string this[string key] => _texts.TryGetValue(key, out var s) ? s : key;

    public string F(string key, params object?[] args)
    {
        var s = string.Format(Culture, this[key], args);
        return Language == "hu" ? WithArticles(s) : s;
    }

    internal static string WithArticles(string text) => Article().Replace(text, m => m.Groups[1].Value + (SoundsLikeVowel(m.Groups[2].Value) ? "z" : ""));

    [GeneratedRegex("""\b([Aa])\(z\)(?=[\s„”"'(]*([\w]+))""")]
    private static partial Regex Article();

    /// <summary>
    /// The Hungarian article depends on what is said after it: "a tábla", "az alma", "az 5" (öt), "a 10" (tíz), "az 1200" (ezer).
    /// The texts say "a(z)" where the next word is known only when the program runs.
    /// </summary>
    private static bool SoundsLikeVowel(string word)
    {
        var c = char.ToLowerInvariant(word[0]);
        if (!char.IsAsciiDigit(c))
        {
            return "aáeéiíoóöőuúüű".Contains(c);
        }
        var digits = word.TakeWhile(char.IsAsciiDigit).Count();
        return c == '5' || c == '1' && digits % 3 == 1;
    }
}
