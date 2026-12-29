// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Xml;
using System.Xml.XPath;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>
/// FILTERXML: what a path finds in a text of XML. The text is read from memory and nothing else: a document type is refused (so there are no entities, inside or outside of it), nothing is
/// looked up at an address, and a path that would go through the text over and over is broken off. What Excel makes of the parts it finds was measured (excel/xml.py).
/// </summary>
internal static class XmlFilter
{
    /// <summary>A path longer than this is refused by Excel as well.</summary>
    private const int MostPath = 1024;

    /// <summary>So many steps through the text one path may take; the longest text of a cell has some thousand parts.</summary>
    private const int MostSteps = 10_000_000;

    /// <summary>Paths up to here need little room on the stack.</summary>
    private const int Simple = 40;

    /// <summary>Brackets within brackets.</summary>
    private const int MostNested = 60;

    public static Val Find(Eval e, string xml, string path)
    {
        if (path.Length > MostPath || Signs(path) is not { } signs)
        {
            return ErrorCode.Value;
        }
        List<CellValue>? found = null;
        void Work() => found = Values(e, xml, path);
        if (signs <= Simple)
        {
            Work();
        }
        else
        {
            // The library goes as deep as the path is long; on a stack of its own there is room for that, wherever the formula stands.
            WorkGuard.OnOwnStack(Work, 16_000_000);
        }
        WorkGuard.Tick(xml.Length);
        return found switch
        {
            null or [] => ErrorCode.Value,
            [{ IsError: true } wrong] => wrong,
            _ => ArrayVal.Column(found),
        };
    }

    /// <summary>How many signs there are that make a path deeper; null when brackets stand within brackets without an end.</summary>
    private static int? Signs(string path)
    {
        var (count, depth, quote) = (0, 0, '\0');
        foreach (var c in path)
        {
            if (quote != '\0')
            {
                quote = c == quote ? '\0' : quote;
                continue;
            }
            switch (c)
            {
                case '"' or '\'':
                    quote = c;
                    break;
                case '(' or '[':
                    count++;
                    if (++depth > MostNested)
                    {
                        return null;
                    }
                    break;
                case ')' or ']':
                    depth--;
                    break;
                case '/' or '|' or '+' or '-' or '*' or '=' or '<' or '>' or '!' or ' ':
                    count++;
                    break;
            }
        }
        return count;
    }

    /// <summary>What was found, in the order of the text; null when the text or the path is wrong, or the path gives something else than parts of the text.</summary>
    private static List<CellValue>? Values(Eval e, string xml, string path)
    {
        try
        {
            var names = new XmlNamespaceManager(new NameTable());
            using (var r = Read(xml))
            {
                // Every prefix the text declares can be used in the path.
                while (r.Read())
                {
                    for (var more = r.MoveToFirstAttribute(); more; more = r.MoveToNextAttribute())
                    {
                        if (r.Prefix == "xmlns" && !names.HasNamespace(r.LocalName))
                        {
                            names.AddNamespace(r.LocalName, r.Value);
                        }
                    }
                }
            }
            using var reader = Read(xml);
            var top = new Counted(new XPathDocument(reader, XmlSpace.Default).CreateNavigator(), new Counter(CostOf(path)));
            var wanted = XPathExpression.Compile(path, names);
            if (wanted.ReturnType != XPathResultType.NodeSet || top.Evaluate(wanted) is not XPathNodeIterator all)
            {
                return null;
            }
            var values = new List<CellValue>();
            while (all.MoveNext())
            {
                values.Add(ValueOf(e, all.Current!));
            }
            return values;
        }
        catch (Exception x) when (!WorkGuard.IsStop(x) && !Common.Editing.StopSign.IsStop(x) && x is XmlException or XPathException or ArgumentException or InvalidOperationException or FormatException or OverflowException or TooManyStepsException)
        {
            return null;
        }
    }

