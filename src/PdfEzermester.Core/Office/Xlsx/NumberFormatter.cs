// SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfEzermester.Core.Office.Xlsx;

/// <summary>
/// Excel's number formats ("#,##0.00", "yyyy. mm. dd.", "0%", …) for showing cell values. Separators follow the
/// display language, as Excel does with the system's settings. Not everything of the format language is known
/// (fractions, conditions beyond the sign); unknown formats fall back to "General".
/// </summary>
public sealed class NumberFormatter
{
    private static readonly Dictionary<string, int> FormatColors = new()
    {
        ["black"] = 0x000000, ["white"] = 0xFFFFFF, ["red"] = 0xFF0000, ["green"] = 0x00FF00,
        ["blue"] = 0x0000FF, ["yellow"] = 0xFFFF00, ["magenta"] = 0xFF00FF, ["cyan"] = 0x00FFFF,
    };

    private static readonly Regex Conditional = new(@"^\[[<>=]", RegexOptions.Compiled);

    private readonly CultureInfo _culture;
    private readonly bool _date1904;
    private readonly char _decimal;
    private readonly char _grouping;
    private readonly char _dateSeparator;

    public NumberFormatter(CultureInfo culture, bool date1904 = false)
    {
        _culture = culture;
        _date1904 = date1904;
        var en = culture.TwoLetterISOLanguageName == "en";
        _decimal = en ? '.' : ',';
        _grouping = en ? ',' : ' ';
        _dateSeparator = culture.TwoLetterISOLanguageName == "hu" ? '.' : '/';
    }

    /// <summary>The text of a numeric cell. <paramref name="color"/> receives a colour given in the format ([Red] …), as 0xRRGGBB.</summary>
    public string Format(double value, string? formatCode, Action<int>? color = null)
    {
        var code = formatCode?.Trim() ?? "";
        if (code.Length == 0 || code.Equals("General", StringComparison.OrdinalIgnoreCase))
        {
            return General(value);
        }
        var sections = SplitSections(code);
        string section;
        var useAbs = false;
        if (sections.Count >= 3 && value == 0.0)
        {
            section = sections[2];
        }
        else if (sections.Count >= 2 && value < 0)
        {
            section = sections[1];
            useAbs = true;
        }
        else
        {
            section = sections[0];
        }
        var conditional = Conditional.IsMatch(section);
        var v = useAbs && !conditional ? Math.Abs(value) : value;
        try
        {
            return FormatSection(v, section, color);
        }
        catch (Exception e) when (e is ArgumentException or OverflowException or FormatException or IndexOutOfRangeException)
        {
            return General(value);
        }
    }

    /// <summary>A text cell with a format: only the fourth section ("@" stands for the text) matters.</summary>
    public string FormatText(string text, string? formatCode)
    {
        if (formatCode is null)
        {
            return text;
        }
        var sections = SplitSections(formatCode);
        var section = sections.Count > 3 ? sections[3] : sections.Count > 0 && sections[0].Contains('@') ? sections[0] : null;
        if (section is null)
        {
            return text;
        }
        var sb = new StringBuilder();
        foreach (var t in Tokenize(section))
        {
            if (t.Kind == TokKind.Lit)
            {
                sb.Append(t.S);
            }
            else if (t.Kind == TokKind.Ph && t.S == "@")
            {
                sb.Append(text);
            }
        }
        return sb.ToString();
    }

