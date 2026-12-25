// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Model;
using Meaning = Matrix.Sheets.Vba.VbaWords.Meaning;

namespace Matrix.Sheets.Vba;

/// <summary>
/// Goes through the texts twice: first for the names they define, then for what they call. A name the author has given to a
/// variable or a procedure of their own hides a call of the same name only where it really does.
/// </summary>
internal sealed class VbaAnalyzer(VbaProject? project, IReadOnlyList<VbaStarts.Named> named, int oldSheets)
{
    // More names than these are not kept. Nobody writes so many; a hostile file must not fill the memory with them.
    private const int MaxNames = 200_000;
    private const int MaxUnknown = 5_000;
    private const int MaxJoined = 20_000;

    /// <summary>A procedure, or the lines of a module outside of all of them (Index -1).</summary>
    private sealed class Room
    {
        public required VbaModule Module { get; init; }

        public VbaProcedure? Procedure { get; init; }

        public HashSet<string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The texts that have a name here; null when it is not certain which text that is.</summary>
        public Dictionary<string, string?> Constants { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>It stands between "#If" and "#End If", so it may not be there at all.</summary>
        public bool IsUncertain { get; init; }

        /// <summary>It is no procedure but stands for several.</summary>
        public bool IsGroup { get; init; }

        /// <summary>The procedures it names.</summary>
        public HashSet<Room> Calls { get; } = [];

        /// <summary>Names it has been looked for already.</summary>
        public HashSet<string> Named { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<VbaFinding> Outside { get; } = [];

        public HashSet<VbaAct> Inside { get; } = [];
    }

    /// <summary>
    /// The procedures of one name. A call of the name leads to one room that leads to all of them: with thousands of the same name
    /// there would otherwise be thousands of ways from each of their calls.
    /// </summary>
    private sealed class Namesakes
    {
        /// <summary>For each module with such a procedure the first one in it.</summary>
        public Dictionary<VbaModule, Room> First { get; } = [];

        /// <summary>Those in a module.</summary>
        public Dictionary<VbaModule, Room> Here { get; } = [];

        public Room? All { get; private set; }

        private readonly HashSet<VbaModule> _certain = [];
        private bool _isPublic;

        public void Add(Room room)
        {
            First.TryAdd(room.Module, room);
            Here[room.Module] = Both(Here.GetValueOrDefault(room.Module), room);
            All = Both(All, room);
            if (!room.IsUncertain)
            {
                _certain.Add(room.Module);
                _isPublic |= room.Module.Kind == VbaModuleKind.Standard && room.Procedure is { IsPrivate: false };
            }
        }

        /// <summary>One in the module of the caller, or one that every module sees.</summary>
        public bool IsSeenFrom(VbaModule module) => _isPublic || _certain.Contains(module);

        private static Room Both(Room? before, Room one)
        {
            if (before is null)
            {
                return one;
            }
            var all = before.IsGroup ? before : new Room { Module = one.Module, IsGroup = true };
            all.Calls.Add(one);
            if (all != before)
            {
                all.Calls.Add(before);
            }
            return all;
        }
    }

    private readonly StringComparer _same = StringComparer.OrdinalIgnoreCase;
    private readonly List<VbaFinding> _findings = [];
    private readonly Dictionary<VbaAct, int> _counts = [];
    private readonly Dictionary<string, int> _unknown = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Forms.VbaForm, HashSet<string>> _controls = [];

    /// <summary>Everything the project gives a name to, wherever it is.</summary>
    private readonly HashSet<string> _own = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Namesakes> _procedures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Classes and windows: what names one may run anything in it.</summary>
    private readonly Dictionary<string, Room> _living = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The texts whose names every module sees; null when there are several of one name.</summary>
    private readonly Dictionary<string, string?> _constants = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Meaning> _fromWindows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<VbaModule, List<Room>> _rooms = [];
    private int _names;
    private int _joined;

    /// <summary>How many "#If" are open. What is defined in there hides nothing: it may never be there.</summary>
    private int _maybe;
    private (int All, int Known) _statements;

    // Where the second round is.
    private Room _outside = null!;
    private Room _now = null!;
    private List<VbaToken> _t = [];
    private bool _isKnown;
    private int _oddLetters;
    private int _firstOdd;

    public VbaReport Report()
    {
        var starts = new List<VbaStart>();
        if (project is not null)
        {
            foreach (var m in project.Modules)
            {
                Collect(m);
            }
            foreach (var m in project.Modules)
            {
                Look(m);
                LookAtLines(m);
            }
            starts = Starts();
            FollowStarts(starts);
            foreach (var other in project.OtherProjects)
            {
                var isFar = other.StartsWith("http", StringComparison.OrdinalIgnoreCase) || other.StartsWith(@"\\", StringComparison.Ordinal) || other.StartsWith("//", StringComparison.Ordinal);
                Add(new VbaFinding(VbaAct.Macros, isFar ? VbaWeight.Suspicious : VbaWeight.Mild, isFar ? VbaReason.OutsideTemplate : VbaReason.None, Short(other), null, null, 0));
            }
            foreach (var name in project.OnlyTranslated)
            {
                Add(new VbaFinding(VbaAct.Hidden, VbaWeight.Suspicious, VbaReason.Compiled, name, null, null, 0));
            }
        }
        if (_joined > VbaProject.MaxBytes)
        {
            // So much is put together that the rest was not followed any more.
            Add(new VbaFinding(VbaAct.Hidden, VbaWeight.Suspicious, VbaReason.InPieces, "&", null, null, 0));
        }
        if (oldSheets > 0)
        {
            Add(new VbaFinding(VbaAct.Macros, VbaWeight.Suspicious, VbaReason.OldSheets, oldSheets.ToString(CultureInfo.InvariantCulture), null, null, 0));
        }
        return new VbaReport
        {
            Project = project, Findings = _findings, Counts = _counts, Starts = starts, Statements = _statements, OldSheets = oldSheets,
            Unknown = [.. _unknown.OrderByDescending(u => u.Value).ThenBy(u => u.Key, StringComparer.OrdinalIgnoreCase).Select(u => u.Key).Take(200)],
        };
    }

    // ---- The first round: names ----

    private void Name(Room where, string name)
    {
        if (_names >= MaxNames)
        {
            return;
        }
        _own.Add(name);
        if (_maybe > 0)
        {
            // It may be there or not. So it hides nothing, and which text a name of the same letters stands for is not certain either.
            _names += where.Constants.TryAdd(name, null) ? 1 : 0;
            where.Constants[name] = null;
        }
        else
        {
            _names += where.Names.Add(name) ? 1 : 0;
        }
    }

    /// <summary>Only something else can begin like this: the list before it is over, even if its end was not found where "#If" leaves things out.</summary>
    private static bool EndsList(List<VbaToken> t) => VbaWords.BeginsDeclaration(t[0]) && !(t.Count > 1 && (t[1].Is("as") || t[1].IsSign('(')));

    /// <summary>The end of a procedure. One between "#If" and "#End If" may not be there.</summary>
    private bool EndsProcedure(List<VbaToken> t) => _maybe == 0 && (t[1].Is("sub") || t[1].Is("function") || t[1].Is("property"));

    private void Conditional(List<VbaToken> t)
    {
        if (t.Count > 1 && t[0].IsSign('#'))
        {
            _maybe = Math.Max(0, _maybe + (t[1].Is("if") ? 1 : t[1].Is("end") ? -1 : 0));
        }
    }

    private void Collect(VbaModule m)
    {
        var outside = new Room { Module = m };
        var (rooms, now) = (new List<Room> { outside }, outside);
        (_outside, _now, _maybe) = (outside, outside, 0);
        _rooms[m] = rooms;
        if (_names < MaxNames)
        {
            _own.Add(m.Name);
        }
        var (lexer, inList, isType) = (new VbaLexer(m.Text), false, false);
        while (lexer.Next())
        {
            var t = lexer.Tokens;
            if (t[0].IsSign('#'))
            {
                Conditional(t);
                continue;
            }
            inList &= !EndsList(t);
            if (VbaProject.Begins(t) is { } begins)
            {
                inList = false;
                var before = now;
                // The list of the module says the same in the same order, but may be cut short.
                var index = rooms.Count - 1;
                now = index < m.Procedures.Count ? new Room { Module = m, Procedure = m.Procedures[index], IsUncertain = _maybe > 0 } : outside;
                _now = now;
                if (now != outside)
                {
                    rooms.Add(now);
                    var name = t[begins.Name].Text;
                    if (!_procedures.TryGetValue(name, out var same))
                    {
                        _procedures[name] = same = new Namesakes();
                    }
                    same.Add(now);
                    _own.Add(name);
                    if (before != outside)
                    {
                        // The one before it has no certain end, so what is in this one may belong to it.
                        before.Calls.Add(now);
                    }
                }
                Names(t, begins.Name + 2, now);
                continue;
            }
            if (t.Count == 2 && t[0].Is("end"))
            {
                inList = false;
                _now = now = EndsProcedure(t) ? outside : now;
                continue;
            }
            if (inList)
            {
                // The values of an enumeration are names of their own, the parts of a type only stand behind a dot.
                if (!isType)
                {
                    Name(outside, t[0].Text);
                }
                else if (_names < MaxNames && _own.Add(t[0].Text))
                {
                    _names++;
                }
                continue;
            }
            var i = 0;
            while (i < t.Count && (t[i].Is("public") || t[i].Is("private") || t[i].Is("global") || t[i].Is("friend")))
            {
                i++;
            }
            if (i >= t.Count)
            {
                continue;
            }
            if (t[i].Is("declare"))
            {
                Declared(t, i, outside);
            }
            else if ((t[i].Is("enum") || t[i].Is("type")) && i + 1 < t.Count && t[i + 1].Kind == VbaTokenKind.Word)
            {
                NameOfKind(outside, t[i + 1].Text);
                (inList, isType) = (true, t[i].Is("type"));
            }
            else if (t[i].Is("event") && i + 1 < t.Count)
            {
                NameOfKind(outside, t[i + 1].Text);
            }
            else if (t[i].Is("const"))
            {
                // Other modules see only what is public, and only that of an ordinary module.
                Constants(t, i + 1, now, now == outside && m.Kind == VbaModuleKind.Standard && (t[0].Is("public") || t[0].Is("global")));
            }
            else if (i > 0 || t[0].Is("dim") || t[0].Is("static") || t[0].Is("redim"))
            {
                Names(t, i > 0 ? i : 1, now);
            }
            else
            {
                // Without "Option Explicit" a variable is made by using it.
                var at = t[0].Is("set") || t[0].Is("let") || t[0].Is("for") ? 1 : 0;
                at += at == 1 && t.Count > 1 && t[1].Is("each") ? 1 : 0;
                if (at + 1 < t.Count && t[at].Kind == VbaTokenKind.Word && (t[at + 1].IsSign('=') || t[at + 1].Is("in")) && !VbaWords.IsCall(t[at].Text))
                {
                    Name(now, t[at].Text);
                }
            }
        }
        if (m.Kind is VbaModuleKind.Class or VbaModuleKind.Form)
        {
            var all = new Room { Module = m };
            all.Calls.UnionWith(rooms);
            _living.TryAdd(m.Name, all);
        }
    }

    /// <summary>"a As Long, b(1 To 5), c": the word at the beginning and those after the commas.</summary>
    private void Names(List<VbaToken> t, int from, Room where)
    {
        var (depth, expected) = (0, true);
        for (var i = from; i < t.Count; i++)
        {
            if (t[i].IsSign('('))
            {
                depth++;
            }
            else if (t[i].IsSign(')'))
            {
                depth--;
            }
            else if (t[i].IsSign(',') && depth == 0)
            {
                expected = true;
            }
            else if (expected && t[i].Kind is VbaTokenKind.Word or VbaTokenKind.Bracket)
            {
                if (!(t[i].Is("byval") || t[i].Is("byref") || t[i].Is("optional") || t[i].Is("paramarray") || t[i].Is("withevents") || t[i].Is("preserve") || t[i].Is("static")))
                {
                    Name(where, t[i].Text);
                    expected = false;
                }
            }
        }
    }

    private void NameOfKind(Room where, string name)
    {
        if (VbaWords.IsHidden(name))
        {
            Name(where, name);
        }
    }

    private void Constants(List<VbaToken> t, int from, Room where, bool isPublic)
    {
        Names(t, from, where);
        for (var i = from; i < t.Count; i++)
        {
            if (t[i].IsSign('=') && i + 1 < t.Count)
            {
                var name = i - 2 > from && t[i - 2].Is("as") ? i - 3 : i - 1;
                var value = Joined(t, i + 1);
                if (name >= from && _names < MaxNames)
                {
                    var said = value.IsAll && _maybe == 0 ? value.Text : null;
                    Keep(where.Constants, t[name].Text, said);
                    if (isPublic)
                    {
                        Keep(_constants, t[name].Text, said);
                    }
                }
                i = Math.Max(i, value.End - 1);
            }
        }
    }

    private static void Keep(Dictionary<string, string?> all, string name, string? text)
    {
        if (!all.TryAdd(name, text) && all[name] != text)
        {
            all[name] = null;
        }
    }

    /// <summary>The text a name stands for, seen from where we are; null when that is not certain.</summary>
    private string? Constant(string name)
    {
        if (_names >= MaxNames)
        {
            // Not all of the names are known.
            return null;
        }
        if (_now.Constants.TryGetValue(name, out var text))
        {
            return text;
        }
        if (_now != _outside)
        {
            // A variable of the same name here is something else.
            if (_now.Names.Contains(name))
            {
                return null;
            }
            if (_outside.Constants.TryGetValue(name, out text))
            {
                return text;
            }
        }
        return _outside.Names.Contains(name) ? null : _constants.GetValueOrDefault(name);
    }

    /// <summary>"Declare Function Name Lib "x" Alias "y"": a function of Windows gets a name in the project.</summary>
    private void Declared(List<VbaToken> t, int at, Room outside)
    {
        var i = at + 1;
        while (i < t.Count && (t[i].Is("ptrsafe") || t[i].Is("function") || t[i].Is("sub")))
        {
            i++;
        }
        if (i >= t.Count)
        {
            return;
        }
        var name = t[i].Text;
        string? alias = null;
        for (var k = i; k + 1 < t.Count; k++)
        {
            alias ??= t[k].Is("alias") && t[k + 1].Kind == VbaTokenKind.Text ? t[k + 1].Text : null;
        }
        Name(outside, name);
        var meaning = alias is not null && alias.StartsWith('#') ? new Meaning(VbaAct.Windows, VbaWeight.Suspicious, VbaReason.InPieces) : OfWindows(alias ?? name) ?? OfWindows(name) ?? new Meaning(VbaAct.Windows, VbaWeight.Outside);
        _fromWindows[name] = meaning;
    }

    private static Meaning? OfWindows(string name)
    {
        name = name.Trim();
        return VbaWords.Windows.TryGetValue(name, out var m) || name.Length > 1 && name[^1] is 'A' or 'W' && VbaWords.Windows.TryGetValue(name[..^1], out m) ? m : null;
    }

    // ---- Texts that are put together from pieces ----

    private readonly record struct Join(string Text, int Parts, int From, int End, bool IsAll);

    /// <summary>"WScr" &amp; "ipt." &amp; Chr(83) …: what comes of it, as far as it does not depend on anything that is only known when it runs.</summary>
    private Join Joined(List<VbaToken> t, int from, int depth = 0)
    {
        // Nearly always it is one text, or none at all: only for more of them something is put together.
        StringBuilder? made = null;
        var (first, length) = ("", 0);
        var (at, parts) = (from, 0);
        var isAll = false;
        while (at < t.Count && One(t, at, depth) is { } one && length + one.Text.Length <= MaxJoined && _joined <= VbaProject.MaxBytes)
        {
            if (parts == 0)
            {
                first = one.Text;
            }
            else
            {
                (made ??= new StringBuilder(first)).Append(one.Text);
            }
            length += one.Text.Length;
            _joined += one.Text.Length;
            parts++;
            at = one.End;
            if (!(at + 1 < t.Count && (t[at].IsSign('&') || t[at].IsSign('+'))))
            {
                isAll = true;
                break;
            }
            at++;
        }
        return new Join(made?.ToString() ?? first, parts, from, at, isAll);
    }

    private (string Text, int End)? One(List<VbaToken> t, int at, int depth)
    {
        var token = t[at];
        if (token.Kind == VbaTokenKind.Text)
        {
            return (token.Text, at + 1);
        }
        if (depth > 20)
        {
            return null;
        }
        if (token.IsSign('('))
        {
            return Joined(t, at + 1, depth + 1) is { IsAll: true } inner && inner.End < t.Count && t[inner.End].IsSign(')') ? (inner.Text, inner.End + 1) : null;
        }
        if (token.Kind != VbaTokenKind.Word)
        {
            return null;
        }
        var isCall = at + 2 < t.Count && t[at + 1].IsSign('(');
        if (isCall && (token.Is("chr") || token.Is("chrw") || token.Is("chrb")))
        {
            return Number(t, at + 2) is { } n && n.End < t.Count && t[n.End].IsSign(')') ? (n.Value is > 0 and < 0xD800 ? ((char)n.Value).ToString() : "", n.End + 1) : null;
        }
        if (isCall && token.Is("strreverse"))
        {
            if (Joined(t, at + 2, depth + 1) is not { IsAll: true } inner || inner.End >= t.Count || !t[inner.End].IsSign(')'))
            {
                return null;
            }
            var letters = inner.Text.ToCharArray();
            Array.Reverse(letters);
            return (new string(letters), inner.End + 1);
        }
        if (isCall)
        {
            return null;
        }
        return token.Is("vbnullstring") ? ("", at + 1) : token.Is("vbcrlf") || token.Is("vbnewline") || token.Is("vblf") || token.Is("vbcr") ? ("\n", at + 1) : token.Is("vbtab") ? ("\t", at + 1)
            : Constant(token.Text) is { } value ? (value, at + 1) : null;
    }

    /// <summary>A number, or a few of them added up, as in Chr(60 + 5).</summary>
    private static (int Value, int End)? Number(List<VbaToken> t, int at)
    {
        long sum = 0;
        var sign = 1;
        for (var i = at; i < t.Count; i += 2)
        {
            if (t[i].IsSign('-'))
            {
                sign = -sign;
                i++;
            }
            if (i >= t.Count || t[i].Kind != VbaTokenKind.Number || NumberOf(t[i].Text) is not { } n)
            {
                return null;
            }
            sum += sign * n;
            if (i + 1 >= t.Count || !(t[i + 1].IsSign('+') || t[i + 1].IsSign('-')))
            {
                return Math.Abs(sum) < 100_000 ? ((int)sum, i + 1) : null;
            }
            sign = t[i + 1].IsSign('-') ? -1 : 1;
        }
        return null;
    }

    private static long? NumberOf(string text) => text.StartsWith('&')
        ? long.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex) && Math.Abs(hex) < int.MaxValue ? hex : null
        : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && Math.Abs(d) < int.MaxValue ? (long)d : null;

