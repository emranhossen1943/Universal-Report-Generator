using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NJsonSchema;
using NJsonSchema.Validation;

namespace ReportTemplate;

public sealed record ValidationIssue(string Path, string Message);

public sealed record ValidationResult(IReadOnlyList<ValidationIssue> Errors, IReadOnlyList<ValidationIssue> Warnings, Template? Template)
{
    public bool IsValid => Errors.Count == 0 && Template is not null;
}

/// <summary>
/// Validates a template document in three steps: it must be JSON of a schema version this service understands,
/// it must satisfy schema/template.schema.json, and it must satisfy the rules a schema cannot express.
/// </summary>
public static partial class TemplateValidator
{
    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex AssetKey();

    public const string CurrentSchemaVersion = "1.0";

    /// <summary>The least height, in mm, a page must keep for its body once the header and footer are placed.</summary>
    public const double MinBodyHeight = 10;

    static readonly Lazy<JsonSchema> Schema = new(() =>
    {
        using var stream = typeof(TemplateValidator).Assembly.GetManifestResourceStream("template.schema.json")
            ?? throw new InvalidOperationException("The embedded template schema is missing.");
        using var reader = new StreamReader(stream);
        return JsonSchema.FromJsonAsync(reader.ReadToEnd()).GetAwaiter().GetResult();
    });

