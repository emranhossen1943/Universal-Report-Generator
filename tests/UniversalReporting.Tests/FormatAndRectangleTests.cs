using System.Text.Json;
using System.Text.Json.Nodes;
using ReportEngine;
using ReportRenderers.Pdf;
using ReportTemplate;
using UglyToad.PdfPig;

namespace UniversalReporting.Tests;

public class FormatPatternTests
{
    static readonly JsonNode Fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "format-parity.json")))!;

    public static IEnumerable<object[]> Cases() =>
        Fixture["cases"]!.AsArray().Select(c => new object[] { c!["name"]!.GetValue<string>(), c.ToJsonString() });

    public static IEnumerable<object[]> InvalidPatterns() =>
        Fixture["invalid"]!.AsArray().Select(p => new object[] { p!.GetValue<string>() });

    /// <summary>The designer runs the same cases against its TypeScript formatter (formats.test.ts).</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_value_is_shown_as_the_shared_fixture_expects(string name, string caseJson)
    {
        using var document = JsonDocument.Parse(caseJson);
        var testCase = document.RootElement;
        var pattern = FormatPattern.Parse(testCase.GetProperty("pattern").GetString()!, out string? problem);
        Assert.True(pattern is not null, $"{name}: {problem}");
        Assert.True(FormatOptions.TryCreate(testCase.TryGetProperty("timeZone", out var zone) ? zone.GetString() : null, out var options), name);

        Assert.Equal(testCase.GetProperty("expected").GetString(), ValueFormatter.Apply(pattern, testCase.GetProperty("value"), options));
    }

    [Theory]
    [MemberData(nameof(InvalidPatterns))]
    public void A_pattern_that_cannot_be_read_is_refused_with_a_sentence(string pattern)
    {
        Assert.Null(FormatPattern.Parse(pattern, out string? problem));
        Assert.False(string.IsNullOrWhiteSpace(problem));
        Assert.EndsWith(".", problem);
    }

    [Theory]
    [InlineData("yyy", "'yyy' is not a date code. Use yy or yyyy.")]
    [InlineData("dd/MM/YYYY", "'YYYY' is not a date code. Use d, M, y, H, h, m, s and tt, and put other words in single quotes.")]
    [InlineData("0#", "Before the decimal point, put # first and 0 after it: #,##0.")]
    [InlineData("#,##0.00;(neg)", "The form for negative numbers needs # or 0 as well, as in #,##0.00;(#,##0.00).")]
    [InlineData("'open", "A single quote is opened but never closed. Put fixed words between two single quotes.")]
    public void The_sentence_says_what_to_write_instead(string pattern, string expected)
    {
        FormatPattern.Parse(pattern, out string? problem);
        Assert.Equal(expected, problem);
    }

    [Fact]
    public void A_pattern_with_hash_or_zero_is_for_numbers_and_any_other_is_for_dates()
    {
        Assert.IsType<FormatPattern.Number>(FormatPattern.Parse("BDT #,##0.00", out _));
        Assert.IsType<FormatPattern.Date>(FormatPattern.Parse("dd/MM/yyyy", out _));
        Assert.IsType<FormatPattern.Date>(FormatPattern.Parse("d MMM yyyy 'at 10'", out _));   // the 0 is in quotes
    }

    [Fact]
    public void A_number_keeps_every_digit_it_was_sent_with()
    {
        // Twenty digits and four decimals: more than a floating-point number holds.
        var pattern = FormatPattern.Parse("#,##0.00", out _);
        var value = JsonDocument.Parse("12345678901234567890.1250").RootElement;
        Assert.Equal("12,345,678,901,234,567,890.13", ValueFormatter.Apply(pattern, value, FormatOptions.Default));
    }

    [Theory]
    [InlineData("Asia/Dhaka", true)]
    [InlineData("UTC", true)]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("Mars/Olympus", false)]
    [InlineData("Bangladesh Standard Time", false)]
    public void A_time_zone_is_named_the_iana_way(string? name, bool known) =>
        Assert.Equal(known, FormatOptions.TryCreate(name, out _));
}