    // ---- The second round: what is called ----

    private void Look(VbaModule m)
    {
        var rooms = _rooms[m];
        _outside = _now = rooms[0];
        (_oddLetters, _firstOdd, _maybe) = (0, 0, 0);
        var (lexer, next, inList) = (new VbaLexer(m.Text), 1, false);
        _t = lexer.Tokens;
        while (lexer.Next())
        {
            _isKnown = true;
            inList &= !EndsList(_t);
            if (VbaProject.Begins(_t) is { })
            {
                _now = next < rooms.Count ? rooms[next++] : _outside;
                inList = false;
            }
            else if (_t.Count == 2 && _t[0].Is("end"))
            {
                inList = false;
                _now = EndsProcedure(_t) ? _outside : _now;
            }
            else if (_t[0].IsSign('#'))
            {
                Conditional(_t);
                continue;
            }
            else if (_t[0].Is("option") || _t[0].Is("attribute") || _t[0].Is("implements"))
            {
                continue;
            }
            else if (_now == _outside && _t.Take(2).Any(x => x.Is("enum") || x.Is("type")))
            {
                inList = true;
            }
            else if (!inList)
            {
                Statement(lexer.IsLabel);
            }
            _statements.All++;
            _statements.Known += _isKnown ? 1 : 0;
        }
        if (_oddLetters >= 20)
        {
            _now = _outside;
            Found(new Meaning(VbaAct.Hidden, VbaWeight.Suspicious, VbaReason.InPieces), "Chr", _firstOdd);
        }
    }

