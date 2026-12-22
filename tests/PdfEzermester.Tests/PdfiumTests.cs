// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using PdfEzermester.Core.Pdf;

namespace PdfEzermester.Tests;

public class PdfiumTests
{
    [Fact]
    public void OpensRendersAndReadsText()
    {
        using var doc = PdfiumDocument.Open(Samples.Get("minta-excel.pdf"));
        Assert.True(doc.PageCount >= 1);
        var (w, h) = doc.PageSize(0);
        Assert.True(w > 100 && h > 100);
        var image = doc.Render(0, 72);
        Assert.Equal((int)Math.Round(w), image.PixelWidth);
        var glyphs = doc.Glyphs(0);
        Assert.True(glyphs.Count > 20);
        Assert.All(glyphs, g => Assert.InRange(g.X, -1, w + 1));
        Assert.All(glyphs, g => Assert.InRange(g.Y, -1, h + 1));
        var text = string.Concat(glyphs.Select(g => g.Text));
        Assert.False(string.IsNullOrWhiteSpace(text));
    }

    [Fact]
    public void RejectsWhatIsNotAPdf()
    {
        Assert.Throws<NotAPdfException>(() => PdfiumDocument.Open(Samples.Get("kep.png")));
    }

    [Fact]
    public void SavesACopyThatOpensAgain()
    {
        using var tmp = new TempDir();
        var copy = tmp.File("copy.pdf");
        using (var doc = PdfiumDocument.Open(Samples.Get("minta-ppt.pdf")))
        {
            doc.SaveCopy(copy);
        }
        using var again = PdfiumDocument.Open(copy);
        Assert.True(again.PageCount >= 1);
        Assert.False(again.IsEncrypted);
    }
}
