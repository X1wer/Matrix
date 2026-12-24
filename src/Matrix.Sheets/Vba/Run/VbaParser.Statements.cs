// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Vba.Run;

/// <summary>What stands above the procedures of a module.</summary>
internal sealed class VbaHead
{
    public int Base { get; set; }

    /// <summary>Capital and small letters are the same when texts are compared.</summary>
    public bool ComparesText { get; set; }

    public bool IsExplicit { get; set; }

    public List<(VbaVariable Variable, bool IsPublic)> Variables { get; } = [];

    public List<(VbaVariable As, VbaExpr Value, bool IsPublic)> Constants { get; } = [];

    /// <summary>Names of things that are there but not done here: functions of Windows, own kinds of variables, what depends on the version of Excel.</summary>
    public Dictionary<string, (string Key, string What)> Refused { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The names of its lists of constants; as types they are whole numbers.</summary>
    public HashSet<string> Enums { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Something that changes the meaning of everything in the module.</summary>
    public VbaRefused? Problem { get; set; }
}

internal sealed partial class VbaParser
{
    // ---- Statements ----

    /// <summary>What ends the statements inside of something: "End If", "Next", "Loop"…</summary>
    private bool IsBlockEnd() => _i == 0 && Here is { Kind: VbaTokenKind.Word } t && t.Text.ToLowerInvariant() switch
    {
        "else" or "elseif" or "case" or "loop" or "wend" or "next" or "endif" => true,
        "end" => _t.Count > 1,
        _ => false,
    };

    private List<VbaStatement> Block()
    {
        if (++_deep > MostDeep)
        {
            throw new VbaSyntaxException(Spot, "macro.stop.deep");
        }
        var into = new List<VbaStatement>();
        while (true)
        {
            if (_isOver)
            {
                throw new VbaSyntaxException(Spot, "macro.vba.noEnd");
            }
            if (IsBlockEnd())
            {
                break;
            }
            Statement(into);
            if (_closing)
            {
                // "Next j, i" has ended the loop inside, and this one with it.
                break;
            }
            if (!AtEnd)
            {
                throw Bad();
            }
            Next();
        }
        _deep--;
        return into;
    }

    /// <summary>Reads the procedure that begins here.</summary>
    public VbaRoutine Routine()
    {
        if (VbaProject.Begins(_t) is not { } begins)
        {
            throw Bad();
        }
        _i = begins.Name;
        var isStatic = _t.Take(begins.Name).Any(t => t.Is("static"));
        var spot = VbaSpot.Of(_t[_i]);
        var (name, _, type) = OwnName();
        var parameters = new List<VbaParameter>();
        if (Take('('))
        {
            while (!Take(')'))
            {
                if (parameters.Count > 0)
                {
                    Expect(',');
                }
                bool optional = false, byVal = false, rest = false;
                while (true)
                {
                    if (Take("optional"))
                    {
                        optional = true;
                    }
                    else if (Take("byval"))
                    {
                        byVal = true;
                    }
                    else if (Take("paramarray"))
                    {
                        rest = true;
                    }
                    else if (!Take("byref"))
                    {
                        break;
                    }
                }
                var variable = Declared();
                parameters.Add(new VbaParameter(variable, byVal, optional, rest, Take('=') ? Expression() : null));
            }
        }
        VbaVariable? result = null;
        if (begins.Kind == VbaProcedureKind.Function)
        {
            result = new VbaVariable(spot, name, type ?? VbaType.Variant, null, null);
            if (Take("as"))
            {
                var (of, className, unknown, _) = TypeName();
                result = new VbaVariable(spot, name, of, className, null) { Unknown = unknown };
                if (Take('('))
                {
                    // It gives an array.
                    Expect(')');
                    result = result with { Bounds = [] };
                }
            }
        }
        if (!AtEnd)
        {
            throw Bad();
        }
        Next();
        var body = Block();
        if (!Take("end") || !(Take("sub") || Take("function") || Take("property")) || !AtEnd)
        {
            throw Bad();
        }
        if (isStatic)
        {
            body.Insert(0, new VbaRefused(spot, "macro.vba.unsupported", "Static"));
        }
        return new VbaRoutine(spot, name, begins.Kind, begins.IsPrivate, parameters, result, body);
    }

    private static readonly HashSet<string> OfFiles = new(["open", "close", "print", "write", "put", "get", "seek", "lock", "unlock", "name", "line", "input", "reset", "width"], StringComparer.OrdinalIgnoreCase);

    private void Skip() => _i = AtEnd ? _i : _t.FindIndex(_i, t => _inline > 0 && t.Is("else")) is >= 0 and var i ? i : _t.Count;

    private void Statement(List<VbaStatement> into)
    {
        if (_i == 0 && !_follows && _inline == 0 && Here is { Kind: VbaTokenKind.Number } number)
        {
            // The old way: every line has a number.
            into.Add(new VbaLabel(VbaSpot.Of(number), number.Text));
            _i++;
            if (AtEnd)
            {
                return;
            }
        }
        if (_isLabel && _i == 0 && Here is { } label && !Reserved.Contains(label.Text) && !label.Is("randomize") && !label.Is("doevents") && !label.Is("beep"))
        {
            into.Add(new VbaLabel(VbaSpot.Of(label), label.Text));
            _i++;
            return;
        }
        var at = Whole();
        if (Here is not { } first)
        {
            throw Bad();
        }
        if (first.IsSign('#'))
        {
            throw new VbaSyntaxException(at, "macro.vba.unsupported", "#" + (_t.Count > _i + 1 ? _t[_i + 1].Text : ""));
        }
        var next = _i + 1 < _t.Count ? _t[_i + 1] : (VbaToken?)null;
        if (first.Kind != VbaTokenKind.Word)
        {
            Ordinary(at, into);
            return;
        }
        // "Name = 5" gives a value to something called so, and "Close.Value" is a member of it.
        if (OfFiles.Contains(first.Text) && !(next is { } n && (n.IsSign('=') || n.IsSign('.') || n.IsSign('(') && !(n.Start > first.Start + first.Length))))
        {
            into.Add(new VbaRefused(at, "macro.vba.outside", first.Text));
            Skip();
            return;
        }
        switch (first.Text.ToLowerInvariant())
        {
            case "dim":
                _i++;
                into.Add(new VbaDim(at, Variables()));
                break;
            case "static":
                into.Add(new VbaRefused(at, "macro.vba.unsupported", first.Text));
                Skip();
                break;
            case "const":
                _i++;
                into.Add(new VbaConstant(at, Constants()));
                break;
            case "redim":
                _i++;
                ReDim(at, into);
                break;
            case "erase":
                _i++;
                var items = new List<VbaExpr>();
                do
                {
                    items.Add(Expression());
                }
                while (Take(','));
                into.Add(new VbaErase(at, items));
                break;
            case "set":
                _i++;
                var thing = Postfix(Start());
                Expect('=');
                into.Add(new VbaLet(at, thing, Expression(), true));
                break;
            case "let":
                _i++;
                var target = Postfix(Start());
                Expect('=');
                into.Add(new VbaLet(at, target, Expression(), false));
                break;
            case "call":
                _i++;
                into.Add(new VbaDo(at, Postfix(Start())));
                break;
            case "if":
                If(at, into);
                break;
            case "select":
                Select(at, into);
                break;
            case "for":
                For(at, into);
                break;
            case "do" or "while":
                Loop(at, into);
                break;
            case "with":
                _i++;
                var of = Expression();
                Line();
                var inside = Block();
                Expect("end");
                Expect("with");
                into.Add(new VbaWith(at, of, inside));
                break;
            case "exit":
                _i++;
                into.Add(new VbaExit(at, Take("for") ? VbaExitKind.For : Take("do") ? VbaExitKind.Do : Take("sub") || Take("function") || Take("property") ? VbaExitKind.Procedure : throw Bad()));
                break;
            case "goto":
                _i++;
                into.Add(new VbaGoTo(at, LabelName()));
                break;
            case "on":
                On(at, into);
                break;
            case "resume":
                _i++;
                into.Add(new VbaResume(at, AtEnd ? null : Take("next") ? "" : LabelName() is var to && to == "0" ? null : to));
                break;
            case "end":
                _i++;
                into.Add(new VbaEnd(at));
                break;
            case "doevents" or "beep" when AtEndAfter(1):
                _i++;
                into.Add(new VbaNothingDone(at));
                break;
            case "gosub" or "return" or "lset" or "rset" or "stop" or "raiseevent" or "event" or "type" or "enum" or "option" or "implements" or "error" when !(next is { } x && x.IsSign('=')):
                into.Add(new VbaRefused(at, "macro.vba.unsupported", first.Text));
                Skip();
                break;
            case "debug" when next is { } dot && dot.IsSign('.'):
                Debug(at, into);
                break;
            default:
                Ordinary(at, into);
                break;
        }
    }

    private bool AtEndAfter(int count) => _i + count >= _t.Count || _inline > 0 && _t[_i + count].Is("else");

    /// <summary>The line is over; the next one begins.</summary>
    private void Line()
    {
        if (_i < _t.Count)
        {
            throw Bad();
        }
        Next();
    }

    /// <summary>What an assignment or a call can begin with.</summary>
    private VbaExpr Start()
    {
        if (Here is { } t && t.IsSign('.'))
        {
            _i++;
            var name = MemberName(out var at);
            return new VbaDot(at, null, name);
        }
        if (Here is { Kind: VbaTokenKind.Bracket } b)
        {
            _i++;
            return new VbaBracket(VbaSpot.Of(b), b.Text);
        }
        return Word();
    }

    /// <summary>A value for something, or a call.</summary>
    private void Ordinary(VbaSpot at, List<VbaStatement> into)
    {
        var made = Postfix(Start(), call: true);
        if (Take('='))
        {
            into.Add(new VbaLet(at, made, Expression(), false));
            return;
        }
        var args = Arguments(null);
        into.Add(new VbaDo(at, args.Count == 0 ? made : new VbaApply(made.At, made, args)));
    }

    /// <summary>What a macro tells its author, who is not there: worked out, but shown nowhere.</summary>
    private void Debug(VbaSpot at, List<VbaStatement> into)
    {
        var name = new VbaName(VbaSpot.Of(_t[_i]), "Debug");
        _i += 2;
        var member = MemberName(out var spot);
        var args = new List<VbaArg>();
        while (!AtEnd)
        {
            if (!Take(';') && !Take(','))
            {
                args.Add(new VbaArg(null, Expression()));
            }
        }
        into.Add(new VbaDo(at, new VbaApply(spot, new VbaDot(spot, name, member), args)));
    }

    /// <param name="hearing">Collects those that would hear of what happens; only modules can have them.</param>
    private List<VbaVariable> Variables(HashSet<string>? hearing = null)
    {
        var all = new List<VbaVariable>();
        do
        {
            var hears = hearing is not null && Take("withevents");
            all.Add(Declared());
            if (hears)
            {
                hearing!.Add(all[^1].Name);
            }
        }
        while (Take(','));
        return all;
    }

    private List<(VbaVariable, VbaExpr)> Constants()
    {
        var all = new List<(VbaVariable, VbaExpr)>();
        do
        {
            var name = Declared();
            Expect('=');
            all.Add((name, Expression()));
        }
        while (Take(','));
        return all;
    }

    private void ReDim(VbaSpot at, List<VbaStatement> into)
    {
        var keep = Take("preserve");
        var items = new List<(VbaExpr, VbaVariable)>();
        do
        {
            // "ReDim x(5)" and "ReDim box.list(5)": the last parenthesis is the size.
            var made = Start();
            while (Take('.'))
            {
                made = new VbaDot(Spot, made, MemberName(out _));
            }
            var spot = made.At;
            Expect('(');
            var bounds = new List<(VbaExpr?, VbaExpr)>();
            while (!Take(')'))
            {
                if (bounds.Count > 0)
                {
                    Expect(',');
                }
                var first = Expression();
                bounds.Add(Take("to") ? (first, Expression()) : (null, first));
            }
            var variable = new VbaVariable(spot, made is VbaName n ? n.Name : "", VbaType.Variant, null, bounds);
            if (Take("as"))
            {
                var (type, className, unknown, _) = TypeName();
                variable = variable with { Type = type, ClassName = className ?? "", Unknown = unknown };
            }
            items.Add((made, bounds.Count == 0 ? throw Bad() : variable));
        }
        while (Take(','));
        into.Add(new VbaReDim(at, keep, items));
    }

    private void If(VbaSpot at, List<VbaStatement> into)
    {
        _i++;
        var condition = Expression();
        Expect("then");
        if (_i < _t.Count)
        {
            InOneLine(at, condition, into);
            return;
        }
        var branches = new List<(VbaSpot, VbaExpr, IReadOnlyList<VbaStatement>)>();
        List<VbaStatement>? rest = null;
        Next();
        while (true)
        {
            branches.Add((at, condition, Block()));
            if (Is("elseif"))
            {
                at = Whole();
                _i++;
            }
            else if (Is("else", "if"))
            {
                // Two words are taken for one by the editor.
                at = Whole();
                _i += 2;
            }
            else
            {
                break;
            }
            condition = Expression();
            Expect("then");
            Line();
        }
        if (Take("else"))
        {
            if (_i < _t.Count)
            {
                throw Bad();
            }
            Next();
            rest = Block();
        }
        if (!Take("endif"))
        {
            Expect("end");
            Expect("if");
        }
        into.Add(new VbaIf(branches[0].Item1, branches, rest));
    }

    private void InOneLine(VbaSpot at, VbaExpr condition, List<VbaStatement> into)
    {
        _inline++;
        if (++_deep > MostDeep)
        {
            throw new VbaSyntaxException(Spot, "macro.stop.deep");
        }
        var then = new List<VbaStatement>();
        List<VbaStatement>? rest = null;
        var now = then;
        while (true)
        {
            if (Is("else"))
            {
                if (rest is not null)
                {
                    // It belongs to an "If" around this one.
                    break;
                }
                _i++;
                now = rest = [];
                if (_i < _t.Count)
                {
                    continue;
                }
            }
            else if (_i < _t.Count)
            {
                if (_i == 0 && IsBlockEnd())
                {
                    throw Bad();
                }
                if (Here is { Kind: VbaTokenKind.Number, Text: var line } && AtEndAfter(1))
                {
                    // "If a Then 100" jumps there.
                    now.Add(new VbaGoTo(Whole(), line));
                    _i++;
                }
                else
                {
                    Statement(now);
                }
                if (!AtEnd)
                {
                    throw Bad();
                }
                if (_i < _t.Count)
                {
                    continue;
                }
            }
            // After a colon the line goes on, and the branch with it.
            if (!Peek())
            {
                break;
            }
            Next();
        }
        _deep--;
        _inline--;
        into.Add(new VbaIf(at, [(at, condition, then)], rest));
    }

    /// <summary>Whether another statement follows in the same line.</summary>
    private bool Peek() => _lexer.GoesOn();

    private void Select(VbaSpot at, List<VbaStatement> into)
    {
        _i++;
        Expect("case");
        var value = Expression();
        Line();
        var branches = new List<(VbaSpot, IReadOnlyList<VbaCase>?, IReadOnlyList<VbaStatement>)>();
        while (Is("case"))
        {
            var spot = Whole();
            _i++;
            List<VbaCase>? cases = null;
            if (!Take("else"))
            {
                cases = [];
                do
                {
                    if (Take("is"))
                    {
                        var op = Operator() is { Level: 6, Op: not (VbaOperator.Is or VbaOperator.Like) } o ? o.Op : throw Bad();
                        _i++;
                        cases.Add(new VbaCase(Expression(), null, op));
                    }
                    else if (Operator() is { Level: 6, Op: not (VbaOperator.Is or VbaOperator.Like) } o)
                    {
                        _i++;
                        cases.Add(new VbaCase(Expression(), null, o.Op));
                    }
                    else
                    {
                        var first = Expression();
                        cases.Add(Take("to") ? new VbaCase(first, Expression(), VbaOperator.Eq) : new VbaCase(first, null, VbaOperator.Eq));
                    }
                }
                while (Take(','));
            }
            if (_i < _t.Count)
            {
                throw Bad();
            }
            Next();
            branches.Add((spot, cases, Block()));
        }
        Expect("end");
        Expect("select");
        into.Add(new VbaSelect(at, value, branches));
    }

    private void For(VbaSpot at, List<VbaStatement> into)
    {
        _i++;
        if (Take("each"))
        {
            var item = Postfix(Start());
            Expect("in");
            var list = Expression();
            Line();
            var each = Block();
            into.Add(new VbaForEach(at, item, list, each, EndOfFor()));
            return;
        }
        var counter = Postfix(Start());
        Expect('=');
        var from = Expression();
        Expect("to");
        var to = Expression();
        var step = Take("step") ? Expression() : null;
        Line();
        var body = Block();
        into.Add(new VbaFor(at, counter, from, to, step, body, EndOfFor()));
    }

    private VbaSpot EndOfFor()
    {
        var at = Whole();
        if (_closing)
        {
            _closing = false;
        }
        else
        {
            Expect("next");
        }
        if (_i < _t.Count)
        {
            Postfix(Start());
            _closing = Take(',');
        }
        return at;
    }

    private void Loop(VbaSpot at, List<VbaStatement> into)
    {
        if (Take("while"))
        {
            var condition = Expression();
            Line();
            var inside = Block();
            var last = Whole();
            Expect("wend");
            into.Add(new VbaLoop(at, condition, false, false, inside, last, true));
            return;
        }
        _i++;
        VbaExpr? test = null;
        var until = false;
        if (Is("while") || Is("until"))
        {
            until = Is("until");
            _i++;
            test = Expression();
        }
        Line();
        var body = Block();
        var end = Whole();
        Expect("loop");
        var atEnd = false;
        if (Is("while") || Is("until"))
        {
            if (test is not null)
            {
                throw Bad();
            }
            until = Is("until");
            atEnd = true;
            _i++;
            test = Expression();
        }
        into.Add(new VbaLoop(at, test, until, atEnd, body, end, false));
    }

    private string LabelName()
    {
        if (Here is not { Kind: VbaTokenKind.Word or VbaTokenKind.Number } t)
        {
            throw Bad();
        }
        _i++;
        return t.Text;
    }

    private void On(VbaSpot at, List<VbaStatement> into)
    {
        _i++;
        if (!Take("error"))
        {
            into.Add(new VbaRefused(at, "macro.vba.unsupported", "On … GoTo"));
            Skip();
            return;
        }
        if (Take("resume"))
        {
            Expect("next");
            into.Add(new VbaOnError(at, VbaOnErrorKind.Next, null));
            return;
        }
        Expect("goto");
        if (Take('-'))
        {
            LabelName();
            into.Add(new VbaOnError(at, VbaOnErrorKind.Forget, null));
            return;
        }
        var label = LabelName();
        into.Add(label == "0" ? new VbaOnError(at, VbaOnErrorKind.Stop, null) : new VbaOnError(at, VbaOnErrorKind.GoTo, label));
    }

    // ---- Above the procedures ----

    /// <summary>Reads the declarations of a module. What it does not know there is only refused when somebody uses it.</summary>
    public VbaHead Head()
    {
        var head = new VbaHead();
        var depends = 0;
        while (!_isOver && VbaProject.Begins(_t) is null)
        {
            var at = Whole();
            try
            {
                if (Take('#'))
                {
                    // Which of the two parts counts depends on the version of Excel.
                    depends += Is("if") ? 1 : Is("end") ? -1 : 0;
                    Skip();
                }
                else
                {
                    Declaration(head, at, depends > 0);
                }
            }
            catch (VbaSyntaxException e)
            {
                head.Problem ??= new VbaRefused(e.At, e.Key, e.Args);
            }
            Next();
        }
        return head;
    }

    private void Declaration(VbaHead head, VbaSpot at, bool depends)
    {
        if (Take("option"))
        {
            if (Take("base"))
            {
                head.Base = Here is { Text: "1" } ? 1 : 0;
            }
            else if (Take("compare"))
            {
                head.ComparesText = Is("text");
            }
            head.IsExplicit |= Is("explicit");
            return;
        }
        var isPublic = Is("public") || Is("global");
        if (isPublic || Is("private") || Is("dim"))
        {
            _i++;
        }
        void Refuse(string name, string key, string what) => head.Refused[name] = (key, what);
        if (Take("declare"))
        {
            Take("ptrsafe");
            _i++;
            if (Here is { } name)
            {
                Refuse(name.Text, "macro.vba.outside", name.Text);
            }
        }
        else if (Is("type") && _i + 1 < _t.Count && _t[_i + 1].Kind == VbaTokenKind.Word)
        {
            Refuse(_t[_i + 1].Text, "macro.vba.unsupported", "Type " + _t[_i + 1].Text);
            while (!_isOver && !(Is("end", "type") && _i == 0))
            {
                Next();
            }
        }
        else if (Take("enum"))
        {
            Enum(head, depends);
        }
        else if (Take("const"))
        {
            foreach (var (name, value) in Constants())
            {
                if (depends)
                {
                    Refuse(name.Name, "macro.vba.unsupported", "#If");
                }
                else
                {
                    head.Constants.Add((name, value, isPublic));
                }
            }
        }
        else if (Is("event") || Is("implements"))
        {
            // Only classes and windows have them, and those cannot be used here anyway.
        }
        else if (Here is { } t && t.Kind == VbaTokenKind.Word && t.Text.StartsWith("def", StringComparison.OrdinalIgnoreCase) && _i == 0)
        {
            head.Problem ??= new VbaRefused(at, "macro.vba.unsupported", t.Text);
        }
        else if (_i > 0)
        {
            var hearing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in Variables(hearing))
            {
                if (depends || hearing.Contains(v.Name))
                {
                    Refuse(v.Name, "macro.vba.unsupported", depends ? "#If" : "WithEvents");
                }
                else
                {
                    head.Variables.Add((v, isPublic));
                }
            }
        }
        else
        {
            throw Bad();
        }
    }

    /// <summary>Constants that count upwards by themselves.</summary>
    private void Enum(VbaHead head, bool depends)
    {
        var list = OwnName().Name;
        head.Enums.Add(list);
        Next();
        VbaExpr? before = null;
        var count = 0;
        while (!_isOver && !Is("end", "enum"))
        {
            var bracket = Here is { Kind: VbaTokenKind.Bracket } b ? b : (VbaToken?)null;
            _i += bracket is null ? 0 : 1;
            var (name, at) = bracket is { } x ? (x.Text, VbaSpot.Of(x)) : OwnName() is var own ? (own.Name, own.At) : throw Bad();
            if (Take('='))
            {
                (before, count) = (Expression(), 0);
            }
            VbaExpr value = before is null ? new VbaLiteral(at, count) : count == 0 ? before : new VbaBinary(at, VbaOperator.Add, before, new VbaLiteral(at, count));
            count++;
            if (depends)
            {
                head.Refused[name] = ("macro.vba.unsupported", "#If");
            }
            else
            {
                // Without "Private" everybody can use them.
                head.Constants.Add((new VbaVariable(at, name, VbaType.Long, null, null), value, true));
            }
            Next();
        }
        _i = _t.Count;
    }
}
