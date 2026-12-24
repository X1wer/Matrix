// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;
using Xunit;

namespace Matrix.Tests;

public class DamageTests
{
    private static readonly CultureInfo Hu = CultureInfo.GetCultureInfo("hu-HU");

    [Fact]
    public void DamagedFilesGiveAnUnderstandableError()
    {
        OpenProblem Problem(byte[] b) => Assert.Throws<FileOpenException>(() => XlsxReader.Read(b, Hu)).Problem;
        Assert.Equal(OpenProblem.Empty, Problem([]));
        Assert.Equal(OpenProblem.NotKnown, Problem("hello world"u8.ToArray()));
        Assert.Equal(OpenProblem.OldFormat, Problem([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0]));
        var good = FullSample.Build();
        Assert.Equal(OpenProblem.Damaged, Problem(good[..(good.Length / 2)]));
        // Parts with broken pieces: either it opens, or it says why not; nothing else may happen.
        var random = new Random(7);
        var p = OoxmlPackage.Read(good);
        var parts = p.PartNames.Where(n => n.EndsWith(".xml") || n.EndsWith(".rels")).ToList();
        for (var i = 0; i < 150; i++)
        {
            var broken = OoxmlPackage.Read(good);
            var part = parts[random.Next(parts.Count)];
            var bytes = (byte[])broken.Bytes(part)!.Clone();
            for (var k = 0; k < 3; k++)
            {
                bytes[random.Next(bytes.Length)] = (byte)" <>\"/09A&="[random.Next(10)];
            }
            broken.Set(part, bytes);
            try
            {
                var book = XlsxReader.Read(broken, Hu);
                XlsxWriter.Write(book);
            }
            catch (FileOpenException)
            {
            }
        }
    }
}