    private static XmlReader Read(string xml) => XmlReader.Create(new StringReader(xml), new XmlReaderSettings
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = 10_000_000,
        MaxCharactersFromEntities = 1024,
        IgnoreWhitespace = true,
    });

    /// <summary>Of an element only its own text counts, not that of the elements in it. It becomes a number or a day where it looks like one.</summary>
    private static CellValue ValueOf(Eval e, XPathNavigator node)
    {
        string text;
        switch (node.NodeType)
        {
            case XPathNodeType.Element:
                var sb = new StringBuilder();
                var child = node.Clone();
                for (var more = child.MoveToFirstChild(); more; more = child.MoveToNext())
                {
                    if (child.NodeType is XPathNodeType.Text or XPathNodeType.SignificantWhitespace)
                    {
                        sb.Append(child.Value);
                    }
                }
                text = sb.ToString();
                break;
            case XPathNodeType.Attribute or XPathNodeType.Namespace:
                text = node.Value;
                break;
            default:
                return ErrorCode.Value;
        }
        text = text.Trim(' ', '\t', '\r', '\n');
        if (text.Length == 0)
        {
            return ErrorCode.Value;
        }
        if (text[0] == '\'' || text.Length > 60)
        {
            return text;
        }
        var v = InputParser.Parse(text, e.Culture, e.Book.Date1904, e.Book.Now()).Value;
        // TRUE is a word like any other where people write IGAZ.
        return v.IsNumber || v.IsBool && e.ToText(v).Text.Equals(text, StringComparison.OrdinalIgnoreCase) ? v : text;
    }

    private sealed class TooManyStepsException : Exception;

    /// <summary>
    /// What one step through the text may cost: with a long path a whole row of comparisons, sums and texts is worked out at each of them, and nobody counts those; to exchange letters
    /// goes through one text for every letter of another.
    /// </summary>
    private static int CostOf(string path) => 1 + path.Length / 8 + (path.Contains("translate", StringComparison.Ordinal) ? path.Length * path.Length / 8192 : 0);

    private sealed class Counter(int cost)
    {
        private int _steps;

        public void Count(int steps = 1)
        {
            WorkGuard.Tick(steps * cost);
            if ((_steps += steps * cost) > MostSteps)
            {
                throw new TooManyStepsException();
            }
        }
    }

    /// <summary>
    /// Goes through the text for the library, and counts: a path of a few letters can ask for more steps than there will ever be time for. Elements without a prefix count as having no
    /// namespace, so that //b finds them where the text declares one for all, as in Excel.
    /// </summary>
    private sealed class Counted(XPathNavigator inner, Counter counter) : XPathNavigator
    {
        private readonly XPathNavigator _inner = inner;

        private bool Go(bool gone)
        {
            counter.Count();
            return gone;
        }

        private static XPathNavigator Inner(XPathNavigator other) => other is Counted c ? c._inner : other;

        public override XPathNavigator Clone()
        {
            counter.Count();
            return new Counted(_inner.Clone(), counter);
        }

        public override string BaseURI => "";

        public override bool IsEmptyElement => _inner.IsEmptyElement;

        public override string LocalName => _inner.LocalName;

        public override string Name => _inner.Name;

        public override XmlNameTable NameTable => _inner.NameTable;

        public override string NamespaceURI => _inner.Prefix.Length == 0 && _inner.NodeType == XPathNodeType.Element ? "" : _inner.NamespaceURI;

        public override XPathNodeType NodeType => _inner.NodeType;

        public override string Prefix => _inner.Prefix;

        public override string Value
        {
            get
            {
                var value = _inner.Value;
                counter.Count(1 + value.Length / 16);
                return value;
            }
        }

        public override bool IsSamePosition(XPathNavigator other) => Go(_inner.IsSamePosition(Inner(other)));

        public override XmlNodeOrder ComparePosition(XPathNavigator? nav)
        {
            counter.Count();
            return _inner.ComparePosition(nav is null ? null : Inner(nav));
        }

        public override bool MoveTo(XPathNavigator other) => Go(_inner.MoveTo(Inner(other)));

        public override bool MoveToFirstAttribute() => Go(_inner.MoveToFirstAttribute());

        public override bool MoveToFirstChild() => Go(_inner.MoveToFirstChild());

        public override bool MoveToFirstNamespace(XPathNamespaceScope namespaceScope) => Go(_inner.MoveToFirstNamespace(namespaceScope));

        public override bool MoveToId(string id) => false;

        public override bool MoveToNext() => Go(_inner.MoveToNext());

        public override bool MoveToNextAttribute() => Go(_inner.MoveToNextAttribute());

        public override bool MoveToNextNamespace(XPathNamespaceScope namespaceScope) => Go(_inner.MoveToNextNamespace(namespaceScope));

        public override bool MoveToParent() => Go(_inner.MoveToParent());

        public override bool MoveToPrevious() => Go(_inner.MoveToPrevious());
    }
}
