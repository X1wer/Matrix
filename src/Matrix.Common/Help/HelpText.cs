// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using Matrix.Common.Forms;

namespace Matrix.Common.Help;

public enum HelpKind
{
    Paragraph,
    Heading,
    Point,
    Numbered,
    Row,
    HeadRow,
    Code,
}

/// <summary>A piece of a line: usual, thick, or something to be typed or pressed.</summary>
public readonly record struct HelpRun(string Text, bool Bold = false, bool Code = false);

/// <summary>One paragraph, line of a list, or row of a table (that has several cells).</summary>
public sealed record HelpBlock(HelpKind Kind, IReadOnlyList<IReadOnlyList<HelpRun>> Cells, int Level = 0, string Mark = "")
{
    public string Text => string.Join(" ", Cells.Select(c => string.Concat(c.Select(r => r.Text))));
}

/// <summary>What stands under one heading of the first rank.</summary>
public sealed class HelpChapter(string title, IReadOnlyList<HelpBlock> blocks)
{
    private string? _plain;

    public string Title => title;

    public IReadOnlyList<HelpBlock> Blocks => blocks;

    /// <summary>The first paragraph in which all words stand; -1 for the title alone, null when they are not in the chapter.</summary>
    public int? Find(IReadOnlyList<string> words)
    {
        for (var i = 0; i < Blocks.Count; i++)
        {
            if (HelpText.HasAll(HelpText.Plain(Blocks[i].Text), words))
            {
                return i;
            }
        }
        // Spread over the chapter they count as well.
        _plain ??= HelpText.Plain(Title + " " + string.Join(" ", Blocks.Select(b => b.Text)));
        return !HelpText.HasAll(_plain, words) ? null
            : HelpText.HasAll(HelpText.Plain(Title), words) ? -1
            : Blocks.ToList().FindIndex(b => HelpText.Plain(b.Text).Contains(words[0], StringComparison.Ordinal));
    }

    public override string ToString() => Title;
}

/// <summary>
/// Reads the texts of the manual: the part of Markdown they are written in (headings, paragraphs, lists, tables, code, bold). The same
/// files can be read on the web, too, so there is only one manual.
/// </summary>
public static class HelpText
{
    /// <summary>Small letters without accents: what is searched is found however it is typed.</summary>
    public static string Plain(string text) => PlainText.Of(text);

    public static IReadOnlyList<string> Words(string query) => Plain(query).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal static bool HasAll(string plain, IReadOnlyList<string> words) => words.Count > 0 && words.All(w => plain.Contains(w, StringComparison.Ordinal));

    /// <summary>The chapters of a text. What stands before the first one belongs to a chapter with the title of the whole.</summary>
    public static IReadOnlyList<HelpChapter> Read(string markdown)
    {
        var chapters = new List<HelpChapter>();
        var (title, blocks) = ("", new List<HelpBlock>());
        void End()
        {
            if (blocks.Count > 0)
            {
                chapters.Add(new HelpChapter(title, blocks));
            }
            blocks = [];
        }
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var bare = line.Trim();
            // The way to the other language is for those who read it on the web.
            if (bare.Length == 0 || bare.StartsWith("<!--", StringComparison.Ordinal) || bare[0] == '[' && bare.EndsWith(".md)", StringComparison.Ordinal))
            {
                continue;
            }
            if (bare.StartsWith("```", StringComparison.Ordinal))
            {
                var code = new List<string>();
                var indent = line.Length - line.TrimStart().Length;
                while (++i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    code.Add(lines[i].Length >= indent ? lines[i][indent..] : lines[i].TrimStart());
                }
                blocks.Add(new HelpBlock(HelpKind.Code, [[new HelpRun(string.Join("\n", code), Code: true)]]));
                continue;
            }
            if (bare[0] == '#')
            {
                var level = bare.TakeWhile(c => c == '#').Count();
                var text = bare[level..].Trim();
                if (level <= 2)
                {
                    End();
                    title = text;
                }
                else
                {
                    blocks.Add(new HelpBlock(HelpKind.Heading, [Runs(text)], level));
                }
                continue;
            }
            if (bare[0] == '|')
            {
                var isHead = i + 1 < lines.Length && IsRule(lines[i + 1]);
                blocks.Add(new HelpBlock(isHead ? HelpKind.HeadRow : HelpKind.Row, [.. bare.Trim('|').Split('|').Select(c => Runs(c.Trim()))]));
                i += isHead ? 1 : 0;
                continue;
            }
            var (kind, mark, rest) = Mark(bare);
            var all = new StringBuilder(rest);
            // The lines that follow belong to it, until something else begins.
            while (i + 1 < lines.Length && lines[i + 1].Trim() is { Length: > 0 } next && next[0] is not ('#' or '|') && !next.StartsWith("```", StringComparison.Ordinal) && Mark(next).Kind == HelpKind.Paragraph)
            {
                all.Append(' ').Append(next);
                i++;
            }
            blocks.Add(new HelpBlock(kind, [Runs(all.ToString())], (line.Length - line.TrimStart().Length) / 2, mark));
        }
        End();
        return chapters;
    }

    private static bool IsRule(string line) => line.Trim() is ['|', ..] t && t.All(c => c is '|' or '-' or ':' or ' ');

    private static (HelpKind Kind, string Mark, string After) Mark(string line)
    {
        if (line.StartsWith("- ", StringComparison.Ordinal))
        {
            return (HelpKind.Point, "", line[2..].Trim());
        }
        var digits = line.TakeWhile(char.IsAsciiDigit).Count();
        return digits is > 0 and < 4 && line.AsSpan(digits).StartsWith(". ") ? (HelpKind.Numbered, line[..(digits + 1)], line[(digits + 2)..].Trim()) : (HelpKind.Paragraph, "", line);
    }

    /// <summary>Thick text, and what is to be typed; of a link its text stays.</summary>
    private static IReadOnlyList<HelpRun> Runs(string text)
    {
        var runs = new List<HelpRun>();
        var plain = new StringBuilder();
        var bold = false;
        void Flush()
        {
            if (plain.Length > 0)
            {
                runs.Add(new HelpRun(plain.ToString(), bold));
                plain.Clear();
            }
        }
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && char.IsPunctuation(text[i + 1]))
            {
                plain.Append(text[++i]);
            }
            else if (text.AsSpan(i).StartsWith("**"))
            {
                Flush();
                bold = !bold;
                i++;
            }
            else if (text[i] == '`' && text.IndexOf('`', i + 1) is > 0 and var end)
            {
                Flush();
                runs.Add(new HelpRun(text[(i + 1)..end], bold, Code: true));
                i = end;
            }
            else if (text[i] == '[' && text.IndexOf("](", i, StringComparison.Ordinal) is > 0 and var middle && text.IndexOf(')', middle) is > 0 and var close)
            {
                plain.Append(text, i + 1, middle - i - 1);
                i = close;
            }
            else
            {
                plain.Append(text[i]);
            }
        }
        Flush();
        return runs;
    }
}
