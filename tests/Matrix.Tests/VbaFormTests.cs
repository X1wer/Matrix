// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Forms;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>How windows of macros look: read from what Excel has written, and from what somebody has spoilt.</summary>
public class VbaFormTests
{
    private const string Code = """
        Private Sub cmdMegse_Click()
            Unload Me
        End Sub

        Private Sub cmdMentes_Click()
            Dim sor As Long
            sor = Cells(Rows.Count, 1).End(xlUp).Row + 1
            Cells(sor, 1).Value = txtNev.Text
            Unload Me
        End Sub

        Private Sub UserForm_Initialize()
            cboVaros.AddItem "Szeged"
        End Sub
        """;

    /// <summary>The windows Excel has made ("forms-by-excel.zip"): the streams of each, and what Excel says about everything on them.</summary>
    internal static (Dictionary<string, List<(string Path, byte[] Bytes)>> Forms, string[] Seen) OfExcel()
    {
        using var zip = new ZipArchive(new MemoryStream(PivotExcelTests.Sample("forms-by-excel.zip")));
        byte[] Bytes(ZipArchiveEntry e)
        {
            using var s = e.Open();
            using var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        }
        var forms = zip.Entries.Where(e => e.FullName.Contains('/')).GroupBy(e => e.FullName.Split('/')[0]).ToDictionary(g => g.Key, g => g.Select(e => (e.FullName[(g.Key.Length + 1)..], Bytes(e))).ToList());
        return (forms, Encoding.UTF8.GetString(Bytes(zip.GetEntry("seen.txt")!)).Split('\n'));
    }

    /// <summary>A workbook with the windows of Excel, one with pictures, and macros with a class of their own.</summary>
    internal static byte[] Workbook()
    {
        var forms = OfExcel().Forms;
        return VbaSample.Workbook(new VbaSample
        {
            CodePage = 1252,
            Modules =
            [
                new Module("ThisWorkbook", VbaModuleKind.Document, ""), new Module("Munka1", VbaModuleKind.Document, ""),
                .. forms.Select(f => new Module(f.Key, VbaModuleKind.Form, f.Key == "Vevo" ? Code.Replace("\r", "") : "Option Explicit") { Streams = f.Value }),
                new Module("Kepek", VbaModuleKind.Form, "") { Look = FormSample.WithPictures() },
                new Module("Modul1", VbaModuleKind.Standard, "Sub VevoFelvetele()\n    Vevo.Show\nEnd Sub\n\nSub KosarProba()\n    Dim k As New Kosar, t As Tetel\n    t.Nev = \"alma\": t.Ar = 300\n    k.Betesz t\n    t.Nev = \"tej\": t.Ar = 450\n    k.Betesz t\n    Range(\"A1\").Value = k.Darab\n    Range(\"B1\").Value = k.Osszesen\nEnd Sub"),
                new Module("Tipusok", VbaModuleKind.Standard, "Public Type Tetel\n    Nev As String\n    Ar As Currency\nEnd Type"),
                new Module("Kosar", VbaModuleKind.Class, "Private mTetelek() As Tetel, mDarab As Long\n\nPublic Sub Betesz(t As Tetel)\n    mDarab = mDarab + 1\n    ReDim Preserve mTetelek(1 To mDarab)\n    mTetelek(mDarab) = t\nEnd Sub\n\nPublic Property Get Darab() As Long\n    Darab = mDarab\nEnd Property\n\nPublic Property Get Osszesen() As Currency\n    Dim i As Long\n    For i = 1 To mDarab\n        Osszesen = Osszesen + mTetelek(i).Ar\n    Next\nEnd Property"),
            ],
        }.Build());
    }

    private static VbaForm Read(FormSample look) => VbaProject.Read(new VbaSample { Modules = [new Module("Ablak", VbaModuleKind.Form, "") { Look = look }] }.Build()).Modules[0].Form!;

    [Fact]
    public void WindowsOfExcelAreReadAsItSays()
    {
        var (wrong, compared) = ExcelForms.Compare(Workbook(), OfExcel().Seen);
        Assert.True(wrong.Count == 0, string.Join("\n", wrong.Take(4)));
        Assert.True(compared > 1800, compared.ToString());
    }

    [Fact]
    public void WhatStandsOnWhat()
    {
        var project = VbaProject.Of(Matrix.Sheets.Files.XlsxReader.Read(Workbook(), System.Globalization.CultureInfo.GetCultureInfo("hu-HU")))!;
        Assert.True(project.IsWhole);
        var form = project.Modules.First(m => m.Name == "Vevo").Form!;
        Assert.Equal("Új vásárló felvétele", form.Window.Caption);
        Assert.Equal((270.0, 264.75), (form.Window.Width, form.Window.Height));
        string Tree(VbaControl c) => c.Name + (c.Children.Count > 0 ? "(" + string.Join(" ", c.Children.Select(Tree)) + ")" : "");
        Assert.Equal("Vevo(cimNev txtNev cimVaros cboVaros kerFizetes(optKp optKartya) chkLevel lstCsoport lapok(Page1(txtMegj) Page2(cimSzazalek scrSzazalek)) cmdMentes cmdMegse)", Tree(form.Window));
        var save = form.Window.All.First(c => c.Name == "cmdMentes");
        Assert.Equal((VbaControlKind.CommandButton, "Mentés", true, false, "M", true), (save.Kind, save.Caption, save.IsDefault, save.IsCancel, save.Accelerator, save.Font.IsBold));
        Assert.Equal(["Megjegyzés", "Kedvezmény"], form.Window.All.First(c => c.Name == "lapok").Tabs.Select(t => t.Caption));
        // Other modules have none, and neither has a window whose look is not there.
        Assert.All(project.Modules.Where(m => m.Kind != VbaModuleKind.Form), m => Assert.Null(m.Form));
        Assert.Null(VbaProject.Read(new VbaSample { Modules = [new Module("Ures", VbaModuleKind.Form, "") { Streams = [] }] }.Build()).Modules[0].Form);
    }

