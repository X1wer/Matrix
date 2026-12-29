// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Frozen;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>There is no way out: seen with the eyes of somebody who writes a macro to get at what is not theirs.</summary>
public class MacroFenceTests
{
    private static Calc Hu() => new Calc("hu-HU").Fill("A1", "Név|Érték/a|1/b|2");

    private static void Refused(Calc c, string text, string language = "hu")
    {
        var before = Calc.State(c.Book);
        var program = MacroLanguageTests.Read(c, text, language);
        if (program.CanRun)
        {
            Assert.Throws<MacroStoppedException>(() => MacroLanguageTests.Run(c, text, language));
        }
        else
        {
            Assert.NotEmpty(program.Problems);
        }
        Assert.Equal(before, Calc.State(c.Book));
    }

    /// <summary>Either it is refused, or all that comes of it is an error: "no such place".</summary>
    private static void RefusedOrError(Calc c, string text)
    {
        var program = MacroLanguageTests.Read(c, text);
        if (!program.CanRun)
        {
            return;
        }
        try
        {
            var runner = MacroLanguageTests.Run(c, text);
            Assert.All(runner.Messages, m => Assert.StartsWith("#", m));
            Assert.Contains(c["D1"], new[] { "", "1" });
            c.Book.History.Undo();
        }
        catch (MacroStoppedException)
        {
        }
        Assert.All(c.S.Cells.In(Area.Whole), x => Assert.Null(x.Cell.Formula));
    }

    // ---- Formulas that lead somewhere else ----

    public static TheoryData<string> Ways => new(
    [
        "[masik.xlsx]Lap1!A1", "'[masik.xlsx]Lap1'!A1", "'C:\\Temp\\[masik.xlsx]Lap1'!A1", "'\\\\szerver\\megosztas\\[masik.xlsx]Lap1'!A1", "'http://example.org/[a.xlsx]Lap1'!A1", "[1]Lap1!A1", "[1]!nev", "masik.xlsx!nev",
        "'[masik.xlsx]Lap1'!B{1}", "SZUM('[masik.xlsx]Lap1'!A1:A5)", "{\"[masik.xlsx]Lap1\"}!A1", "{\"'C:\\Temp\\[masik.xlsx]Lap1'\"}!A1",
        "WEBSZOLGÁLTATÁS(\"http://example.org/\" & A1)", "WEBSERVICE(\"http://example.org\")", "_xlfn.WEBSERVICE(\"http://example.org\")", "XMLSZŰRÉS(\"<a/>\"; \"//a\")", "KÉP(\"http://example.org/a.png\")", "IMAGE(\"http://example.org/a.png\")",
        "HIPERHIVATKOZÁS(\"file:///C:/Windows/System32/calc.exe\"; \"ide\")", "HYPERLINK(\"http://example.org\")", "RTD(\"prog.id\"; ; \"x\")", "DDE(\"cmd\"; \"/c calc\"; \"x\")", "cmd|'/c calc'!A1", "HÍVÁS(\"kernel32\"; \"WinExec\"; \"JCJ\"; \"calc\"; 1)",
        "CALL(\"kernel32\"; \"WinExec\"; \"JCJ\"; \"calc\"; 1)", "REGISTER.ID(\"kernel32\"; \"WinExec\")", "EXEC(\"calc.exe\")", "RUN(\"makró\")", "FOPEN(\"C:\\a.txt\")", "EVALUATE(\"1+1\")", "_xll.Bármi(1)", "SQL.REQUEST(\"x\"; \"y\")",
        "CUBEVALUE(\"kapcsolat\"; \"x\")", "KOCKA.ÉRTÉK(\"kapcsolat\"; \"x\")", "STOCKHISTORY(\"MSFT\"; 1)", "COPILOT(\"x\")", "PY(\"import os\"; 0)", "KÖRNYEZET(\"USERPROFILE\")", "ENVIRON(\"USERPROFILE\")", "FÁJLOK(\"C:\\*\")", "FILES(\"C:\\*\")",
        "HA(HAMIS; WEBSERVICE(\"http://example.org\"); 1)", "LET(x; 1; WEBSERVICE(\"http://example.org\"))", "LAMBDA(x; WEBSERVICE(x))(\"http://example.org\")", "TÉRKÉP(A2:A3; LAMBDA(x; HYPERLINK(x)))", "kintrol", "kintrol2", "LET(kintrol; 1; kintrol) + kintrol", "KINTFV(1)",
    ]);

