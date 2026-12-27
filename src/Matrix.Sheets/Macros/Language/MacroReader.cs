// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>A part of a line.</summary>
internal readonly record struct Cut(string Line, int Start, int End)
{
    public string Text => Line[Start..End];

    public bool IsEmpty => Start >= End;

    public Cut Trim()
    {
        var (start, end) = (Start, End);
        while (start < end && char.IsWhiteSpace(Line[start]))
        {
            start++;
        }
        while (end > start && char.IsWhiteSpace(Line[end - 1]))
        {
            end--;
        }
        return new Cut(Line, start, end);
    }

    /// <summary>The places outside of texts, sheet names in apostrophes and parentheses; an opening parenthesis itself is one.</summary>
    public IEnumerable<int> Open()
    {
        var depth = 0;
        for (var i = Start; i < End; i++)
        {
            var c = Line[i];
            if (c is '"' or '\'' && Line.IndexOf(c, i + 1) is >= 0 and var close && close < End)
            {
                if (depth == 0)
                {
                    yield return i;
                }
                i = close;
                continue;
            }
            if (c is ')' or '}' or ']')
            {
                depth = Math.Max(0, depth - 1);
                continue;
            }
            if (depth == 0)
            {
                yield return i;
            }
            if (c is '(' or '{' or '[')
            {
                depth++;
            }
        }
    }

    /// <summary>The first of these (folded) words that stands by itself, not as a function; null when there is none.</summary>
    public (int Start, int End, string Word)? Word(params string[] words)
    {
        foreach (var i in Open())
        {
            if (!MacroWords.IsLetter(Line[i]) || i > Start && MacroWords.IsLetter(Line[i - 1]))
            {
                continue;
            }
            var end = i;
            while (end < End && MacroWords.IsLetter(Line[end]))
            {
                end++;
            }
            if ((end >= End || Line[end] is not ('(' or '!')) && end - i <= 20 && MacroWords.Fold(Line[i..end]) is var word && words.Contains(word))
            {
                return (i, end, word);
            }
        }
        return null;
    }

    /// <summary>An ending after a hyphen, as in "2-től"; <see langword="null"/> when there is none.</summary>
    public (int Start, int End)? Ending(params string[] endings)
    {
        foreach (var i in Open())
        {
            if (Line[i] != '-' || i + 1 >= End || !char.IsLetter(Line[i + 1]))
            {
                continue;
            }
            var end = i + 1;
            while (end < End && MacroWords.IsLetter(Line[end]))
            {
                end++;
            }
            if (end - i <= 6 && endings.Contains(MacroWords.Fold(Line[(i + 1)..end])))
            {
                return (i, end);
            }
        }
        return null;
    }

    /// <summary>The first equal sign that is no part of a comparison.</summary>
    public int? Equal()
    {
        foreach (var i in Open())
        {
            if (Line[i] == '=' && (i == Start || Line[i - 1] is not ('<' or '>')))
            {
                return i;
            }
        }
        return null;
    }

    public Cut Before(int at) => new Cut(Line, Start, at).Trim();

    public Cut After(int at) => new Cut(Line, at, End).Trim();
}

/// <summary>
/// Reads the lines of a macro into the steps of a <see cref="MacroProgram"/>. Every line is a statement of its own, so after
/// a mistake it goes on with the next one and finds the others too.
/// </summary>
internal sealed class MacroReader(string text, string language, Workbook book)
{
    private const int MostProblems = 50;
    private const int MostVariables = 500;

    /// <summary>A formula in a cell cannot be longer either; one of endless parentheses would take the program down.</summary>
    private const int MostInLine = 8192;

    private sealed class Block(string kind, int line)
    {
        public string Kind { get; } = kind;

        public int Line { get; } = line;

        /// <summary>For "if": where it goes on when the condition is not met.</summary>
        public MacroMark Next { get; set; } = new();

        public MacroMark End { get; } = new();

        /// <summary>For loops: where the next round begins.</summary>
        public MacroMark? Again { get; init; }

        public bool HasElse { get; set; }
    }

    private readonly FormulaSyntax _syntax = MacroProgram.SyntaxOf(language);
    private readonly List<MacroStatement> _statements = [];
    private readonly List<MacroProblem> _problems = [];
    private readonly List<string> _variables = [];
    private readonly List<string> _plays = [];
    private readonly Stack<Block> _blocks = new();
    private int _loops;
    private int _line;
    private int _inside;

    public MacroProgram Read()
    {
        // The selection is a place like any other.
        Declare(language == "hu" ? MacroWords.Selection.Hungarian : MacroWords.Selection.English);
        Declare(language == "hu" ? MacroWords.Selection.English : MacroWords.Selection.Hungarian);
        if (text.Length > Macro.MaxText)
        {
            Wrong(0, 0, "macro.tooLong", Macro.MaxText);
            return Done();
        }
        var lines = text.Split('\n');
        foreach (var line in lines)
        {
            if (_problems.Count >= MostProblems)
            {
                return Done();
            }
            var cut = WithoutComment(line).Trim();
            if (cut.End - cut.Start > MostInLine)
            {
                Wrong(0, line.Length, "macro.lineTooLong", MostInLine);
            }
            else if (!cut.IsEmpty && IsBalanced(cut))
            {
                Statement(cut, false);
            }
            _line++;
        }
        while (_problems.Count < MostProblems && _blocks.TryPop(out var open))
        {
            _line = open.Line;
            Wrong(WithoutComment(lines[open.Line]).Trim(), "macro.noEnd", WithoutComment(lines[open.Line]).Trim().Text);
        }
        _problems.Sort((a, b) => a.Line.CompareTo(b.Line));
        return Done();
    }

