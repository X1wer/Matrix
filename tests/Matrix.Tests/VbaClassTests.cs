// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>What the author of a macro makes himself: "Type", classes with their properties and events, and ways back with "GoSub".</summary>
public class VbaClassTests
{
    private static Module Class(string name, string text) => new(name, VbaModuleKind.Class, text.Replace("\r", ""));

    /// <summary>Runs the macro "Proba"; what it says comes back, in one line.</summary>
    private static string Do(string text, params Module[] more) => Do(new Calc(), text, more);

    private static string Do(Calc c, string text, params Module[] more)
    {
        var said = new List<string>();
        VbaTry.Run(c, VbaTry.Project(text.Contains("Sub Proba", StringComparison.Ordinal) ? text : "Sub Proba()\n" + text + "\nEnd Sub", more), q =>
        {
            said.Add(q.Text);
            return null;
        }, macro: "Proba");
        return string.Join("|", said);
    }

    private static string Refused(string text, params Module[] more)
    {
        var program = VbaTry.Read(new Calc(), VbaTry.Project(text.Contains("Sub Proba", StringComparison.Ordinal) ? text : "Sub Proba()\n" + text + "\nEnd Sub", more), "Proba");
        Assert.False(program.CanRun, text);
        return string.Join("; ", program.Problems.Select(VbaTry.Said));
    }

    private static string Fails(string text, params Module[] more)
    {
        var c = new Calc();
        var before = Calc.State(c.Book);
        var e = Assert.Throws<VbaStoppedException>(() => Do(c, text, more));
        Assert.Equal(before, Calc.State(c.Book));
        return VbaTry.Said(e.Problem);
    }

    // ---- Type ----

    private const string Types = """
        Private Type Cim
            Varos As String
            Szam As Integer
        End Type
        Public Type Ember
            Nev As String
            Kor As Long
            Lakik As Cim
            Jegyek(1 To 3) As Integer
            Lista() As String
            Barmi As Variant
            Kod As String * 4
            Tarsak As Collection
        End Type

        """;

    [Theory]
    // It is a value: a copy goes its own way.
    [InlineData("Dim a As Ember, b As Ember\na.Nev = \"Anna\"\na.Lakik.Varos = \"Eger\"\na.Jegyek(2) = 5\nb = a\nb.Nev = \"Bea\"\nb.Lakik.Varos = \"Pécs\"\nb.Jegyek(2) = 1\nMsgBox a.Nev & a.Lakik.Varos & a.Jegyek(2) & b.Nev & b.Lakik.Varos & b.Jegyek(2)", "AnnaEger5BeaPécs1")]
    // Before anything is put into it.
    [InlineData("Dim a As Ember\nMsgBox \"[\" & a.Nev & \"]\" & a.Kor & a.Jegyek(1) & IsEmpty(a.Barmi) & Len(a.Kod) & (a.Tarsak Is Nothing)", "[]00True4True")]
    // In an array, and arrays in it.
    [InlineData("Dim t(1 To 3) As Ember, i As Long\nFor i = 1 To 3\nt(i).Nev = \"n\" & i\nt(i).Lakik.Szam = i * 10\nReDim t(i).Lista(i)\nt(i).Lista(i) = \"x\" & i\nNext\nt(1) = t(3)\nt(3).Nev = \"más\"\nMsgBox t(1).Nev & t(1).Lakik.Szam & t(1).Lista(3) & UBound(t(2).Lista) & t(2).Nev", "n330x32n2")]
    [InlineData("Dim t() As Ember\nReDim t(1)\nt(0).Nev = \"a\"\nt(1).Kor = 7\nReDim Preserve t(5)\nMsgBox t(0).Nev & t(1).Kor & t(5).Kor & UBound(t)\nErase t\nReDim t(1)\nMsgBox \"[\" & t(0).Nev & \"]\"", "a705|[]")]
    [InlineData("Dim t() As Ember, u() As Ember\nReDim t(1 To 2)\nt(2).Nev = \"m\"\nu = t\nt(2).Nev = \"n\"\nMsgBox u(2).Nev & t(2).Nev & LBound(u) & IsArray(u)", "mn1True")]
    [InlineData("Dim a As Ember\nReDim a.Lista(1 To 2)\na.Lista(1) = \"p\"\na.Lista(2) = \"q\"\nReDim Preserve a.Lista(1 To 3)\na.Lista(3) = \"r\"\nMsgBox Join(a.Lista, \"\")\nErase a.Lista\nOn Error Resume Next\nMsgBox UBound(a.Lista)\nMsgBox Err.Number", "pqr|9")]
    // "With" works on the thing itself.
    [InlineData("Dim t(2) As Ember\nWith t(1)\n.Nev = \"W\"\n.Kor = 3\nWith .Lakik\n.Varos = \"Vác\"\nEnd With\n.Kor = .Kor + 1\nEnd With\nMsgBox t(1).Nev & t(1).Kor & t(1).Lakik.Varos", "W4Vác")]
    [InlineData("Dim a As Ember, b As Ember\nb.Nev = \"b\"\nWith a\n.Nev = \"a\"\na = b\n.Kor = 5\nMsgBox .Nev\nEnd With\nMsgBox a.Nev & a.Kor & b.Kor", "b|b50")]
    // Values get the type of their place.
    [InlineData("Dim a As Ember\na.Kor = \"12\"\na.Jegyek(1) = 2.5\na.Barmi = 2.5\nMsgBox TypeName(a.Kor) & a.Jegyek(1) & TypeName(a.Barmi)\nOn Error Resume Next\na.Kor = \"x\"\nMsgBox Err.Number & a.Kor", "Long2Double|1312")]
    // Always as long.
    [InlineData("Dim a As Ember, s As String * 5\na.Kod = \"abcdef\"\ns = \"xy\"\nMsgBox a.Kod & \"|\" & s & \"|\" & Len(s)\na.Kod = \"z\"\nMsgBox \"[\" & a.Kod & \"]\"\nLSet s = \"q\"\nRSet a.Kod = \"w\"\nMsgBox \"[\" & s & a.Kod & \"]\"", "abcd|xy   |5|[z   ]|[q       w]")]
    // Things in it are only pointed at.
    [InlineData("Dim a As Ember, b As Ember\nSet a.Tarsak = New Collection\nb = a\nb.Tarsak.Add 5\nMsgBox a.Tarsak.Count & a.Tarsak(1)", "15")]
    public void SeveralValuesHaveOneName(string body, string said) => Assert.Equal(said, Do(Types + "Sub Proba()\n" + body + "\nEnd Sub"));