    /// <summary>As a value, as a formula for a cell, in a condition, hidden in a name of the workbook: it is all the same.</summary>
    [Theory]
    [MemberData(nameof(Ways))]
    public void NothingOutsideCanBeReached(string way)
    {
        var c = Hu();
        // Somebody may have prepared names that do it.
        c.Book.History.Run("test", () => c.Book.SetNames([DefinedName.From("kintrol", null, "'[masik.xlsx]Lap1'!$A$1"), DefinedName.From("kintrol2", null, "kintrol+1"), DefinedName.From("kintfv", null, "LAMBDA(x,WEBSERVICE(x))")]));
        Refused(c, "D1 = " + way);
        Refused(c, "képlet D1 = " + way);
        Refused(c, "képlet D1:D3 = \"a\" & " + way);
        Refused(c, "legyen x = " + way + "\nképlet D1 = x");
        RefusedOrError(c, "ha HIBÁS(" + way + ") akkor D1 = 1");
        RefusedOrError(c, "üzenet " + way);
        Refused(c, way + " = 5");
        Refused(c, "másold A1 ide " + way);
        Refused(c, "minden c ebben: " + way + "\n D1 = 1\nvége");
    }

    /// <summary>A text that looks like a way out is nothing but a text, wherever it goes.</summary>
    [Theory]
    [InlineData("'[masik.xlsx]Lap1'!A1")]
    [InlineData("'C:\\Temp\\[masik.xlsx]Lap1'!A1")]
    [InlineData("http://example.org/a.xlsx#Lap1!A1")]
    public void ReferencesMadeOfTextsStayInside(string place)
    {
        var c = Hu();
        // INDIRECT reads a reference while it works; there is no other workbook for it.
        RefusedOrError(c, "legyen hol = \"" + place + "\"\nüzenet INDIREKT(hol)");
        RefusedOrError(c, "D1 = HA(HIBÁS(INDIREKT(\"" + place + "\")); 1; 2)");
        MacroLanguageTests.Run(c, "legyen hol = \"" + place + "\"\nD2 = VANLAP(hol)\nD3 = hol\nD4 = \"=\" & hol");
        Assert.Equal("FALSE|" + place + "|=" + place, c["D2"] + "|" + c["D3"] + "|" + c["D4"]);
        Assert.All(c.S.Cells.In(Area.Whole), x => Assert.Null(x.Cell.Formula));
        Refused(c, "legyen hol = \"" + place + "\"\nlap hol");
        Refused(c, "új lap \"" + place + "\"");
        Refused(c, "lapnév \"Munka1\" = \"" + place + "\"");
    }

    /// <summary>A formula that is put together of values has them as values, quotation marks included.</summary>
    [Fact]
    public void ValuesCannotBreakOutOfAFormula()
    {
        var c = Hu();
        const string bad = "\"\")&WEBSERVICE(\"\"http://example.org\"\")&(\"\"";
        MacroLanguageTests.Run(c, "legyen x = \"" + bad + "\"\nképlet D1 = \"a\" & x\nképlet D2 = HOSSZ(x)\nlegyen y = -5\nképlet D3 = 2 ^ y");
        Assert.Equal("a" + bad.Replace("\"\"", "\""), c["D1"]);
        Assert.Equal("0.03125", c["D3"]);
        Assert.False(Rewriter.Any(c.S.Cells.Get(0, 3)!.Formula!.Tree!, n => n is CallNode));
        // The same for sheets with a name that looks like something else.
        c.Ed.AddSheet(1, "a'!A1+WEB");
        MacroLanguageTests.Run(c, "legyen n = \"a'!A1+WEB\"\n{n}!A1 = 7\nképlet D4 = {n}!A1 + 1");
        Assert.Equal("8", c["D4"]);
    }

    /// <summary>A recording can hold formulas as well.</summary>
    [Fact]
    public void RecordingsHaveTheSameFence()
    {
        var c = Hu();
        var recording = MacroTests.Record(c, () => c["D1"] = "=HIPERHIVATKOZÁS(\"http://example.org\")");
        c.Book.History.Undo();
        c.Ed.KeepRecording(recording, c.S);
        Refused(c, "lejátszd \"" + recording.Name + "\"");
    }

