// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Editing;

/// <summary>
/// An address the program is willing to open: a web page or an e-mail address, and nothing else. Links to files, network
/// places, scripts and programs never become one of these, whatever they are written like.
/// </summary>
public sealed record LinkTarget
{
    public const int MaxLength = 2000;

    private LinkTarget(string address, string host, bool isMail) => (Address, Host, IsMail) = (address, host, isMail);

    /// <summary>In its full, escaped form: this is shown to the user, and exactly this is opened.</summary>
    public string Address { get; }

    /// <summary>Who is at the other end: the name of the computer (foreign letters in their coded form, so nothing can look like something else), or the e-mail address.</summary>
    public string Host { get; }

    public bool IsMail { get; }

    /// <summary>The address if it may be opened; null for everything else.</summary>
    public static LinkTarget? From(string? text)
    {
        text = text?.Trim() ?? "";
        // Characters that are invisible or that make programs read an address differently.
        if (text.Length is 0 or > MaxLength || text.Any(c => c is '\\' or '"' or '<' or '>' || char.IsControl(c) || char.IsWhiteSpace(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)
            || !Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            return null;
        }
        bool Starts(string scheme) => uri.Scheme == scheme && text.StartsWith(scheme + ":", StringComparison.OrdinalIgnoreCase);
        if (Starts("http") || Starts("https"))
        {
            // "https://bank.example@other.example" goes to the other one: only a trick would be written like that.
            return text.AsSpan(uri.Scheme.Length + 1).StartsWith("//") && uri.IdnHost.Length > 0 && uri.UserInfo.Length == 0 ? new LinkTarget(uri.AbsoluteUri, uri.IdnHost, false) : null;
        }
        if (!Starts("mailto"))
        {
            return null;
        }
        var rest = uri.AbsoluteUri["mailto:".Length..];
        var question = rest.IndexOf('?');
        var to = question >= 0 ? rest[..question] : rest;
        var fields = question >= 0 ? rest[(question + 1)..].Split('&') : [];
        // A letter may be begun with a subject or a text, but nothing may be attached to it.
        return IsMailAddress(to) && fields.All(f => f.Split('=')[0].ToLowerInvariant() is "subject" or "body" or "cc" or "bcc") ? new LinkTarget(uri.AbsoluteUri, to, true) : null;
    }

    /// <summary>An address of any kind so that it can be read: nothing invisible in it, and not without end.</summary>
    public static string Readable(string text, int most)
    {
        var plain = string.Concat(text.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator ? ' ' : c)).Trim();
        return plain.Length > most ? plain[..most] + "…" : plain;
    }

    /// <summary>What a user types: the beginning may be missing. Null when it is no address of the allowed kinds.</summary>
    public static LinkTarget? FromTyped(string text)
    {
        text = text.Trim();
        if (From(text) is { } whole)
        {
            return whole;
        }
        if (text.Contains(':') && !System.Text.RegularExpressions.Regex.IsMatch(text, @"^[^/:?#]+\.[^/:?#]+:\d{1,5}(/|$)"))
        {
            return null;
        }
        if (IsMailAddress(text))
        {
            return From("mailto:" + text);
        }
        var host = text.Split('/', '?', '#', ':')[0];
        return host.Contains('.') && !host.StartsWith('.') && !host.EndsWith('.') && !host.Contains('@') ? From("https://" + text) : null;
    }

    private static bool IsMailAddress(string s) => s.IndexOf('@') is > 0 and var at && at == s.LastIndexOf('@') && s.IndexOf('.', at) > at + 1 && !s.EndsWith('.') && s.IndexOfAny(['/', ' ', ',', ';', '?', '#', '\\', ':', '%', '&']) < 0;
}