    [Fact]
    public void ProceduresGetAndGiveThem()
    {
        Assert.Equal("Dani8|Dani9|Új1|3", Do(Types + """
            Private kozos As Ember
            Sub Proba()
                Dim a As Ember, t(1) As Ember
                a.Nev = "Dani": a.Kor = 7
                Idosit a
                MsgBox a.Nev & a.Kor
                t(1) = a
                Idosit t(1)
                MsgBox t(1).Nev & t(1).Kor
                a = Uj("Új")
                MsgBox a.Nev & a.Kor
                kozos.Kor = 1
                Novel kozos.Kor
                Novel kozos.Kor
                MsgBox kozos.Kor
            End Sub
            Sub Idosit(e As Ember)
                e.Kor = e.Kor + 1
            End Sub
            Sub Novel(ByRef n As Long)
                n = n + 1
            End Sub
            Function Uj(nev As String) As Ember
                Uj.Nev = nev
                Uj.Kor = 1
            End Function
            """));
        // From another module; the own one of the same name comes first there.
        Assert.Equal("5", Do("Sub Proba()\nDim p As Pont\np.x = 5\nMsgBox p.x\nEnd Sub", new Module("Module2", VbaModuleKind.Standard, "Public Type Pont\nx As Double\nEnd Type")));
        Assert.Equal("7", Do("Private Type Pont\nz As Double\nEnd Type\nSub Proba()\nDim p As Pont, q As Module2.Pont\np.z = 7\nq.x = 1\nMsgBox p.z\nEnd Sub", new Module("Module2", VbaModuleKind.Standard, "Public Type Pont\nx As Double\nEnd Type")));
        // Words of the language can be names in it.
        Assert.Equal("3x", Do("Type T\nDate As Long\nName As String\nType As Integer\nEnd Type\nSub Proba()\nDim a As T\na.Date = 3\na.Name = \"x\"\nMsgBox a.Date & a.Name\nEnd Sub"));
    }

    [Theory]
    [InlineData("Dim a As Ember\nMsgBox a")]
    [InlineData("Dim a As Ember, v\nv = a")]
    [InlineData("Dim a As Ember, k As New Collection\nk.Add a")]
    [InlineData("Dim a As Ember\nRange(\"A1\").Value = a")]
    [InlineData("Dim a As Ember\na.Nincs = 5")]
    [InlineData("Dim a As Ember\na = 5")]
    [InlineData("Dim a As Ember\nIf a = a Then Beep")]
    [InlineData("Dim a As Ember, c As Cim\na = c")]
    [InlineData("Dim a(2) As Ember, x\nFor Each x In a\nNext")]
    [InlineData("Dim a(2) As Ember, x\nx = a")]
    [InlineData("Dim a(2) As Ember, k As New Collection\nk.Add a")]
    [InlineData("Dim a(2) As Ember\nMsgBox Join(a)")]
    [InlineData("Dim a() As Ember, c() As Cim\nReDim c(1)\na = c")]
    [InlineData("Dim a(2) As Ember\nMasnak a\nEnd Sub\nSub Masnak(c() As Cim)")]
    [InlineData("Dim a(2) As Ember\nMasnak a\nEnd Sub\nSub Masnak(c)")]
    [InlineData("Dim a(2) As Long\nMasnak a\nEnd Sub\nSub Masnak(c() As Cim)")]
    public void OnlyTheSameGoTogether(string body) => Refused(Types + "Sub Proba()\n" + body + "\nEnd Sub");

    [Fact]
    public void TypesCannotGrowWithoutEnd()
    {
        Refused("Type A\nx As B\nEnd Type\nType B\ny As A\nEnd Type\nSub Proba()\nDim a As A\nEnd Sub");
        Refused("Type A\nx As A\nEnd Type\nSub Proba()\nDim a As A\nEnd Sub");
        // Ten of ten of ten…
        var many = string.Concat(Enumerable.Range(1, 9).Select(n => $"Type T{n}\n" + string.Concat(Enumerable.Range(0, 10).Select(i => $"x{i} As {(n == 1 ? "Long" : "T" + (n - 1))}\n")) + "End Type\n"));
        Assert.Contains("macro.vba.size", Refused(many + "Sub Proba()\nDim a As T9\nEnd Sub"));
        var deep = string.Concat(Enumerable.Range(1, 5000).Select(n => $"Type T{n}\nx As {(n == 1 ? "Long" : "T" + (n - 1))}\nEnd Type\n"));
        Refused(deep + "Sub Proba()\nDim a As T5000\nEnd Sub");
        // One that is not understood does no harm as long as nobody uses it.
        Assert.Equal("1", Do("Type A\nx As Valami.Ismeretlen\ny As New Collection\nEnd Type\nSub Proba()\nMsgBox 1\nEnd Sub"));
    }

    // ---- GoSub ----

    [Theory]
    [InlineData("Dim s\nGoSub Egy\nGoSub Ketto\nMsgBox s\nExit Sub\nEgy:\ns = s & 1\nReturn\nKetto:\ns = s & 2\nGoSub Egy\nReturn", "121")]
    [InlineData("Dim i, s\nFor i = 0 To 4\nOn i GoSub A, B, C\ns = s & \".\"\nNext\nMsgBox s\nExit Sub\nA: s = s & \"a\": Return\nB: s = s & \"b\": Return\nC: s = s & \"c\"\nReturn", ".a.b.c..")]
    [InlineData("Dim i\ni = 2\nOn i GoTo X, Y\nMsgBox \"nem\"\nX:\nMsgBox \"x\"\nY:\nMsgBox \"y\"", "y")]
    [InlineData("On 7 GoTo X\nMsgBox \"tovább\"\nExit Sub\nX: MsgBox \"x\"", "tovább")]
    [InlineData("On Error Resume Next\nReturn\nMsgBox Err.Number\nOn -1 GoTo X\nMsgBox Err.Number\nX:", "3|5")]
    [InlineData("10 GoSub 100\n20 MsgBox \"kész\"\n30 Exit Sub\n100 MsgBox \"száz\"\n110 Return", "száz|kész")]
    [InlineData("On Error GoTo Hiba\nError 11\nExit Sub\nHiba:\nMsgBox Err.Number", "11")]
    public void ItComesBack(string body, string said) => Assert.Equal(said, Do(body));

