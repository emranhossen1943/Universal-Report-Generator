using System.Text.RegularExpressions;

namespace ReportTemplate;

/// <summary>One piece of a text: literal characters, a data path, or a page counter.</summary>
public abstract record TextPart
{
    public sealed record Literal(string Value) : TextPart;
    public sealed record Field(string Path) : TextPart;
    public sealed record PageNumber : TextPart;
    public sealed record PageCount : TextPart;
    /// <summary>{{#}}: the number of the row, in a table.</summary>
    public sealed record RowNumber : TextPart;
}

/// <summary>
/// Parses the {{ }} placeholders in a text. In this phase a placeholder holds a data path, "page" or "pages".
/// Anything else is reported instead of being guessed at; the fixed function set arrives in Phase 3.
/// </summary>
public static partial class Placeholders
{
    [GeneratedRegex(@"\{\{(.*?)\}\}", RegexOptions.Singleline)]
    private static partial Regex Token();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\[[0-9]+\])?(\.[A-Za-z_][A-Za-z0-9_]*(\[[0-9]+\])?)*$")]
    private static partial Regex Path();

    [GeneratedRegex(@"\[\]")]
    private static partial Regex EveryRow();

    /// <summary>True for a path that names one value: employee.photo, items[0].amount.</summary>
    public static bool IsFieldPath(string value) => Path().IsMatch(value);

    /// <summary>
    /// The path of the one field a text shows, when it shows one field and nothing else: "amount" for "{{amount}}".
    /// A total is worked out from such a column; words around the value, or two values, leave nothing to add up.
    /// </summary>
    public static string? SingleField(string text) =>
        Parse(text.Trim(), out var problems) is [TextPart.Field field] && problems.Count == 0 ? field.Path : null;

    public static IReadOnlyList<TextPart> Parse(string text, out IReadOnlyList<string> problems)
    {
        var parts = new List<TextPart>();
        var issues = new List<string>();
        int position = 0;

        foreach (Match match in Token().Matches(text))
        {
            if (match.Index > position) parts.Add(new TextPart.Literal(text[position..match.Index]));
            position = match.Index + match.Length;

            string inner = match.Groups[1].Value.Trim();
            if (inner == "#") parts.Add(new TextPart.RowNumber());
            else if (inner == "page") parts.Add(new TextPart.PageNumber());
            else if (inner == "pages") parts.Add(new TextPart.PageCount());
            else if (Path().IsMatch(inner)) parts.Add(new TextPart.Field(inner));
            else
            {
                issues.Add(inner.Length == 0
                    ? "Placeholder '{{}}' is empty. Put a field path inside, such as {{employee.name}}."
                    : EveryRow().IsMatch(inner)
                        ? $"Placeholder '{match.Value}' reads every row of a list. That only works inside a table."
                        : $"Placeholder '{match.Value}' is not supported yet. Use a field path such as {{{{employee.name}}}}.");
                parts.Add(new TextPart.Literal(match.Value));
            }
        }

        if (position < text.Length)
        {
            string rest = text[position..];
            if (rest.Contains("{{")) issues.Add("A placeholder is opened with '{{' but never closed with '}}'.");
            parts.Add(new TextPart.Literal(rest));
        }

        problems = issues;
        return parts;
    }
}
