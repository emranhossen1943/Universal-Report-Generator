using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ReportTemplate;

namespace ReportEngine;

/// <summary>What a render request says about how values are shown.</summary>
public sealed record FormatOptions(TimeZoneInfo TimeZone)
{
    /// <summary>Times are shown in UTC unless the request names a time zone.</summary>
    public static readonly FormatOptions Default = new(TimeZoneInfo.Utc);

    /// <summary>
    /// Options for a time zone named the IANA way: Asia/Dhaka, Europe/London, UTC.
    /// False when the name is not known, so the caller can say so instead of printing wrong times.
    /// </summary>
    public static bool TryCreate(string? timeZone, out FormatOptions options)
    {
        options = Default;
        if (string.IsNullOrWhiteSpace(timeZone)) return true;
        if (timeZone.Length > 64) return false;
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone.Trim());
            if (!zone.HasIanaId) return false;   // a Windows name would not work on another server
            options = new FormatOptions(zone);
            return true;
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return false;
        }
    }
}

/// <summary>
/// Applies a format pattern to a value from the data. A value the pattern does not suit, such as a name under a
/// number pattern, prints as it was sent. The designer formats the same way (apps/designer-web/src/lib/formats.ts);
/// both are tested against schema/fixtures/format-parity.json.
/// </summary>
public static partial class ValueFormatter
{
    // English is the one language built in so far. Other languages are added here and in the designer together.
    static readonly string[] Months = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
    static readonly string[] Days = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];
    const char DecimalPoint = '.';
    const char GroupMark = ',';

    /// <summary>The value as text, with the pattern applied when it suits the value.</summary>
    public static string Apply(FormatPattern? pattern, JsonElement value, FormatOptions options)
    {
        string? formatted = pattern switch
        {
            FormatPattern.Number number => NumberOf(value) is { } text ? Number(number, text) : null,
            FormatPattern.Date date when value.ValueKind == JsonValueKind.String => Date(date, value.GetString()!.Trim(), options.TimeZone),
            _ => null
        };
        return formatted ?? DataBinder.Text(value);
    }

    /// <summary>The value as number text, when it is a number: a JSON number, or text that is a number written plainly.</summary>
    public static string? NumberOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.String when PlainNumber().IsMatch(value.GetString()!.Trim()) => value.GetString()!.Trim(),
        _ => null
    };

    /// <summary>
    /// The value as number text when a spreadsheet should hold it as a number: a JSON number always, and text that
    /// is a number only when the template gave it a number format. Without that, a code such as "0012" stays text.
    /// </summary>
    public static string? TypedNumberOf(JsonElement value, FormatPattern? format) =>
        format is FormatPattern.Date ? null
        : value.ValueKind == JsonValueKind.Number ? value.GetRawText()
        : format is FormatPattern.Number ? NumberOf(value) : null;

    // ------------------------------------------------------------------ numbers

    /// <summary>Text that is a number written plainly, which is how many applications send decimals: "1234.50".</summary>
    [GeneratedRegex(@"^[+-]?[0-9]+(\.[0-9]+)?$")]
    private static partial Regex PlainNumber();

    [GeneratedRegex(@"^([+-])?([0-9]*)(?:\.([0-9]*))?(?:[eE]([+-]?[0-9]{1,4}))?$")]
    private static partial Regex NumberText();

    /// <summary>
    /// Formats a number given as text. The digits are worked on as written, never through a floating-point
    /// number, so 1.005 with two decimals is 1.01 and a 30-digit amount keeps every digit.
    /// Halves round away from zero.
    /// </summary>
    public static string? Number(FormatPattern.Number pattern, string text)
    {
        var match = NumberText().Match(text);
        if (!match.Success || match.Groups[2].Length + match.Groups[3].Length == 0) return null;
        bool negative = match.Groups[1].Value == "-";
        string digits = match.Groups[2].Value + match.Groups[3].Value;
        // The decimal point sits this many digits from the left of "digits".
        int point = match.Groups[2].Length + (match.Groups[4].Success ? int.Parse(match.Groups[4].Value) : 0) + (pattern.Percent ? 2 : 0);
        if (Math.Abs(point) > 400) return null;

        if (point < 0) { digits = new string('0', -point) + digits; point = 0; }
        if (point > digits.Length) digits = digits.PadRight(point, '0');
        string whole = digits[..point], fraction = digits[point..];

        if (fraction.Length > pattern.MaxFraction)
        {
            bool up = fraction[pattern.MaxFraction] >= '5';
            fraction = fraction[..pattern.MaxFraction];
            if (up)
            {
                // Add one in the last kept place and carry to the left.
                var all = (whole + fraction).ToCharArray();
                int i = all.Length - 1;
                while (i >= 0 && all[i] == '9') all[i--] = '0';
                string carried = i >= 0 ? new string(all[..i]) + (char)(all[i] + 1) + new string(all[(i + 1)..]) : "1" + new string(all);
                whole = carried[..^fraction.Length];
                fraction = carried[^fraction.Length..];
            }
        }

        fraction = fraction.TrimEnd('0').PadRight(pattern.MinFraction, '0');
        whole = whole.TrimStart('0').PadLeft(pattern.MinInteger, '0');
        if (whole.Length == 0 && fraction.Length == 0) whole = "0";
        if (negative && (whole + fraction).All(c => c == '0')) negative = false;   // -0.004 shown with two decimals is 0.00

        var result = new StringBuilder(negative ? pattern.NegativePrefix : pattern.Prefix);
        if (pattern.Group > 0 && whole.Length > pattern.Group)
        {
            // The group beside the decimal point, then groups of the further size to its left.
            int first = (whole.Length - pattern.Group) % pattern.SecondaryGroup;
            if (first > 0) result.Append(whole, 0, first).Append(GroupMark);
            for (int i = first; i < whole.Length - pattern.Group; i += pattern.SecondaryGroup)
                result.Append(whole, i, pattern.SecondaryGroup).Append(GroupMark);
            result.Append(whole, whole.Length - pattern.Group, pattern.Group);
        }
        else result.Append(whole);
        if (fraction.Length > 0) result.Append(DecimalPoint).Append(fraction);
        return result.Append(negative ? pattern.NegativeSuffix : pattern.Suffix).ToString();
    }

    // ------------------------------------------------------------------ dates

    /// <summary>A date as applications send it: 2026-12-24, 2026-12-24T18:30:00, with Z or +06:00 when it names a moment.</summary>
    [GeneratedRegex(@"^([0-9]{4})-([0-9]{2})-([0-9]{2})(?:[T ]([0-9]{2}):([0-9]{2})(?::([0-9]{2})(?:\.[0-9]+)?)?(Z|[+-][0-9]{2}:?[0-9]{2})?)?$")]
    private static partial Regex DateText();

    /// <summary>
    /// Formats a date given as ISO 8601 text. A value with Z or an offset names a moment and is shown in the
    /// request's time zone. A value without one, and a date with no time, is shown as written.
    /// </summary>
    public static string? Date(FormatPattern.Date pattern, string text, TimeZoneInfo zone)
    {
        if (!TryReadDate(text, zone, out var moment)) return null;

        var result = new StringBuilder();
        foreach (var part in pattern.Parts)
        {
            if (part.Literal is not null) { result.Append(part.Literal); continue; }
            int hour12 = moment.Hour % 12 == 0 ? 12 : moment.Hour % 12;
            result.Append((part.Code, part.Count) switch
            {
                ('d', 1) => moment.Day.ToString(),
                ('d', 2) => moment.Day.ToString("00"),
                ('d', 3) => Days[(int)moment.DayOfWeek][..3],
                ('d', 4) => Days[(int)moment.DayOfWeek],
                ('M', 1) => moment.Month.ToString(),
                ('M', 2) => moment.Month.ToString("00"),
                ('M', 3) => Months[moment.Month - 1][..3],
                ('M', 4) => Months[moment.Month - 1],
                ('y', 2) => (moment.Year % 100).ToString("00"),
                ('y', 4) => moment.Year.ToString("0000"),
                ('H', 1) => moment.Hour.ToString(),
                ('H', 2) => moment.Hour.ToString("00"),
                ('h', 1) => hour12.ToString(),
                ('h', 2) => hour12.ToString("00"),
                ('m', 1) => moment.Minute.ToString(),
                ('m', 2) => moment.Minute.ToString("00"),
                ('s', 1) => moment.Second.ToString(),
                ('s', 2) => moment.Second.ToString("00"),
                ('t', 2) => moment.Hour < 12 ? "AM" : "PM",
                _ => ""
            });
        }
        return result.ToString();
    }

    /// <summary>
    /// Reads ISO 8601 text as a calendar moment. A value with Z or an offset is moved to <paramref name="zone"/>;
    /// a value without one is taken as written.
    /// </summary>
    public static bool TryReadDate(string text, TimeZoneInfo zone, out DateTime moment)
    {
        moment = default;
        var match = DateText().Match(text);
        if (!match.Success) return false;
        int Part(int group) => match.Groups[group].Success ? int.Parse(match.Groups[group].Value) : 0;
        int year = Part(1), month = Part(2), day = Part(3), hour = Part(4), minute = Part(5), second = Part(6);
        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || hour > 23 || minute > 59 || second > 59) return false;

        moment = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
        if (match.Groups[7].Success)
        {
            string offsetText = match.Groups[7].Value;
            var offset = TimeSpan.Zero;
            if (offsetText != "Z")
            {
                int hours = int.Parse(offsetText[1..3]), minutes = int.Parse(offsetText[^2..]);
                if (hours > 14 || minutes > 59) return false;
                offset = new TimeSpan(hours, minutes, 0) * (offsetText[0] == '-' ? -1 : 1);
            }
            try
            {
                moment = TimeZoneInfo.ConvertTime(new DateTimeOffset(moment, offset), zone).DateTime;
            }
            catch (ArgumentException)
            {
                return false;   // the first or last hours of the calendar, moved out of range by the offset
            }
        }
        return true;
    }
}