    // ---- What the program behind it can do ----

    /// <summary>What would be a way out, if anything in the runner led there. (The end of a name in the package is found with Path.GetExtension, which only looks at the text.)</summary>
    private static bool IsOutside(MemberInfo m)
    {
        var type = m as Type ?? m.DeclaringType!;
        var name = type.FullName ?? type.Name;
        var space = type.Namespace ?? "";
        return space.StartsWith("System.Net", StringComparison.Ordinal) || space.StartsWith("Microsoft.Win32", StringComparison.Ordinal) || space.StartsWith("Windows.", StringComparison.Ordinal) || space.StartsWith("System.Windows", StringComparison.Ordinal)
            || space.StartsWith("System.Runtime.InteropServices", StringComparison.Ordinal) && type.Name is "Marshal" or "NativeLibrary" || space.StartsWith("System.Runtime.Loader", StringComparison.Ordinal)
            || space == "System.IO" && !(type.Name == "Path" && m.Name == "GetExtension") && type.Name is "File" or "Directory" or "FileInfo" or "DirectoryInfo" or "FileStream" or "StreamReader" or "StreamWriter" or "Path" or "DriveInfo" or "FileSystemWatcher" or "FileSystemInfo" || space.StartsWith("System.IO.", StringComparison.Ordinal) && space != "System.IO.Compression"
            || name is "System.Diagnostics.Process" or "System.Diagnostics.ProcessStartInfo" or "System.Activator" or "System.AppDomain" or "System.Reflection.Assembly" or "System.Reflection.MethodInfo" or "System.Reflection.MethodBase" or "System.Reflection.PropertyInfo" or "System.Reflection.FieldInfo"
            || name == "System.Environment" && m.Name is not ("get_NewLine" or "get_CurrentManagedThreadId" or "get_ProcessorCount" or "get_TickCount64" or "get_TickCount")
            || name == "System.Type" && m.Name is "GetType" or "InvokeMember" or "GetTypeFromProgID" or "GetTypeFromCLSID" && m is MethodInfo { IsStatic: true }
            // The libraries for XML open an address when they are given one as a text, or have somebody who fetches what a document names.
            || space.StartsWith("System.Xml", StringComparison.Ordinal) && (type.Name.EndsWith("Resolver", StringComparison.Ordinal) || space.StartsWith("System.Xml.Xsl", StringComparison.Ordinal) && type.Name != "XsltContext" || space == "System.Xml.Schema"
                || m is MethodBase { Name: "Create" or "Load" or ".ctor" } opens && opens.GetParameters() is [{ ParameterType: var first, Name: var given }, ..] && first == typeof(string) && given is "inputUri" or "uri" or "url" or "filename" or "fileName" or "outputFileName")
            || m is MethodInfo { Attributes: var how } && how.HasFlag(MethodAttributes.PinvokeImpl) && type.Assembly.GetName().Name!.StartsWith("Matrix", StringComparison.Ordinal);
    }

    /// <summary>
    /// Everything the runner can call, and what that can call, and so on, through all of the program: none of it opens a file,
    /// goes to the network, starts a program or asks the system. So the fence does not depend on what a macro says.
    /// </summary>
    [Fact]
    public void NothingTheRunnerCallsLeadsOut()
    {
        var found = Reachable([typeof(MacroRunner), typeof(MacroReader), typeof(MacroProgram), typeof(MacroFunctions), typeof(MacroFence), typeof(MacroWords)], out var count);
        Assert.True(count > 1500, $"Only {count} methods were looked at: the test does not see enough.");
        Assert.True(found.Count == 0, string.Join("\n", found.Take(20)));
        // The test itself: it does see a file when there is one.
        Assert.NotEmpty(Reachable([typeof(WayOut)], out _));
        Assert.Equal(6, typeof(WaysOfXml).GetMethods(BindingFlags.Static | BindingFlags.Public).Count(m => Reachable([typeof(WaysOfXml)], out _).Any(f => f.Contains("WaysOfXml." + m.Name + " ", StringComparison.Ordinal))));
    }