    [Fact]
    public void WithoutAnEndItIsStopped()
    {
        Assert.Contains("28", Fails("Ide:\nGoSub Ide"));
        Assert.Contains("macro.vba.noLabel", Refused("GoSub Sehol"));
    }

    // ---- Static ----

    [Fact]
    public void ItRemembersFromCallToCall()
    {
        Assert.Equal("123|1|2", Do("""
            Sub Proba()
                MsgBox Kov & Kov & Kov
                MsgBox Masik
                MsgBox Masik
            End Sub
            Function Kov() As Long
                Static n As Long
                n = n + 1
                Kov = n
            End Function
            Static Function Masik()
                Dim m
                m = m + 1
                Masik = m
            End Function
            """));
        // Between two runs it would remember in Excel, but not here: a macro that counts on that is not begun.
        Assert.Contains("macro.vba.static", Refused("Static be As Boolean\nbe = Not be\nIf be Then MsgBox 1"));
        // Each thing has its own.
        Assert.Equal("121", Do("Dim a As New Sz, b As New Sz\nMsgBox a.Kov & a.Kov & b.Kov", Class("Sz", "Function Kov()\nStatic n\nn = n + 1\nKov = n\nEnd Function")));
    }

    // ---- Classes ----

    private static readonly Module Szamla = Class("Szamla", """
        Option Explicit
        Private mNev As String
        Private mOsszeg As Currency
        Private mTetelek As Collection
        Public Megjegyzes As String
        Public Barmi As Variant

        Private Sub Class_Initialize()
            Set mTetelek = New Collection
            mNev = "névtelen"
        End Sub

        Public Property Get Nev() As String
            Nev = mNev
        End Property
        Public Property Let Nev(ByVal uj As String)
            If Len(uj) = 0 Then Err.Raise 5, "Szamla", "Üres név"
            mNev = uj
        End Property

        Public Property Get Osszeg() As Currency
            Osszeg = mOsszeg
        End Property

        Public Sub Hozzaad(ByVal mi As String, Optional ByVal mennyi As Currency = 1)
            mTetelek.Add mi
            mOsszeg = mOsszeg + mennyi
        End Sub

        Public Property Get Tetel(ByVal i As Long) As String
            Tetel = mTetelek(i)
        End Property
        Public Property Let Tetel(ByVal i As Long, ByVal mi As String)
            mTetelek.Add mi, After:=i
            mTetelek.Remove i
        End Property

        Public Property Get Tetelek() As Collection
            Set Tetelek = mTetelek
        End Property
        Public Property Set Tetelek(ByVal mas As Collection)
            Set mTetelek = mas
        End Property

        Public Function Masolat() As Szamla
            Set Masolat = New Szamla
            Masolat.Nev = mNev & " másolata"
            Masolat.Hozzaad "összesen", Me.Osszeg
        End Function

        Friend Sub Dupla(n As Long)
            n = n * 2
        End Sub
        """);

    [Theory]
    [InlineData("Dim s As Szamla\nSet s = New Szamla\nMsgBox s.Nev\ns.Nev = \"Bolt\"\ns.Hozzaad \"tej\", 350\ns.Hozzaad \"kifli\"\nMsgBox s.Nev & s.Osszeg & s.Tetel(2) & s.Tetelek.Count & TypeName(s.Osszeg)", "névtelen|Bolt351kifli2Currency")]
    // "As New": it is made when it is first used, and again after "Nothing".
    [InlineData("Dim s As New Szamla\ns.Nev = \"a\"\nSet s = Nothing\nMsgBox s.Nev & (s Is Nothing)", "névtelenFalse")]
    // Two of them have nothing in common; two variables can hold the same.
    [InlineData("Dim a As New Szamla, b As New Szamla, c As Szamla\na.Nev = \"a\"\nb.Nev = \"b\"\nSet c = a\nc.Nev = \"c\"\nMsgBox a.Nev & b.Nev & (a Is c) & (a Is b)", "cbTrueFalse")]
    // Variables of it that everybody sees.
    [InlineData("Dim s As New Szamla\ns.Megjegyzes = 12\nMsgBox TypeName(s.Megjegyzes) & s.Megjegyzes\ns.Barmi = Array(1, 2, 3)\nMsgBox s.Barmi(1)\nSet s.Barmi = Range(\"A1\")\nMsgBox TypeName(s.Barmi)", "String12|2|Range")]
    // Properties with values, and with things.
    [InlineData("Dim s As New Szamla, k As New Collection\ns.Hozzaad \"x\"\ns.Hozzaad \"y\"\ns.Tetel(1) = \"z\"\nMsgBox s.Tetel(1) & s.Tetel(2)\nk.Add \"k\"\nSet s.Tetelek = k\nMsgBox s.Tetel(1) & s.Tetelek(1)", "zy|kk")]
    // When nobody knows what the variable holds.
    [InlineData("Dim s As Object, v\nSet s = New Szamla\ns.Nev = \"o\"\ns.Hozzaad mi:=\"p\", mennyi:=5\nSet v = s\nMsgBox v.Nev & v.Tetel(1) & v.Osszeg & v.Tetelek(1) & TypeName(v)\nv.Megjegyzes = \"m\"\nMsgBox s.Megjegyzes\nv.Tetel(1) = \"új\"\nMsgBox v.Tetel(1)", "op5pSzamla|m|új")]
    [InlineData("Dim k As New Collection, i\nFor i = 1 To 3\nk.Add New Szamla, \"k\" & i\nk(i).Nev = \"n\" & i\nNext\nDim s As Szamla\nFor Each s In k\nMsgBox s.Nev\nNext\nMsgBox k(\"k2\").Nev", "n1|n2|n3|n2")]
    // What a procedure of it is given can be changed there.
    [InlineData("Dim s As New Szamla, n As Long, o As Object\nn = 5\ns.Dupla n\nMsgBox n\nSet o = s\no.Dupla n\nMsgBox n\ns.Dupla (n)\nMsgBox n", "10|20|20")]
    [InlineData("Dim s As New Szamla\ns.Nev = \"e\"\ns.Hozzaad \"x\", 9\nWith s.Masolat\nMsgBox .Nev & .Osszeg & .Tetel(1)\nEnd With", "e másolata9összesen")]
    // Errors come back to the one who has called.
    [InlineData("Dim s As New Szamla\nOn Error Resume Next\ns.Nev = \"\"\nMsgBox Err.Number & Err.Description & Err.Source & s.Nev", "5Üres névSzamlanévtelen")]
    [InlineData("Dim s As Szamla\nOn Error Resume Next\ns.Nev = \"x\"\nMsgBox Err.Number\nErr.Clear\nMsgBox s.Nev\nMsgBox Err.Number", "91|91")]
    [InlineData("Dim s As Object\nSet s = New Szamla\nOn Error Resume Next\nMsgBox s.Szin\nMsgBox Err.Number", "438")]
    [InlineData("Dim s As Szamla\nOn Error Resume Next\nSet s = New Collection\nMsgBox Err.Number & (s Is Nothing)", "13True")]
    [InlineData("Dim t(1 To 2) As Szamla\nSet t(2) = New Szamla\nt(2).Nev = \"tömb\"\nMsgBox t(2).Nev & (t(1) Is Nothing) & (TypeOf t(2) Is Szamla) & (TypeOf t(2) Is Collection)", "tömbTrueTrueFalse")]
    public void ThingsOfAClass(string body, string said)
    {
        // An undeclared member is known only because the whole project is.
        var more = body.Contains("Szin", StringComparison.Ordinal) ? [Szamla, Class("Masik", "Public Szin As Long")] : new[] { Szamla };
        Assert.Equal(said, Do(body, more));
    }