    private void Found(Meaning meaning, string what, int line)
    {
        _counts[meaning.Act] = _counts.GetValueOrDefault(meaning.Act) + 1;
        if (meaning.Weight == VbaWeight.Inside)
        {
            if (_now.Inside.Add(meaning.Act))
            {
                Add(new VbaFinding(meaning.Act, meaning.Weight, meaning.Reason, Short(what), _now.Module, _now.Procedure, line), counted: true);
            }
            return;
        }
        var finding = new VbaFinding(meaning.Act, meaning.Weight, meaning.Reason, Short(what), _now.Module, _now.Procedure, line);
        // The same thing twice in a line is said once.
        if (_now.Outside.Count < VbaReport.MaxFindings && !_now.Outside.TakeLast(8).Contains(finding))
        {
            _now.Outside.Add(finding);
            Add(finding, counted: true);
        }
    }

    private void Add(VbaFinding finding, bool counted = false)
    {
        if (!counted)
        {
            _counts[finding.Act] = _counts.GetValueOrDefault(finding.Act) + 1;
        }
        // Something suspicious is never left out because there is so much else.
        if (_findings.Count < VbaReport.MaxFindings || finding.Weight == VbaWeight.Suspicious && _findings.Count < VbaReport.MaxFindings * 2)
        {
            _findings.Add(finding);
        }
    }

