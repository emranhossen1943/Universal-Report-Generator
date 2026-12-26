using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using ReportEngine;
using ReportRenderers.Pdf;
using ReportTemplate;
using UglyToad.PdfPig;

namespace UniversalReporting.Tests;

public class ExactDecimalTests
{
    static ExactDecimal D(string text) => ExactDecimal.TryParse(text, out var value) ? value : throw new FormatException(text);

    [Theory]
    [InlineData("12.50", "12.5")]
    [InlineData("-0.001", "-0.001")]
    [InlineData("1e3", "1000")]
    [InlineData("2.5e-3", "0.0025")]
    [InlineData("0012", "12")]
    [InlineData("-0", "0")]
    [InlineData(".5", "0.5")]
    [InlineData("5.", "5")]
    public void A_number_is_read_and_written_back_as_plain_decimal_text(string text, string expected) => Assert.Equal(expected, D(text).ToString());

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1,234")]
    [InlineData("1e99999")]
    [InlineData(".")]
    public void What_is_not_a_number_is_not_read(string text) => Assert.False(ExactDecimal.TryParse(text, out _));

    [Fact]
    public void Adding_keeps_every_digit()
    {
        Assert.Equal("0.3", (D("0.1") + D("0.2")).ToString());
        Assert.Equal("123456789012345678901234567890.123456789", (D("123456789012345678901234567890") + D("0.123456789")).ToString());
        Assert.Equal(new BigInteger(1250), D("12.50").Unscaled);
    }

    [Theory]
    [InlineData("1", 3, 4, "0.3333")]
    [InlineData("2", 3, 4, "0.6667")]
    [InlineData("-2", 3, 4, "-0.6667")]
    [InlineData("1", 8, 2, "0.13")]     // 0.125 rounds away from zero
    [InlineData("-1", 8, 2, "-0.13")]
    [InlineData("10", 4, 0, "3")]       // 2.5 rounds away from zero
    public void Dividing_rounds_halves_away_from_zero(string value, long by, int digits, string expected) =>
        Assert.Equal(expected, D(value).DividedBy(by, digits).ToString());

    [Fact]
    public void Numbers_compare_by_value_not_by_how_they_were_written()
    {
        Assert.Equal(0, D("1.50").CompareTo(D("1.5")));
        Assert.True(D("-10.5").CompareTo(D("-2")) < 0);
        Assert.True(D("0.10").CompareTo(D("0.09")) > 0);
    }
}

public class ColumnTotalTests
{
    public static IEnumerable<object[]> Cases() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "total-parity.json")))!["cases"]!.AsArray()
            .Select(c => new object[] { c!["name"]!.GetValue<string>(), c.ToJsonString() });

    /// <summary>The designer runs the same cases against its TypeScript totals (totals.test.ts).</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_total_comes_to_what_the_shared_fixture_expects(string name, string caseJson)
    {
        using var document = JsonDocument.Parse(caseJson);
        var testCase = document.RootElement;
        var format = testCase.TryGetProperty("format", out var pattern) ? FormatPattern.Parse(pattern.GetString()!, out _) : null;
        var total = new ColumnTotal(testCase.GetProperty("total").GetString()!);
        foreach (var value in testCase.GetProperty("values").EnumerateArray()) total.Add(value);

        Assert.True(testCase.GetProperty("expected").GetString() == total.Text(format), $"{name}: got '{total.Text(format)}'");
    }

    [Fact]
    public void A_sum_of_numbers_too_long_for_floating_point_keeps_every_digit()
    {
        // Sent as JSON numbers, not text: the engine reads the digits as written.
        var values = JsonDocument.Parse("[12345678901234567890.12, 98765432109876543210.34, 0.54]").RootElement;
        var total = new ColumnTotal("sum");
        foreach (var value in values.EnumerateArray()) total.Add(value);

        Assert.Equal("111111111011111111101", total.Text(null));
        Assert.Equal("111,111,111,011,111,111,101.00", total.Text(FormatPattern.Parse("#,##0.00", out _)));
    }

    [Fact]
    public void A_value_the_row_does_not_have_is_neither_added_nor_counted()
    {
        var total = new ColumnTotal("count");
        total.Add(default);   // what the binder gives for a field the row lacks
        total.Add(JsonDocument.Parse("7").RootElement);
        Assert.Equal("1", total.Text(null));
    }
}

