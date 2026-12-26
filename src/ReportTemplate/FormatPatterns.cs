using System.Text;

namespace ReportTemplate;

/// <summary>One piece of a date pattern: a code such as dd or MMM, or fixed characters.</summary>
public readonly record struct DatePart(char Code, int Count, string? Literal);

/// <summary>
/// A format pattern, read once and then applied to many values.
/// A pattern with # or 0 outside quotes formats numbers: #,##0.00, BDT #,##,##0.00, 0.0%.
/// Any other pattern formats dates: dd/MM/yyyy, d MMMM yyyy, HH:mm.
/// The designer reads patterns the same way (apps/designer-web/src/lib/formats.ts); both are tested
/// against schema/fixtures/format-parity.json.
/// </summary>
public abstract record FormatPattern
{
    /// <param name="Group">Digits in the group next to the decimal point, or 0 for no grouping.</param>
    /// <param name="SecondaryGroup">Digits in every further group: 3 for 1,234,567 and 2 for 12,34,567.</param>
    public sealed record Number(
        string Prefix, string Suffix, string NegativePrefix, string NegativeSuffix,
        int MinInteger, int MinFraction, int MaxFraction, int Group, int SecondaryGroup, bool Percent) : FormatPattern;

    public sealed record Date(IReadOnlyList<DatePart> Parts) : FormatPattern;