    private MacroProgram Done() => new(language, _statements, _problems, _variables, _loops, _plays);

    // ---- Lines ----

    /// <summary>Where a comment begins, outside of texts; the length of the line when there is none.</summary>
    internal static int CommentAt(string line)
    {
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            quoted ^= line[i] == '"';
            if (!quoted && line[i] == '/' && i + 1 < line.Length && line[i + 1] == '/')
            {
                return i;
            }
        }
        return line.Length;
    }

    private static Cut WithoutComment(string line) => new(line, 0, CommentAt(line));

    /// <summary>Quotation marks and parentheses come in pairs; when not, everything else said about the line would mislead.</summary>
    private bool IsBalanced(Cut c)
    {
        var open = new Stack<int>();
        for (var i = c.Start; i < c.End; i++)
        {
            var ch = c.Line[i];
            if (ch == '"')
            {
                var close = c.Line.IndexOf('"', i + 1);
                if (close < 0 || close >= c.End)
                {
                    return Wrong(i, c.End - i, "macro.quote");
                }
                i = close;
            }
            else if (ch == '\'' && c.Line.IndexOf('\'', i + 1) is >= 0 and var end && end < c.End)
            {
                i = end;
            }
            else if (ch is '(' or '{' or '[')
            {
                open.Push(i);
            }
            else if (ch is ')' or '}' or ']')
            {
                if (!open.TryPop(out var from))
                {
                    return Wrong(i, 1, "macro.parenthesisMore", ch.ToString());
                }
                if ((c.Line[from], ch) is not (('(', ')') or ('{', '}') or ('[', ']')))
                {
                    return Wrong(from, i - from + 1, "macro.parenthesis", c.Line[from].ToString());
                }
            }
        }
        return !open.TryPop(out var last) || Wrong(last, 1, "macro.parenthesis", c.Line[last].ToString());
    }

    private bool Wrong(int start, int length, string key, params object[] args)
    {
        _problems.Add(new MacroProblem(_line, start, length, key, args));
        return false;
    }

    private bool Wrong(Cut c, string key, params object[] args) => Wrong(c.Start, c.End - c.Start, key, args);

    private void Emit(Cut c, Func<MacroRunner, MacroMark?> action) => _statements.Add(new MacroStatement(_line, c.Start, c.End - c.Start, action));

    private void Emit(Cut c, Action<MacroRunner> action) => Emit(c, r =>
    {
        action(r);
        return null;
    });

    private void Mark(MacroMark mark) => mark.At = _statements.Count;

    // ---- Statements ----

    private void Statement(Cut c, bool inside)
    {
        // "name = …" is about a variable, even when it is called like a command.
        var words = MacroWords.WordsAt(c.Line, c.Start, c.End, 1);
        var assigns = words.Count == 1 && c.After(words[0].End) is { IsEmpty: false } rest && rest.Line[rest.Start] == '=' && (!MacroWords.IsReserved(rest.Line[words[0].Start..words[0].End]) || Find(rest.Line[words[0].Start..words[0].End]) >= 0);
        if (assigns || MacroWords.CommandAt(c.Line, c.Start, c.End) is not { } command)
        {
            Assign(c);
            return;
        }
        if (inside && command.Name is "end" or "for" or "for each" or "while" or "repeat")
        {
            Wrong(c, "macro.notInside", c.Line[c.Start..command.End]);
            return;
        }
        Command(command.Name, c, c.After(command.End), inside);
    }

    private void Command(string name, Cut whole, Cut c, bool inside)
    {
        switch (name)
        {
            case "if":
                If(whole, c, inside);
                break;
            case "else":
                Else(whole, c);
                break;
            case "end":
                End(whole, c);
                break;
            case "repeat":
                Repeat(whole, c);
                break;
            case "for" or "for each":
                For(whole, c);
                break;
            case "while":
                var test = Expression(c, "macro.needsCondition");
                var loop = new Block(name, _line) { Again = new MacroMark() };
                Mark(loop.Again);
                _blocks.Push(loop);
                Emit(whole, r => r.IsTrue(test!) ? null : loop.End);
                break;
            case "break" or "continue":
                if (!Nothing(c))
                {
                    break;
                }
                if (_blocks.FirstOrDefault(b => b.Again is not null) is not { } around)
                {
                    Wrong(whole, "macro.noLoop", whole.Text);
                    break;
                }
                var to = name == "break" ? around.End : around.Again!;
                Emit(whole, _ => to);
                break;
            case "stop":
                if (c.IsEmpty)
                {
                    Emit(whole, r => r.Stop());
                }
                else if (Expression(c) is { } last)
                {
                    Emit(whole, r =>
                    {
                        r.Say(last);
                        return r.Stop();
                    });
                }
                break;
            case "let" or "place":
                Introduce(whole, c, name == "place");
                break;
            case "message":
                One(whole, c, "macro.needsText", (r, x) => r.Say(x));
                break;
            case "clear":
                One(whole, c, "macro.needsPlace", (r, x) => r.Clear(x, true));
                break;
            case "clear format":
                One(whole, c, "macro.needsPlace", (r, x) => r.Clear(x, false));
                break;
            case "formula":
                Formula(whole, c);
                break;
            case "copy" or "move":
                Copy(whole, c, name == "move");
                break;
            case "fill":
                Two(whole, c, ["eddig", "to"], (r, from, until) => r.Fill(from, until));
                break;
            case "sort":
                Sort(whole, c);
                break;
            case "filter":
                Filter(whole, c);
                break;
            case "show all":
                if (Nothing(c))
                {
                    Emit(whole, r => r.ShowAll());
                }
                break;
            case "filter off":
                if (Nothing(c))
                {
                    Emit(whole, r => r.FilterOff());
                }
                break;
            case "new row" or "new column" or "delete row" or "delete column":
                One(whole, c, name.EndsWith("row", StringComparison.Ordinal) ? "macro.needsRow" : "macro.needsColumn", (r, x) => r.Lines(x, name.EndsWith("row", StringComparison.Ordinal), name.StartsWith("new", StringComparison.Ordinal)), name.EndsWith("column", StringComparison.Ordinal));
                break;
            case "new sheet":
                One(whole, c, "macro.needsSheet", (r, x) => r.NewSheet(x));
                break;
            case "delete sheet":
                One(whole, c, "macro.needsSheet", (r, x) => r.DeleteSheet(x));
                break;
            case "hide sheet" or "show sheet":
                One(whole, c, "macro.needsSheet", (r, x) => r.HideSheet(x, name == "hide sheet"));
                break;
            case "sheet":
                One(whole, c, "macro.needsSheet", (r, x) => r.GoTo(x));
                break;
            case "sheet name":
                Equal(whole, c, "macro.needsSheet", (r, x, y) => r.RenameSheet(x, y));
                break;
            case "format":
                Look(whole, c);
                break;
            case "number format":
                Equal(whole, c, "macro.needsPlace", (r, x, y) => r.NumberFormat(x, y));
                break;
            case "column width" or "row height":
                Size(whole, c, name == "row height");
                break;
            case "hide" or "show":
                One(whole, c, "macro.needsLines", (r, x) => r.Hide(x, name == "hide"));
                break;
            case "merge" or "unmerge":
                One(whole, c, "macro.needsPlace", (r, x) => r.Merge(x, name == "merge"));
                break;
            case "note":
                Equal(whole, c, "macro.needsPlace", (r, x, y) => r.Note(x, y));
                break;
            case "freeze":
                One(whole, c, "macro.needsPlace", (r, x) => r.Freeze(x));
                break;
            case "play":
                if (c.Text is ['"', .., '"'] quoted && quoted.Length > 2 && quoted.IndexOf('"', 1) == quoted.Length - 1)
                {
                    // Named outright: before it begins, the user is asked about everything it is going to play.
                    var recording = quoted[1..^1];
                    _plays.Add(recording);
                    Emit(whole, r => r.Play(recording));
                }
                else
                {
                    Wrong(c.IsEmpty ? whole : c, "macro.needsRecording");
                }
                break;
        }
    }

    private bool Nothing(Cut c) => c.IsEmpty || Wrong(c, "macro.unexpected", c.Text);

    private void One(Cut whole, Cut c, string missing, Action<MacroRunner, MacroExpression> action, bool columns = false)
    {
        if ((columns ? Columns(c, missing) : Expression(c, missing, whole)) is { } x)
        {
            Emit(whole, r => action(r, x));
        }
    }

    /// <summary>A place, a word and another place.</summary>
    private void Two(Cut whole, Cut c, string[] words, Action<MacroRunner, MacroExpression, MacroExpression> action)
    {
        if (c.Word(words) is not { } link)
        {
            Wrong(whole, "macro.needsWord", WordFor(words));
            return;
        }
        var (x, y) = (Expression(c.Before(link.Start), "macro.needsPlace", whole), Expression(c.After(link.End), "macro.needsPlace", whole));
        if (x is not null && y is not null)
        {
            Emit(whole, r => action(r, x, y));
        }
    }

    /// <summary>A place, an equal sign and a value.</summary>
    private void Equal(Cut whole, Cut c, string missing, Action<MacroRunner, MacroExpression, MacroExpression> action)
    {
        if (c.Equal() is not { } equal)
        {
            Wrong(whole, "macro.needsWord", "=");
            return;
        }
        var (x, y) = (Expression(c.Before(equal), missing, whole), Expression(c.After(equal + 1), "macro.needsValue", whole));
        if (x is not null && y is not null)
        {
            Emit(whole, r => action(r, x, y));
        }
    }

    /// <summary>A word as it is written in the language of the macro.</summary>
    private string WordFor(string[] folded) => MacroWords.Links.FirstOrDefault(l => folded.Contains(language == "hu" ? MacroWords.Fold(l.Hungarian) : l.English)) is { English: not null } link ? language == "hu" ? link.Hungarian : link.English : folded[0];

    // ---- Conditions ----

    private void If(Cut whole, Cut c, bool inside)
    {
        if (c.Word("akkor", "then") is not { } then)
        {
            Wrong(whole, "macro.needsWord", WordFor(["akkor", "then"]));
            if (!inside)
            {
                _blocks.Push(new Block("if", _line));
            }
            return;
        }
        var test = Expression(c.Before(then.Start), "macro.needsCondition", whole);
        var rest = c.After(then.End);
        if (rest.IsEmpty)
        {
            if (inside)
            {
                Wrong(whole, "macro.notInside", whole.Text);
                return;
            }
            var block = new Block("if", _line);
            _blocks.Push(block);
            var next = block.Next;
            Emit(whole, r => r.IsTrue(test!) ? null : next);
            return;
        }
        // All in one line: if … then … else …
        if (_inside >= 10)
        {
            Wrong(rest, "macro.newLine", rest.Text);
            return;
        }
        _inside++;
        MacroMark otherwise = new(), end = new();
        Emit(whole, r => r.IsTrue(test!) ? null : otherwise);
        if (rest.Word("kulonben", "else") is { } other)
        {
            Statement(rest.Before(other.Start), true);
            Emit(whole, _ => end);
            Mark(otherwise);
            var last = rest.After(other.End);
            if (last.IsEmpty)
            {
                Wrong(whole, "macro.needsStatement", rest.Line[other.Start..other.End]);
            }
            else
            {
                Statement(last, true);
            }
        }
        else
        {
            Statement(rest, true);
            Mark(otherwise);
        }
        _inside--;
        Mark(end);
    }

    private void Else(Cut whole, Cut c)
    {
        if (!_blocks.TryPeek(out var block) || block.Kind != "if" || block.HasElse)
        {
            Wrong(whole, "macro.noIf", whole.Text);
            return;
        }
        Emit(whole, _ => block.End);
        Mark(block.Next);
        block.Next = new MacroMark();
        if (c.IsEmpty)
        {
            block.HasElse = true;
            return;
        }
        // … or another condition.
        if (MacroWords.CommandAt(c.Line, c.Start, c.End) is not { Name: "if" } command)
        {
            Wrong(c, "macro.newLine", c.Text);
            block.HasElse = true;
            return;
        }
        c = c.After(command.End);
        if (c.Word("akkor", "then") is not { } then)
        {
            Wrong(whole, "macro.needsWord", WordFor(["akkor", "then"]));
            return;
        }
        if (c.After(then.End) is { IsEmpty: false } more)
        {
            Wrong(more, "macro.newLine", more.Text);
        }
        var test = Expression(c.Before(then.Start), "macro.needsCondition", whole);
        var next = block.Next;
        Emit(whole, r => r.IsTrue(test!) ? null : next);
    }

    private void End(Cut whole, Cut c)
    {
        Nothing(c);
        if (!_blocks.TryPop(out var block))
        {
            Wrong(whole, "macro.noStart", whole.Text);
            return;
        }
        if (block.Again is { } again)
        {
            Emit(whole, _ => again);
        }
        Mark(block.Next);
        Mark(block.End);
    }

    // ---- Repeating ----

    private void Repeat(Cut whole, Cut c)
    {
        var block = new Block("repeat", _line) { Again = new MacroMark() };
        _blocks.Push(block);
        var loop = _loops++;
        Cut count;
        if (c.Ending("szor", "szer") is { } ending)
        {
            Nothing(c.After(ending.End));
            count = c.Before(ending.Start);
        }
        else if (c.Word("alkalommal", "times") is { } times)
        {
            Nothing(c.After(times.End));
            count = c.Before(times.Start);
        }
        else
        {
            Wrong(whole, "macro.needsWord", language == "hu" ? "5-ször" : "5 times");
            return;
        }
        if (Expression(count, "macro.needsNumber", whole) is { } x)
        {
            Emit(whole, r => r.StartCount(loop, x));
            Mark(block.Again);
            Emit(whole, r => r.Count(loop) ? null : block.End);
        }
    }

    private void For(Cut whole, Cut c)
    {
        var block = new Block("for", _line) { Again = new MacroMark() };
        _blocks.Push(block);
        var loop = _loops++;
        if (MacroWords.WordsAt(c.Line, c.Start, c.End, 1) is not [var first])
        {
            Wrong(whole, "macro.needsName");
            return;
        }
        var name = c.Line[first.Start..first.End];
        var variable = Declare(name, new Cut(c.Line, first.Start, first.End));
        var rest = c.After(first.End);
        if (rest.Word("ebben", "in") is { } inside && rest.Before(inside.Start).IsEmpty)
        {
            // Each cell of an area, or each value of a list.
            var list = rest.After(inside.End);
            if (!list.IsEmpty && list.Line[list.Start] == ':')
            {
                list = list.After(list.Start + 1);
            }
            if (Expression(list, "macro.needsPlace", whole) is { } x && variable is { } each)
            {
                Emit(whole, r => r.StartEach(loop, x));
                Mark(block.Again);
                Emit(whole, r => r.Each(loop, each) ? null : block.End);
            }
            return;
        }
        Cut? from = null, to = null, by = null;
        if (rest.Word("lepes", "step") is { } step)
        {
            by = rest.After(step.End);
            rest = rest.Before(step.Start);
        }
        if (rest.Ending("tol") is { } since && rest.After(since.End) is var tail && tail.Ending("ig") is { } until)
        {
            (from, to) = (rest.Before(since.Start), tail.Before(until.Start));
            Nothing(tail.After(until.End));
        }
        else if (!rest.IsEmpty && rest.Line[rest.Start] == '=' && rest.Word("to") is { } between)
        {
            (from, to) = (new Cut(rest.Line, rest.Start + 1, between.Start).Trim(), rest.After(between.End));
        }
        if (from is null)
        {
            Wrong(whole, "macro.needsRange", language == "hu" ? $"minden {name} 2-től 10-ig" : $"for {name} = 2 to 10", language == "hu" ? $"minden {name} ebben: B2:B10" : $"for each {name} in B2:B10");
            return;
        }
        var (a, b) = (Expression(from.Value, "macro.needsNumber", whole), Expression(to!.Value, "macro.needsNumber", whole));
        var s = by is { } given ? Expression(given, "macro.needsNumber", whole) : null;
        if (a is not null && b is not null && (by is null || s is not null) && variable is { } v)
        {
            Emit(whole, r => r.StartRange(loop, a, b, s));
            Mark(block.Again);
            Emit(whole, r => r.Range(loop, v) ? null : block.End);
        }
    }

    // ---- Variables and cells ----

    private int Find(string name) => _variables.FindIndex(v => string.Equals(v, name, StringComparison.OrdinalIgnoreCase));

    private void Declare(string name) => _variables.Add(name);

    /// <summary>The number of a variable, a new one if need be; null when it cannot be called like that.</summary>
    private int? Declare(string name, Cut where)
    {
        if (Find(name) is >= 2 and var known)
        {
            return known;
        }
        if (MacroWords.IsReserved(name))
        {
            Wrong(where, "macro.nameTaken", name);
        }
        else if (A1.TryCell(name, out _, out _))
        {
            Wrong(where, "macro.nameCell", name);
        }
        else if (!char.IsLetter(name[0]) && name[0] != '_' || name.Length > 100)
        {
            Wrong(where, "macro.nameBad", name);
        }
        else if (_variables.Count >= MostVariables)
        {
            Wrong(where, "macro.tooLong", MostVariables);
        }
        else
        {
            _variables.Add(name);
            return _variables.Count - 1;
        }
        return null;
    }

    /// <summary>let name = value, or place name = cells.</summary>
    private void Introduce(Cut whole, Cut c, bool place)
    {
        if (c.Equal() is not { } equal || c.Before(equal) is not { IsEmpty: false } left)
        {
            Wrong(whole, "macro.needsWord", "=");
            return;
        }
        // What it is worked out from may not name it yet, unless it is there already.
        var x = Expression(c.After(equal + 1), place ? "macro.needsPlace" : "macro.needsValue", whole);
        if (!left.Text.All(MacroWords.IsLetter))
        {
            Wrong(left, left.Text.Any(ch => ch is ':' or '!' or '{') ? "macro.letCell" : "macro.nameBad", left.Text);
            return;
        }
        if (Declare(left.Text, left) is { } variable && x is not null)
        {
            Emit(whole, r => r.Set(variable, x, place));
        }
    }

    private void Assign(Cut c)
    {
        if (c.Equal() is not { } equal)
        {
            var first = MacroWords.WordsAt(c.Line, c.Start, c.End, 1);
            Wrong(c, "macro.unknown", first.Count > 0 ? c.Line[first[0].Start..first[0].End] : c.Text);
            return;
        }
        var left = c.Before(equal);
        if (left.IsEmpty)
        {
            Wrong(c, "macro.needsPlace");
            return;
        }
        if (left.Text.All(MacroWords.IsLetter) && !A1.TryCell(left.Text, out _, out _) && Find(left.Text) < 0 && book.FindName(left.Text, null) is null && !book.Names.Any(n => string.Equals(n.Name, left.Text, StringComparison.OrdinalIgnoreCase)))
        {
            Wrong(left, "macro.noVariable", left.Text, language == "hu" ? $"legyen {left.Text} = …" : $"let {left.Text} = …");
            Expression(c.After(equal + 1), "macro.needsValue", c);
            return;
        }
        var value = Expression(c.After(equal + 1), "macro.needsValue", c);
        if (Find(left.Text) is >= 0 and var variable)
        {
            if (value is not null)
            {
                Emit(c, r => r.Assign(variable, value));
            }
            return;
        }
        if (Place(left) is { } target && value is not null)
        {
            Emit(c, r => r.Write(target, value));
        }
    }

    /// <summary>An expression that can stand for cells.</summary>
    private MacroExpression? Place(Cut c, Cut? whole = null)
    {
        var x = Expression(c, "macro.needsPlace", whole);
        if (x is not null && x.Node is not (AreaNode or PlaceNode or OnSheetNode or NameNode or TableNode or SpillNode or BinaryNode { Op: Op.Range or Op.Union or Op.Intersect } or CallNode { Function: null or { ReturnsReference: true } } or ParenNode))
        {
            Wrong(c, "macro.notPlace", c.Text);
            return null;
        }
        return x;
    }

    private void Formula(Cut whole, Cut c)
    {
        if (c.Equal() is not { } equal)
        {
            Wrong(whole, "macro.needsWord", "=");
            return;
        }
        var (target, formula) = (Place(c.Before(equal), whole), Expression(c.After(equal + 1), "macro.needsFormula", whole));
        if (formula is null || target is null)
        {
            return;
        }
        string? own = null;
        Rewriter.Any(WithoutPlaces(formula.Node), n => n is CallNode { Function: { } f } && MacroFunctions.All.Contains(f) && (own = language == "hu" ? f.Hungarian : f.Name) is not null);
        if (own is not null)
        {
            Wrong(c.After(equal + 1), "macro.onlyMacro", own);
            return;
        }
        Emit(whole, r => r.Formula(target, formula));
    }

    /// <summary>A formula without what is worked out before it is written.</summary>
    private static Node WithoutPlaces(Node node) => Rewriter.Rewrite(node, n => n is PlaceNode ? MissingNode.Instance : n is OnSheetNode o ? o.Area : n);

    // ---- Commands with parts of their own ----

    private void Copy(Cut whole, Cut c, bool move)
    {
        if (c.Word("ide", "to") is not { } link)
        {
            Wrong(whole, "macro.needsWord", WordFor(["ide", "to"]));
            return;
        }
        var how = new PasteHow();
        var to = c.After(link.End);
        // The ways to copy stand at the end, after the place.
        for (var i = to.Start; i < to.End; i++)
        {
            if (i > to.Start && MacroWords.IsLetter(to.Line[i]) && char.IsWhiteSpace(to.Line[i - 1]) && MacroWords.WayAt(to.Line, i, to.End) is { } way)
            {
                var rest = to.After(i);
                to = to.Before(i);
                while (!rest.IsEmpty)
                {
                    if (MacroWords.WayAt(rest.Line, rest.Start, rest.End) is not { Name: "values only" or "formulas only" or "format only" or "turned" or "added" or "subtracted" or "multiplied" or "divided" or "without blanks" or "as links" } next || move)
                    {
                        Wrong(rest, "macro.unexpected", rest.Text);
                        return;
                    }
                    how = next.Name switch
                    {
                        "values only" => how with { What = PasteWhat.Values }, "formulas only" => how with { What = PasteWhat.Formulas }, "format only" => how with { What = PasteWhat.Formats }, "turned" => how with { Turned = true },
                        "added" => how with { Sum = PasteSum.Add }, "subtracted" => how with { Sum = PasteSum.Subtract }, "multiplied" => how with { Sum = PasteSum.Multiply }, "divided" => how with { Sum = PasteSum.Divide },
                        "without blanks" => how with { SkipBlanks = true }, _ => how with { Linked = true },
                    };
                    rest = rest.After(next.End);
                    if (!rest.IsEmpty && rest.Line[rest.Start] == ',')
                    {
                        rest = rest.After(rest.Start + 1);
                    }
                }
                break;
            }
        }
        var (x, y) = (Expression(c.Before(link.Start), "macro.needsPlace", whole), Expression(to, "macro.needsPlace", whole));
        if (x is not null && y is not null)
        {
            Emit(whole, r => r.Copy(x, y, move, how));
        }
    }

    /// <summary>A column of a list: its letters, its number, or what is written above it.</summary>
    private MacroExpression? Columns(Cut c, string missing)
    {
        // Letters alone mean a column, unless there is a variable called so.
        if (!c.IsEmpty && Find(c.Text) < 0 && A1.ReadCol(c.Text, out var index, out _) == c.Text.Length)
        {
            return new MacroExpression(new AreaNode(null, new Coord(0, true), new Coord(index, true), new Coord(A1.MaxRows - 1, true), new Coord(index, true), AreaShape.Cols), _line, c.Start, c.End - c.Start);
        }
        return Expression(c, missing);
    }

    private void Sort(Cut whole, Cut c)
    {
        if (c.Word("eszerint", "by") is not { } link)
        {
            Wrong(whole, "macro.needsWord", WordFor(["eszerint", "by"]));
            return;
        }
        var keys = new List<(MacroExpression Column, bool Descending)>();
        foreach (var part in Parts(c.After(link.End)))
        {
            var column = part;
            var descending = false;
            foreach (var i in part.Open().Where(i => i > part.Start && MacroWords.IsLetter(part.Line[i]) && !MacroWords.IsLetter(part.Line[i - 1])))
            {
                if (MacroWords.WayAt(part.Line, i, part.End) is { Name: "ascending" or "descending" } way && part.After(way.End).IsEmpty)
                {
                    (column, descending) = (part.Before(i), way.Name == "descending");
                    break;
                }
            }
            if (Columns(column, "macro.needsColumn") is not { } x)
            {
                return;
            }
            keys.Add((x, descending));
        }
        if (Expression(c.Before(link.Start), "macro.needsPlace", whole) is { } list)
        {
            Emit(whole, r => r.Sort(list, keys));
        }
    }

    /// <summary>What "and" joins.</summary>
    private static List<Cut> Parts(Cut c)
    {
        var parts = new List<Cut>();
        while (c.Word("es", "and") is { } and)
        {
            parts.Add(c.Before(and.Start));
            c = c.After(and.End);
        }
        parts.Add(c);
        return parts;
    }

    private void Filter(Cut whole, Cut c)
    {
        if (c.Word("ahol", "where") is not { } link)
        {
            Wrong(whole, "macro.needsWord", WordFor(["ahol", "where"]));
            return;
        }
        var rules = new List<(MacroExpression Column, string Operator, MacroExpression Value)>();
        foreach (var part in Parts(c.After(link.End)))
        {
            var at = part.Open().FirstOrDefault(i => part.Line[i] is '=' or '<' or '>', -1);
            if (at < 0)
            {
                Wrong(part.IsEmpty ? whole : part, "macro.needsComparison");
                return;
            }
            var sign = at + 1 < part.End && part.Line[at..(at + 2)] is "<>" or "<=" or ">=" ? part.Line[at..(at + 2)] : part.Line[at..(at + 1)];
            var (column, value) = (Columns(part.Before(at), "macro.needsColumn"), Expression(part.After(at + sign.Length), "macro.needsValue", whole));
            if (column is null || value is null)
            {
                return;
            }
            rules.Add((column, sign switch { "=" => "equal", "<>" => "notEqual", ">" => "greaterThan", ">=" => "greaterThanOrEqual", "<" => "lessThan", _ => "lessThanOrEqual" }, value));
        }
        if (Expression(c.Before(link.Start), "macro.needsPlace", whole) is { } list)
        {
            Emit(whole, r => r.Filter(list, rules));
        }
    }

    private void Look(Cut whole, Cut c)
    {
        // The place ends where the first word about the look begins.
        var at = -1;
        foreach (var i in c.Open())
        {
            if (i > c.Start && char.IsWhiteSpace(c.Line[i - 1]) && MacroWords.BeginsLook(c.Line, i, c.End))
            {
                at = i;
                break;
            }
        }
        if (at < 0)
        {
            // Said with the word that is not known, if there is one.
            var last = c.Text.LastIndexOf(' ');
            Wrong(last < 0 ? whole : c.After(c.Start + last), "macro.needsLook");
            return;
        }
        var look = new MacroLook();
        var rest = new Cut(c.Line, at, c.End);
        while (!rest.IsEmpty)
        {
            var comma = rest.Line.IndexOfAny([',', ';'], rest.Start, rest.End - rest.Start);
            var part = comma < 0 ? rest : rest.Before(comma);
            if (!MacroWords.TryLook(part.Text, look))
            {
                Wrong(part, "macro.lookUnknown", part.Text);
                return;
            }
            rest = comma < 0 ? rest.After(rest.End) : rest.After(comma + 1);
        }
        if (Expression(c.Before(at), "macro.needsPlace", whole) is { } x)
        {
            Emit(whole, r => r.Look(x, look));
        }
    }

    private void Size(Cut whole, Cut c, bool rows)
    {
        if (c.Equal() is not { } equal)
        {
            Wrong(whole, "macro.needsWord", "=");
            return;
        }
        var value = c.After(equal + 1);
        var place = rows ? Expression(c.Before(equal), "macro.needsRow", whole) : Columns(c.Before(equal), "macro.needsColumn");
        if (MacroWords.WayAt(value.Line, value.Start, value.End) is { Name: "automatic" } way && value.After(way.End).IsEmpty)
        {
            if (place is not null)
            {
                Emit(whole, r => r.Size(place, null, rows));
            }
            return;
        }
        if (Expression(value, "macro.needsNumber", whole) is { } x && place is not null)
        {
            Emit(whole, r => r.Size(place, x, rows));
        }
    }

    // ---- What is worked out ----

    /// <param name="c">Where it stands.</param>
    /// <param name="missing">What to say when there is nothing.</param>
    /// <param name="whole">Then the whole statement is marked.</param>
    private MacroExpression? Expression(Cut c, string missing = "macro.needsValue", Cut? whole = null)
    {
        if (c.IsEmpty)
        {
            Wrong(whole ?? new Cut(c.Line, 0, c.Line.Length), missing);
            return null;
        }
        Node node;
        try
        {
            node = Parser.Parse(c.Text, _syntax);
        }
        catch (FormulaException e)
        {
            var at = Math.Clamp(e.Position, 0, c.End - c.Start);
            if (SaysComma(c, at))
            {
                Wrong(c.Start + at, 1, "macro.comma");
            }
            else if (at < c.End - c.Start)
            {
                Wrong(c.Start + at, 1, "macro.formulaAt", c.Text[at..Math.Min(c.Text.Length, at + 12)]);
            }
            else
            {
                Wrong(c, "macro.formulaEnds");
            }
            return null;
        }
        var bound = MacroFence.BoundIn(node);
        FunctionInfo? wrong = null;
        if (Rewriter.Any(node, n => n is CallNode { Function: { } f } call && (call.Args.Count < f.Min || call.Args.Count > f.Max) && (wrong = f) is not null))
        {
            var name = language == "hu" ? wrong!.Hungarian : wrong!.Name;
            Wrong(Of(c, name, wrong.Name, wrong.Hungarian), "macro.arguments", name, wrong.Min == wrong.Max ? $"{wrong.Min}" : wrong.Max >= 100 ? $"{wrong.Min}…" : $"{wrong.Min}–{wrong.Max}");
            return null;
        }
        if (MacroFence.Find(node, book, null, name => Find(name) >= 0) is { } barrier)
        {
            var close = barrier.Key == "macro.functionUnknown" ? Nearest(barrier.What) : null;
            Wrong(Of(c, barrier.What), close is null ? barrier.Key : "macro.functionPerhaps", (close ?? barrier.Inner) is { } more ? [barrier.What, more] : [barrier.What]);
            return null;
        }
        // A name nobody has given a meaning to.
        string? unknown = null;
        if (Rewriter.Any(node, n => n is NameNode { Sheet: null } x && !bound.Contains(x.Name) && Find(x.Name) < 0 && book.FindTable(x.Name) is null && !book.Names.Any(d => string.Equals(d.Name, x.Name, StringComparison.OrdinalIgnoreCase)) && (unknown = x.Name) is not null))
        {
            var near = _variables.Skip(2).Select(v => (Name: v, Far: Distance(MacroWords.Fold(v), MacroWords.Fold(unknown!)))).Where(v => v.Far <= Math.Max(1, unknown!.Length / 4)).OrderBy(v => v.Far).FirstOrDefault().Name;
            Wrong(Of(c, unknown!), near is null ? "macro.noName" : "macro.noNamePerhaps", near is null ? [unknown!] : [unknown!, near]);
            return null;
        }
        var sheets = new List<string>();
        var reads = false;
        var formats = false;
        Rewriter.Any(node, n =>
        {
            if ((n is AreaNode a ? a.Sheet : n is PlaceNode p ? p.Sheet : n is NameNode m ? m.Sheet : null) is { } spec)
            {
                sheets.Add(spec.Name);
                if (spec.Last is { } last)
                {
                    sheets.Add(last);
                }
            }
            // A variable may stand for cells, or for a function that reads them.
            reads |= n is AreaNode or PlaceNode or OnSheetNode or NameNode or TableNode or SpillNode or CallNode { Function: null or { ReturnsReference: true } };
            formats |= n is AreaNode or PlaceNode or OnSheetNode or NameNode or TableNode or CallNode;
            return false;
        });
        return new MacroExpression(node, _line, c.Start, c.End - c.Start) { Bound = bound, Sheets = [.. sheets.Distinct(StringComparer.OrdinalIgnoreCase)], ReadsCells = reads, MayHaveFormat = formats };
    }

    /// <summary>In Hungarian values are divided by semicolons: "SZUM(A1, B1)" fails at the comma.</summary>
    private bool SaysComma(Cut c, int position) => language == "hu" && c.Text[..Math.Min(c.Text.Length, position + 1)].TrimEnd() is [.., ','];

    /// <summary>Where one of these words stands in a part of a line; the whole of it when it is not found.</summary>
    private static Cut Of(Cut c, params string[] words)
    {
        foreach (var word in words)
        {
            for (var at = c.Line.IndexOf(word, c.Start, c.End - c.Start, StringComparison.OrdinalIgnoreCase); at >= 0; at = at + 1 < c.End ? c.Line.IndexOf(word, at + 1, c.End - at - 1, StringComparison.OrdinalIgnoreCase) : -1)
            {
                if ((at == 0 || !MacroWords.IsLetter(c.Line[at - 1])) && (at + word.Length >= c.Line.Length || !MacroWords.IsLetter(c.Line[at + word.Length])))
                {
                    return new Cut(c.Line, at, at + word.Length);
                }
            }
        }
        return c;
    }

    /// <summary>The function somebody may have meant.</summary>
    private string? Nearest(string name)
    {
        if (name.Length < 3)
        {
            return null;
        }
        var folded = MacroWords.Fold(name);
        return FunctionTable.All.Concat(MacroFunctions.All).Select(f => language == "hu" ? f.Hungarian : f.Name).Select(n => (Name: n, Far: Distance(MacroWords.Fold(n), folded)))
            .Where(n => n.Far <= Math.Max(1, name.Length / 4)).OrderBy(n => n.Far).ThenBy(n => n.Name, StringComparer.Ordinal).FirstOrDefault().Name;
    }

    /// <summary>How many letters are different.</summary>
    private static int Distance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 3 || a.Length > 100)
        {
            return int.MaxValue;
        }
        var before = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var now = new int[b.Length + 1];
            now[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                now[j] = Math.Min(Math.Min(now[j - 1], before[j]) + 1, before[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }
            before = now;
        }
        return before[b.Length];
    }
}