    [Theory]
    [InlineData("Dim s As New Szamla\ns.Osszeg = 5")]
    [InlineData("Dim s As New Szamla\ns.Nincs")]
    [InlineData("Dim s As New Szamla\nMsgBox s.mNev")]
    [InlineData("Dim s As New Szamla\nx = s.Hozzaad(\"a\")")]
    [InlineData("Dim s As New Szamla\ns.Hozzaad")]
    [InlineData("Dim s As New Szamla\ns.Class_Initialize")]
    [InlineData("MsgBox Szamla.Nev")]
    [InlineData("Dim s As New Szamla, d As Double\ns.Dupla d")]
    public void WhatExcelWouldNotTake(string body) => Refused(body, Szamla);

    /// <summary>The usual ways classes are used, together.</summary>
    [Theory]
    // A stack, with an array that grows and a property that is counted with.
    [InlineData("Dim v As New Verem, i\nFor i = 1 To 5\nv.Tesz i * i\nNext\nv.Hatar = v.Hatar + 1\nMsgBox v.Vesz & v.Vesz & v.Mennyi & v.Hatar & v.Ures\nDo Until v.Ures\nv.Vesz\nLoop\nOn Error Resume Next\nv.Vesz\nMsgBox Err.Number - vbObjectError & Err.Description", "251631False|513Üres a verem")]
    [InlineData("Dim v As New Verem\nCall v.Tesz(3)\nv.Tesz (4)\nv.Mind 5, 6, 7\nMsgBox Join(v.Szoveg, \";\") & v.Szoveg()(1) & UBound(v.Szoveg)", "3;4;5;6;744")]
    // Each of them holds the next.
    [InlineData("Dim e As Szem, u As Szem, i\nFor i = 1 To 4\nSet u = New Szem\nu.Ertek = i\nSet u.Kov = e\nSet e = u\nNext\nDim s\nDo Until u Is Nothing\ns = s & u.Ertek\nSet u = u.Kov\nLoop\nMsgBox s & e.Kov.Kov.Ertek & e.Hossz", "432124")]
    [InlineData("Dim e As New Szem, f As New Szem\ne.Ertek = 1\nSet e.Kov = f\ne.Kov.Ertek = e.Ertek + 1\ne.Kov.Ertek = e.Kov.Ertek * 10\nSelect Case f.Ertek\nCase 20: MsgBox \"húsz\"\nEnd Select\nIf e.Kov.Ertek > 5 And Not e Is f Then MsgBox e.Magam Is e", "húsz|True")]
    // Constants of a class are for everybody, and "Exit Property" leaves.
    [InlineData("Dim e As New Szem, s As Szinek\ns = szKek\nMsgBox s & szPiros & e.Nev(szKek) & e.Nev(7)", "51kék?")]
    // Sorted in an array, and given to a procedure that changes it.
    [InlineData("Dim t(1 To 3) As Szem, i, j, x As Szem\nFor i = 1 To 3\nSet t(i) = New Szem\nt(i).Ertek = (i * 5) Mod 7\nNext\nFor i = 1 To 2\nFor j = i + 1 To 3\nIf t(i).Ertek > t(j).Ertek Then\nSet x = t(i)\nSet t(i) = t(j)\nSet t(j) = x\nEnd If\nNext j, i\nMsgBox t(1).Ertek & t(2).Ertek & t(3).Ertek", "135")]
    [InlineData("Dim a() As Long, e As New Szem\nReDim a(1 To 3)\na(2) = 4\ne.Duplaz a\nMsgBox a(2) & e.Osszeg(1, 2, 3) & e.Koszon() & e.Koszon(\"Szia\")", "86HelloSzia")]
    // An error inside is dealt with inside.
    [InlineData("Dim e As New Szem\nMsgBox e.Oszt(6, 2) & e.Oszt(1, 0) & Err.Number", "3-10")]
    public void ClassesAtWork(string body, string said) => Assert.Equal(said, Do(body,
        Class("Verem", "Private t() As Variant, db As Long, mHatar As Integer\nPublic Sub Tesz(ByVal mi)\ndb = db + 1\nReDim Preserve t(1 To db)\nt(db) = mi\nEnd Sub\nPublic Sub Mind(ParamArray mik())\nDim m\nFor Each m In mik\nTesz m\nNext\nEnd Sub\nPublic Function Vesz()\nIf Ures Then Err.Raise vbObjectError + 513, \"Verem\", \"Üres a verem\"\nVesz = t(db)\ndb = db - 1\nEnd Function\nProperty Get Mennyi() As Long\nMennyi = db\nEnd Property\nProperty Get Ures() As Boolean\nUres = (db = 0)\nEnd Property\nProperty Get Hatar() As Integer\nHatar = mHatar\nEnd Property\nProperty Let Hatar(ByVal h As Integer)\nmHatar = h\nEnd Property\nFunction Szoveg() As String()\nDim s() As String, i\nReDim s(0 To db - 1)\nFor i = 1 To db\ns(i - 1) = t(i)\nNext\nSzoveg = s\nEnd Function"),
        Class("Szem", "Public Enum Szinek\nszPiros = 1\nszKek = 5\nEnd Enum\nPublic Ertek As Long\nPublic Kov As Szem\nProperty Get Hossz() As Long\nIf Kov Is Nothing Then Hossz = 1 Else Hossz = 1 + Kov.Hossz\nEnd Property\nFunction Magam() As Szem\nSet Magam = Me\nEnd Function\nProperty Get Nev(sz As Szinek) As String\nNev = \"?\"\nIf sz <> szKek Then Exit Property\nNev = \"kék\"\nEnd Property\nSub Duplaz(t() As Long)\nDim i\nFor i = LBound(t) To UBound(t)\nt(i) = t(i) * 2\nNext\nEnd Sub\nFunction Osszeg(ParamArray x())\nDim i\nFor i = 0 To UBound(x)\nOsszeg = Osszeg + x(i)\nNext\nEnd Function\nFunction Koszon(Optional mit As String = \"Hello\") As String\nKoszon = mit\nEnd Function\nFunction Oszt(a, b)\nOn Error GoTo Hiba\nOszt = a / b\nExit Function\nHiba:\nOszt = -1\nResume Vege\nVege:\nEnd Function")));