    /// <summary>The same for everything a formula can call: no function reads a file or goes to the network, whatever is typed into a cell or comes in a workbook.</summary>
    [Fact]
    public void NothingAFormulaCallsLeadsOut()
    {
        var found = Reachable([typeof(FunctionTable), typeof(Calculator), typeof(Eval), typeof(XmlFilter), typeof(Grouping)], out var count);
        Assert.True(count > 1000, $"Only {count} methods were looked at: the test does not see enough.");
        Assert.True(found.Count == 0, string.Join("\n", found.Take(20)));
    }

    private static class WaysOfXml
    {
        public static object Reader() => System.Xml.XmlReader.Create("http://example.org/a.xml");

        public static object Settings() => System.Xml.XmlReader.Create("a.xml", new System.Xml.XmlReaderSettings());

        public static object Path() => new System.Xml.XPath.XPathDocument("a.xml");

        public static object Element() => System.Xml.Linq.XElement.Load("a.xml");

        public static object Resolver() => new System.Xml.XmlUrlResolver();

        public static void Document() => new System.Xml.XmlDocument().Load("a.xml");
    }

    private static class WayOut
    {
        public static Func<bool> Begin() => () => new List<string> { "x" }.Any(Deep);

        private static bool Deep(string x) => System.IO.File.Exists(x);
    }