public class TableTotalTests
{
    static Template WithTotals(Action<JsonObject>? table = null) => Tables.Template(t =>
    {
        t["grandTotal"] = true;
        t["columns"]![2]!["total"] = "sum";
        table?.Invoke(t);
    });

    static readonly JsonElement Data = JsonDocument.Parse("""
        { "currency": "BDT", "period": "January", "items": [
            { "code": "A", "name": "Basic salary", "amount": 40000.10 },
            { "code": "B", "name": "House rent", "amount": 8000.20 },
            { "code": "C", "name": "Medical allowance", "amount": "n/a" } ] }
        """).RootElement;

    [Fact]
    public void The_total_row_follows_the_last_row_with_its_label_over_the_columns_before_the_first_total()
    {
        string html = ReportHtml.Build(WithTotals(), Data);

        // 40000.10 + 8000.20 = 48000.30 exactly, in the column's own format and alignment. The text "n/a" is left out.
        Assert.Contains("<td style=\"text-align:right\">n/a</td></tr>\n" +
                        "<tr class=\"ur-total\" style=\"height:7mm\"><td colspan=\"2\" style=\"text-align:left\">Total</td><td style=\"text-align:right\">48,000.30</td></tr>\n" +
                        "</tbody></table>", html);
    }

    [Fact]
    public void Every_kind_of_total_can_stand_in_one_row_under_its_own_column()
    {
        var template = WithTotals(t =>
        {
            t["totalLabel"] = "Totals for {{period}}";
            t["columns"]![0]!["total"] = "count";
            t["columns"]![2]!["total"] = "average";
        });

        // The code column counts its 3 values; the name column has no total and takes the label; the average is of the two numbers.
        Assert.Contains("<tr class=\"ur-total\" style=\"height:7mm\"><td style=\"text-align:left\">3</td><td style=\"text-align:left\">Totals for January</td><td style=\"text-align:right\">24,000.15</td></tr>",
            ReportHtml.Build(template, Data));
    }

    [Fact]
    public void A_column_total_prints_nothing_until_the_table_has_a_total_row()
    {
        string html = ReportHtml.Build(Tables.Template(t => t["columns"]![2]!["total"] = "sum"), Data);
        Assert.DoesNotContain("ur-total\"", html);
    }

    [Fact]
    public void With_no_rows_the_total_row_still_prints_and_a_sum_is_zero()
    {
        string html = ReportHtml.Build(WithTotals(), JsonDocument.Parse("""{ "items": [] }""").RootElement);
        Assert.Contains("<td colspan=\"2\" style=\"text-align:left\">Total</td><td style=\"text-align:right\">0.00</td></tr>", html);
    }

    [Fact]
    public void The_total_row_is_bold_under_a_line_and_stays_with_the_row_above_it()
    {
        string html = ReportHtml.Build(WithTotals(), Data);
        Assert.Contains(".ur-table tr.ur-total{break-before:avoid}", html);
        Assert.Contains(".ur-table .ur-total td{font-weight:700;border-top:var(--ur-line)}", html);
    }

