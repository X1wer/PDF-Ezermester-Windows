// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;

namespace PdfEzermester.Core.Text;

/// <summary>Numbers as written in documents ("1 234,5", "1,234.5", "12%"), for spreadsheet cells.</summary>
public static partial class NumberText
{
    /// <summary>A cell value: the number and the Excel format that shows it as it was written (null: General).</summary>
    public sealed record Value(double Number, string? Format);

    private static readonly string[] CurrencyAfter = ["Ft", "HUF", "€", "EUR", "Ft.", "USD", "$", "£", "GBP", "CHF", "Kč", "zł", "lei"];
    private static readonly string[] CurrencyBefore = ["$", "€", "£"];

    /// <summary>Numbers, percentages, amounts with a currency and dates, with a matching format.</summary>
    public static Value? Cell(string raw)
    {
        var s = raw.Trim();
        if (Date(s) is { } date)
        {
            return date;
        }
        foreach (var sym in CurrencyAfter)
        {
            if (s.EndsWith(sym, StringComparison.Ordinal) && s.Length > sym.Length)
            {
                var head = s[..^sym.Length];
                if (Parse(head.Trim()) is not { } n || n.Percent)
                {
                    continue;
                }
                return new Value(n.Number, NumberFormat(DecimalsOf(head)) + "\\ \"" + sym + "\"");
            }
        }
        foreach (var sym in CurrencyBefore)
        {
            if (s.StartsWith(sym, StringComparison.Ordinal) && s.Length > 1)
            {
                if (Parse(s[1..].Trim()) is not { } n)
                {
                    continue;
                }
                return new Value(n.Number, "\"" + sym + "\"" + NumberFormat(DecimalsOf(s[1..])));
            }
        }
        if (Parse(s) is not { } v)
        {
            return null;
        }
        if (!v.Percent)
        {
            return new Value(v.Number, null);
        }
        var withoutPercent = s.EndsWith('%') ? s[..^1] : s;
        return new Value(v.Number, DecimalsOf(withoutPercent) > 0 ? "0.0%" : "0%");
    }

    private static string NumberFormat(int decimals) => decimals > 0 ? "#,##0." + new string('0', Math.Min(decimals, 4)) : "#,##0";

    private static int DecimalsOf(string s)
    {
        var t = s.Trim();
        var i = Math.Max(t.LastIndexOf(','), t.LastIndexOf('.'));
        if (i < 0)
        {
            return 0;
        }
        var after = new string(t[(i + 1)..].TakeWhile(char.IsDigit).ToArray());
        // "1,234" style thousands are not decimals (Parse() refuses the ambiguous cases).
        return after.Length == 3 && t.Count(c => c is ',' or '.') > 1 ? 0 : after.Length;
    }

    [GeneratedRegex(@"^([0-9]{4})[.\-/] ?([0-9]{1,2})[.\-/] ?([0-9]{1,2})\.?$")]
    private static partial Regex Ymd();

    [GeneratedRegex(@"^([0-9]{1,2})[./]([0-9]{1,2})[./]([0-9]{4})$")]
    private static partial Regex Dmy();

