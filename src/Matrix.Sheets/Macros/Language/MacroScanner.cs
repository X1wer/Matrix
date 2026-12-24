// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>What a part of a line is, for the editor to colour it.</summary>
public enum MacroPart { Command, Link, Text, Number, Comment, Function, Place }

/// <summary>Looks at a macro line by line, without understanding it: that also goes for one that is half written.</summary>
public static class MacroScanner
{
    /// <summary>The parts of a line that have a colour, from left to right.</summary>
    public static List<(int Start, int Length, MacroPart Part)> Parts(string line)
    {
        var parts = new List<(int, int, MacroPart)>();
        var end = MacroReader.CommentAt(line);
        var i = 0;
        while (i < end && char.IsWhiteSpace(line[i]))
        {
            i++;
        }
        var afterThen = true;
        while (i < end)
        {
            if (afterThen && !char.IsWhiteSpace(line[i]))
            {
                afterThen = false;
                if (MacroWords.CommandAt(line, i, end) is { } command && !IsAssigned(line, command.End, end))
                {
                    parts.Add((i, command.End - i, MacroPart.Command));
                    // "else if": another command follows at once.
                    afterThen = command.Name == "else";
                    i = command.End;
                    continue;
                }
            }
            var c = line[i];
            if (c == '"')
            {
                var close = line.IndexOf('"', i + 1);
                var to = close < 0 || close >= end ? end : close + 1;
                parts.Add((i, to - i, MacroPart.Text));
                i = to;
            }
            else if (c == '\'' && line.IndexOf('\'', i + 1) is > 0 and var apostrophe && apostrophe < end)
            {
                parts.Add((i, apostrophe + 1 - i, MacroPart.Place));
                i = apostrophe + 1;
            }
            else if (char.IsAsciiDigit(c))
            {
                var to = i + 1;
                while (to < end && (char.IsAsciiDigit(line[to]) || line[to] is '.' or ',' && to + 1 < end && char.IsAsciiDigit(line[to + 1])))
                {
                    to++;
                }
                parts.Add((i, to - i, MacroPart.Number));
                i = to;
                // 5-ször, 2-től
                if (i + 1 < end && line[i] == '-' && char.IsLetter(line[i + 1]))
                {
                    i = Ending(line, i, end, parts);
                }
            }
            else if (c == '-' && i > 0 && i + 1 < end && char.IsLetter(line[i + 1]) && (MacroWords.IsLetter(line[i - 1]) || line[i - 1] is ')' or '}'))
            {
                i = Ending(line, i, end, parts);
            }
            else if (MacroWords.IsLetter(c) || c == '$')
            {
                var to = i + 1;
                while (to < end && (MacroWords.IsLetter(line[to]) || line[to] == '$' || line[to] == '.' && to + 1 < end && MacroWords.IsLetter(line[to + 1])))
                {
                    to++;
                }
                var word = line[i..to];
                if (to < end && line[to] == '(')
                {
                    parts.Add((i, to - i, MacroPart.Function));
                }
                else if (A1.TryCell(word.Replace("$", ""), out _, out _) || to < end && line[to] is '!' or '{')
                {
                    parts.Add((i, to - i, MacroPart.Place));
                }
                else if (MacroWords.IsLink(word))
                {
                    parts.Add((i, to - i, MacroPart.Link));
                    afterThen = MacroWords.Fold(word) is "akkor" or "then";
                    if (MacroWords.Fold(word) is "kulonben" or "else")
                    {
                        afterThen = true;
                    }
                }
                i = to;
            }
            else
            {
                i++;
            }
        }
        if (end < line.Length)
        {
            parts.Add((end, line.Length - end, MacroPart.Comment));
        }
        return parts;
    }

    private static int Ending(string line, int at, int end, List<(int, int, MacroPart)> parts)
    {
        var to = at + 1;
        while (to < end && MacroWords.IsLetter(line[to]))
        {
            to++;
        }
        if (MacroWords.Endings.Any(e => MacroWords.Fold(e) == MacroWords.Fold(line[(at + 1)..to])))
        {
            parts.Add((at, to - at, MacroPart.Link));
            return to;
        }
        return at + 1;
    }

    /// <summary>"name = …": then it is a variable that is called like a command.</summary>
    private static bool IsAssigned(string line, int at, int end)
    {
        while (at < end && char.IsWhiteSpace(line[at]))
        {
            at++;
        }
        return at < end && line[at] == '=';
    }

    /// <summary>How many blocks each line stands in: so far it is moved to the right.</summary>
    public static int[] Levels(IReadOnlyList<string> lines)
    {
        var levels = new int[lines.Count];
        var now = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var end = MacroReader.CommentAt(line);
            var name = MacroWords.CommandAt(line, 0, end)?.Name;
            if (name is "end" or "else")
            {
                now = Math.Max(0, now - 1);
            }
            levels[i] = now;
            if (name is "for" or "for each" or "while" or "repeat" or "else" || name == "if" && new Cut(line, 0, end).Trim() is var cut && cut.Word("akkor", "then") is { } then && cut.After(then.End).IsEmpty)
            {
                now++;
            }
        }
        return levels;
    }
}