    [Fact]
    public void The_table_ends_one_row_lower_on_the_design_page_so_what_is_below_keeps_its_place()
    {
        // 40 + 8 + 7 + 7 = 62 mm. A note at 65 mm is below the table; one at 58 mm, level with the total row, is not.
        var template = Tables.Template(t => t["grandTotal"] = true, root =>
        {
            Samples.Elements(root).Add(JsonNode.Parse("""{ "id": "low", "type": "text", "x": 0, "y": 65, "width": 50, "height": 8, "text": "Below" }"""));
            Samples.Elements(root).Add(JsonNode.Parse("""{ "id": "level", "type": "text", "x": 150, "y": 58, "width": 30, "height": 8, "text": "Level" }"""));
        });
        string html = ReportHtml.Build(template, Data);

        Assert.Contains("<div class=\"ur-shift\" style=\"top:-62mm\">", html);
        int table = html.IndexOf("<table class=\"ur-table", StringComparison.Ordinal);
        Assert.True(html.IndexOf("data-el=\"level\"", StringComparison.Ordinal) < table);
        Assert.True(html.IndexOf("data-el=\"low\"", StringComparison.Ordinal) > table);
    }

    [Theory]
    [InlineData("Net: {{amount}}")]
    [InlineData("{{amount}} {{code}}")]
    [InlineData("fixed text")]
    [InlineData("")]
    public void A_total_needs_a_column_that_shows_one_field_and_nothing_else(string value)
    {
        var result = TemplateValidator.Validate(Tables.Json(t =>
        {
            t["columns"]![2]!["value"] = value;
            t["columns"]![2]!["total"] = "sum";
        }));
        Assert.Contains(result.Errors, e => e.Path == "bands[0].elements[2].columns[2].total" && e.Message.StartsWith("A total needs a column that shows one field"));
    }

    [Fact]
    public void A_field_with_spaces_around_it_is_still_one_field()
    {
        var result = TemplateValidator.Validate(Tables.Json(t =>
        {
            t["columns"]![2]!["value"] = "  {{ amount }} ";
            t["columns"]![2]!["total"] = "sum";
        }));
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
    }

    [Fact]
    public void A_total_row_with_nothing_to_add_up_is_a_warning_not_an_error()
    {
        var result = TemplateValidator.Validate(Tables.Json(t => t["grandTotal"] = true));
        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w => w.Path == "bands[0].elements[2].grandTotal" && w.Message.StartsWith("The total row has nothing to add up."));
    }

    [Fact]
    public void A_label_with_a_placeholder_that_cannot_be_read_is_not_valid()
    {
        var result = TemplateValidator.Validate(Tables.Json(t => { t["grandTotal"] = true; t["totalLabel"] = "Total {{sum(amount)}}"; }));
        Assert.Contains(result.Errors, e => e.Path == "bands[0].elements[2].totalLabel");
    }

    [ChromeFact]
    public async Task The_total_row_is_never_alone_at_the_top_of_a_page()
    {
        // A body of 267 mm: 40 mm above the table, an 8 mm header and rows of 7 mm. Around 31 rows the last row lands at
        // the foot of the page; without help the total row would start page 2 on its own.
        var template = TemplateValidator.Validate(Tables.Json(t =>
        {
            t["grandTotal"] = true;
            t["totalLabel"] = "TOTALROW";
            t["columns"]![2]!["total"] = "sum";
        }, root => root["bands"]![0]!["height"] = 267)).Template!;
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());
        var alone = new List<string>();
        bool crossed = false;

        for (int rows = 28; rows <= 34; rows++)
        {
            using var document = PdfDocument.Open(await renderer.RenderAsync(ReportHtml.Build(template, Tables.Data(rows)), CancellationToken.None));
            for (int number = 1; number <= document.NumberOfPages; number++)
            {
                var words = document.GetPage(number).GetWords().Select(w => w.Text).ToList();
                if (!words.Contains("TOTALROW")) continue;
                crossed |= number > 1;
                if (!words.Any(w => w.StartsWith("ROW-"))) alone.Add($"{rows} rows: the total row is alone on page {number}");
                // The sum of 1000.5 x (1 + 2 + ... + rows), in the column's format.
                Assert.Contains((1000.5m * rows * (rows + 1) / 2).ToString("#,##0.00", System.Globalization.CultureInfo.InvariantCulture), words);
            }
        }

        Assert.True(crossed, "the sweep never reached a second page, so it proved nothing");
        Assert.Empty(alone);
    }
}