public class FormatRenderingTests
{
    static readonly JsonElement Data = JsonDocument.Parse(
        """{ "department": "Finance", "employee": { "name": "R. Karim" }, "amount": 73500.5, "joined": "2019-03-04", "paidAt": "2026-12-24T18:30:00Z" }""").RootElement;

    static Template With(string elementJson, Action<JsonObject>? change = null) =>
        TemplateValidator.Validate(Samples.With(root =>
        {
            Samples.Elements(root).Add(JsonNode.Parse(elementJson));
            change?.Invoke(root);
        })).Template ?? throw new InvalidOperationException("The template is not valid.");

    [Fact]
    public void A_number_format_is_applied_to_the_value_and_not_to_the_words_around_it()
    {
        var template = With("""{ "id": "pay", "type": "text", "x": 0, "y": 50, "width": 80, "height": 8, "text": "Net pay: {{amount}}", "format": "BDT #,##0.00" }""");
        Assert.Contains(">Net pay: BDT 73,500.50</div>", ReportHtml.Build(template, Data));
    }

    [Fact]
    public void A_format_leaves_alone_the_values_it_does_not_suit()
    {
        // One text, two values: the number pattern formats the amount and prints the name as sent.
        var template = With("""{ "id": "pay", "type": "text", "x": 0, "y": 50, "width": 120, "height": 8, "text": "{{employee.name}} earned {{amount}} since {{joined}}", "format": "#,##0" }""");
        Assert.Contains(">R. Karim earned 73,501 since 2019-03-04</div>", ReportHtml.Build(template, Data));
    }

    [Fact]
    public void A_date_format_shows_a_moment_in_the_time_zone_of_the_request()
    {
        var template = With("""{ "id": "paid", "type": "text", "x": 0, "y": 50, "width": 120, "height": 8, "text": "Joined {{joined}}, paid {{paidAt}}", "format": "d MMM yyyy, h:mm tt" }""");
        Assert.True(FormatOptions.TryCreate("Asia/Dhaka", out var dhaka));

        Assert.Contains(">Joined 4 Mar 2019, 12:00 AM, paid 24 Dec 2026, 6:30 PM</div>", ReportHtml.Build(template, Data));
        Assert.Contains(">Joined 4 Mar 2019, 12:00 AM, paid 25 Dec 2026, 12:30 AM</div>", ReportHtml.Build(template, Data, dhaka));
    }

    [Fact]
    public void A_missing_value_prints_nothing_whatever_the_format()
    {
        var template = With("""{ "id": "pay", "type": "text", "x": 0, "y": 50, "width": 80, "height": 8, "text": "[{{bonus}}]", "format": "#,##0.00" }""");
        Assert.Contains(">[]</div>", ReportHtml.Build(template, Data));
    }

    [Fact]
    public void A_formatted_value_beside_a_page_number_is_formatted_too()
    {
        var template = Bands.Template(change: root =>
        {
            var page = root["bands"]![2]!["elements"]![1]!.AsObject();
            page["text"] = "{{amount}} / page {{page}}";
            page["format"] = "#,##0.00";
        });
        Assert.Contains("content:\"73,500.50\" \" / page \" counter(page);", ReportHtml.Build(template, Data));
    }

    [Theory]
    [InlineData("yyy", "'yyy' is not a date code. Use yy or yyyy.")]
    [InlineData("0#", "Before the decimal point, put # first and 0 after it: #,##0.")]
    public void A_template_with_a_format_that_cannot_be_read_is_not_valid(string pattern, string message)
    {
        var result = TemplateValidator.Validate(Samples.With(root => Samples.Element(root, 1)["format"] = pattern));
        var error = Assert.Single(result.Errors);
        Assert.Equal("bands[0].elements[1].format", error.Path);
        Assert.Equal(message, error.Message);
    }

    [Fact]
    public void An_empty_format_is_refused_by_the_schema() =>
        Assert.Contains(TemplateValidator.Validate(Samples.With(root => Samples.Element(root, 1)["format"] = "")).Errors, e => e.Path.EndsWith("format"));
}

public class RectangleTests
{
    static readonly JsonElement Data = JsonDocument.Parse("""{ "department": "Finance", "amount": 73500.5 }""").RootElement;