    /// <summary>Marks nobody sees in the text say what a class does as well: the consent is for them, too.</summary>
    [Fact]
    public void ConsentIsForTheMarksOfAClassToo()
    {
        static string Of(string text, bool named = false) => VbaTry.Read(new Calc(), VbaTry.Project("Sub Proba()\nEnd Sub", new Module("K", VbaModuleKind.Class, text) { IsPredeclared = named })).Digest;
        var plain = Of("Function A()\nEnd Function");
        Assert.Equal(plain, Of("Function A()\nEnd Function"));
        Assert.Equal(4, new[] { plain, Of("Function A()\nEnd Function", true), Of("Function A()\nAttribute A.VB_UserMemId = 0\nEnd Function"), Of("Function A()\nAttribute A.VB_UserMemId = -4\nEnd Function") }.Distinct().Count());
    }

    /// <summary>Properties are not only in classes.</summary>
    [Fact]
    public void ModulesHavePropertiesToo()
    {
        Assert.Equal("0|14|k5", Do("""
            Private mErtek As Long, mK As New Collection
            Sub Proba()
                MsgBox Ertek
                Ertek = 7
                Module1.Ertek = Ertek * 2
                MsgBox Module1.Ertek
                Lista("a") = "k"
                Lista("b") = 5
                MsgBox Lista("a") & Lista("b")
            End Sub
            Property Get Ertek() As Long
                Ertek = mErtek
            End Property
            Property Let Ertek(uj As Long)
                mErtek = uj
            End Property
            Property Get Lista(kulcs As String)
                Lista = mK(kulcs)
            End Property
            Property Let Lista(kulcs As String, mi)
                Set mK = mK
                mK.Add mi, kulcs
            End Property
            """));
    }

    [Fact]
    public void AClassStandsForAnother()
    {
        var alak = Class("Alak", "Public Function Terulet() As Double\nEnd Function\nPublic Property Get Nev() As String\nEnd Property\nPublic Property Let Nev(ByVal n As String)\nEnd Property");
        var negyzet = Class("Negyzet", "Implements Alak\nPublic Oldal As Double\nPrivate mN As String\nPrivate Function Alak_Terulet() As Double\nAlak_Terulet = Oldal * Oldal\nEnd Function\nPrivate Property Get Alak_Nev() As String\nAlak_Nev = \"négyzet\" & mN\nEnd Property\nPrivate Property Let Alak_Nev(ByVal n As String)\nmN = n\nEnd Property");
        var kor = Class("Kor", "Implements Alak\nPublic R As Double\nPrivate Function Alak_Terulet() As Double\nAlak_Terulet = 3 * R * R\nEnd Function\nPrivate Property Get Alak_Nev() As String\nAlak_Nev = \"kör\"\nEnd Property\nPrivate Property Let Alak_Nev(ByVal n As String)\nEnd Property");
        Assert.Equal("négyzet!4|kör3|TrueTrueFalse|Negyzet", Do("""
            Sub Proba()
                Dim n As New Negyzet, k As New Kor, a As Alak
                n.Oldal = 2: k.R = 1
                Set a = n
                a.Nev = "!"
                MsgBox a.Nev & a.Terulet
                Mutat k
                MsgBox (TypeOf a Is Alak) & (TypeOf a Is Negyzet) & (TypeOf a Is Kor)
                MsgBox TypeName(a)
            End Sub
            Sub Mutat(ByVal a As Alak)
                MsgBox a.Nev & a.Terulet
            End Sub
            """, alak, negyzet, kor));
        // A member is missing: Excel does not take that, either.
        Refused("Dim a As Alak\nSet a = New Fel\nMsgBox a.Terulet", alak, Class("Fel", "Implements Alak\nPublic X As Long"));
        // Which of two would be meant, nobody can tell here.
        Assert.Contains("macro.vba.unsupported", Fails("Dim a As Alak, o As Object\nSet a = New Negyzet\nMsgBox a.Nev\nSet o = a\nMsgBox o.Nev", alak, negyzet));
    }

    [Fact]
    public void AListOfItsOwn()
    {
        var lista = Class("Lista", """
            Private mK As New Collection
            Public Sub Add(ByVal mi, Optional kulcs)
                If IsMissing(kulcs) Then mK.Add mi Else mK.Add mi, kulcs
            End Sub
            Public Property Get Item(ByVal i As Variant) As Variant
            Attribute Item.VB_UserMemId = 0
                Item = mK(i)
            End Property
            Public Property Let Item(ByVal i As Variant, ByVal mi As Variant)
                mK.Remove i
                mK.Add mi, i
            End Property
            Public Property Get Count() As Long
                Count = mK.Count
            End Property
            Public Property Get NewEnum() As IUnknown
            Attribute NewEnum.VB_UserMemId = -4
            Attribute NewEnum.VB_MemberFlags = "40"
                Set NewEnum = mK.[_NewEnum]
            End Property
            """);
        const string Body = "l.Add \"a\", \"x\"\nl.Add \"b\", \"y\"\nl(\"x\") = \"c\"\nMsgBox l(1) & l(\"x\") & l.Count & l!y\nDim e, s\nFor Each e In l\ns = s & e\nNext\nMsgBox s";
        Assert.Equal("bc2b|bc", Do("Dim l As New Lista\n" + Body, lista));
        Assert.Equal("bc2b|bc", Do("Dim l As Object\nSet l = New Lista\n" + Body, lista));
        Assert.Equal("bc2b|bc", Do("Dim l\nSet l = New Lista\n" + Body, lista));
        // An ordinary collection and an array are still what they are.
        Assert.Equal("1", Do("Dim v, w(3), l As New Lista\nSet v = New Collection\nv.Add 1\nw(2) = Array(4, 5)\nMsgBox v(1)", lista));
    }

