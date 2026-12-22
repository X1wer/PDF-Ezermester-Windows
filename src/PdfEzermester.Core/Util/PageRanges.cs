// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;

namespace PdfEzermester.Core.Util;

/// <summary>Why a page range typed by the user cannot be used.</summary>
public abstract class PageRangeException(string message) : ArgumentException(message);

public sealed class EmptyPageRangeException() : PageRangeException("empty");

public sealed class InvalidPageRangeException(string token) : PageRangeException("invalid: " + token)
{
    public string Token { get; } = token;
}

public sealed class PageOutOfRangeException(int page, int pageCount) : PageRangeException($"out of range: {page} / {pageCount}")
{
    public int Page { get; } = page;

    public int PageCount { get; } = pageCount;
}

/// <summary>
/// Page ranges typed by the user, for example "1-3, 5, 8-": page numbers start at 1, "8-" means "from 8 to the end",
/// "-3" means "from the first to 3". Commas, semicolons or spaces separate the parts.
/// </summary>
public static partial class PageRanges
{
    [GeneratedRegex(@"\s*[-–—]\s*")]
    private static partial Regex Dash();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>Each part as a list of 0-based page indexes, in the order the user wrote them.</summary>
    public static List<List<int>> Parse(string text, int pageCount)
    {
        var tokens = text.Split([',', ';', '\n'])
            .SelectMany(part => Spaces().Split(Dash().Replace(part.Trim(), "-")))
            .Where(t => t.Length > 0)
            .ToList();
        if (tokens.Count == 0)
        {
            throw new EmptyPageRangeException();
        }
        return tokens.Select(t => ParseToken(t, pageCount)).ToList();
    }

    private static List<int> ParseToken(string token, int pageCount)
    {
        int from, to;
        var dash = token.IndexOf('-');
        if (dash < 0)
        {
            from = to = int.TryParse(token, out var n) ? n : throw new InvalidPageRangeException(token);
        }
        else
        {
            var a = token[..dash];
            var b = token[(dash + 1)..];
            if (b.Contains('-') || (a.Length == 0 && b.Length == 0))
            {
                throw new InvalidPageRangeException(token);
            }
            from = a.Length == 0 ? 1 : int.TryParse(a, out var x) ? x : throw new InvalidPageRangeException(token);
            to = b.Length == 0 ? pageCount : int.TryParse(b, out var y) ? y : throw new InvalidPageRangeException(token);
        }
        foreach (var p in new[] { from, to })
        {
            if (p < 1 || p > pageCount)
            {
                throw new PageOutOfRangeException(p, pageCount);
            }
        }
        var result = new List<int>();
        if (from <= to)
        {
            for (var p = from; p <= to; p++)
            {
                result.Add(p - 1);
            }
        }
        else
        {
            for (var p = from; p >= to; p--)
            {
                result.Add(p - 1);
            }
        }
        return result;
    }

    /// <summary>All pages, each in its own part.</summary>
    public static List<List<int>> EachPage(int pageCount) => Enumerable.Range(0, pageCount).Select(i => new List<int> { i }).ToList();

    /// <summary>Parts of <paramref name="size"/> pages: 1-3, 4-6, …</summary>
    public static List<List<int>> Chunks(int pageCount, int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        return Enumerable.Range(0, pageCount).Chunk(size).Select(c => c.ToList()).ToList();
    }

    /// <summary>"1-3, 5" for the given 0-based indexes, used in file names and messages.</summary>
    public static string Describe(IReadOnlyList<int> pages)
    {
        if (pages.Count == 0)
        {
            return "";
        }
        var parts = new List<string>();
        int start = pages[0], prev = pages[0];
        foreach (var p in pages.Skip(1).Append(int.MinValue))
        {
            if (p == prev + 1)
            {
                prev = p;
                continue;
            }
            parts.Add(start == prev ? $"{start + 1}" : $"{start + 1}-{prev + 1}");
            start = p;
            prev = p;
        }
        return string.Join(", ", parts);
    }
}