    /// <summary>The parsed pattern, or null with <paramref name="problem"/> saying in a sentence what is wrong.</summary>
    public static FormatPattern? Parse(string pattern, out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(pattern))
        {
            problem = "The pattern is empty.";
            return null;
        }
        var chars = Unquote(pattern, out problem);
        if (chars is null) return null;
        return chars.Any(IsDigit) ? ParseNumber(chars, out problem) : ParseDate(chars, out problem);
    }

    // ------------------------------------------------------------------ quoting

    /// <summary>A character of a pattern, and whether it stood in quotes and so means only itself.</summary>
    readonly record struct Ch(char Char, bool Fixed);

    /// <summary>Text between single quotes is fixed text. Two single quotes together are one quote character.</summary>
    static List<Ch>? Unquote(string pattern, out string? problem)
    {
        problem = null;
        var chars = new List<Ch>();
        bool quoted = false;
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            if (c == '\'')
            {
                if (i + 1 < pattern.Length && pattern[i + 1] == '\'') { chars.Add(new('\'', true)); i++; }
                else quoted = !quoted;
            }
            else chars.Add(new(c, quoted));
        }
        if (quoted)
        {
            problem = "A single quote is opened but never closed. Put fixed words between two single quotes.";
            return null;
        }
        return chars;
    }

    static string TextOf(IEnumerable<Ch> chars) => string.Concat(chars.Select(c => c.Char));

    /// <summary>A place for a digit: # or 0 outside quotes.</summary>
    static bool IsDigit(Ch c) => !c.Fixed && c.Char is '#' or '0';

    /// <summary>A character of the number itself: a digit place, a group comma or the decimal point.</summary>
    static bool IsCore(Ch c) => !c.Fixed && c.Char is '#' or '0' or ',' or '.';

    // ------------------------------------------------------------------ numbers

    static Number? ParseNumber(List<Ch> chars, out string? problem)
    {
        var breaks = Enumerable.Range(0, chars.Count).Where(i => !chars[i].Fixed && chars[i].Char == ';').ToList();
        if (breaks.Count > 1)
        {
            problem = "A pattern can have one ';'. What follows it is the form for negative numbers.";
            return null;
        }

        var positive = ParseNumberForm(breaks.Count == 0 ? chars : chars[..breaks[0]], out problem);
        if (positive is null) return null;
        if (breaks.Count == 0) return positive with { NegativePrefix = "-" + positive.Prefix, NegativeSuffix = positive.Suffix };

        var negative = ParseNumberForm(chars[(breaks[0] + 1)..], out string? negativeProblem);
        if (negative is null)
        {
            problem = negativeProblem == NoDigits
                ? "The form for negative numbers needs # or 0 as well, as in #,##0.00;(#,##0.00)."
                : negativeProblem;
            return null;
        }
        return positive with { NegativePrefix = negative.Prefix, NegativeSuffix = negative.Suffix, Percent = positive.Percent || negative.Percent };
    }

    const string NoDigits = "A number pattern needs # or 0.";

    static Number? ParseNumberForm(List<Ch> chars, out string? problem)
    {
        problem = null;
        int start = chars.FindIndex(IsDigit);
        if (start < 0) { problem = NoDigits; return null; }
        int end = start;
        while (end < chars.Count && IsCore(chars[end])) end++;
        // A full stop or comma after the last digit is punctuation, not part of the number: "Total #,##0."
        while (chars[end - 1].Char is '.' or ',') end--;

        var prefix = chars[..start];
        var suffix = chars[end..];
        if (suffix.Any(IsDigit))
        {
            problem = "A number pattern has one run of # and 0. Put other text in single quotes.";
            return null;
        }

        string core = TextOf(chars[start..end]);
        string[] halves = core.Split('.');
        if (halves.Length > 2) { problem = "A number pattern has one decimal point."; return null; }
        string whole = halves[0], fraction = halves.Length == 2 ? halves[1] : "";

        if (fraction.Contains(',') || fraction.TrimStart('0').TrimStart('#').Length > 0)
        {
            problem = "After the decimal point, use 0 for digits that always print and then # for digits that print when needed: 0.00 or 0.0#.";
            return null;
        }
        if (whole.Contains(",,")) { problem = "Two commas cannot stand together."; return null; }
        string digits = whole.Replace(",", "");
        if (digits.TrimStart('#').TrimStart('0').Length > 0)
        {
            problem = "Before the decimal point, put # first and 0 after it: #,##0.";
            return null;
        }

        int group = 0, secondary = 0;
        string[] groups = whole.Split(',');
        if (groups.Length > 1)
        {
            group = groups[^1].Length;
            secondary = groups.Length > 2 ? groups[^2].Length : group;
        }

        return new Number(
            TextOf(prefix), TextOf(suffix), "", "",
            MinInteger: digits.Count(c => c == '0'),
            MinFraction: fraction.Count(c => c == '0'),
            MaxFraction: fraction.Length,
            Group: group, SecondaryGroup: secondary,
            Percent: prefix.Concat(suffix).Any(c => !c.Fixed && c.Char == '%'));
    }

    // ------------------------------------------------------------------ dates

    /// <summary>The date codes and how many letters each may have.</summary>
    static readonly Dictionary<char, int[]> DateCodes = new()
    {
        ['d'] = [1, 2, 3, 4], ['M'] = [1, 2, 3, 4], ['y'] = [2, 4],
        ['H'] = [1, 2], ['h'] = [1, 2], ['m'] = [1, 2], ['s'] = [1, 2], ['t'] = [2]
    };

    static Date? ParseDate(List<Ch> chars, out string? problem)
    {
        problem = null;
        var parts = new List<DatePart>();
        var fixedText = new StringBuilder();
        void Flush()
        {
            if (fixedText.Length == 0) return;
            parts.Add(new DatePart('\0', 0, fixedText.ToString()));
            fixedText.Clear();
        }

        for (int i = 0; i < chars.Count;)
        {
            var c = chars[i];
            bool letter = c.Char is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
            if (c.Fixed || !letter) { fixedText.Append(c.Char); i++; continue; }

            int end = i;
            while (end < chars.Count && !chars[end].Fixed && chars[end].Char == c.Char) end++;
            string run = new(c.Char, end - i);
            if (!DateCodes.TryGetValue(c.Char, out int[]? lengths))
            {
                problem = $"'{run}' is not a date code. Use d, M, y, H, h, m, s and tt, and put other words in single quotes.";
                return null;
            }
            if (!lengths.Contains(end - i))
            {
                problem = $"'{run}' is not a date code. Use {string.Join(lengths.Length > 2 ? ", " : " or ", lengths.Select(n => new string(c.Char, n)))}.";
                return null;
            }
            Flush();
            parts.Add(new DatePart(c.Char, end - i, null));
            i = end;
        }
        Flush();

        if (parts.All(p => p.Literal is not null))
        {
            problem = "The pattern has no number or date codes. Use # and 0 for a number, or d, M and y for a date.";
            return null;
        }
        return new Date(parts);
    }
}
