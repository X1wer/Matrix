// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;
using Matrix.Sheets.Macros;

namespace Matrix.Sheets.Vba.Run;

/// <summary>
/// Reads one procedure, or what stands above the procedures of a module, into statements. It stops at the first thing it does not
/// understand: a macro that is only half understood is not run.
/// </summary>
internal sealed partial class VbaParser
{
    /// <summary>What can stand inside of something else.</summary>
    private const int MostDeep = 200;

    private readonly string _text;
    private readonly List<int> _lines;
    private readonly VbaLexer _lexer;
    private readonly List<VbaToken> _t = [];
    private int _i;
    private int _deep;
    private int _inline;
    private bool _closing;
    private bool _follows;
    private bool _isLabel;
    private bool _isOver;

    /// <param name="module">The text of the module.</param>
    /// <param name="line">Where to begin: at the beginning of this line.</param>
    public VbaParser(VbaModule module, int line)
    {
        _text = module.Text;
        _lines = Lines(module.Text);
        _lexer = new VbaLexer(_text, line, line < _lines.Count ? _lines[line] : _text.Length);
        Next();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, List<int>> KnownLines = [];

    private static List<int> Lines(string text) => KnownLines.GetValue(text, t =>
    {
        var starts = new List<int> { 0 };
        for (var i = t.IndexOf('\n'); i >= 0; i = t.IndexOf('\n', i + 1))
        {
            starts.Add(i + 1);
        }
        return starts;
    });

    // ---- The pieces ----

    private void Next()
    {
        _t.Clear();
        _i = 0;
        _isOver = !_lexer.Next();
        _follows = _lexer.FollowsColon;
        _isLabel = _lexer.IsLabel;
        _t.AddRange(_lexer.Tokens);
        if (_t.Count >= VbaLexer.MostTokens)
        {
            throw Bad();
        }
    }

    private VbaToken? Here => _i < _t.Count ? _t[_i] : null;

    private VbaSpot Spot => _i < _t.Count ? VbaSpot.Of(_t[_i]) : _t.Count > 0 ? VbaSpot.Of(_t[^1]) : new VbaSpot(_lines.Count - 1, 0, 0);

    /// <summary>The whole statement, from here.</summary>
    private VbaSpot Whole()
    {
        var spot = Spot;
        for (var i = _i; i < _t.Count && !(_inline > 0 && _t[i].Is("else")); i++)
        {
            spot = spot.To(_t[i]);
        }
        return spot;
    }

    /// <summary>The statement ends here; in an "If" of one line also before its "Else".</summary>
    private bool AtEnd => _i >= _t.Count || _inline > 0 && _t[_i].Is("else");

    private bool Is(string word) => _i < _t.Count && _t[_i].Is(word);

    private bool Is(string first, string second) => Is(first) && _i + 1 < _t.Count && _t[_i + 1].Is(second);

    private bool IsSign(char sign) => _i < _t.Count && _t[_i].IsSign(sign);

    private bool Take(string word)
    {
        if (Is(word))
        {
            _i++;
            return true;
        }
        return false;
    }

    private bool Take(char sign)
    {
        if (IsSign(sign))
        {
            _i++;
            return true;
        }
        return false;
    }

    private void Expect(char sign)
    {
        if (!Take(sign))
        {
            throw Bad();
        }
    }

    private void Expect(string word)
    {
        if (!Take(word))
        {
            throw Bad();
        }
    }

    private VbaSyntaxException Bad() => new(Spot, "macro.vba.syntax", Here is { } t ? Said(t) : "");

    private string Said(VbaToken t)
    {
        var from = Math.Min(_lines[Math.Min(t.Line, _lines.Count - 1)] + t.Start, _text.Length);
        var said = _text.Substring(from, Math.Min(t.Length, _text.Length - from));
        return said.Length > 60 ? said[..60] + "…" : said;
    }

    /// <summary>The sign behind a number or a name that says its type; 0 when there is none.</summary>
    private char Suffix(VbaToken t)
    {
        var last = _lines[t.Line] + t.Start + t.Length - 1;
        return t.Length > t.Text.Length && last < _text.Length ? _text[last] : default;
    }

    // ---- Names ----

    private static readonly HashSet<string> Reserved = new(
        ("and as boolean byref byte byval call case const currency date debug decimal declare dim do double each else elseif empty end enum eqv erase event exit false for friend function get global gosub goto if imp implements in integer is let like long longlong longptr loop lset me mod new "
        + "next not nothing null on option optional or paramarray preserve private public raiseevent redim resume return rset select set single static stop string sub then to true type typeof until variant wend while with withevents xor").Split(' '), StringComparer.OrdinalIgnoreCase);

    /// <summary>A name somebody has given to something.</summary>
    private (string Name, VbaSpot At, VbaType? Type) OwnName()
    {
        if (Here is not { Kind: VbaTokenKind.Word } t || Reserved.Contains(t.Text))
        {
            throw Bad();
        }
        _i++;
        var type = TypeOf(Suffix(t));
        // "x&", "x!" and "x#": the sign is a piece of its own, right behind the name.
        if (type is null && Here is { Kind: VbaTokenKind.Sign, Length: 1 } sign && sign.Line == t.Line && sign.Start == t.Start + t.Length && TypeOf(sign.Text[0]) is { } more)
        {
            type = more;
            _i++;
        }
        return (t.Text, VbaSpot.Of(t), type);
    }

    private static VbaType? TypeOf(char suffix) => suffix switch
    {
        '%' => VbaType.Integer,
        '&' => VbaType.Long,
        '^' => VbaType.LongLong,
        '!' => VbaType.Single,
        '#' => VbaType.Double,
        '@' => VbaType.Currency,
        '$' => VbaType.String,
        _ => null,
    };

    /// <summary>What comes after "As".</summary>
    private (VbaType Type, string? Said, bool IsNew, VbaExpr? Length) TypeName()
    {
        var isNew = Take("new");
        if (Here is not { Kind: VbaTokenKind.Word or VbaTokenKind.Bracket } t)
        {
            throw Bad();
        }
        _i++;
        var name = t.Text;
        while (Take('.'))
        {
            if (Here is not { Kind: VbaTokenKind.Word } more)
            {
                throw Bad();
            }
            name += "." + more.Text;
            _i++;
        }
        VbaExpr? length = null;
        if (Take('*'))
        {
            // String * 10: a number, or the name of one.
            length = t.Is("string") && Here is { Kind: VbaTokenKind.Number or VbaTokenKind.Word } ? Primary() : throw Bad();
        }
        VbaType? plain = name.ToLowerInvariant() switch
        {
            "variant" => VbaType.Variant,
            "boolean" => VbaType.Boolean,
            "byte" => VbaType.Byte,
            "integer" => VbaType.Integer,
            "long" => VbaType.Long,
            "longlong" or "longptr" => VbaType.LongLong,
            "single" => VbaType.Single,
            "double" => VbaType.Double,
            "currency" => VbaType.Currency,
            "date" => VbaType.Date,
            "string" => VbaType.String,
            "object" => VbaType.Object,
            _ => null,
        };
        if (plain is { } p)
        {
            return isNew ? throw new VbaSyntaxException(VbaSpot.Of(t), "macro.vba.unsupported", "New " + name) : (p, null, false, length);
        }
        return (VbaType.Object, name, isNew, null);
    }

    /// <summary>One variable of a "Dim": its name, its size, its type.</summary>
    /// <param name="isField">Inside of a "Type" words of the language can be names as well.</param>
    private VbaVariable Declared(bool isField = false)
    {
        var (name, at, type) = isField && Here is { Kind: VbaTokenKind.Word } word && Reserved.Contains(word.Text) ? Plainly(word) : OwnName();
        List<(VbaExpr?, VbaExpr)>? bounds = null;
        if (Take('('))
        {
            bounds = [];
            while (!Take(')'))
            {
                if (bounds.Count > 0)
                {
                    Expect(',');
                }
                var first = Expression();
                bounds.Add(Take("to") ? (first, Expression()) : (null, first));
            }
        }
        if (Take("as"))
        {
            var (of, said, isNew, length) = TypeName();
            return new VbaVariable(at, name, of, said, bounds) { IsNew = isNew, Length = length, HasType = true };
        }
        return new VbaVariable(at, name, type ?? VbaType.Variant, null, bounds) { HasType = type is not null };
    }

    private (string, VbaSpot, VbaType?) Plainly(VbaToken t)
    {
        _i++;
        return (t.Text, VbaSpot.Of(t), null);
    }

    // ---- Expressions ----

    // How strongly they hold together, the weakest first. "Not" stands between "And" and the comparisons.
    private const int NotLevel = 5, UnaryLevel = 12;

    private (VbaOperator Op, int Level)? Operator()
    {
        if (Here is not { } t)
        {
            return null;
        }
        if (t.Kind == VbaTokenKind.Sign)
        {
            return t.Text switch
            {
                "=" => (VbaOperator.Eq, 6),
                "<>" => (VbaOperator.Ne, 6),
                "<" => (VbaOperator.Lt, 6),
                ">" => (VbaOperator.Gt, 6),
                "<=" => (VbaOperator.Le, 6),
                ">=" => (VbaOperator.Ge, 6),
                "&" => (VbaOperator.Concat, 7),
                "+" => (VbaOperator.Add, 8),
                "-" => (VbaOperator.Sub, 8),
                "\\" => (VbaOperator.IntDiv, 10),
                "*" => (VbaOperator.Mul, 11),
                "/" => (VbaOperator.Div, 11),
                "^" => (VbaOperator.Pow, 13),
                _ => null,
            };
        }
        return t.Kind != VbaTokenKind.Word ? null : t.Text.ToLowerInvariant() switch
        {
            "imp" => (VbaOperator.Imp, 0),
            "eqv" => (VbaOperator.Eqv, 1),
            "xor" => (VbaOperator.Xor, 2),
            "or" => (VbaOperator.Or, 3),
            "and" => (VbaOperator.And, 4),
            "like" => (VbaOperator.Like, 6),
            "is" => (VbaOperator.Is, 6),
            "mod" => (VbaOperator.Mod, 9),
            _ => null,
        };
    }

    public VbaExpr Expression(int level = 0)
    {
        if (++_deep > MostDeep)
        {
            throw new VbaSyntaxException(Spot, "macro.stop.deep");
        }
        VbaExpr left;
        if (Here is { } t && t.Is("not"))
        {
            _i++;
            left = new VbaUnary(VbaSpot.Of(t), true, Expression(NotLevel));
        }
        else if (Here is { } sign && (sign.IsSign('-') || sign.IsSign('+')))
        {
            _i++;
            // -2 ^ 2 is -4: the power comes first.
            var of = Expression(UnaryLevel);
            left = sign.IsSign('+') ? of : of is VbaLiteral { Value: short or int or double } l ? l with { At = VbaSpot.Of(sign), Value = l.Value switch { short s => (object)(short)-s, int n => -n, _ => -(double)l.Value } } : new VbaUnary(VbaSpot.Of(sign), false, of);
        }
        else
        {
            left = Primary();
        }
        // A long chain such as a & b & c goes on here, without getting any deeper; what works on it later does so as well.
        var chain = 0;
        while (Operator() is { } op && op.Level >= level)
        {
            if (++chain > MostDeep * 5)
            {
                throw new VbaSyntaxException(Spot, "macro.stop.deep");
            }
            var at = Spot;
            _i++;
            left = new VbaBinary(at, op.Op, left, Expression(op.Level + 1));
        }
        _deep--;
        return left;
    }

    private VbaExpr Primary()
    {
        if (Here is not { } t)
        {
            throw Bad();
        }
        var at = VbaSpot.Of(t);
        VbaExpr made;
        switch (t.Kind)
        {
            case VbaTokenKind.Text:
                _i++;
                return new VbaLiteral(at, t.Text);
            case VbaTokenKind.Number:
                _i++;
                return new VbaLiteral(at, NumberOf(t));
            case VbaTokenKind.Date:
                _i++;
                return new VbaLiteral(at, DateOf(t));
            case VbaTokenKind.Bracket:
                _i++;
                made = new VbaBracket(at, t.Text);
                break;
            case VbaTokenKind.Sign when t.IsSign('('):
                _i++;
                var inner = Expression();
                Expect(')');
                made = new VbaParen(at, inner);
                break;
            case VbaTokenKind.Sign when t.IsSign('.'):
                _i++;
                made = new VbaDot(at, null, MemberName(out at)) { At = at };
                break;
            case VbaTokenKind.Word:
                switch (t.Text.ToLowerInvariant())
                {
                    case "true":
                        _i++;
                        return new VbaLiteral(at, true);
                    case "false":
                        _i++;
                        return new VbaLiteral(at, false);
                    case "empty":
                        _i++;
                        return new VbaLiteral(at, null);
                    case "null":
                        _i++;
                        return new VbaLiteral(at, VbaNull.Value);
                    case "nothing":
                        _i++;
                        return new VbaLiteral(at, VbaObject.Nothing);
                    case "new":
                        _i++;
                        var name = Here is { Kind: VbaTokenKind.Word or VbaTokenKind.Bracket } c ? c : throw Bad();
                        return new VbaNew(VbaSpot.Of(name), TypeName().Said ?? name.Text);
                    case "typeof":
                        _i++;
                        var of = Postfix(Word());
                        Expect("is");
                        var type = Here is { } n ? VbaSpot.Of(n) : throw Bad();
                        var (plain, wanted, _, _) = TypeName();
                        return new VbaTypeTest(type, of, wanted ?? plain.ToString());
                    case "addressof":
                        throw new VbaSyntaxException(at, "macro.vba.outside", "AddressOf");
                }
                made = Word();
                break;
            default:
                throw Bad();
        }
        return Postfix(made);
    }

    // Words of the language that are also functions or things.
    private static readonly HashSet<string> AlsoNames = new(["date", "string", "me", "debug", "get", "type", "event", "static", "currency", "single", "option"], StringComparer.OrdinalIgnoreCase);

    private VbaExpr Word()
    {
        if (Here is not { Kind: VbaTokenKind.Word } t || Reserved.Contains(t.Text) && !AlsoNames.Contains(t.Text))
        {
            throw Bad();
        }
        _i++;
        // The sign of the type behind a name says nothing new.
        if (Here is { Kind: VbaTokenKind.Sign, Length: 1 } sign && sign.Text[0] is '&' or '!' or '#' && IsSuffixAt(t))
        {
            _i++;
        }
        return new VbaName(VbaSpot.Of(t), t.Text);
    }

    /// <summary>Whether the sign here belongs to the name before it: nothing between them, and nothing right behind it that it could join.</summary>
    private bool IsSuffixAt(VbaToken name)
    {
        var sign = _t[_i];
        if (sign.Line != name.Line || sign.Start != name.Start + name.Length)
        {
            return false;
        }
        return _i + 1 >= _t.Count || _t[_i + 1] is var next && (next.Line != sign.Line || next.Start > sign.Start + 1 || next.Kind == VbaTokenKind.Sign && !next.IsSign('('));
    }

    private string MemberName(out VbaSpot at)
    {
        // After a dot every word is a name.
        if (Here is not { Kind: VbaTokenKind.Word } t)
        {
            throw Bad();
        }
        at = VbaSpot.Of(t);
        _i++;
        return t.Text;
    }

    /// <summary>What follows: members, items, values given to a call.</summary>
    /// <param name="made">So far.</param>
    /// <param name="call">At the beginning of a statement a parenthesis with a space before it begins the first value of a call.</param>
    private VbaExpr Postfix(VbaExpr made, bool call = false)
    {
        var length = 0;
        while (Here is { } t)
        {
            if (++length > MostDeep)
            {
                throw new VbaSyntaxException(Spot, "macro.stop.deep");
            }
            if (t.IsSign('.'))
            {
                if (call && IsApart(t))
                {
                    // "Debug.Print .Name" inside of a "With".
                    return made;
                }
                _i++;
                var name = MemberName(out var at);
                made = new VbaDot(at, made, name);
                if (Here is { Kind: VbaTokenKind.Sign, Length: 1 } sign && sign.Text[0] is '&' or '!' or '#' && IsSuffixAt(_t[_i - 1]))
                {
                    _i++;
                }
            }
            else if (t.IsSign('(') && !(call && IsApart(t)))
            {
                _i++;
                made = new VbaApply(made.At, made, Arguments(')'));
                Expect(')');
            }
            else if (t.IsSign('!') && !IsApart(t) && _i + 1 < _t.Count && _t[_i + 1] is { Kind: VbaTokenKind.Word or VbaTokenKind.Bracket } key)
            {
                // x!name is x("name").
                _i += 2;
                made = new VbaApply(made.At, made, [new VbaArg(null, new VbaLiteral(VbaSpot.Of(key), key.Text))]);
            }
            else
            {
                break;
            }
        }
        return made;
    }

    /// <summary>There is a space before it.</summary>
    private bool IsApart(VbaToken t) => _i > 0 && (_t[_i - 1].Line != t.Line || _t[_i - 1].Start + _t[_i - 1].Length < t.Start);

    /// <summary>Values with commas between them, some of them with a name or left out.</summary>
    private List<VbaArg> Arguments(char? close)
    {
        var args = new List<VbaArg>();
        bool Ends() => close is { } c ? IsSign(c) : AtEnd;
        if (Ends())
        {
            return args;
        }
        while (true)
        {
            if (args.Count > 300)
            {
                throw Bad();
            }
            if (IsSign(',') || Ends())
            {
                args.Add(new VbaArg(null, null));
            }
            else if (_i + 1 < _t.Count && _t[_i].Kind == VbaTokenKind.Word && _t[_i + 1] is { Kind: VbaTokenKind.Sign, Text: ":=" })
            {
                var name = _t[_i].Text;
                _i += 2;
                args.Add(new VbaArg(name, Expression()));
            }
            else
            {
                Take("byval");
                args.Add(args.Count > 0 && args[^1].Name is not null ? throw Bad() : new VbaArg(null, Expression()));
            }
            if (!Take(','))
            {
                return args;
            }
        }
    }

    // ---- Values that are written out ----

    private object NumberOf(VbaToken t)
    {
        var suffix = TypeOf(Suffix(t));
        if (t.Text[0] == '&')
        {
            if (!VbaConvert.TryRadix(t.Text, out var radix))
            {
                throw new VbaSyntaxException(VbaSpot.Of(t), "macro.vba.syntax", Said(t));
            }
            // &HFFFF& is 65535, without the sign it is -1.
            return suffix == VbaType.Long && radix is short s ? (object)(int)(ushort)s : radix;
        }
        if (!double.TryParse(t.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !double.IsFinite(n))
        {
            throw new VbaSyntaxException(VbaSpot.Of(t), "macro.vba.syntax", Said(t));
        }
        try
        {
            switch (suffix)
            {
                case VbaType.Integer:
                    return checked((short)n);
                case VbaType.Long:
                    return checked((int)n);
                case VbaType.LongLong:
                    return checked((long)n);
                case VbaType.Single:
                    return (float)n;
                case VbaType.Currency:
                    return new VbaCurrency(Math.Round((decimal)n, 4));
                case VbaType.Double:
                    return n;
            }
        }
        catch (OverflowException)
        {
            throw new VbaSyntaxException(VbaSpot.Of(t), "macro.vba.syntax", Said(t));
        }
        var whole = t.Text.All(char.IsAsciiDigit);
        return whole && n <= short.MaxValue ? (object)(short)n : whole && n <= int.MaxValue ? (object)(int)n : n;
    }

    /// <summary>#12/24/2026 5:30:00 PM#: always in the American order.</summary>
    private static object DateOf(VbaToken t)
    {
        // The editor of Excel writes every one in this way, also those before 1900, which are none in a cell.
        if (DayInText().Match(t.Text.Trim()) is { Success: true } m)
        {
            int Part(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture) : 0;
            var (month, day, year, hour) = (Part(1), Part(2), Part(3), Part(4));
            if (year is >= 100 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month) && Part(5) < 60 && Part(6) < 60 && (m.Groups[7].Success ? hour is >= 1 and <= 12 : hour < 24))
            {
                hour = m.Groups[7].Success ? hour % 12 + (m.Groups[7].ValueSpan[0] is 'p' or 'P' ? 12 : 0) : hour;
                return VbaConvert.DateOf(new DateTime(year, month, day, hour, Part(5), Part(6)));
            }
        }
        return new VbaConvert(CultureInfo.GetCultureInfo("en-US")).TryDate(t.Text.Trim(), out var date) ? date : throw new VbaSyntaxException(VbaSpot.Of(t), "macro.vba.syntax", "#" + t.Text + "#");
    }

    [GeneratedRegex(@"^([0-9]{1,2})/([0-9]{1,2})/([0-9]{3,4})(?: +([0-9]{1,2}):([0-9]{1,2})(?::([0-9]{1,2}))?(?: *([AaPp])[Mm])?)?$")]
    private static partial Regex DayInText();
}