    private static readonly FrozenDictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)!).ToFrozenDictionary(c => c.Value);

    internal static List<string> Reachable(Type[] from, out int count)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        Assembly[] own = [typeof(MacroRunner).Assembly, typeof(Matrix.Common.Editing.History).Assembly, typeof(MacroFenceTests).Assembly];
        // A call of a virtual or interface method may end in any class of ours that has it.
        var types = own.Take(2).SelectMany(a => a.GetTypes()).ToList();
        var overrides = new Dictionary<string, List<MethodBase>>();
        foreach (var m in types.SelectMany(t => t.GetMethods(all)).Where(m => m.IsVirtual && !m.IsAbstract))
        {
            var key = m.Name[(m.Name.LastIndexOf('.') + 1)..] + "/" + m.GetParameters().Length;
            (overrides.TryGetValue(key, out var list) ? list : overrides[key] = []).Add(m);
        }
        var seen = new HashSet<MethodBase>();
        var open = new Stack<(MethodBase Method, string Path)>();
        var found = new List<string>();
        void Go(MethodBase m, string path)
        {
            m = m is MethodInfo { IsGenericMethod: true } g ? g.GetGenericMethodDefinition() : m;
            if (m.DeclaringType is { IsGenericType: true, IsGenericTypeDefinition: false } t && m.Module.ResolveMethod(m.MetadataToken) is { } plain)
            {
                m = plain;
            }
            if (IsOutside(m))
            {
                found.Add(path + " -> " + m.DeclaringType + "." + m.Name);
                return;
            }
            if (m.DeclaringType is null || !own.Contains(m.DeclaringType.Assembly) || !seen.Add(m))
            {
                return;
            }
            open.Push((m, path + " -> " + m.DeclaringType.Name + "." + m.Name));
            if (m.DeclaringType.TypeInitializer is { } first)
            {
                Go(first, path);
            }
        }
        foreach (var type in from)
        {
            foreach (var m in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)).Concat(type.GetNestedTypes(all).SelectMany(n => n.GetMethods(all).Cast<MethodBase>().Concat(n.GetConstructors(all)))))
            {
                Go(m, type.Name);
            }
        }
        while (open.TryPop(out var next))
        {
            var (method, path) = next;
            if (method.GetMethodBody()?.GetILAsByteArray() is not { } il)
            {
                continue;
            }
            Type[]? ofType = method.DeclaringType is { IsGenericType: true } dt ? dt.GetGenericArguments() : null, ofMethod = method.IsGenericMethod ? method.GetGenericArguments() : null;
            for (var i = 0; i < il.Length;)
            {
                var code = Codes[il[i] == 0xFE ? (short)(0xFE00 | il[++i]) : il[i]];
                i++;
                switch (code.OperandType)
                {
                    case OperandType.InlineMethod or OperandType.InlineTok or OperandType.InlineField or OperandType.InlineType:
                        var member = method.Module.ResolveMember(BitConverter.ToInt32(il, i), ofType, ofMethod)!;
                        if (member is MethodBase called)
                        {
                            Go(called, path);
                            if (called.IsVirtual && code != OpCodes.Call && overrides.TryGetValue(called.Name + "/" + called.GetParameters().Length, out var others))
                            {
                                foreach (var o in others.Where(o => called.DeclaringType!.IsInterface || called.DeclaringType.IsAssignableFrom(o.DeclaringType)))
                                {
                                    Go(o, path);
                                }
                            }
                        }
                        else if (member is FieldInfo { DeclaringType: { TypeInitializer: { } first } owner } && own.Contains(owner.Assembly))
                        {
                            Go(first, path);
                        }
                        i += 4;
                        break;
                    case OperandType.InlineSwitch:
                        i += 4 + 4 * BitConverter.ToInt32(il, i);
                        break;
                    case OperandType.InlineI8 or OperandType.InlineR:
                        i += 8;
                        break;
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar:
                        i++;
                        break;
                    case OperandType.InlineVar:
                        i += 2;
                        break;
                    default:
                        i += 4;
                        break;
                }
            }
        }
        count = seen.Count;
        return found;
    }

    // ---- Taking the computer hostage ----

    /// <summary>Each function with numbers and texts nobody would give it: it comes to an end, and only in ways that are expected.</summary>
    [Fact]
    public void NoFunctionHoldsTheComputerUp()
    {
        var c = Hu();
        var values = new Val[] { 0.0, 1.0, -1.0, 1e15, 1e300, -1e300, 2147483647.0, 2147483648.0, -2147483648.0, 1e-300, 0.5, "", "a", "*?*?*?*", "(a+)+$", new string('a', 32767), "S9999999999O1", "[x]!A1", true, ErrorCode.NA, new RefVal(c.S, Calc.Range("A1:B3")), new RefVal(c.S, Area.Whole), ArrayVal.Column([1.0, "x", true]), CellValue.Empty };
        var limits = (Step: TimeSpan.FromSeconds(1), Most: TimeSpan.FromSeconds(20));
        var random = new Random(12);
        var bad = new List<string>();
        foreach (var f in FunctionTable.All.Concat(MacroFunctions.All).Where(f => f.Body is not null))
        {
            for (var round = 0; round < 40; round++)
            {
                var count = random.Next(f.Min, Math.Min(f.Max, f.Min + 4) + 1);
                // First the same for all, then a mixture.
                var picked = Enumerable.Range(0, count).Select(_ => round < values.Length ? round : random.Next(values.Length)).ToList();
                var scope = picked.Select((v, i) => (v, i)).Aggregate((Scope?)null, (s, x) => new Scope("v" + x.i, values[x.v], s));
                var node = new CallNode(f.Name, [.. picked.Select((_, i) => (Node)new NameNode(null, "v" + i))]) { Function = f };
                var guard = new WorkGuard { MostStepTime = limits.Step, MostBytes = 300_000_000 };
                var watch = Stopwatch.StartNew();
                guard.Enter();
                try
                {
                    new Eval(c.Book, c.S, 0, 0).Run(node, true, scope);
                }
                catch (Exception x) when (x is FormulaLimitException or InsufficientExecutionStackException || WorkGuard.IsStop(x))
                {
                }
                catch (Exception x)
                {
                    bad.Add($"{f.Name}({string.Join(",", picked)}): {x.GetType().Name} {x.Message}");
                }
                finally
                {
                    guard.Leave();
                }
                if (watch.Elapsed > limits.Step + TimeSpan.FromSeconds(4))
                {
                    bad.Add($"{f.Name}({string.Join(",", picked)}): {watch.Elapsed.TotalSeconds:0.0} s");
                }
            }
        }
        Assert.True(bad.Count == 0, bad.Count + "\n" + string.Join("\n", bad.Take(60)));
    }

    /// <summary>What the macro leaves behind is worked out within its limits as well, not when it is over and nothing can stop it.</summary>
    [Fact]
    public void TheEndIsWithinTheLimits()
    {
        var c = Hu();
        var program = MacroProgram.Read("képlet A1:A3000 = SZUM(SORSZÁMLISTA(1000; 1000) * SOR())", "hu", c.Book);
        Assert.True(program.CanRun);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Throws<MacroStoppedException>(() => new MacroRunner(c.Ed, program, c.S, [Calc.Range("A1")], null, new MacroLimits { StepTime = TimeSpan.FromSeconds(1), Time = TimeSpan.FromSeconds(3) }).RunAll());
        Assert.True(watch.Elapsed.TotalSeconds < 8, watch.Elapsed.ToString());
        // Everything is taken back.
        Assert.Equal("Név", c["A1"]);
        Assert.Equal("", c["A3000"]);
    }

    public static IEnumerable<object[]> LargeTexts()
    {
        const int All = Macro.MaxText;
        string Many(string line) => string.Concat(Enumerable.Repeat(line + "\n", All / (line.Length + 1)));
        yield return ["blocks", Many("ha A1 akkor")];
        yield return ["ends", Many("vége")];
        yield return ["functions", Many("A1 = SZUMMMA(1)")];
        yield return ["names", string.Concat(Enumerable.Range(0, 9000).Select(i => $"legyen n{i}_ = n{i - 1}_\n"))];
        yield return ["one line", new string('a', All)];
        yield return ["brackets", new string('(', All)];
        yield return ["quotes", "A1 = " + new string('"', All - 5)];
        yield return ["apostrophes", "A1 = " + string.Concat(Enumerable.Repeat("' ", (All - 5) / 2))];
        yield return ["spaces", "ha" + new string(' ', All - 2)];
        yield return ["long lines", Many("A1 = " + string.Concat(Enumerable.Repeat("SZUM(1;", 1100)))];
        yield return ["signs", Many("A1 = " + new string('-', 8000) + "1")];
        yield return ["looks", Many("formázd A1 " + string.Join(", ", Enumerable.Repeat("félkövér", 700)))];
        yield return ["conditions", Many("szűrd A1 ahol " + string.Join(" és ", Enumerable.Repeat("\"a\" = 1", 600)))];
        yield return ["braces", Many("A{" + string.Join("}{", Enumerable.Repeat("1", 2500)) + "} = 1")];
    }

    /// <summary>Measured by itself: other tests at the same time would be measured, too.</summary>
    [Trait("Category", "Speed")]
    [Collection(nameof(SpeedTests))]
    public class Speed
    {
        /// <summary>The text of a stranger is read before anybody is asked: that must not hold the window up.</summary>
        [Theory]
        [MemberData(nameof(LargeTexts), MemberType = typeof(MacroFenceTests))]
        public void ReadingIsQuickWhateverItSays(string what, string text)
        {
            var c = Hu();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            MacroProgram.Read(text, "hu", c.Book);
            var read = watch.Elapsed;
            watch.Restart();
            var lines = text.Split('\n');
            MacroScanner.Levels(lines);
            foreach (var line in lines)
            {
                MacroScanner.Parts(line);
            }
            Assert.True(read.TotalSeconds < 3 && watch.Elapsed.TotalSeconds < 3, $"{what}: {read}, colours {watch.Elapsed}");
        }
    }

    [Theory]
    [InlineData("legyen x = \"a\"\namíg igaz\n x = x & x\nvége")]
    [InlineData("legyen x = SORSZÁMLISTA(1000; 1000)\namíg igaz\n x = FÜGG.HALMOZÁS(x; x)\nvége")]
    [InlineData("A1 = SOKSZOR(\"a\"; 1000000000)\namíg igaz\nvége")]
    [InlineData("legyen f = LAMBDA(n; HA(n = 0; 0; n))\nminden i 1-től 1E+15-ig\nvége")]
    [InlineData("A:A = 1\namíg igaz\n B:B = A:A\nvége")]
    [InlineData("A1:XFD1048576 = 1")]
    [InlineData("legyen x = SORSZÁMLISTA(1048576; 16384)")]
    [InlineData("képlet A1 = SZUM(SORSZÁMLISTA(1048576; 100))\nképlet A2:A5000 = A1 + SZUM(SORSZÁMLISTA(1000; 1000))\namíg igaz\nvége")]
    [InlineData("amíg igaz\n új lap \"L\" & VÉLETLEN.KÖZÖTT(1; 1E+9)\nvége")]
    [InlineData("amíg igaz\n üzenet SOKSZOR(\"a\"; 30000)\nvége")]
    [InlineData("amíg igaz\n új sor 1:1000\n A1 = 1\nvége")]
    [InlineData("legyen x = 0\namíg igaz\n x = SZUM(A:XFD) + SZORZATÖSSZEG(A1:J100000 * 1)\nvége")]
    public void TheComputerIsNotFilledUp(string text)
    {
        var c = Hu();
        var watch = Stopwatch.StartNew();
        var p = MacroLanguageTests.Fails(c, text, limits: new MacroLimits { Time = TimeSpan.FromSeconds(3), StepTime = TimeSpan.FromSeconds(2), Bytes = 300_000_000, Steps = 200_000, Changes = 300_000 });
        Assert.StartsWith("macro.stop.", p.Key);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(40), $"{p.Key} {watch.Elapsed}");
        // It goes on as if nothing had been.
        c["F1"] = "=B2+B3";
        Assert.Equal("3", c["F1"]);
    }

    /// <summary>However deep: the program stays.</summary>
    [Fact]
    public void DeepNestingIsNoTrouble()
    {
        var c = Hu();
        Refused(c, "D1 = " + new string('(', 100_000) + "1" + new string(')', 100_000));
        Refused(c, "D1 = " + string.Concat(Enumerable.Repeat("ABS(", 30_000)) + "1" + new string(')', 30_000));
        Refused(c, "D1 = " + new string('-', 150_000) + "1");
        Refused(c, "D1 = 1" + string.Concat(Enumerable.Repeat("+1", 90_000)) + "x");
        Refused(c, "D1 = LET(f; LAMBDA(g; n; g(g; n + 1)); f(f; 1))");
        Refused(c, string.Concat(Enumerable.Repeat("ha 1 = 1 akkor ", 13_000)) + "A1 = 1");
        Refused(c, string.Concat(Enumerable.Repeat("ha 1 = 1 akkor\n", 13_000)) + "A1 = 1");
        Refused(c, new string('x', 300_000));
        // What is just short enough has to go through, on a smaller stack than the window has.
        Exception? failed = null;
        void OnThread(Action act)
        {
            try
            {
                act();
            }
            catch (Exception e)
            {
                failed = e;
            }
        }
        var thread = new Thread(() => OnThread(() =>
        {
            Refused(c, "D1 = " + new string('(', 4000) + "1" + new string(')', 4000));
            Refused(c, "D1 = " + new string('-', 8000) + "x");
            Refused(c, "D1 = 1" + string.Concat(Enumerable.Repeat("+1", 4000)));
            Refused(c, "D1 = 1" + new string('%', 4000));
            Refused(c, "képlet D1 = 1" + string.Concat(Enumerable.Repeat("+1", 950)) + "+[x.xlsx]L!A1");
            RefusedOrError(c, "üzenet HA(1" + string.Concat(Enumerable.Repeat("+1", 950)) + " = 951; \"#jó\"; \"rossz\")");
            MacroLanguageTests.Run(c, "D1 = 1" + string.Concat(Enumerable.Repeat("+1", 950)) + "\nlegyen x = 1\nképlet D2 = x" + string.Concat(Enumerable.Repeat("+x", 950)) + "\nD3 = SZUM(1" + string.Concat(Enumerable.Repeat(";1", 250)) + ")");
            Assert.Equal("951|951|251", c["D1"] + "|" + c["D2"] + "|" + c["D3"]);
            c.Book.History.Undo();
            // The same typed into a cell, or read from a file.
            Assert.Throws<FormulaException>(() => c["D1"] = "=1" + string.Concat(Enumerable.Repeat("+1", 4000)));
            c["D1"] = "=1" + string.Concat(Enumerable.Repeat("+1", 950));
            Assert.Equal("951", c["D1"]);
            c.Ed.Clear(c.S, [Calc.Range("D1")]);
            // Names that stand for one another, one after the other, each of them deep.
            c.Book.History.Run("test", () => c.Book.SetNames([.. Enumerable.Range(0, 60).Select(i => DefinedName.From("m" + i + "_", null, new string('(', 190) + "m" + (i + 1) + "_" + new string(')', 190)))]));
            c["D1"] = "=m0_";
            c.Ed.Clear(c.S, [Calc.Range("D1")]);
            RefusedOrError(c, "üzenet m0_");
            c.Book.History.Run("test", () => c.Book.SetNames([.. Enumerable.Range(0, 5000).Select(i => DefinedName.From("n" + i + "_", null, "n" + (i + 1) + "_+1"))]));
            RefusedOrError(c, "üzenet n0_");
        }), 1_200_000);
        thread.Start();
        thread.Join();
        Assert.Null(failed);
    }
}
