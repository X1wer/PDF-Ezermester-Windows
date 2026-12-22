// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using PdfEzermester.Core.Util;

namespace PdfEzermester.Tests;

public class PageRangesTests
{
    [Fact]
    public void ParsesTheUsualForms()
    {
        var parts = PageRanges.Parse("1-3, 5; 8-  ,-2 4 – 2", 10);
        Assert.Equal([0, 1, 2], parts[0]);
        Assert.Equal([4], parts[1]);
        Assert.Equal([7, 8, 9], parts[2]);
        Assert.Equal([0, 1], parts[3]);
        Assert.Equal([3, 2, 1], parts[4]);
    }

    [Fact]
    public void RejectsBadInput()
    {
        Assert.Throws<EmptyPageRangeException>(() => PageRanges.Parse(" , ", 5));
        Assert.Equal("x", Assert.Throws<InvalidPageRangeException>(() => PageRanges.Parse("1, x", 5)).Token);
        Assert.Throws<InvalidPageRangeException>(() => PageRanges.Parse("1-2-3", 5));
        Assert.Throws<InvalidPageRangeException>(() => PageRanges.Parse("-", 5));
        var e = Assert.Throws<PageOutOfRangeException>(() => PageRanges.Parse("4-9", 5));
        Assert.Equal(9, e.Page);
        Assert.Throws<PageOutOfRangeException>(() => PageRanges.Parse("0", 5));
    }

    [Fact]
    public void MakesChunksAndDescriptions()
    {
        Assert.Equal(3, PageRanges.Chunks(7, 3).Count);
        Assert.Equal([6], PageRanges.Chunks(7, 3)[2]);
        Assert.Equal(4, PageRanges.EachPage(4).Count);
        Assert.Equal("1-3, 5, 7-8", PageRanges.Describe([0, 1, 2, 4, 6, 7]));
        Assert.Equal("", PageRanges.Describe([]));
    }
}