    private static string Short(string text)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        return text.Length > 120 ? text[..120] + "…" : text;
    }

    /// <summary>The author has given this name to something of their own that is meant here.</summary>
    private bool IsOwn(string name) => _now.Names.Contains(name) || _outside.Names.Contains(name) || _procedures.TryGetValue(name, out var same) && same.IsSeenFrom(_now.Module);

    private void Unknown(string name)
    {
        if (_now.Module.Form is { } form)
        {
            // What stands on the window is known by its name. That it could hide a call is another matter: this is only asked when there is none.
            if (!_controls.TryGetValue(form, out var names))
            {
                _controls[form] = names = form.Window.All.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
            if (names.Contains(name))
            {
                return;
            }
        }
        _isKnown = false;
        if (_unknown.TryGetValue(name, out var n))
        {
            _unknown[name] = n + 1;
        }
        else if (_unknown.Count < MaxUnknown)
        {
            _unknown[Short(name)] = 1;
        }
    }

    private bool Is(int at, string word) => at >= 0 && at < _t.Count && _t[at].Is(word);

    private bool IsSign(int at, char sign) => at >= 0 && at < _t.Count && _t[at].IsSign(sign);

    /// <summary>A statement begins here: at the beginning, after the number of the line, or after "Then" and "Else".</summary>
    private bool IsFirst(int at) => at == 0 || at == 1 && _t[0].Kind == VbaTokenKind.Number || Is(at - 1, "then") || Is(at - 1, "else");

    /// <summary>Where a word follows, -1 for nowhere near.</summary>
    private int Later(int from, string word)
    {
        for (var i = from + 1; i < _t.Count && i < from + 200; i++)
        {
            if (_t[i].Is(word))
            {
                return i;
            }
        }
        return -1;
    }

    private void Statement(bool isLabel)
    {
        if (isLabel && _t.Count == 1)
        {
            return;
        }
        var declared = Enumerable.Range(0, Math.Min(2, _t.Count)).FirstOrDefault(i => _t[i].Is("declare"), -1);
        if (declared >= 0)
        {
            var name = _t.Skip(declared + 1).FirstOrDefault(x => x.Kind == VbaTokenKind.Word && !x.Is("ptrsafe") && !x.Is("function") && !x.Is("sub")).Text;
            if (name is not null && _fromWindows.TryGetValue(name, out var meaning))
            {
                Found(meaning, _t.FindIndex(x => x.Is("alias")) is > 0 and var alias && alias + 1 < _t.Count ? $"{name} ({_t[alias + 1].Text})" : name, _t[0].Line);
            }
            return;
        }
        var (numbers, joinedTo) = (0, 0);
        for (var i = 0; i < _t.Count; i++)
        {
            var token = _t[i];
            if (i >= joinedTo && (token.Kind == VbaTokenKind.Text || token.Kind == VbaTokenKind.Word && !IsSign(i - 1, '.')) && Joined(_t, i) is { Parts: > 0 } text)
            {
                LookAtText(text, token.Line);
                joinedTo = text.End;
            }
            switch (token.Kind)
            {
                case VbaTokenKind.Text:
                    // A macro can also be named in a text: Application.Run "Macro1".
                    if (token.Text.Length is > 0 and < 200 && VbaStarts.NameOf(token.Text) is { } called)
                    {
                        Calls(called.Contains('.') ? called[(called.LastIndexOf('.') + 1)..] : called);
                    }
                    break;
                case VbaTokenKind.Number:
                    numbers += NumberOf(token.Text) is >= 0 and <= 255 ? 1 : 0;
                    break;
                case VbaTokenKind.Bracket when !IsOwn(token.Text) && !VbaWords.Free.ContainsKey(token.Text) && !VbaWords.IsCall(token.Text):
                    // A macro may be called like a cell.
                    Calls(token.Text);
                    Found(new Meaning(VbaAct.Cells, VbaWeight.Inside), token.Text, token.Line);
                    break;
                case VbaTokenKind.Bracket or VbaTokenKind.Word:
                    Word(i, token);
                    break;
            }
        }
        if (numbers >= 100)
        {
            Found(new Meaning(VbaAct.Hidden, VbaWeight.Suspicious, VbaReason.Packed), _t[0].Text + "…", _t[0].Line);
        }
    }

    private void Calls(string name)
    {
        if (_now.Named.Add(name) && _procedures.TryGetValue(name, out var same))
        {
            // Of several with the same name the one in this module is meant; without one there, any of them.
            _now.Calls.Add(same.Here.GetValueOrDefault(_now.Module) ?? same.All!);
        }
    }

    private void Word(int i, VbaToken token)
    {
        var name = token.Text;
        if (i + 1 < _t.Count && _t[i + 1].Text == ":=")
        {
            return;
        }
        var isMember = IsSign(i - 1, '.') || IsSign(i - 1, '!');
        var before = isMember && i >= 2 && _t[i - 2].Kind == VbaTokenKind.Word ? _t[i - 2].Text : "";
        // "VBA.Shell" is "Shell", whatever else is called so.
        var isPlain = !isMember || _same.Equals(before, "vba") || _same.Equals(before, "interaction") || _same.Equals(before, "filesystem");
        if (!isMember && (Is(i - 1, "as") || Is(i - 1, "new")))
        {
            Kind(i, token);
            return;
        }
        if (Is(i - 1, "goto") || Is(i - 1, "gosub") || Is(i - 1, "resume"))
        {
            return;
        }
        if (isPlain && (isMember || !IsOwn(name)))
        {
            if (_same.Equals(token.Text, "createobject") || _same.Equals(token.Text, "getobject"))
            {
                Asked(i, token);
                return;
            }
            if (Is(i, "open") && IsFirst(i) && !IsSign(i + 1, '='))
            {
                var reads = Later(i, "for") is > 0 and var mode && Is(mode + 1, "input");
                Found(new Meaning(VbaAct.Files, reads ? VbaWeight.Mild : VbaWeight.Outside), "Open " + (Joined(_t, i + 1) is { Parts: > 0 } path ? path.Text : ""), token.Line);
                return;
            }
            if (Is(i, "name") && IsFirst(i) && i + 1 < _t.Count && !IsSign(i + 1, '=') && !IsSign(i + 1, '.') && Later(i, "as") > i + 1)
            {
                Found(new Meaning(VbaAct.Files, VbaWeight.Outside), "Name … As …", token.Line);
                return;
            }
            if (Is(i, "chr") || Is(i, "chrw") || Is(i, "chrb"))
            {
                if (IsSign(i + 1, '(') && Number(_t, i + 2) is { Value: not (9 or 10 or 13 or 32 or 34 or 39 or 44 or 59 or 160) })
                {
                    _firstOdd = _oddLetters++ == 0 ? token.Line : _firstOdd;
                }
                return;
            }
            if (Is(i, "run"))
            {
                Runs(i);
                return;
            }
            if (VbaWords.Free.TryGetValue(name, out var meaning) && !(IsSign(i + 1, '=') && IsFirst(i) && meaning.Weight != VbaWeight.Inside))
            {
                Found(meaning, Said(i), token.Line);
                return;
            }
        }
        if (isMember)
        {
            Member(i, token, before);
            return;
        }
        Calls(name);
        if (_fromWindows.TryGetValue(name, out var windows) && windows.Weight >= VbaWeight.Outside && !_now.Names.Contains(name))
        {
            Found(windows, Said(i), token.Line);
        }
        if (_living.TryGetValue(name, out var all) && !_now.Names.Contains(name))
        {
            _now.Calls.Add(all);
        }
        if (!_own.Contains(name) && !VbaWords.Knows(name) && (IsSign(i + 1, '(') || IsSign(i + 1, '.') || IsFirst(i) && !IsSign(i + 1, '=') || Is(i - 1, "call")))
        {
            Unknown(name);
        }
    }

    /// <summary>The call with the beginning of what it is given, as it is written.</summary>
    private string Said(int i)
    {
        var at = IsSign(i + 1, '(') ? i + 2 : i + 1;
        return at < _t.Count && Joined(_t, at) is { Parts: > 0, Text.Length: > 0 } text ? $"{_t[i].Text} \"{text.Text}\"" : _t[i].Text;
    }

    /// <summary>A kind of thing: "As New FileSystemObject", "New Outlook.Application".</summary>
    private void Kind(int i, VbaToken token)
    {
        if (Is(i, "new"))
        {
            return;
        }
        var second = IsSign(i + 1, '.') && i + 2 < _t.Count ? _t[i + 2].Text : null;
        var name = second is null ? token.Text : token.Text + "." + second;
        var asked = VbaWords.Classes.GetValueOrDefault(second ?? token.Text) ?? (second is null ? null : name.ToLowerInvariant() switch
        {
            "shell32.shell" => "shell.application",
            { } n when n.StartsWith("excel.", StringComparison.Ordinal) && n != "excel.application" => null,
            { } n when n.StartsWith("adodb.", StringComparison.Ordinal) || n.StartsWith("dao.", StringComparison.Ordinal) || n.StartsWith("msxml2.", StringComparison.Ordinal) || n.StartsWith("winhttp.", StringComparison.Ordinal)
                || n.StartsWith("scripting.", StringComparison.Ordinal) || n.EndsWith(".application", StringComparison.Ordinal) => n,
            _ => null,
        });
        if (asked is not null)
        {
            if (VbaWords.ObjectOf(asked) is { } meaning)
            {
                Found(meaning, name, token.Line);
            }
            return;
        }
        Calls(token.Text);
        if (_living.TryGetValue(token.Text, out var all))
        {
            _now.Calls.Add(all);
        }
        if (second is null && !_own.Contains(name) && !VbaWords.Knows(name))
        {
            Unknown(name);
        }
    }

    /// <summary>CreateObject and GetObject: another program, or a part of Windows, by its name.</summary>
    private void Asked(int i, VbaToken token)
    {
        var at = IsSign(i + 1, '(') ? i + 2 : i + 1;
        at += IsSign(at, ',') ? 1 : 0;
        if (at < _t.Count && Joined(_t, at) is { IsAll: true, Text.Length: > 0 } text)
        {
            if (VbaWords.ObjectOf(text.Text) is { } meaning)
            {
                Found(meaning, text.Text, token.Line);
            }
            return;
        }
        var opens = token.Is("getobject");
        Found(new Meaning(VbaAct.Programs, opens ? VbaWeight.Outside : VbaWeight.Suspicious, opens ? VbaReason.None : VbaReason.UnseenProgram), token.Text, token.Line);
    }

    /// <summary>Application.Run: a macro of this workbook is no news, another one is.</summary>
    private void Runs(int i)
    {
        var token = _t[i];
        var at = IsSign(i + 1, '(') ? i + 2 : i + 1;
        var text = at < _t.Count && _t[at].Kind == VbaTokenKind.Text && !IsSign(at + 1, '&') ? _t[at].Text : null;
        if (text is null || VbaStarts.NameOf(text) is not { } name || !_procedures.ContainsKey(name[(name.LastIndexOf('.') + 1)..]))
        {
            Found(new Meaning(VbaAct.Macros, VbaWeight.Mild), text is null ? token.Text : $"{token.Text} \"{text}\"", token.Line);
        }
    }

    private void Member(int i, VbaToken token, string before)
    {
        var name = token.Text;
        bool After(params ReadOnlySpan<string> names)
        {
            foreach (var n in names)
            {
                if (_same.Equals(before, n))
                {
                    return true;
                }
            }
            return false;
        }
        if (_procedures.ContainsKey(name))
        {
            Calls(name);
        }
        if (Is(i, "run"))
        {
            if (After("application") || before.Length == 0 && IsSign(i - 1, '.') && i == 1)
            {
                Runs(i);
            }
            else if (!_own.Contains(name))
            {
                Found(new Meaning(VbaAct.Programs, VbaWeight.Outside), Said(i), token.Line);
            }
            return;
        }
        if (Is(i, "createobject") || Is(i, "getobject"))
        {
            Asked(i, token);
            return;
        }
        if (Is(i, "open"))
        {
            var at = IsSign(i + 1, '(') ? i + 2 : i + 1;
            var first = at < _t.Count && _t[at].Kind == VbaTokenKind.Text ? _t[at].Text : "";
            if (After("workbooks"))
            {
                Found(new Meaning(VbaAct.Books, VbaWeight.Mild), Said(i), token.Line);
            }
            else if (_same.Equals(first, "get") || _same.Equals(first, "post") || _same.Equals(first, "put"))
            {
                Found(new Meaning(VbaAct.Web, VbaWeight.Outside), at + 2 < _t.Count && Joined(_t, at + 2) is { Parts: > 0 } url ? url.Text : name, token.Line);
            }
            return;
        }
        var special = (Is(i, "add") && After("workbooks") || (Is(i, "save") || Is(i, "close")) && After("activeworkbook", "thisworkbook", "workbooks") || Is(i, "save") && !_own.Contains(name) || Is(i, "quit")) ? new Meaning(VbaAct.Books, VbaWeight.Mild)
            : Is(i, "visible") && After("application") && IsSign(i + 1, '=') && Is(i + 2, "false") || Is(i, "enablecancelkey") ? new Meaning(VbaAct.Settings, VbaWeight.Mild)
            : (Is(i, "add") || Is(i, "copy") || Is(i, "move")) && After("worksheets", "sheets", "activesheet") || Is(i, "delete") ? new Meaning(VbaAct.Sheets, VbaWeight.Inside)
            : Is(i, "copy") || Is(i, "cut") ? new Meaning(VbaAct.Cells, VbaWeight.Inside)
            : Is(i, "show") ? new Meaning(VbaAct.Talks, VbaWeight.Inside)
            : (Meaning?)null;
        if (special is { } own)
        {
            Found(own, Said(i), token.Line);
            return;
        }
        // A member the author has made themselves may be called like one of these; what could do harm is told all the same.
        if (VbaWords.Member.TryGetValue(name, out var meaning) && (meaning.Weight == VbaWeight.Suspicious || !_own.Contains(name)))
        {
            Found(meaning, Said(i), token.Line);
            return;
        }
        if (!_own.Contains(name) && !VbaWords.KnowsMember(name))
        {
            Unknown("." + name);
        }
    }

    // ---- Texts ----

    private static readonly string[] Namespaces = ["http://schemas.microsoft.com", "http://schemas.openxmlformats.org", "http://www.w3.org", "http://purl.org", "https://schemas.microsoft.com"];

    private static readonly string[] Split = ["wscript.", "shell.application", "powershell", "cmd.exe", "http://", "https://", "xmlhttp", "adodb.stream", "urldownload", "scripting.filesystem", "winmgmts", "mshta", "rundll32", "regsvr32", ".exe"];

    private static readonly string[] Runnable = [".exe", ".bat", ".cmd", ".vbs", ".vbe", ".ps1", ".hta", ".scr", ".jse", ".wsf", ".dll", ".xll", ".msi", ".lnk"];

    private void LookAtText(Join join, int line)
    {
        var text = join.Text;
        if (text.Length < 4)
        {
            return;
        }
        bool Has(string s, string part) => s.Contains(part, StringComparison.OrdinalIgnoreCase);
        if (join.Parts > 1 && Array.Find(Split, s => Has(text, s)) is not null && Split.Where(s => Has(text, s)).Any(s => !IsInOne(join, s)))
        {
            Found(new Meaning(VbaAct.Hidden, VbaWeight.Suspicious, VbaReason.InPieces), text, line);
        }
        if (text.Length >= 200 && !text.Contains(' ') && text.Count(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=') > text.Length * 95 / 100)
        {
            Found(new Meaning(VbaAct.Hidden, VbaWeight.Suspicious, VbaReason.Packed), text[..40] + "…", line);
            return;
        }
        if (Array.Find(VbaWords.Commands, s => Has(text, s)) is not null || Run.VbaFormulas.AsksOtherProgram(text))
        {
            Found(new Meaning(VbaAct.Programs, VbaWeight.Suspicious, VbaReason.RunsProgram), text, line);
        }
        else if (Array.Exists(Runnable, s => text.TrimEnd().EndsWith(s, StringComparison.OrdinalIgnoreCase)))
        {
            Found(new Meaning(VbaAct.Programs, VbaWeight.Outside), text, line);
        }
        var at = new[] { "http://", "https://", "ftp://" }.Select(s => text.IndexOf(s, StringComparison.OrdinalIgnoreCase)).Where(n => n >= 0).DefaultIfEmpty(-1).Min();
        if (at >= 0 && !Array.Exists(Namespaces, n => text.AsSpan(at).StartsWith(n, StringComparison.OrdinalIgnoreCase)))
        {
            Found(new Meaning(VbaAct.Web, VbaWeight.Mild), text[at..].Split(' ', '"', '\n')[0], line);
        }
    }

    /// <summary>One of the pieces says it already: then nobody has tried to hide it.</summary>
    private bool IsInOne(Join join, string word)
    {
        for (var i = join.From; i < join.End; i++)
        {
            var piece = _t[i].Kind == VbaTokenKind.Text ? _t[i].Text : _t[i].Kind == VbaTokenKind.Word ? Constant(_t[i].Text) : null;
            if (piece?.Contains(word, StringComparison.OrdinalIgnoreCase) == true)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// What stands so far to the right, or so far below, that nobody sees it in the editor of Excel; and lines longer than that
    /// editor can make (1,023 characters).
    /// </summary>
    private void LookAtLines(VbaModule m)
    {
        var text = m.Text;
        var (line, blank, empty, first, isLong) = (0, 0, 0, 0, false);
        var isBlank = true;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                empty = isBlank ? empty + 1 : 0;
                line++;
                (blank, isBlank, first, isLong) = (0, true, i + 1, false);
                continue;
            }
            if (text[i] is ' ' or '\t')
            {
                blank++;
                continue;
            }
            if ((blank >= 120 || isBlank && empty >= 200) && text[i] != '\'' || i >= first + 1100 && !isLong)
            {
                isLong = i >= first + 1100;
                _now = _rooms[m].LastOrDefault(r => r.Procedure is { } p && p.Line <= line && line < p.Line + p.Lines) ?? _rooms[m][0];
                var end = text.IndexOf('\n', i);
                Found(new Meaning(VbaAct.Hidden, VbaWeight.Suspicious, VbaReason.OutOfSight), text[i..Math.Min(end < 0 ? text.Length : end, i + 200)], line);
                if (_counts[VbaAct.Hidden] > 1000)
                {
                    return;
                }
            }
            (blank, isBlank, empty) = (0, false, 0);
        }
    }

    // ---- How they are started ----

    private List<VbaStart> Starts()
    {
        var all = new List<VbaStart>();
        foreach (var m in project!.Modules)
        {
            foreach (var p in m.Procedures)
            {
                if (KindOf(m, p) is { } kind)
                {
                    all.Add(new VbaStart(m, p, kind));
                }
                if (p.Shortcut is { } key)
                {
                    all.Add(new VbaStart(m, p, VbaStartKind.Shortcut, Keys: (char.IsUpper(key) ? "Ctrl+Shift+" : "Ctrl+") + char.ToUpperInvariant(key)));
                }
            }
        }
        foreach (var n in named)
        {
            var dot = n.Macro.LastIndexOf('.');
            var (module, name) = dot > 0 ? (n.Macro[..dot], n.Macro[(dot + 1)..]) : (null, n.Macro);
            if (_procedures.TryGetValue(name, out var same) && (same.First.Values.FirstOrDefault(r => module is not null && _same.Equals(r.Module.Name, module)) ?? same.First.Values.First()) is { Procedure: { } p } room && all.Count < VbaProject.MaxProcedures)
            {
                all.Add(new VbaStart(room.Module, p, n.Kind, n.Sheet));
            }
        }
        // The same button can be named in more than one part of the file.
        return [.. all.Distinct()];
    }

    private static VbaStartKind? KindOf(VbaModule m, VbaProcedure p)
    {
        var name = p.Name.ToLowerInvariant();
        if (p.Kind != VbaProcedureKind.Sub)
        {
            return null;
        }
        if (m.Kind == VbaModuleKind.Standard)
        {
            return name.StartsWith("auto_open", StringComparison.Ordinal) ? VbaStartKind.Opening : name.StartsWith("auto_close", StringComparison.Ordinal) ? VbaStartKind.Closing : name is "auto_activate" or "auto_deactivate" ? VbaStartKind.Event : null;
        }
        if (m.Kind != VbaModuleKind.Document || name.LastIndexOf('_') is not (> 0 and var at))
        {
            return null;
        }
        if (VbaWords.OnOpening.Contains(name) || VbaWords.OnClosing.Contains(name))
        {
            return VbaWords.OnOpening.Contains(name) ? VbaStartKind.Opening : VbaStartKind.Closing;
        }
        var (of, what) = (name[..at], name[(at + 1)..]);
        return of is "workbook" or "worksheet" or "chart" ? VbaStartKind.Event
            : VbaWords.ControlByItself.Contains(what) ? VbaStartKind.Event
            : what is "click" or "dblclick" or "mousedown" or "mouseup" or "keydown" or "keyup" or "keypress" or "beforedragover" or "beforedroporpaste" ? VbaStartKind.Click : null;
    }

    /// <summary>What reaches out of the workbook without anybody asking for it is suspicious, even if it would not be behind a button.</summary>
    private void FollowStarts(List<VbaStart> starts)
    {
        // From what reaches out back to whatever calls it, so that each of them is looked at once.
        var callers = new Dictionary<Room, List<Room>>();
        var rooms = new Dictionary<VbaProcedure, Room>(ReferenceEqualityComparer.Instance);
        var groups = _procedures.Values.SelectMany(s => s.Here.Values.Append(s.All!)).Where(r => r.IsGroup).Distinct();
        foreach (var room in _rooms.Values.SelectMany(r => r).Concat(_living.Values).Concat(groups))
        {
            if (room.Procedure is { } p)
            {
                rooms[p] = room;
            }
            foreach (var called in room.Calls)
            {
                if (!callers.TryGetValue(called, out var list))
                {
                    callers[called] = list = [];
                }
                list.Add(room);
            }
        }
        var reaching = new Dictionary<Room, VbaAct>();
        var next = new Queue<Room>();
        foreach (var room in _rooms.Values.SelectMany(r => r))
        {
            if (room.Outside.Find(f => f.Weight >= VbaWeight.Outside) is { } far && reaching.TryAdd(room, far.Act))
            {
                next.Enqueue(room);
            }
        }
        while (next.TryDequeue(out var room))
        {
            foreach (var caller in callers.GetValueOrDefault(room) ?? [])
            {
                if (reaching.TryAdd(caller, reaching[room]))
                {
                    next.Enqueue(caller);
                }
            }
        }
        foreach (var s in starts.Where(s => s.IsByItself).DistinctBy(s => s.Procedure, ReferenceEqualityComparer.Instance))
        {
            if (rooms.TryGetValue(s.Procedure, out var room) && reaching.TryGetValue(room, out var act))
            {
                Add(new VbaFinding(act, VbaWeight.Suspicious, VbaReason.StartsItself, s.Procedure.Name, s.Module, s.Procedure, s.Procedure.Line));
            }
        }
    }
}