    /// <summary>The name of a class itself stands for one of them, when its author wanted that.</summary>
    [Fact]
    public void OneIsThereWithoutBeingMade() =>
        Assert.Equal("Kati|1", Do("Dim e As Ember\nSet e = Ember.Uj(\"Kati\")\nMsgBox e.Nev\nMsgBox Ember.Hanyadik", new Module("Ember", VbaModuleKind.Class, "Public Nev As String\nPrivate n As Long\nPublic Function Uj(nev As String) As Ember\nn = n + 1\nSet Uj = New Ember\nUj.Nev = nev\nEnd Function\nPublic Function Hanyadik()\nHanyadik = n\nEnd Function") { IsPredeclared = true }));

    // ---- Events ----

    private static readonly Module Ora = Class("Ora", "Public Event Utott(ByVal hanyat As Long, ByRef eleg As Boolean)\nEvent Vege()\nPublic Sub Jar(meddig As Long)\nDim i As Long, eleg As Boolean\nFor i = 1 To meddig\nRaiseEvent Utott(i, eleg)\nIf eleg Then Exit For\nNext\nRaiseEvent Vege\nEnd Sub");

    private static readonly Module Figyelo = Class("Figyelo", "Private WithEvents mOra As Ora\nPublic Nev As String\nPublic Hanyig As Long\nPublic Property Set Ora(o As Ora)\nSet mOra = o\nEnd Property\nPrivate Sub mOra_Utott(ByVal hanyat As Long, ByRef eleg As Boolean)\nMsgBox Nev & hanyat\nIf hanyat = Hanyig Then eleg = True\nEnd Sub\nPrivate Sub mOra_Vege()\nMsgBox Nev & \" vége\"\nEnd Sub");

    [Theory]
    [InlineData("Dim o As New Ora, f As New Figyelo\nf.Nev = \"f\"\nf.Hanyig = 2\nSet f.Ora = o\no.Jar 5", "f1|f2|f vége")]
    // Two hear it, one after the other.
    [InlineData("Dim o As New Ora, f As New Figyelo, g As New Figyelo\nf.Nev = \"f\"\ng.Nev = \"g\"\nSet f.Ora = o\nSet g.Ora = o\no.Jar 1", "f1|g1|f vége|g vége")]
    // Nobody any more.
    [InlineData("Dim o As New Ora, f As New Figyelo\nSet f.Ora = o\nSet f.Ora = Nothing\no.Jar 3\nMsgBox \"csend\"", "csend")]
    // One that nobody holds is gone, and hears nothing.
    [InlineData("Dim o As New Ora, f As Figyelo\nSet f = New Figyelo\nSet f.Ora = o\nSet f = Nothing\no.Jar 3\nMsgBox \"csend\"", "csend")]
    [InlineData("Dim o As New Ora, f As Figyelo, k As New Collection\nSet f = New Figyelo\nf.Nev = \"k\"\nSet f.Ora = o\nk.Add f\nSet f = Nothing\no.Jar 1\nk.Remove 1\no.Jar 1\nMsgBox \"csend\"", "k1|k vége|csend")]
    public void WhatHappensIsHeard(string body, string said) => Assert.Equal(said, Do(body, Ora, Figyelo));

    [Fact]
    public void EventsOfExcelAreNot()
    {
        Refused("Dim f As New F\nf.Kezd", Class("F", "Private WithEvents a As Application\nSub Kezd()\nSet a = Application\nEnd Sub"));
        // As long as nobody uses it, it does no harm.
        Assert.Equal("ok", Do("Dim f As New F\nf.Szol", Class("F", "Private WithEvents a As Application\nSub Szol()\nMsgBox \"ok\"\nEnd Sub")));
        Refused("Dim f As New Figyelo, o As New Ora\nSet f.Ora = o", Ora, Class("Figyelo", "Private WithEvents mOra As Ora\nPublic Property Set Ora(o As Ora)\nSet mOra = o\nEnd Property\nPrivate Sub mOra_Utott()\nEnd Sub"));
        // An error in one of them has nobody who could deal with it.
        Assert.Contains("macro.vba.error 11", Fails("Dim f As New F2, o As New Ora\nOn Error Resume Next\nSet f.O = o\no.Jar 1\nMsgBox \"tovább\"", Ora, Class("F2", "Public WithEvents O As Ora\nPrivate Sub O_Vege()\nx = 1 / 0\nEnd Sub")));
    }

    // ---- The end of a thing ----

    private static readonly Module Nyom = Class("Nyom", "Public Nev As String\nPublic Mas As Nyom\nPublic Tobb As New Collection\nPrivate Sub Class_Terminate()\nMsgBox \"-\" & Nev\nEnd Sub");

    private const string Uj = "\nFunction Uj(nev As String) As Nyom\nSet Uj = New Nyom\nUj.Nev = nev\nEnd Function";

    [Theory]
    [InlineData("Dim a As Nyom\nSet a = Uj(\"a\")\nMsgBox 1\nSet a = Nothing\nMsgBox 2", "1|-a|2")]
    // Another one still holds it.
    [InlineData("Dim a As Nyom, b As Nyom\nSet a = Uj(\"a\")\nSet b = a\nSet a = Nothing\nMsgBox 1\nSet b = Uj(\"b\")\nMsgBox 2", "1|-a|2|-b")]
    // At the end of the procedure, one after the other.
    [InlineData("Dim a As Nyom, b As Nyom\nSet b = Uj(\"b\")\nSet a = Uj(\"a\")\nMsgBox 1", "1|-a|-b")]
    // What it holds goes behind it.
    [InlineData("Dim a As Nyom\nSet a = Uj(\"a\")\nSet a.Mas = Uj(\"m\")\nSet a.Mas.Mas = Uj(\"mm\")\nSet a = Nothing\nMsgBox 1", "-a|-m|-mm|1")]
    [InlineData("Dim k As New Collection\nk.Add Uj(\"1\")\nk.Add Uj(\"2\")\nk.Add Uj(\"3\")\nk.Remove 2\nMsgBox \"x\"\nSet k = Nothing\nMsgBox \"y\"", "-2|x|-1|-3|y")]
    // Two that hold each other are never gone.
    [InlineData("Dim a As Nyom\nSet a = Uj(\"a\")\nSet a.Mas = Uj(\"b\")\nSet a.Mas.Mas = a\nSet a = Nothing\nMsgBox 1", "1")]
    // One nobody has ever taken.
    [InlineData("Uj \"e\"\nMsgBox 1\nMsgBox Uj(\"f\").Nev\nMsgBox 2", "-e|1|f|-f|2")]
    [InlineData("Dim t(1 To 2) As Nyom\nSet t(1) = Uj(\"p\")\nSet t(2) = Uj(\"q\")\nErase t\nMsgBox 1", "-p|-q|1")]
    [InlineData("With Uj(\"w\")\nMsgBox .Nev\nEnd With\nMsgBox 1", "w|-w|1")]
    [InlineData("On Error GoTo Hiba\nBajos\nExit Sub\nHiba:\nMsgBox \"hiba\"\nEnd Sub\nSub Bajos()\nDim a As Nyom\nSet a = Uj(\"b\")\nx = 1 / 0", "-b|hiba")]
    [InlineData("Dim v\nv = Array(Uj(\"r\"), 5)\nv = 1\nMsgBox 1", "-r|1")]
    public void TheEndIsTold(string body, string said) => Assert.Equal(said, Do("Sub Proba()\n" + body + "\nEnd Sub" + Uj, Nyom));

