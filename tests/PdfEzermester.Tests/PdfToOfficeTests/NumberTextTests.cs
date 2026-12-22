// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using PdfEzermester.Core.Text;

namespace PdfEzermester.Tests.PdfToOfficeTests;

public class NumberTextTests
{
    [Theory]
    [InlineData("1 234,5", 1234.5, false)]
    [InlineData("1.234,5", 1234.5, false)]
    [InlineData("1,234.5", 1234.5, false)]
    [InlineData("-12", -12.0, false)]
    [InlineData("(12)", -12.0, false)]
    [InlineData("12,5%", 0.125, true)]
    [InlineData("1 234 567", 1234567.0, false)]
    [InlineData("0.125", 0.125, false)]
    [InlineData("1.234.567", 1234567.0, false)]
    public void NumbersInTheUsualWritings(string text, double value, bool percent)
    {
        var parsed = NumberText.Parse(text);
        Assert.NotNull(parsed);
        Assert.Equal(value, parsed.Value.Number, 9);
        Assert.Equal(percent, parsed.Value.Percent);
    }

    [Fact]
    public void NoBreakSpacesAndTheMinusSignCount()
    {
        Assert.Equal(1234.0, NumberText.Parse("1" + (char)0x00A0 + "234")!.Value.Number);
        Assert.Equal(1234.0, NumberText.Parse("1" + (char)0x202F + "234")!.Value.Number);
        Assert.Equal(-5.0, NumberText.Parse((char)0x2212 + "5")!.Value.Number);
    }

    [Theory]
    [InlineData("1,234")]
    [InlineData("abc")]
    [InlineData("12 34")]
    [InlineData("1.2.3")]
    [InlineData("")]
    [InlineData("12a")]
    public void AmbiguousOrTextIsNotANumber(string text) => Assert.Null(NumberText.Parse(text));

    [Fact]
    public void CellsKeepTheirLook()
    {
        var ft = NumberText.Cell("120 000 Ft")!;
        Assert.Equal(120000.0, ft.Number);
        Assert.Equal("#,##0\\ \"Ft\"", ft.Format);
        var eur = NumberText.Cell("€ 12,50")!;
        Assert.Equal(12.5, eur.Number);
        Assert.Equal("\"€\"#,##0.00", eur.Format);
        var date = NumberText.Cell("2026.01.31")!;
        Assert.Equal(46053.0, date.Number); // Excel's serial number of that day
        Assert.Equal("yyyy.mm.dd", date.Format);
        Assert.Equal("dd.mm.yyyy", NumberText.Cell("31.01.2026")!.Format);
        Assert.Equal("yyyy-mm-dd", NumberText.Cell("2026-01-31")!.Format);
        Assert.Equal("0.0%", NumberText.Cell("12,5%")!.Format);
        Assert.Equal("0%", NumberText.Cell("25%")!.Format);
        Assert.Null(NumberText.Cell("Lakbér"));
        Assert.Null(NumberText.Cell("2026.02.30"));
    }
}
