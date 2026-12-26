using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using ReportTemplate;

namespace ReportEngine;

/// <summary>
/// A decimal number held exactly, as a whole number and the count of its digits after the point: 12.50 is 1250 and 2.
/// Sums of money are worked out with these, never with floating-point numbers, so 0.1 + 0.2 is 0.3
/// and a column of thirty-digit amounts keeps every digit.
/// </summary>
public readonly partial record struct ExactDecimal(BigInteger Unscaled, int Scale) : IComparable<ExactDecimal>
{
    [GeneratedRegex(@"^([+-])?([0-9]*)(?:\.([0-9]*))?(?:[eE]([+-]?[0-9]{1,4}))?$")]
    private static partial Regex NumberText();

    /// <summary>Reads a number written as decimal text, with or without an exponent: 12.5, -0.001, 1e3.</summary>
    public static bool TryParse(string text, out ExactDecimal value)
    {
        value = default;
        var match = NumberText().Match(text);
        if (!match.Success || match.Groups[2].Length + match.Groups[3].Length == 0) return false;
        int exponent = match.Groups[4].Success ? int.Parse(match.Groups[4].Value) : 0;
        if (Math.Abs(exponent) > 400) return false;

        var unscaled = BigInteger.Parse(match.Groups[2].Value + match.Groups[3].Value);
        int scale = match.Groups[3].Length - exponent;
        if (scale < 0)
        {
            unscaled *= BigInteger.Pow(10, -scale);
            scale = 0;
        }
        value = new ExactDecimal(match.Groups[1].Value == "-" ? -unscaled : unscaled, scale);
        return true;
    }

    /// <summary>The same number with at least <paramref name="scale"/> digits after the point.</summary>
    BigInteger At(int scale) => Unscaled * BigInteger.Pow(10, scale - Scale);

    public static ExactDecimal operator +(ExactDecimal a, ExactDecimal b)
    {
        int scale = Math.Max(a.Scale, b.Scale);
        return new ExactDecimal(a.At(scale) + b.At(scale), scale);
    }

    public int CompareTo(ExactDecimal other)
    {
        int scale = Math.Max(Scale, other.Scale);
        return At(scale).CompareTo(other.At(scale));
    }

    /// <summary>This number divided by a count, to <paramref name="scale"/> digits after the point. Halves round away from zero.</summary>
    public ExactDecimal DividedBy(long count, int scale) => new(RoundedQuotient(At(Math.Max(scale, Scale)), count), Math.Max(scale, Scale));

    /// <summary>This number with at most <paramref name="scale"/> digits after the point. Halves round away from zero.</summary>
    public ExactDecimal Rounded(int scale) =>
        scale >= Scale ? this : new ExactDecimal(RoundedQuotient(Unscaled, BigInteger.Pow(10, Scale - scale)), scale);

    static BigInteger RoundedQuotient(BigInteger dividend, BigInteger divisor)
    {
        var quotient = BigInteger.DivRem(dividend, divisor, out var remainder);
        if (BigInteger.Abs(remainder) * 2 >= BigInteger.Abs(divisor)) quotient += dividend.Sign * divisor.Sign;
        return quotient;
    }

    /// <summary>Plain decimal text: no exponent, no zeros after the last digit that matters, no minus on zero.</summary>
    public override string ToString()
    {
        string digits = BigInteger.Abs(Unscaled).ToString().PadLeft(Scale + 1, '0');
        string whole = digits[..^Scale], fraction = digits[^Scale..].TrimEnd('0');
        return (Unscaled.Sign < 0 ? "-" : "") + whole + (fraction.Length > 0 ? "." + fraction : "");
    }
}

/// <summary>
/// Works out one column's total as its rows go by: sum, count, average, min or max.
/// The designer does the same in TypeScript (apps/designer-web/src/lib/totals.ts); both are tested
/// against schema/fixtures/total-parity.json.
/// </summary>
public sealed partial class ColumnTotal(string kind)
{
    /// <summary>Digits kept after the point when dividing for an average, beyond those the values have. Rounding to a format comes after.</summary>
    const int AverageDigits = 20;

    /// <summary>Digits shown after the point for an average with no format, beyond those the values have.</summary>
    const int PlainAverageDigits = 2;

    [GeneratedRegex(@"^[+-]?[0-9]+(\.[0-9]+)?$")]
    private static partial Regex PlainNumber();

    long _present, _numbers;
    int _scale;
    ExactDecimal _sum = new(BigInteger.Zero, 0), _min, _max;

    /// <summary>Takes in the value of one row. A value that is not a number is left out of sums; an empty one is not counted.</summary>
    public void Add(JsonElement value)
    {
        string? number = value.ValueKind switch
        {
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.String when PlainNumber().IsMatch(value.GetString()!.Trim()) => value.GetString()!.Trim(),
            _ => null
        };
        bool present = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()!.Length > 0,
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => true,
            _ => false
        };
        if (present) _present++;
        if (number is null || !ExactDecimal.TryParse(number, out var parsed)) return;

        _min = _numbers == 0 || parsed.CompareTo(_min) < 0 ? parsed : _min;
        _max = _numbers == 0 || parsed.CompareTo(_max) > 0 ? parsed : _max;
        _sum += parsed;
        _scale = Math.Max(_scale, parsed.Scale);
        _numbers++;
    }

    /// <summary>The total as exact number text for a spreadsheet, or null when there is nothing to show.</summary>
    public string? Number()
    {
        if (kind == "count") return _present.ToString();
        if (_numbers == 0 && kind != "sum") return null;
        return (kind switch { "sum" => _sum, "min" => _min, "max" => _max, _ => _sum.DividedBy(_numbers, _scale + AverageDigits) }).ToString();
    }

    /// <summary>
    /// The total as it prints. A sum, average, minimum or maximum takes the column's number format.
    /// A count is a whole number and is never formatted. With no numbers, a sum is 0 and the others print nothing.
    /// </summary>
    public string Text(FormatPattern? format)
    {
        if (kind == "count") return _present.ToString();
        if (_numbers == 0 && kind != "sum") return "";
        var exact = kind switch
        {
            "sum" => _sum,
            "min" => _min,
            "max" => _max,
            _ => _sum.DividedBy(_numbers, _scale + AverageDigits)
        };
        if (format is FormatPattern.Number pattern && ValueFormatter.Number(pattern, exact.ToString()) is { } formatted) return formatted;
        return (kind == "average" ? exact.Rounded(_scale + PlainAverageDigits) : exact).ToString();
    }
}