    static Template With(params string[] elements) =>
        TemplateValidator.Validate(Samples.With(root =>
        {
            foreach (string element in elements) Samples.Elements(root).Add(JsonNode.Parse(element));
        })).Template ?? throw new InvalidOperationException("The template is not valid.");

    [Fact]
    public void A_rectangle_is_an_empty_box_with_its_border_and_fill()
    {
        var template = With("""{ "id": "panel", "type": "rectangle", "x": 0, "y": 40, "width": 186, "height": 30, "stroke": { "width": 0.5, "color": "#1f3a5f" }, "fill": "#eef1f4", "radius": 2 }""");

        string html = ReportHtml.Build(template, Data);

        Assert.Contains("<div class=\"ur-el ur-rect\" data-el=\"panel\" style=\"left:0mm;top:40mm;width:186mm;height:30mm;" +
                        "border:0.5mm solid #1f3a5f;background-color:#eef1f4;border-radius:2mm\"></div>", html);
        Assert.Empty(ReportHtml.NotSupportedYet(template));
    }

    [Fact]
    public void Elements_print_in_the_order_of_the_template_so_a_rectangle_listed_first_lies_behind()
    {
        string json = Samples.With(root => Samples.Elements(root).Insert(0, JsonNode.Parse(
            """{ "id": "panel", "type": "rectangle", "x": 0, "y": 0, "width": 186, "height": 20, "fill": "#eef1f4" }""")));
        string html = ReportHtml.Build(TemplateValidator.Validate(json).Template!, Data);

        Assert.True(html.IndexOf("data-el=\"panel\"", StringComparison.Ordinal) < html.IndexOf("data-el=\"title\"", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{ "id": "r", "type": "rectangle", "x": 0, "y": 0, "width": 10, "height": 10, "fill": "red" }""", "fill")]
    [InlineData("""{ "id": "r", "type": "rectangle", "x": 0, "y": 0, "width": 10, "height": 10, "radius": -1 }""", "radius")]
    [InlineData("""{ "id": "r", "type": "rectangle", "x": 0, "y": 0, "width": 10, "height": 10, "stroke": { "style": "wavy" } }""", "stroke.style")]
    [InlineData("""{ "id": "r", "type": "rectangle", "x": 0, "y": 0, "width": 10 }""", "")]
    public void A_rectangle_with_a_wrong_property_is_not_valid(string element, string property)
    {
        var result = TemplateValidator.Validate(Samples.With(root => Samples.Elements(root).Add(JsonNode.Parse(element))));
        Assert.Contains(result.Errors, e => e.Path.StartsWith("bands[0].elements[2]") && e.Path.EndsWith(property));
    }

    [ChromeFact]
    public async Task A_filled_rectangle_and_formatted_values_reach_the_pdf()
    {
        var template = With(
            """{ "id": "panel", "type": "rectangle", "x": 0, "y": 40, "width": 100, "height": 20, "stroke": { "width": 0 }, "fill": "#1f3a5f" }""",
            """{ "id": "pay", "type": "text", "x": 2, "y": 70, "width": 100, "height": 8, "text": "Net pay {{amount}}", "format": "BDT #,##,##0.00" }""");
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());

        var pdf = await renderer.RenderAsync(ReportHtml.Build(template, Data), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        var page = document.GetPage(1);
        Assert.Contains("BDT 73,500.50", string.Join(" ", page.GetWords().Select(w => w.Text)));

        // The fill is painted as a rectangle 100 x 20 mm, 12 mm from the left and 15 + 40 mm from the top of the sheet.
        const double mm = 72 / 25.4;
        var box = page.Paths.Where(p => p.IsFilled && p.GetBoundingRectangle() is { } r && r.Width > 50 * mm)
            .Select(p => p.GetBoundingRectangle()!.Value).First();
        Assert.Equal(100, box.Width / mm, tolerance: 0.5);
        Assert.Equal(20, box.Height / mm, tolerance: 0.5);
        Assert.Equal(12, box.Left / mm, tolerance: 0.5);
        Assert.Equal(15 + 40, (page.Height - box.Top) / mm, tolerance: 0.5);
    }
}
