// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using XText = Matrix.Sheets.Files.XText;

namespace Matrix.Sheets.Model;

/// <summary>
/// A text whose letters do not all look the same. In the file it is a list of runs: the first one without words of its own looks like its cell, every other one says its
/// whole font. So the font of the cell is always that of the first letter, as in Excel.
/// </summary>
public sealed class RichText
{
    private readonly record struct Run(string Text, XElement Font);

    private readonly StyleTable _styles;
    private readonly int _style;
    private readonly List<Run> _runs;

    /// <summary>What else there is, such as hints on how to say the text; it only fits the text as it is.</summary>
    private readonly List<XElement> _rest;

    private RichText(StyleTable styles, int style, List<Run> runs, List<XElement> rest)
    {
        (_styles, _style, _runs, _rest) = (styles, style, runs, rest);
        Text = string.Concat(runs.Select(r => r.Text));
    }

    public string Text { get; }

    /// <summary>The text of a cell; null when there is none that could have letters of different looks.</summary>
    public static RichText? Of(StyleTable styles, Cell? cell)
    {
        if (cell is not { Formula: null } || !cell.Constant.IsText)
        {
            return null;
        }
        if (cell.Extra?.Rich is { } rich)
        {
            return Of(styles, rich, cell.Style);
        }
        return new RichText(styles, cell.Style, cell.Constant.Text.Length == 0 ? [] : [new Run(cell.Constant.Text, styles.RunFont(null, cell.Style))], []);
    }

    /// <summary>The runs of an "si" element in a cell with a format.</summary>
    public static RichText Of(StyleTable styles, XElement rich, int style)
    {
        var runs = new List<Run>();
        var rest = new List<XElement>();
        XElement? Child(XElement e, string name) => e.Elements().FirstOrDefault(x => x.Name.LocalName == name);
        // When no run says anything it is an ordinary text, all of it like its cell.
        var plain = !rich.Elements().Any(e => e.Name.LocalName == "r" && Child(e, "rPr") is { HasElements: true });
        foreach (var e in rich.Elements())
        {
            switch (e.Name.LocalName)
            {
                case "t":
                    runs.Add(new Run(XText.Decode(e.Value), styles.RunFont(null, style)));
                    break;
                case "r" when XText.Decode(Child(e, "t")?.Value ?? "") is { Length: > 0 } text:
                    runs.Add(new Run(text, styles.RunFont(Child(e, "rPr"), plain || runs.Count == 0 ? style : null)));
                    break;
                case "r":
                    break;
                default:
                    rest.Add(e);
                    break;
            }
        }
        return new RichText(styles, style, runs, rest);
    }

    /// <summary>The parts of the text, each with its look.</summary>
    public IEnumerable<(int Start, int Length, CellStyle Look)> Parts(CellStyle cell)
    {
        var at = 0;
        foreach (var r in _runs)
        {
            yield return (at, r.Text.Length, _styles.LookOf(r.Font, cell));
            at += r.Text.Length;
        }
    }

    public bool IsMixed => _runs.Count > 1 && _runs.Exists(r => !XNode.DeepEquals(r.Font, _runs[0].Font));

    /// <summary>The look of the letter at a place.</summary>
    public CellStyle LookAt(int index) => Parts(_styles[_style]).Where(p => index < p.Start + p.Length).Select(p => p.Look).FirstOrDefault() ?? (_runs.Count > 0 ? _styles.LookOf(_runs[^1].Font, _styles[_style]) : _styles[_style]);