    [Fact]
    public void TheEndCanFail() => Assert.Contains("macro.vba.error 11", Fails("Dim a As New V\nOn Error Resume Next\na.X = 1\nSet a = Nothing\nMsgBox 1", Class("V", "Public X\nPrivate Sub Class_Terminate()\nX = 1 / 0\nEnd Sub")));

    /// <summary>A beginning that fails: there is nothing in the variable, and the next one who asks begins anew.</summary>
    [Fact]
    public void TheBeginningCanFail()
    {
        Assert.Equal("6True", Do("Dim a As V\nOn Error Resume Next\nSet a = New V\nMsgBox Err.Number & (a Is Nothing)", Class("V", "Private Sub Class_Initialize()\nErr.Raise 6\nEnd Sub")));
        Assert.Equal("2ok", Do("Public n\nSub Proba()\nDim a As New V\nOn Error Resume Next\na.X = 5\na.X = \"ok\"\nMsgBox n & a.X\nEnd Sub", Class("V", "Public X\nPrivate Sub Class_Initialize()\nn = n + 1\nIf n = 1 Then Err.Raise 6\nEnd Sub")));
    }

    [Fact]
    public void ManyThingsAreQuick()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("20000|3000", Do("Dim k As New Collection, i As Long, s As Szamla, o As Long\nFor i = 1 To 20000\nSet s = New Szamla\ns.Nev = \"n\"\ns.Hozzaad \"x\", 1\nk.Add s\nNext\nFor Each s In k\no = o + s.Osszeg\nNext\nMsgBox o\nDim t As Nyom, x As Long\nSet k = Nothing\nFor i = 1 To 3000\nSet t = New Nyom\nx = x + 1\nNext\nMsgBox x", Szamla, Class("Nyom", "Private Sub Class_Terminate()\nDim a\na = 1\nEnd Sub")));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), watch.Elapsed.ToString());
    }

    /// <summary>Its variables go in the order in which they stand in the text, not in which they are used.</summary>
    [Fact]
    public void WhatAThingHoldsGoesInOrder() => Assert.Equal("1|-x|-y|-z", Do("Sub Proba()\nDim h As New H\nh.Kezd\nMsgBox 1\nEnd Sub" + Uj, Nyom, Class("H", "Private x As Nyom, y As Nyom\nPrivate z As Nyom\nSub Kezd()\nSet z = Uj(\"z\")\nSet y = Uj(\"y\")\nSet x = Uj(\"x\")\nEnd Sub")));

    /// <summary>Broken, mixed up and cut: refused or stopped, and never more than that. With MATRIX_LONG=seed x rounds as long as wanted.</summary>
    [Fact]
    public void BrokenClassesDoNoHarm()
    {
        const string Main = """
            Private Type Sor
                Nev As String
                Ar(1 To 2) As Double
                Mas As Collection
                Kod As String * 3
            End Type
            Private kozos As New Bolt
            Dim sorok() As Sor
            Property Get Szorzo() As Long
                Szorzo = 2
            End Property
            Sub Proba()
                Dim b As Bolt, o As Object, i As Integer, s As Sor, f As New Fulel
                Set b = New Bolt: Set kozos = New Bolt
                Set f.Bolt = b
                ReDim sorok(3)
                For i = 0 To 3
                    sorok(i).Nev = "n" & i: sorok(i).Ar(1) = i * Szorzo
                    Set sorok(i).Mas = New Collection
                    b.Add sorok(i).Nev, sorok(i).Ar(1)
                Next i
                s = sorok(2)
                With s
                    .Nev = .Nev & "x"
                    RSet .Kod = "a"
                End With
                Set o = b
                Range("A1") = o.Osszeg & b(1) & s.Nev
                o.Nev = "z": kozos.Nev = o.Nev
                GoSub Al
                On i GoTo Vege, Al
                Dim e As Variant
                For Each e In b
                    Range("B1") = e
                Next
                Set b = Nothing
                Exit Sub
            Al:
                Valtoztat s, i
                Return
            Vege:
            End Sub
            Sub Valtoztat(r As Sor, ByRef n As Integer)
                Static hanyszor As Long
                hanyszor = hanyszor + 1
                r.Nev = "v": n = hanyszor
            End Sub
            """;
        const string Bolt = """
            Implements Alak
            Public Event Uj(ByVal mi As String)
            Private k As New Collection, mOsszeg As Double
            Public Nev As String
            Private Sub Class_Initialize()
                Nev = "bolt"
            End Sub
            Private Sub Class_Terminate()
                k.Add Nev
            End Sub
            Public Sub Add(ByVal mi As String, Optional ar As Double = 1)
                k.Add mi
                mOsszeg = mOsszeg + ar
                RaiseEvent Uj(mi)
            End Sub
            Public Property Get Osszeg() As Double
                Osszeg = mOsszeg
            End Property
            Public Property Get Item(i)
            Attribute Item.VB_UserMemId = 0
                Item = k(i)
            End Property
            Public Function Lista() As IUnknown
            Attribute Lista.VB_UserMemId = -4
                Set Lista = k.[_NewEnum]
            End Function
            Private Function Alak_Rajzol(n As Long) As Long
                Alak_Rajzol = n
            End Function
            """;
        const string Fulel = "Public WithEvents Bolt As Bolt\nPublic Hallott As Long\nPrivate Sub Bolt_Uj(ByVal mi As String)\nHallott = Hallott + Len(mi)\nIf Hallott > 5 Then Set Bolt = Nothing\nEnd Sub";
        var (seed, rounds) = (11, 700);
        if (Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x') is [var s1, var s2])
        {
            (seed, rounds) = (int.Parse(s1), int.Parse(s2));
        }
        var random = new Random(seed);
        var c = new Calc();
        var before = Calc.State(c.Book);
        string[] texts = [Main.Replace("\r", ""), Bolt.Replace("\r", ""), Fulel, "Function Rajzol(n As Long) As Long\nEnd Function"];
        var words = string.Join(' ', texts).Split(' ', '\n').Where(w => w.Length > 0).ToArray();
        var ran = 0;
        for (var round = 0; round < rounds; round++)
        {
            var mixed = texts.ToArray();
            for (var n = round == 0 ? 0 : random.Next(1, 4); n > 0; n--)
            {
                var which = random.Next(3);
                var all = mixed[which].Split(' ').ToList();
                var at = random.Next(all.Count);
                switch (random.Next(5))
                {
                    case 0:
                        all.RemoveAt(at);
                        break;
                    case 1:
                        all[at] = words[random.Next(words.Length)];
                        break;
                    case 2:
                        // A whole line goes, or stands twice.
                        var lines = mixed[which].Split('\n').ToList();
                        var line = random.Next(lines.Count);
                        if (random.Next(2) == 0)
                        {
                            lines.RemoveAt(line);
                        }
                        else
                        {
                            lines.Insert(random.Next(lines.Count), lines[line]);
                        }
                        all = [.. string.Join('\n', lines).Split(' ')];
                        break;
                    default:
                        all.Insert(at, random.Next(5) switch { 0 => "(", 1 => ")", 2 => ",", 3 => "Set", _ => "\n" });
                        break;
                }
                mixed[which] = string.Join(' ', all);
            }
            var project = VbaTry.Project(mixed[0], Class("Bolt", mixed[1]), Class("Fulel", mixed[2]), Class("Alak", mixed[3]));
            var macro = project.Modules[0].Procedures.FirstOrDefault(p => p is { Kind: VbaProcedureKind.Sub, NeedsValues: false });
            if (macro is null || new VbaCompiler(project, c.Book).Compile(project.Modules[0], macro) is not { CanRun: true } program)
            {
                Assert.True(round > 0, macro is null ? "" : string.Join("; ", new VbaCompiler(project, c.Book).Compile(project.Modules[0], macro).Problems.Select(VbaTry.Said)));
                continue;
            }
            ran++;
            try
            {
                if (new VbaRunner(c.Ed, program, c.S, [Calc.Range("A1")], null, new Matrix.Sheets.Macros.MacroLimits { Steps = 20_000, Time = TimeSpan.FromSeconds(2) }).RunAll())
                {
                    c.Book.History.Undo();
                }
                Assert.True(round > 0 || Calc.State(c.Book) == before);
            }
            catch (VbaStoppedException e)
            {
                Assert.True(e.Problem.Key != "macro.stop.other" && round > 0, $"round {round}: {VbaTry.Said(e.Problem)} {e.InnerException}\n" + string.Join("\n----\n", mixed));
            }
            Assert.Equal(before, Calc.State(c.Book));
        }
        Assert.True(ran > rounds / 10, ran.ToString());
    }

    // ---- The fence ----

    [Theory]
    [InlineData("Dim a As New R\na.M", "Sub M()\nShell \"calc\"\nEnd Sub")]
    [InlineData("Dim a As Object\nSet a = New R\na.M", "Sub M()\nShell \"calc\"\nEnd Sub")]
    [InlineData("Dim a\nSet a = New R\nx = a.M", "Property Get M()\nM = Environ(\"USERNAME\")\nEnd Property")]
    [InlineData("Dim a\nSet a = New R\na.M = 1", "Property Let M(x)\nKill \"a\"\nEnd Property")]
    [InlineData("Dim a\nSet a = New R\nSet a.M = Nothing", "Property Set M(x)\nKill \"a\"\nEnd Property")]
    [InlineData("Dim a As New R\na.x = 1", "Public x\nPrivate Sub Class_Initialize()\nShell \"calc\"\nEnd Sub")]
    [InlineData("Set a = New R", "Private Sub Class_Terminate()\nShell \"calc\"\nEnd Sub")]
    [InlineData("Dim a\nSet a = New R\nx = a(1)", "Function M(i)\nAttribute M.VB_UserMemId = 0\nShell \"calc\"\nEnd Function")]
    [InlineData("Dim a, e\nSet a = New R\nFor Each e In a\nNext", "Function M() As IUnknown\nAttribute M.VB_UserMemId = -4\nShell \"calc\"\nEnd Function")]
    [InlineData("Dim a As New R", "Private o As New WshShell\nSub M()\nEnd Sub\nPrivate Sub Class_Initialize()\no.Run \"calc\"\nEnd Sub")]
    [InlineData("Dim a As R\nSet a = CreateObject(\"R\")", "Sub M()\nEnd Sub")]
    [InlineData("GoSub X\nExit Sub\nX: Shell \"calc\"\nReturn", "")]
    [InlineData("On 1 GoTo Shell\nShell:\nVBA.Shell \"calc\"", "")]
    public void ClassesDoNotLeadOut(string body, string text) => Refused(body, Class("R", text));

    /// <summary>What nobody uses may do what it likes: it is never begun.</summary>
    [Fact]
    public void OnlyWhatIsUsedCounts() => Assert.Equal("1", Do("Dim a As New R\nMsgBox a.Jo", Class("R", "Function Jo()\nJo = 1\nEnd Function\nSub Rossz()\nShell \"calc\"\nEnd Sub"), Class("S", "Private Sub Class_Initialize()\nShell \"calc\"\nEnd Sub\nPublic Property Get Jo()\nKill \"x\"\nEnd Property")));

    [Fact]
    public void WithoutAnEndTheyAreStopped()
    {
        Assert.Contains("28", Fails("Dim a As New V\nMsgBox a.X", Class("V", "Public X\nPrivate m As V\nPrivate Sub Class_Initialize()\nSet m = New V\nEnd Sub")).Replace("macro.stop.memory", "28"));
        Assert.Contains("28", Fails("Dim a As New V\nMsgBox a.P", Class("V", "Property Get P()\nP = Me.P\nEnd Property")));
    }
}