    [Fact]
    public void PicturesComeOutAsTheyWentIn()
    {
        var form = Read(FormSample.WithPictures());
        Assert.True(form.IsWhole);
        VbaControl Of(string name) => form.Window.All.First(c => c.Name == name);
        Assert.Equal(FormSample.Bitmap(8, 8, 250, 240, 200), form.Window.Picture);
        Assert.Equal(FormSample.Bitmap(24, 16, 200, 30, 30), Of("kep0").Picture);
        Assert.Equal((0, 1, 3), (Of("kep0").PictureSizeMode, Of("kep1").PictureSizeMode, Of("kep3").PictureSizeMode));
        Assert.Equal((0, 2), (Of("kep3").PictureAlignment, Of("kep0").PictureAlignment));
        Assert.Equal((0, "Mentés", 2), (Of("gomb").PicturePosition, Of("gomb").Caption, Of("gomb").TextAlign));
        Assert.Equal(FormSample.Bitmap(10, 30, 20, 60, 220), Of("keret").Picture);
        Assert.Equal("bent", Of("keret").Children[0].Caption);
        Assert.Equal("Kép nélkül – őű", Of("szoveg").Caption);
    }

    [Fact]
    public void ColoursOfWindowsAreKnown()
    {
        Assert.Equal((255, 0, 0), VbaColors.Of(255));
        Assert.Equal((0x12, 0x34, 0x56), VbaColors.Of(0x563412));
        Assert.Equal((255, 255, 255), VbaColors.Of(VbaControl.WindowColor));
        Assert.Equal((240, 240, 240), VbaColors.Of(VbaControl.ButtonFace));
        Assert.Equal((240, 240, 240), VbaColors.Of(0x8000FFFF));
    }

    /// <summary>A window of which a part could not be read, or with a control of another program on it, is not opened: something might be missing, or be started.</summary>
    [Theory]
    [InlineData("Vevo.Show")]
    [InlineData("Dim v As Vevo\nSet v = New Vevo")]
    [InlineData("Dim v As New Vevo\nv.Show")]
    [InlineData("Load Vevo")]
    public void SomeWindowsAreNotOpened(string body)
    {
        string Key(Module form) => string.Join(",", VbaTry.Read(new Calc(), VbaTry.Project(VbaTry.Whole(body), form)).Problems.Take(1).Select(p => p.Key + " " + p.Args[0]));
        Assert.Equal("", Key(new Module("Vevo", VbaModuleKind.Form, "") { Look = new FormSample() }));
        Assert.Equal("macro.vba.form Vevo", Key(new Module("Vevo", VbaModuleKind.Form, "") { Streams = [] }));
        var good = new FormSample().Label("a", 100, 100, "a").Streams();
        Assert.Equal("macro.vba.form Vevo", Key(new Module("Vevo", VbaModuleKind.Form, "") { Streams = [("f", good[0].Bytes[..^6]), .. good.Skip(1)] }));
        Assert.Equal("macro.vba.control Vevo.idegen", Key(new Module("Vevo", VbaModuleKind.Form, "") { Look = new FormSample().Label("a", 1, 1, "a").Add("idegen", 0x8003, 10, 10, [1, 2, 3, 4]) }));
        // What it hears is looked at as well, before anything starts.
        Assert.Equal("macro.vba.outside Shell", Key(new Module("Vevo", VbaModuleKind.Form, "Private Sub a_Click()\nShell \"calc\"\nEnd Sub") { Look = new FormSample().Label("a", 1, 1, "a") }));
        Assert.Equal("", Key(new Module("Vevo", VbaModuleKind.Form, "Private Sub nincs_ilyen_Click()\nShell \"calc\"\nEnd Sub") { Look = new FormSample().Label("a", 1, 1, "a") }));
        Assert.Equal("macro.vba.arguments a_Click", Key(new Module("Vevo", VbaModuleKind.Form, "Private Sub a_Click(x)\nx = 1\nEnd Sub") { Look = new FormSample().Label("a", 1, 1, "a") }));
        Assert.Equal("macro.vba.unsupported UserForm_Resize", Key(new Module("Vevo", VbaModuleKind.Form, "Private Sub UserForm_Resize()\nx = 1\nEnd Sub") { Look = new FormSample() }));
    }