    /// <summary>The schema document itself, for publishing to clients.</summary>
    public static string SchemaJson()
    {
        using var stream = typeof(TemplateValidator).Assembly.GetManifestResourceStream("template.schema.json")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static ValidationResult Validate(string json)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 64 }); }
        catch (JsonException) { return Fail("", "The template is not valid JSON."); }
        if (node is not JsonObject root) return Fail("", "The template must be a JSON object.");

        // Version gate. Upgrade steps for older versions run here once a second version exists.
        if (root["schemaVersion"] is JsonValue versionNode && versionNode.TryGetValue<string>(out var version)
            && IsNewer(version, CurrentSchemaVersion))
        {
            return Fail("schemaVersion", $"The template was saved with schema version {version}, which is newer than this service understands ({CurrentSchemaVersion}).");
        }

        var schemaErrors = Schema.Value.Validate(json).SelectMany(Flatten).Distinct().ToList();
        if (schemaErrors.Count > 0) return new ValidationResult(schemaErrors, [], null);

        Template template;
        try { template = TemplateJson.Deserialize(json); }
        catch (JsonException ex) { return Fail(ex.Path ?? "", "The template could not be read: " + ex.Message); }

        var errors = new List<ValidationIssue>();
        var warnings = new List<ValidationIssue>();
        CheckRules(template, errors, warnings);
        return new ValidationResult(errors, warnings, errors.Count == 0 ? template : null);
    }

    static ValidationResult Fail(string path, string message) => new([new ValidationIssue(path, message)], [], null);

    static bool IsNewer(string version, string current) =>
        Version.TryParse(version, out var v) && Version.TryParse(current, out var c) && v > c;

    // ------------------------------------------------------------------ rules beyond the schema

    static void CheckRules(Template t, List<ValidationIssue> errors, List<ValidationIssue> warnings)
    {
        if (t.Page.Size == "Custom" && (t.Page.Width is null || t.Page.Height is null))
            errors.Add(new("page", "A custom page size needs both 'width' and 'height'."));

        var page = PageGeometry.For(t.Page);
        if (page.PrintableWidth <= 0 || page.PrintableHeight <= 0)
            errors.Add(new("page.margins", "The margins leave no printable area."));

        if (t.Bands.Count(b => b.Type == BandTypes.Body) == 0)
            errors.Add(new("bands", "A template needs at least one body band."));
        if (t.Bands.Count(b => b.Type == BandTypes.PageHeader) > 1)
            errors.Add(new("bands", "A template can have only one page header band."));
        if (t.Bands.Count(b => b.Type == BandTypes.PageFooter) > 1)
            errors.Add(new("bands", "A template can have only one page footer band."));

        // A header is always the first band and a footer the last, so the order in the file is the order on the page.
        int headerAt = t.Bands.ToList().FindIndex(b => b.Type == BandTypes.PageHeader);
        int footerAt = t.Bands.ToList().FindIndex(b => b.Type == BandTypes.PageFooter);
        if (headerAt > 0) errors.Add(new($"bands[{headerAt}]", "The page header must be the first band."));
        if (footerAt >= 0 && footerAt != t.Bands.Count - 1) errors.Add(new($"bands[{footerAt}]", "The page footer must be the last band."));

        double repeated = t.Bands.Where(b => b.Type != BandTypes.Body).Sum(b => b.Height);
        if (page.PrintableHeight > 0 && repeated > 0 && page.PrintableHeight - repeated < MinBodyHeight)
            errors.Add(new("bands", $"The page header and footer take {Mm(repeated)} mm of a {Mm(page.PrintableHeight)} mm page and leave no room for the body."));
        // What each page has for body bands, between the header and the footer.
        double bodySpace = page.PrintableHeight - repeated;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int b = 0; b < t.Bands.Count; b++)
        {
            var band = t.Bands[b];
            if (!seen.Add(band.Id)) errors.Add(new($"bands[{b}].id", $"The id '{band.Id}' is used more than once."));
            int pageNumberTexts = 0;
            int tables = 0;

            // A band is placed whole on a page: elements keep their positions only when their band is not cut in two.
            if (band.Type == BandTypes.Body && bodySpace >= MinBodyHeight && band.Height > bodySpace + 0.01)
                errors.Add(new($"bands[{b}].height", $"This band is {Mm(band.Height)} mm tall, but a page has {Mm(bodySpace)} mm for it. A band has to fit on one page. Put what continues on the next page in another body band."));

            for (int e = 0; e < band.Elements.Count; e++)
            {
                var element = band.Elements[e];
                string path = $"bands[{b}].elements[{e}]";
                if (!seen.Add(element.Id)) errors.Add(new($"{path}.id", $"The id '{element.Id}' is used more than once."));

                if (element is TextElement text)
                {
                    var parts = Placeholders.Parse(text.Text, out var problems);
                    errors.AddRange(problems.Select(p => new ValidationIssue($"{path}.text", p)));
                    if (parts.Any(p => p is TextPart.RowNumber))
                        warnings.Add(new($"{path}.text", "{{#}} numbers the rows of a table. In a text it prints nothing."));
                    if (parts.Any(p => p is TextPart.PageNumber or TextPart.PageCount))
                    {
                        if (band.Type == BandTypes.Body)
                            warnings.Add(new($"{path}.text", "{{page}} and {{pages}} only print in a page header or page footer band."));
                        else if (++pageNumberTexts > 1)
                            errors.Add(new($"{path}.text", "A page header or footer can hold one text with page numbers. Put {{page}} and {{pages}} in the same text."));
                    }
                }

                if (element is TextElement { Format: { } format } && FormatPattern.Parse(format, out string? formatProblem) is null)
                    errors.Add(new($"{path}.format", formatProblem!));

                if (element is TableElement && band.Type != BandTypes.Body)
                    errors.Add(new(path, "A table belongs in a body band. A page header or footer repeats on every page and cannot grow."));

                if (element is TableElement table)
                {
                    // One table per band: what is below a table moves down as it grows, and two tables side by side cannot both push.
                    if (++tables > 1)
                        errors.Add(new(path, "A band can hold one table. Put the second table in another body band."));
                    if (!Placeholders.IsFieldPath(table.Data))
                        errors.Add(new($"{path}.data", "Must be the path of a list in the data, such as items or department.employees."));

                    var columnIds = new HashSet<string>(StringComparer.Ordinal);
                    for (int c = 0; c < table.Columns.Count; c++)
                    {
                        var column = table.Columns[c];
                        string columnPath = $"{path}.columns[{c}]";
                        if (!columnIds.Add(column.Id)) errors.Add(new($"{columnPath}.id", $"The column id '{column.Id}' is used more than once in this table."));
                        Placeholders.Parse(column.Header, out var headerProblems);
                        errors.AddRange(headerProblems.Select(p => new ValidationIssue($"{columnPath}.header", p)));
                        Placeholders.Parse(column.Value, out var valueProblems);
                        errors.AddRange(valueProblems.Select(p => new ValidationIssue($"{columnPath}.value", p)));
                        if (column.Format is not null && FormatPattern.Parse(column.Format, out string? columnFormatProblem) is null)
                            errors.Add(new($"{columnPath}.format", columnFormatProblem!));
                        if (column.Total is not null && Placeholders.SingleField(column.Value) is null)
                            errors.Add(new($"{columnPath}.total", column is PivotColumns
                                ? "A total needs a column that shows one field and nothing else, such as {{value}}."
                                : "A total needs a column that shows one field and nothing else, such as {{amount}}."));
                        if (column is PivotColumns pivot)
                        {
                            if (!Placeholders.IsFieldPath(pivot.Over))
                                errors.Add(new($"{columnPath}.over", "Must be the path, in a row, of the object or list the columns come from, such as days."));
                            if (pivot.Title is not null)
                            {
                                Placeholders.Parse(pivot.Title, out var titleProblems);
                                errors.AddRange(titleProblems.Select(p => new ValidationIssue($"{columnPath}.title", p)));
                            }
                        }
                    }

                    for (int g = 0; g < (table.Groups?.Count ?? 0); g++)
                    {
                        var group = table.Groups![g];
                        string groupPath = $"{path}.groups[{g}]";
                        if (!Placeholders.IsFieldPath(group.Field))
                            errors.Add(new($"{groupPath}.field", "Must be the path of a field in a row, such as department."));
                        foreach (var (name, wording) in new[] { ("header", group.Header), ("subtotalLabel", group.SubtotalLabel) })
                        {
                            if (wording is null) continue;
                            Placeholders.Parse(wording, out var groupProblems);
                            errors.AddRange(groupProblems.Select(p => new ValidationIssue($"{groupPath}.{name}", p)));
                        }
                        if (group.Subtotal == true && table.Columns.All(c => c.Total is null))
                            warnings.Add(new($"{groupPath}.subtotal", "The subtotal row has nothing to add up. Give a column a total."));
                    }

                    if (table.TotalLabel is not null)
                    {
                        Placeholders.Parse(table.TotalLabel, out var labelProblems);
                        errors.AddRange(labelProblems.Select(p => new ValidationIssue($"{path}.totalLabel", p)));
                    }
                    if (table.GrandTotal == true && table.Columns.All(c => c.Total is null))
                        warnings.Add(new($"{path}.grandTotal", "The total row has nothing to add up. Give a column a total."));
                }

                if (element is ImageElement image)
                {
                    if (image.Source.Kind == ImageSourceKinds.Asset && !AssetKey().IsMatch(image.Source.Value))
                        errors.Add(new($"{path}.source.value", "Must be the key of an image in the asset library: lowercase letters, digits and single hyphens."));
                    if (image.Source.Kind == ImageSourceKinds.Field && !Placeholders.IsFieldPath(image.Source.Value))
                        errors.Add(new($"{path}.source.value", "Must be a field path such as employee.photo."));
                }

                if (page.PrintableWidth > 0)
                {
                    if (element.X < 0 || element.Y < 0)
                        warnings.Add(new(path, "Starts outside its band."));
                    if (element.Right is { } right && right > page.PrintableWidth + 0.01)
                        warnings.Add(new(path, $"Extends {Mm(right - page.PrintableWidth)} mm beyond the printable width."));
                    if (element.Bottom is { } bottom && bottom > band.Height + 0.01)
                        warnings.Add(new(path, $"Extends {Mm(bottom - band.Height)} mm below its band."));
                }
            }
        }
    }

    static string Mm(double value) => Math.Round(value, 1).ToString("0.#", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ schema errors as plain sentences

    static IEnumerable<ValidationIssue> Flatten(ValidationError error)
    {
        if (error is ChildSchemaValidationError child)
        {
            // An element or column matched none of its allowed shapes. Report against the shape it claims to be:
            // the one whose "type" or "kind" it carries. If it carries none of them, say that.
            var matching = child.Errors.Values.Where(group => !group.Any(IsDiscriminatorMismatch)).OrderBy(group => group.Count).ToList();
            if (matching.Count == 0)
            {
                yield return new ValidationIssue(Clean(error.Path), "Has an unknown 'type' or 'kind'.");
                yield break;
            }
            foreach (var issue in matching[0].SelectMany(Flatten)) yield return issue;
            yield break;
        }
        yield return new ValidationIssue(Clean(error.Path), Describe(error));
    }

    static bool IsDiscriminatorMismatch(ValidationError e) =>
        e.Kind == ValidationErrorKind.NotInEnumeration && (e.Property is "type" or "kind");

    static string Clean(string? path) => (path ?? "").TrimStart('#').TrimStart('/');

    static string Describe(ValidationError e)
    {
        var s = e.Schema;
        string Number(decimal? d) => d?.ToString("0.####", CultureInfo.InvariantCulture) ?? "";
        return e.Kind switch
        {
            ValidationErrorKind.PropertyRequired => $"'{e.Property}' is required.",
            ValidationErrorKind.NoAdditionalPropertiesAllowed => $"'{e.Property}' is not a known property.",
            ValidationErrorKind.NotInEnumeration => "Must be one of: " + string.Join(", ", s.Enumeration.Select(v => v?.ToString())) + ".",
            ValidationErrorKind.PatternMismatch => "Is not in the expected format.",
            ValidationErrorKind.NumberTooSmall => s.ExclusiveMinimum is not null
                ? $"Must be greater than {Number(s.ExclusiveMinimum)}."
                : s.IsExclusiveMinimum ? $"Must be greater than {Number(s.Minimum)}." : $"Must be at least {Number(s.Minimum)}.",
            ValidationErrorKind.NumberTooBig => $"Must be at most {Number(s.Maximum ?? s.ExclusiveMaximum)}.",
            ValidationErrorKind.StringTooLong => $"Must be at most {s.MaxLength} characters.",
            ValidationErrorKind.StringTooShort => s.MinLength == 1 ? "Must not be empty." : $"Must be at least {s.MinLength} characters.",
            ValidationErrorKind.TooManyItems => $"Must have at most {s.MaxItems} items.",
            ValidationErrorKind.TooFewItems => s.MinItems == 1 ? "Must not be empty." : $"Must have at least {s.MinItems} items.",
            ValidationErrorKind.StringExpected => "Must be text.",
            ValidationErrorKind.NumberExpected or ValidationErrorKind.IntegerExpected => "Must be a number.",
            ValidationErrorKind.BooleanExpected => "Must be true or false.",
            ValidationErrorKind.ObjectExpected => "Must be an object.",
            ValidationErrorKind.ArrayExpected => "Must be a list.",
            _ => "Is not valid (" + e.Kind + ")."
        };
    }
}