    /// <summary>With some of its letters changed.</summary>
    public RichText With(int start, int length, StyleChange change)
    {
        int end = Math.Clamp(start + length, 0, Text.Length), at = 0;
        // Half of a sign of two letters has no look.
        start = Math.Clamp(start, 0, end);
        start -= start > 0 && start < Text.Length && char.IsLowSurrogate(Text[start]) ? 1 : 0;
        end += end > start && end < Text.Length && char.IsLowSurrogate(Text[end]) ? 1 : 0;
        var runs = new List<Run>();
        void Add(string text, XElement font)
        {
            if (text.Length > 0)
            {
                runs.Add(new Run(text, font));
            }
        }
        foreach (var r in _runs)
        {
            int from = Math.Clamp(start - at, 0, r.Text.Length), to = Math.Clamp(end - at, from, r.Text.Length);
            Add(r.Text[..from], r.Font);
            Add(r.Text[from..to], to > from ? StyleTable.ChangedFont(r.Font, change) : r.Font);
            Add(r.Text[to..], r.Font);
            at += r.Text.Length;
        }
        return new RichText(_styles, _style, runs, _rest);
    }

    /// <summary>
    /// The text after somebody has typed in it. The letters that are still there keep their looks; new ones look like those they take the place of, or like the one
    /// before them.
    /// </summary>
    public RichText Typed(string text)
    {
        if (text == Text)
        {
            return this;
        }
        int same = 0, most = Math.Min(text.Length, Text.Length);
        while (same < most && text[same] == Text[same])
        {
            same++;
        }
        var tail = 0;
        while (tail < most - same && text[^(tail + 1)] == Text[^(tail + 1)])
        {
            tail++;
        }
        var made = text[same..^tail];
        var font = _runs.Count == 0 ? _styles.RunFont(null, _style) : FontAt(Text.Length - tail > same ? same : Math.Max(0, same - 1));
        var runs = new List<Run>(Cut(0, same));
        if (made.Length > 0)
        {
            runs.Add(new Run(made, font));
        }
        runs.AddRange(Cut(Text.Length - tail, Text.Length));
        return new RichText(_styles, _style, runs, []);
    }

    private XElement FontAt(int index)
    {
        var at = 0;
        foreach (var r in _runs)
        {
            at += r.Text.Length;
            if (index < at)
            {
                return r.Font;
            }
        }
        return _runs[^1].Font;
    }

    private IEnumerable<Run> Cut(int from, int to)
    {
        var at = 0;
        foreach (var r in _runs)
        {
            int first = Math.Clamp(from - at, 0, r.Text.Length), last = Math.Clamp(to - at, first, r.Text.Length);
            if (last > first)
            {
                yield return new Run(r.Text[first..last], r.Font);
            }
            at += r.Text.Length;
        }
    }

    /// <summary>The text as a cell; when all its letters look the same, that is an ordinary one.</summary>
    /// <param name="style">The format for all that is not about letters.</param>
    /// <param name="extra">What the cell had beside its text.</param>
    public Cell ToCell(int style, CellExtra? extra = null)
    {
        var runs = new List<Run>();
        foreach (var r in _runs)
        {
            if (runs.Count > 0 && XNode.DeepEquals(runs[^1].Font, r.Font))
            {
                runs[^1] = new Run(runs[^1].Text + r.Text, r.Font);
            }
            else
            {
                runs.Add(r);
            }
        }
        var now = runs.Count == 0 ? style : _styles.WithFont(style, runs[0].Font);
        if (runs.Count <= 1 && _rest.Count == 0)
        {
            return new Cell(Text, null, now, extra is null || extra.Attributes is null && extra.Elements is null ? null : extra with { Rich = null });
        }
        var n = Sheet.Ns;
        XElement T(string text) => new(n + "t", text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]) || text.Contains('\n')) ? new XAttribute(XNamespace.Xml + "space", "preserve") : null, XText.Encode(text));
        var rich = new XElement(n + "si", runs.Count == 1 ? T(runs[0].Text) : runs.Select((r, i) => new XElement(n + "r", i == 0 ? null : StyleTable.RunXml(r.Font), T(r.Text))), _rest);
        return new Cell(Text, null, now, (extra ?? new CellExtra()) with { Rich = rich });
    }
}