    // ---- Spoilt ones ----

    [Fact]
    public void LiesAreNotBelieved()
    {
        var good = new FormSample().Label("a", 100, 100, "a").Label("b", 100, 800, "b").Streams();
        VbaForm? With(Action<byte[]> change)
        {
            var f = (byte[])good[0].Bytes.Clone();
            change(f);
            return VbaProject.Read(new VbaSample { Modules = [new Module("Ablak", VbaModuleKind.Form, "") { Streams = [("f", f), .. good.Skip(1)] }] }.Build()).Modules[0].Form;
        }
        Assert.Equal(2, With(_ => { })!.Window.Children.Count);
        // Behind the head and the list of classes: how many there are.
        const int sites = 26;
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(good[0].Bytes.AsSpan(sites)));
        // Four thousand million things on it.
        var many = With(f => BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(sites), uint.MaxValue))!;
        Assert.True(!many.IsWhole && many.Window.Children.Count <= 2);
        Assert.False(With(f => BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(sites + 4), uint.MaxValue - 3)) is null);
        // Its head is not one at all, or longer than everything.
        Assert.False(With(f => f[0] = 9)!.IsWhole);
        Assert.False(With(f => f[3] = 0xFF)!.IsWhole);
        // Frames in frames in frames: only so deep.
        var deep = new FormSample { First = 1000 }.Label("legbelul", 0, 0, "x");
        for (var i = 30; i > 0; i--)
        {
            deep = new FormSample { First = i }.Frame("k" + i, 0, 0, deep);
        }
        var read = Read(deep);
        Assert.True(!read.IsWhole && read.Window.All.Count() is > 5 and < 30, read.Window.All.Count().ToString());
        // Three frames that all have the same number, and so the same storage.
        var same = new FormSample().Frame("egy", 0, 0, new FormSample().Label("x", 0, 0, "x"));
        Assert.True(Read(same).IsWhole);
    }

    /// <summary>Broken anywhere: no error, no waiting, no flood of memory. With MATRIX_LONG=seed x rounds as long as wanted.</summary>
    [Fact]
    public void DamagedWindowsNeverBreakTheProgram()
    {
        var (seed, rounds) = (3, 4_000);
        if (Environment.GetEnvironmentVariable("MATRIX_LONG")?.Split('x') is [var s, var r])
        {
            (seed, rounds) = (int.Parse(s), int.Parse(r));
        }
        var random = new Random(seed);
        var forms = OfExcel().Forms.Values.Append(FormSample.WithPictures().Streams()).ToList();
        var (most, slowest, read) = (0L, TimeSpan.Zero, 0);
        for (var round = 0; round < rounds; round++)
        {
            var streams = forms[random.Next(forms.Count)].ToDictionary(x => x.Path, x => x.Bytes);
            for (var k = random.Next(1, 5); k > 0; k--)
            {
                var name = streams.Keys.Where(p => p[^1] is 'f' or 'o' or 'x' or 'e').ElementAt(random.Next(streams.Keys.Count(p => p[^1] is 'f' or 'o' or 'x' or 'e')));
                var bytes = (byte[])streams[name].Clone();
                if (bytes.Length < 8)
                {
                    continue;
                }
                var at = random.Next(bytes.Length);
                switch (random.Next(6))
                {
                    case 0:
                        bytes[at] = (byte)random.Next(256);
                        break;
                    case 1:
                        bytes[at] ^= (byte)(1 << random.Next(8));
                        break;
                    case 2:
                        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(Math.Min(at & ~3, bytes.Length - 4)), random.Next(4) switch { 0 => -1, 1 => int.MaxValue, 2 => int.MinValue, _ => random.Next(300) });
                        break;
                    case 3:
                        bytes = bytes[..at];
                        break;
                    case 4:
                        bytes = [.. bytes[..at], .. new byte[random.Next(1, 9)], .. bytes[at..]];
                        break;
                    default:
                        // The head says that something else is there.
                        bytes[4 + random.Next(4)] ^= (byte)(1 << random.Next(8));
                        break;
                }
                streams[name] = bytes;
            }
            var before = GC.GetAllocatedBytesForCurrentThread();
            var watch = Stopwatch.StartNew();
            var form = VbaFormReader.Read("Ablak", p => streams.GetValueOrDefault(p), Encoding.Latin1);
            if (form is not null)
            {
                read++;
                foreach (var c in form.Window.All)
                {
                    Assert.True(double.IsFinite(c.Left + c.Top + c.Width + c.Height + c.ScrollWidth + c.ScrollHeight + c.TabWidth + c.TabHeight) && c.Font.Size is > 0 and < 3000 && c.Font.Name.Length > 0 && c.Zoom is >= 10 and <= 400);
                    _ = VbaColors.Of(c.BackColor);
                }
            }
            (most, slowest) = (Math.Max(most, GC.GetAllocatedBytesForCurrentThread() - before), watch.Elapsed > slowest ? watch.Elapsed : slowest);
        }
        Assert.True(read > rounds / 2 && most < 20_000_000 && slowest < TimeSpan.FromSeconds(3), $"{read}, {most:N0} bytes, {slowest}");
    }
}