    /// <summary>"2026.01.31", "2026. 01. 31.", "2026-01-31" and "31.01.2026" as Excel dates.</summary>
    public static Value? Date(string s)
    {
        string y, m, d, format;
        if (Ymd().Match(s) is { Success: true } a)
        {
            (y, m, d) = (a.Groups[1].Value, a.Groups[2].Value, a.Groups[3].Value);
            format = s.Contains('-') ? "yyyy-mm-dd" : "yyyy.mm.dd";
        }
        else if (Dmy().Match(s) is { Success: true } b)
        {
            (y, m, d) = (b.Groups[3].Value, b.Groups[2].Value, b.Groups[1].Value);
            format = "dd.mm.yyyy";
        }
        else
        {
            return null;
        }
        int year = int.Parse(y, CultureInfo.InvariantCulture), month = int.Parse(m, CultureInfo.InvariantCulture), day = int.Parse(d, CultureInfo.InvariantCulture);
        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return null;
        }
        var serial = (new DateOnly(year, month, day).DayNumber - new DateOnly(1899, 12, 30).DayNumber);
        return serial < 61 ? null : new Value(serial, format);
    }

    [GeneratedRegex(@"\s")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^[0-9]{1,3}(\s[0-9]{3})+([.,][0-9]+)?$")]
    private static partial Regex SpaceGrouped();

    [GeneratedRegex("^[0-9.,]+$")]
    private static partial Regex Digits();

    /// <summary>The value and whether it was a percentage; null when the text is not clearly a number.</summary>
    /// <remarks>.NET's <c>\s</c> also covers the no-break spaces (U+00A0, U+202F) that Java needed listed.</remarks>
    public static (double Number, bool Percent)? Parse(string raw)
    {
        var s = raw.Trim();
        if (s.Length == 0 || s.Length > 30)
        {
            return null;
        }
        var percent = false;
        if (s.EndsWith('%'))
        {
            percent = true;
            s = s[..^1].Trim();
        }
        var negative = false;
        if (s.StartsWith('(') && s.EndsWith(')') && s.Length >= 2)
        {
            negative = true;
            s = s[1..^1];
        }
        if (s.Length > 0 && (s[0] == '-' || s[0] == (char)0x2212 || s[0] == (char)0x2013))
        {
            negative = !negative;
            s = s[1..];
        }
        else if (s.StartsWith('+'))
        {
            s = s[1..];
        }
        if (s.Length == 0 || (!char.IsDigit(s[0]) && s[0] != ',' && s[0] != '.'))
        {
            return null;
        }
        // Thousands separated by spaces: "1 234 567,89".
        if (Spaces().IsMatch(s))
        {
            if (!SpaceGrouped().IsMatch(s))
            {
                return null;
            }
            s = Spaces().Replace(s, "");
        }
        if (!Digits().IsMatch(s))
        {
            return null;
        }
        var dots = s.Count(c => c == '.');
        var commas = s.Count(c => c == ',');
        string normalized;
        if (dots == 0 && commas == 0)
        {
            normalized = s;
        }
        else if (dots > 0 && commas > 0)
        {
            // The one that comes last is the decimal separator.
            if (s.LastIndexOf(',') > s.LastIndexOf('.'))
            {
                if (!GroupsOk(s[..s.LastIndexOf(',')], '.'))
                {
                    return null;
                }
                normalized = s.Replace(".", "").Replace(',', '.');
            }
            else
            {
                if (!GroupsOk(s[..s.LastIndexOf('.')], ','))
                {
                    return null;
                }
                normalized = s.Replace(",", "");
            }
        }
        else if (commas == 1)
        {
            // "1,234" could be one thousand two hundred thirty-four or 1.234: leave such cases as text.
            var i = s.IndexOf(',');
            if (s.Length - i - 1 == 3 && i is >= 1 and <= 3)
            {
                return null;
            }
            normalized = s.Replace(',', '.');
        }
        else if (dots == 1)
        {
            var i = s.IndexOf('.');
            if (s.Length - i - 1 == 3 && i is >= 1 and <= 3 && s[..i] != "0")
            {
                return null;
            }
            normalized = s;
        }
        else if (commas > 1)
        {
            if (!GroupsOk(s, ','))
            {
                return null;
            }
            normalized = s.Replace(",", "");
        }
        else
        {
            if (!GroupsOk(s, '.'))
            {
                return null;
            }
            normalized = s.Replace(".", "");
        }
        if (!double.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v))
        {
            return null;
        }
        var value = negative ? -v : v;
        if (percent)
        {
            value /= 100;
        }
        return (value, percent);
    }

    private static bool GroupsOk(string s, char sep)
    {
        var parts = s.Split(sep);
        return parts[0].Length is >= 1 and <= 3 && parts.Skip(1).All(p => p.Length == 3);
    }
}