    public string General(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return "#NUM!";
        }
        if (value == 0.0)
        {
            return "0";
        }
        var a = Math.Abs(value);
        if (a >= 1e11 || a < 1e-9)
        {
            var exp = (int)Math.Floor(Math.Log10(a));
            var mant = value / Math.Pow(10, exp);
            var m = TrimZeros(mant.ToString("F5", CultureInfo.InvariantCulture));
            return m.Replace('.', _decimal) + "E" + (exp < 0 ? "-" : "+") + Math.Abs(exp).ToString("00", CultureInfo.InvariantCulture);
        }
        // At most 11 characters of digits, like Excel's "General" in a normal column.
        var intDigits = a >= 1 ? (int)Math.Floor(Math.Log10(a)) + 1 : 1;
        var decimals = Math.Clamp(10 - intDigits, 0, 10);
        var s = TrimZeros(value.ToString("F" + decimals, CultureInfo.InvariantCulture));
        return s.Replace('.', _decimal);
    }

    private static string TrimZeros(string s) => s.Contains('.') ? s.TrimEnd('0').TrimEnd('.') : s;

    // ------------------------------------------------------------------------------------------ Tokens

    private enum TokKind
    {
        Lit,
        /// <summary>A number placeholder or other format character: 0 # ? . , % E+ E- / @.</summary>
        Ph,
        Date,
        Elapsed,
        AmPm,
    }

    private readonly record struct Tok(TokKind Kind, string S = "", char Unit = ' ', int Width = 0);

    private static List<string> SplitSections(string code)
    {
        var output = new List<string>();
        var sb = new StringBuilder();
        var inQuote = false;
        var inBracket = false;
        for (var i = 0; i < code.Length; i++)
        {
            var c = code[i];
            if (c == '"' && !inBracket)
            {
                inQuote = !inQuote;
                sb.Append(c);
            }
            else if (c == '\\' && !inQuote && i + 1 < code.Length)
            {
                sb.Append(c).Append(code[i + 1]);
                i++;
            }
            else if (c == '[' && !inQuote)
            {
                inBracket = true;
                sb.Append(c);
            }
            else if (c == ']' && !inQuote)
            {
                inBracket = false;
                sb.Append(c);
            }
            else if (c == ';' && !inQuote && !inBracket)
            {
                output.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }
        output.Add(sb.ToString());
        return output;
    }

    private static bool AllSame(string s, char c)
    {
        if (s.Length == 0)
        {
            return false;
        }
        foreach (var ch in s)
        {
            if (char.ToLowerInvariant(ch) != c)
            {
                return false;
            }
        }
        return true;
    }

    private static List<Tok> Tokenize(string s, Action<int>? colorOut = null)
    {
        var output = new List<Tok>();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '"')
            {
                var end = s.IndexOf('"', i + 1);
                if (end < 0)
                {
                    end = s.Length;
                }
                output.Add(new Tok(TokKind.Lit, s[(i + 1)..end]));
                i = end + 1;
                continue;
            }
            if (c == '\\')
            {
                if (i + 1 < s.Length)
                {
                    output.Add(new Tok(TokKind.Lit, s[i + 1].ToString()));
                }
                i += 2;
                continue;
            }
            if (c == '_')
            {
                output.Add(new Tok(TokKind.Lit, " "));
                i += 2;
                continue;
            }
            if (c == '*')
            {
                i += 2;
                continue;
            }
            if (c == '[')
            {
                var end = s.IndexOf(']', i);
                if (end < 0)
                {
                    end = s.Length;
                }
                var inner = s[(i + 1)..end];
                var lower = inner.ToLowerInvariant();
                if (AllSame(lower, 'h'))
                {
                    output.Add(new Tok(TokKind.Elapsed, Unit: 'h', Width: inner.Length));
                }
                else if (AllSame(lower, 'm'))
                {
                    output.Add(new Tok(TokKind.Elapsed, Unit: 'm', Width: inner.Length));
                }
                else if (AllSame(lower, 's'))
                {
                    output.Add(new Tok(TokKind.Elapsed, Unit: 's', Width: inner.Length));
                }
                else if (inner.StartsWith('$'))
                {
                    // [$€-40E]: a currency symbol and a locale; [$-40E]: only a locale.
                    var rest = inner[1..];
                    var dash = rest.IndexOf('-');
                    var sym = dash >= 0 ? rest[..dash] : rest;
                    if (sym.Length > 0)
                    {
                        output.Add(new Tok(TokKind.Lit, sym));
                    }
                }
                else if (FormatColors.TryGetValue(lower, out var col))
                {
                    colorOut?.Invoke(col);
                }
                i = end + 1;
                continue;
            }
            if (string.Compare(s, i, "AM/PM", 0, 5, StringComparison.OrdinalIgnoreCase) == 0)
            {
                output.Add(new Tok(TokKind.AmPm));
                i += 5;
                continue;
            }
            if (string.Compare(s, i, "A/P", 0, 3, StringComparison.OrdinalIgnoreCase) == 0)
            {
                output.Add(new Tok(TokKind.AmPm));
                i += 3;
                continue;
            }
            if (c is 'E' or 'e')
            {
                if (i + 1 < s.Length && s[i + 1] is '+' or '-')
                {
                    output.Add(new Tok(TokKind.Ph, "E" + s[i + 1]));
                    i += 2;
                }
                else
                {
                    // "e" alone is a year in some locales.
                    output.Add(new Tok(TokKind.Date, "y"));
                    i++;
                }
                continue;
            }
            if ("0#?.,%/@".Contains(c))
            {
                output.Add(new Tok(TokKind.Ph, c.ToString()));
                i++;
                continue;
            }
            var lc = char.ToLowerInvariant(c);
            if ("ymdhs".Contains(lc))
            {
                var j = i;
                while (j < s.Length && char.ToLowerInvariant(s[j]) == lc)
                {
                    j++;
                }
                output.Add(new Tok(TokKind.Date, s[i..j].ToLowerInvariant()));
                i = j;
                continue;
            }
            if (c is 'g' or 'G' or 'B' or 'b')
            {
                i++; // era codes: ignored
                continue;
            }
            output.Add(new Tok(TokKind.Lit, c.ToString()));
            i++;
        }
        return output;
    }

    private string FormatSection(double value, string section, Action<int>? color)
    {
        var tokens = Tokenize(section, color);
        var isDate = tokens.Any(t => t.Kind is TokKind.Date or TokKind.Elapsed or TokKind.AmPm);
        return isDate ? FormatDate(value, tokens) : FormatNumber(value, tokens);
    }

    // ------------------------------------------------------------------------------------------ Numbers

    private static bool IsDigit(Tok t) => t.Kind == TokKind.Ph && t.S is "0" or "#" or "?";

    private string FormatNumber(double value, List<Tok> tokens)
    {
        var ph = tokens.Where(t => t.Kind == TokKind.Ph).Select(t => t.S).ToList();
        if (ph.Count == 0 || ph.All(p => p == "@"))
        {
            // Only literals: the value is not shown (e.g. a "-" for zero).
            var sb0 = new StringBuilder();
            foreach (var t in tokens)
            {
                if (t.Kind == TokKind.Lit)
                {
                    sb0.Append(t.S);
                }
                else if (t.Kind == TokKind.Ph && t.S == "@")
                {
                    sb0.Append(General(value));
                }
            }
            return sb0.ToString();
        }
        var percentCount = ph.Count(p => p == "%");
        var v = value * Math.Pow(100, percentCount);
        var sciIndex = tokens.FindIndex(t => t.Kind == TokKind.Ph && t.S.StartsWith('E'));
        if (ph.Contains("/"))
        {
            return General(value); // fractions: not supported
        }

        // Integer and decimal placeholders, before the exponent.
        var mantTokens = sciIndex >= 0 ? tokens.GetRange(0, sciIndex) : tokens;
        var digitTokens = mantTokens.Where(t => t.Kind == TokKind.Ph).ToList();
        var dot = digitTokens.FindIndex(t => t.S == ".");
        var intPart = dot >= 0 ? digitTokens.GetRange(0, dot) : digitTokens;
        var fracPart = dot >= 0 ? digitTokens.GetRange(dot + 1, digitTokens.Count - dot - 1) : [];
        var decimals = Math.Min(fracPart.Count(IsDigit), 15);
        var minFrac = fracPart.Count(t => t.S == "0");
        var minInt = intPart.Count(t => t.S == "0");
        // Commas after the last digit placeholder scale by 1000; commas between digits mean grouping.
        var lastDigit = intPart.FindLastIndex(IsDigit);
        var trailingCommas = digitTokens.Skip(digitTokens.FindLastIndex(IsDigit) + 1).Count(t => t.S == ",");
        var group = intPart.Take(lastDigit + 1).Any(t => t.S == ",");
        v /= Math.Pow(1000, trailingCommas);

        var exponent = 0;
        if (sciIndex >= 0 && v != 0.0)
        {
            var intDigits = Math.Max(1, minInt);
            exponent = (int)Math.Floor(Math.Log10(Math.Abs(v))) - (intDigits - 1);
            v /= Math.Pow(10, exponent);
        }
        var negative = v < 0;
        var rounded = Math.Round(Math.Abs(v), decimals, MidpointRounding.AwayFromZero);
        var full = rounded.ToString("F" + decimals, CultureInfo.InvariantCulture);
        var dotPos = full.IndexOf('.');
        var intStr = dotPos >= 0 ? full[..dotPos] : full;
        var fracStr = dotPos >= 0 ? full[(dotPos + 1)..] : "";
        var isZero = rounded == 0.0;
        // Optional decimals (#): drop trailing zeros beyond the required ones.
        while (fracStr.Length > minFrac && fracStr.EndsWith('0'))
        {
            fracStr = fracStr[..^1];
        }
        if (intStr == "0" && minInt == 0)
        {
            intStr = "";
        }
        intStr = intStr.PadLeft(minInt, '0');
        if (group && intStr.Length > 3)
        {
            var sbg = new StringBuilder();
            for (var i = 0; i < intStr.Length; i++)
            {
                if (i > 0 && (intStr.Length - i) % 3 == 0)
                {
                    sbg.Append(_grouping);
                }
                sbg.Append(intStr[i]);
            }
            intStr = sbg.ToString();
        }
        var number = fracStr.Length > 0 ? intStr + _decimal + fracStr : intStr.Length > 0 ? intStr : decimals > 0 ? "" : "0";
        var signed = negative && !isZero;

        // Put the number where the first digit placeholder is, the literals around it.
        var sb = new StringBuilder();
        var placed = false;
        for (var i = 0; i < tokens.Count; i++)
        {
            if (sciIndex >= 0 && i >= sciIndex)
            {
                break;
            }
            var t = tokens[i];
            if (t.Kind == TokKind.Lit)
            {
                sb.Append(t.S);
            }
            else if (t.Kind == TokKind.Ph)
            {
                if (t.S == "%")
                {
                    sb.Append('%');
                }
                else if (t.S is "0" or "#" or "?" or "." or "," && !placed)
                {
                    sb.Append(number);
                    placed = true;
                }
            }
        }
        if (sciIndex >= 0)
        {
            var sign = tokens[sciIndex].S[1];
            var expDigits = Math.Max(1, tokens.Skip(sciIndex + 1).Count(IsDigit));
            sb.Append('E');
            sb.Append(exponent < 0 ? "-" : sign == '+' ? "+" : "");
            sb.Append(Math.Abs(exponent).ToString(CultureInfo.InvariantCulture).PadLeft(expDigits, '0'));
            foreach (var t in tokens.Skip(sciIndex + 1))
            {
                if (t.Kind == TokKind.Lit)
                {
                    sb.Append(t.S);
                }
                else if (t.Kind == TokKind.Ph && t.S == "%")
                {
                    sb.Append('%');
                }
            }
        }
        return signed ? "-" + sb : sb.ToString();
    }

    // ------------------------------------------------------------------------------------------ Dates

    public DateTime? ToDateTime(double serial)
    {
        if (serial < 0 || serial > 2958466)
        {
            return null;
        }
        var days = (long)Math.Floor(serial);
        var millis = (long)Math.Round((serial - days) * 86_400_000.0);
        DateTime start;
        if (_date1904)
        {
            start = new DateTime(1904, 1, 1);
        }
        else
        {
            start = new DateTime(1899, 12, 31);
            // Excel counts a 29 February 1900 that did not exist.
            if (days >= 61)
            {
                days -= 1;
            }
            else if (days == 60)
            {
                return new DateTime(1900, 2, 28);
            }
        }
        try
        {
            return start.AddDays(days).AddMilliseconds(millis);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private string FormatDate(double value, List<Tok> tokens)
    {
        if (ToDateTime(value) is not DateTime dt)
        {
            return new string('#', 8);
        }
        var hasAmPm = tokens.Any(t => t.Kind == TokKind.AmPm);
        // Decide for each "m" whether it is a month or minutes: minutes after hours or before seconds.
        var minutes = new bool[tokens.Count];
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t.Kind == TokKind.Date && t.S.StartsWith('m') && t.S.Length <= 2)
            {
                Tok? prev = null;
                for (var k = i - 1; k >= 0; k--)
                {
                    if (tokens[k].Kind is TokKind.Date or TokKind.Elapsed)
                    {
                        prev = tokens[k];
                        break;
                    }
                }
                Tok? next = null;
                for (var k = i + 1; k < tokens.Count; k++)
                {
                    if (tokens[k].Kind is TokKind.Date or TokKind.Elapsed)
                    {
                        next = tokens[k];
                        break;
                    }
                }
                var afterHour = prev is { } p && ((p.Kind == TokKind.Date && p.S.StartsWith('h')) || (p.Kind == TokKind.Elapsed && p.Unit == 'h'));
                var beforeSecond = next is { } n && ((n.Kind == TokKind.Date && n.S.StartsWith('s')) || (n.Kind == TokKind.Elapsed && n.Unit == 's'));
                minutes[i] = afterHour || beforeSecond;
            }
        }
        var names = _culture.DateTimeFormat;
        var sb = new StringBuilder();
        var totalSeconds = (long)Math.Round(value * 86400);
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            switch (t.Kind)
            {
                case TokKind.Lit:
                    sb.Append(t.S);
                    break;
                case TokKind.Ph:
                    switch (t.S)
                    {
                        // In a date a dot is a dot ("yyyy. mm. dd."); only fractions of seconds use the decimal sign.
                        case ".":
                            sb.Append(i + 1 < tokens.Count && tokens[i + 1].Kind == TokKind.Ph && tokens[i + 1].S == "0" ? _decimal : '.');
                            break;
                        case ",":
                            sb.Append(',');
                            break;
                        // The date separator of the display language.
                        case "/":
                            sb.Append(_dateSeparator);
                            break;
                        case "%":
                            sb.Append('%');
                            break;
                    }
                    break;
                case TokKind.AmPm:
                    sb.Append(dt.Hour < 12 ? "AM" : "PM");
                    break;
                case TokKind.Elapsed:
                    var n = t.Unit switch
                    {
                        'h' => totalSeconds / 3600,
                        'm' => totalSeconds / 60,
                        _ => totalSeconds,
                    };
                    sb.Append(n.ToString(CultureInfo.InvariantCulture).PadLeft(t.Width, '0'));
                    break;
                case TokKind.Date:
                    var s = t.S;
                    if (s.StartsWith('y'))
                    {
                        sb.Append(s.Length <= 2 ? (dt.Year % 100).ToString("00", CultureInfo.InvariantCulture) : dt.Year.ToString(CultureInfo.InvariantCulture));
                    }
                    else if (s.StartsWith('m') && minutes[i])
                    {
                        sb.Append(s.Length == 1 ? dt.Minute.ToString(CultureInfo.InvariantCulture) : dt.Minute.ToString("00", CultureInfo.InvariantCulture));
                    }
                    else if (s.StartsWith('m'))
                    {
                        sb.Append(s.Length switch
                        {
                            1 => dt.Month.ToString(CultureInfo.InvariantCulture),
                            2 => dt.Month.ToString("00", CultureInfo.InvariantCulture),
                            3 => names.AbbreviatedMonthNames[dt.Month - 1],
                            4 => names.MonthNames[dt.Month - 1],
                            _ => names.MonthNames[dt.Month - 1][..1],
                        });
                    }
                    else if (s.StartsWith('d'))
                    {
                        sb.Append(s.Length switch
                        {
                            1 => dt.Day.ToString(CultureInfo.InvariantCulture),
                            2 => dt.Day.ToString("00", CultureInfo.InvariantCulture),
                            3 => names.AbbreviatedDayNames[(int)dt.DayOfWeek],
                            _ => names.DayNames[(int)dt.DayOfWeek],
                        });
                    }
                    else if (s.StartsWith('h'))
                    {
                        var h = dt.Hour;
                        if (hasAmPm)
                        {
                            h %= 12;
                            if (h == 0)
                            {
                                h = 12;
                            }
                        }
                        sb.Append(s.Length == 1 ? h.ToString(CultureInfo.InvariantCulture) : h.ToString("00", CultureInfo.InvariantCulture));
                    }
                    else if (s.StartsWith('s'))
                    {
                        sb.Append(s.Length == 1 ? dt.Second.ToString(CultureInfo.InvariantCulture) : dt.Second.ToString("00", CultureInfo.InvariantCulture));
                    }
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>Excel's built-in number formats; the date ones follow the display language.</summary>
    public static string? Builtin(int id, CultureInfo culture)
    {
        var en = culture.TwoLetterISOLanguageName == "en";
        return id switch
        {
            0 => "General",
            1 => "0",
            2 => "0.00",
            3 => "#,##0",
            4 => "#,##0.00",
            5 => "#,##0 ;(#,##0)",
            6 => "#,##0 ;[Red](#,##0)",
            7 => "#,##0.00;(#,##0.00)",
            8 => "#,##0.00;[Red](#,##0.00)",
            9 => "0%",
            10 => "0.00%",
            11 => "0.00E+00",
            12 => "# ?/?",
            13 => "# ??/??",
            14 => en ? "m/d/yyyy" : "yyyy. mm. dd.",
            15 => "d-mmm-yy",
            16 => "d-mmm",
            17 => "mmm-yy",
            18 => "h:mm AM/PM",
            19 => "h:mm:ss AM/PM",
            20 => "h:mm",
            21 => "h:mm:ss",
            22 => en ? "m/d/yyyy h:mm" : "yyyy. mm. dd. h:mm",
            37 => "#,##0 ;(#,##0)",
            38 => "#,##0 ;[Red](#,##0)",
            39 => "#,##0.00;(#,##0.00)",
            40 => "#,##0.00;[Red](#,##0.00)",
            45 => "mm:ss",
            46 => "[h]:mm:ss",
            47 => "mm:ss.0",
            48 => "##0.0E+0",
            49 => "@",
            _ => null,
        };
    }

    public static bool IsDateFormat(string? code)
    {
        if (code is null)
        {
            return false;
        }
        var inQuote = false;
        var inBracket = false;
        foreach (var ch in code)
        {
            if (ch == '"')
            {
                inQuote = !inQuote;
            }
            else if (inQuote)
            {
                continue;
            }
            else if (ch == '[')
            {
                inBracket = true;
            }
            else if (ch == ']')
            {
                inBracket = false;
            }
            else if (!inBracket && "ymdhs".Contains(char.ToLowerInvariant(ch)))
            {
                return true;
            }
        }
        return false;
    }
}
