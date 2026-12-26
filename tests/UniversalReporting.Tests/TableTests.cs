using System.Text.Json;
using System.Text.Json.Nodes;
using ReportEngine;
using ReportRenderers.Pdf;
using ReportTemplate;
using UglyToad.PdfPig;

namespace UniversalReporting.Tests;

/// <summary>Templates with a table of the "items" list, 40 mm down the body.</summary>
public static class Tables
{
    public const string Items = """
        { "id": "rows", "type": "table", "x": 0, "y": 40, "width": 186, "data": "items", "columns": [
            { "id": "code", "kind": "value", "header": "Code", "value": "{{code}}", "width": 30 },
            { "id": "name", "kind": "value", "header": "Item", "value": "{{name}}", "width": 116 },
            { "id": "amount", "kind": "value", "header": "Amount ({{currency}})", "value": "{{amount}}", "width": 40, "align": "right", "format": "#,##0.00" } ] }
        """;

    public static string Json(Action<JsonObject>? table = null, Action<JsonObject>? root = null) => Samples.With(r =>
    {
        var node = JsonNode.Parse(Items)!.AsObject();
        table?.Invoke(node);
        Samples.Elements(r).Add(node);
        root?.Invoke(r);
    });

    public static Template Template(Action<JsonObject>? table = null, Action<JsonObject>? root = null) =>
        TemplateValidator.Validate(Json(table, root)).Template ?? throw new InvalidOperationException("The template is not valid.");

    /// <summary>Data with the given number of items: ROW-1, ROW-2 and so on.</summary>
    public static JsonElement Data(int rows) => JsonSerializer.SerializeToElement(new
    {
        department = "Finance",
        currency = "BDT",
        items = Enumerable.Range(1, rows).Select(i => new { code = $"ROW-{i}", name = $"Item number {i}", amount = i * 1000.5 })
    });
}

public class TableValidationTests
{
    [Fact]
    public void A_template_with_a_table_is_valid_and_can_be_rendered()
    {
        var result = TemplateValidator.Validate(Tables.Json());
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Empty(ReportHtml.NotSupportedYet(result.Template!));
    }

    [Fact]
    public void A_band_holds_one_table()
    {
        var result = TemplateValidator.Validate(Tables.Json(root: r =>
        {
            var second = JsonNode.Parse(Tables.Items)!.AsObject();
            second["id"] = "more";
            Samples.Elements(r).Add(second);
        }));
        Assert.Contains(result.Errors, e => e.Path == "bands[0].elements[3]" && e.Message.StartsWith("A band can hold one table."));
    }

    [Theory]
    [InlineData("items[]")]
    [InlineData("items[0].lines[]")]
    public void The_rows_come_from_one_list(string path)
    {
        var result = TemplateValidator.Validate(Tables.Json(t => t["data"] = path));
        Assert.Contains(result.Errors, e => e.Path == "bands[0].elements[2].data" && e.Message.Contains("path of a list"));
    }

    [Fact]
    public void Column_ids_are_unique_within_a_table()
    {
        var result = TemplateValidator.Validate(Tables.Json(t => t["columns"]![1]!["id"] = "code"));
        Assert.Contains(result.Errors, e => e.Path == "bands[0].elements[2].columns[1].id" && e.Message.Contains("'code' is used more than once"));
    }

    [Fact]
    public void A_column_with_a_placeholder_or_a_format_that_cannot_be_read_is_not_valid()
    {
        var result = TemplateValidator.Validate(Tables.Json(t =>
        {
            t["columns"]![1]!["value"] = "{{sum(amount)}}";
            t["columns"]![2]!["format"] = "0#";
        }));
        Assert.Contains(result.Errors, e => e.Path == "bands[0].elements[2].columns[1].value" && e.Message.Contains("not supported yet"));
        Assert.Contains(result.Errors, e => e.Path == "bands[0].elements[2].columns[2].format" && e.Message.StartsWith("Before the decimal point"));
    }

    [Fact]
    public void Every_part_of_a_table_can_be_rendered()
    {
        var template = Tables.Template(t =>
        {
            t["grandTotal"] = true;
            t["groups"] = JsonNode.Parse("""[ { "field": "code", "subtotal": true } ]""");
            t["columns"]![2]!["total"] = "sum";
            t["columns"]!.AsArray().Add(JsonNode.Parse("""{ "id": "days", "kind": "pivot", "over": "days", "header": "{{key}}", "value": "{{value}}", "width": 10 }"""));
        });
        Assert.Empty(ReportHtml.NotSupportedYet(template));
    }

    [Theory]
    [InlineData("groups", """[ { "field": "items[]" } ]""", "groups[0].field")]
    [InlineData("groups", """[ { "field": "code", "header": "{{sum(x)}}" } ]""", "groups[0].header")]
    [InlineData("groups", """[ { "field": "code", "subtotalLabel": "{{" } ]""", "groups[0].subtotalLabel")]
    public void A_group_names_a_field_and_its_texts_can_be_read(string property, string json, string path)
    {
        var result = TemplateValidator.Validate(Tables.Json(t => t[property] = JsonNode.Parse(json)));
        Assert.Contains(result.Errors, e => e.Path == $"bands[0].elements[2].{path}");
    }

    [Fact]
    public void Generated_columns_name_one_object_or_list_on_the_row()
    {
        var result = TemplateValidator.Validate(Tables.Json(t => t["columns"]!.AsArray().Add(JsonNode.Parse(
            """{ "id": "days", "kind": "pivot", "over": "days[]", "title": "{{", "header": "{{key}}", "value": "x {{value}}", "width": 10, "total": "sum" }"""))));
        Assert.Contains(result.Errors, e => e.Path == "bands[0].elements[2].columns[3].over");
        Assert.Contains(result.Errors, e => e.Path == "bands[0].elements[2].columns[3].title");
        Assert.Contains(result.Errors, e => e.Path == "bands[0].elements[2].columns[3].total" && e.Message.Contains("{{value}}"));
    }

    [Fact]
    public void A_subtotal_with_nothing_to_add_up_is_a_warning()
    {
        var result = TemplateValidator.Validate(Tables.Json(t => t["groups"] = JsonNode.Parse("""[ { "field": "code", "subtotal": true } ]""")));
        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w => w.Path == "bands[0].elements[2].groups[0].subtotal");
    }
}

public class TableRenderingTests
{
    public static IEnumerable<object[]> ParityCases() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "table-parity.json")))!["cases"]!.AsArray()
            .Select(c => new object[] { c!["name"]!.GetValue<string>(), c.ToJsonString() });

    /// <summary>The designer runs the same cases against its TypeScript mapping (tableCss.test.ts).</summary>
    [Theory]
    [MemberData(nameof(ParityCases))]
    public void A_table_becomes_the_css_the_shared_fixture_expects(string name, string caseJson)
    {
        var testCase = JsonNode.Parse(caseJson)!;
        var template = TemplateValidator.Validate(Samples.With(root =>
        {
            if (testCase["defaultStyle"] is JsonObject style) root["defaultStyle"] = style.DeepClone();
            var elements = Samples.Elements(root);
            elements.Clear();
            elements.Add(testCase["element"]!.DeepClone());
        })).Template ?? throw new InvalidOperationException(name);
        var table = (TableElement)template.Bands[0].Elements[0];
        string[] Strings(string property) => testCase[property]!.AsArray().Select(v => v!.GetValue<string>()).ToArray();

        Assert.True(testCase["classes"]!.GetValue<string>() == TableCss.Classes(table), name);
        Assert.Equal(testCase["style"]!.GetValue<string>(), TableCss.Declarations(table));
        Assert.Equal(Strings("columnWidths"), TableCss.ColumnWidths(table).Select(ElementCss.Number).ToArray());
        Assert.Equal(testCase["headerHeight"]!.GetValue<double>(), TableCss.HeaderHeight(table));
        Assert.Equal(testCase["rowHeight"]!.GetValue<double>(), TableCss.RowHeight(table));
        Assert.Equal(testCase["designBottom"]!.GetValue<double>(), table.DesignBottom);
        Assert.Equal(testCase["headerFont"]!.GetValue<string>(), TableCss.HeaderFont(table, template));
        Assert.Equal(testCase["bodyFont"]!.GetValue<string>(), TableCss.BodyFont(table, template));
        Assert.Equal(Strings("cells"), table.Columns.Select(TableCss.CellDeclarations).ToArray());
    }

    [Fact]
    public void A_table_prints_a_header_row_and_one_row_for_every_entry_of_its_list()
    {
        string html = ReportHtml.Build(Tables.Template(), Tables.Data(3));

        Assert.Contains("<table class=\"ur-table ur-lines-rows\" data-el=\"rows\" style=\"margin-left:0mm;width:186mm;--ur-line:0.2mm solid #555555;--ur-head-fill:transparent;--ur-pad:1.5mm\">" +
                        "<colgroup><col style=\"width:30mm\"><col style=\"width:116mm\"><col style=\"width:40mm\"></colgroup>", html);
        // A placeholder in a header reads the whole data; one in a cell reads the row. The column's format applies to its values.
        Assert.Contains("<tr style=\"height:8mm\"><th style=\"text-align:left\">Code</th><th style=\"text-align:left\">Item</th><th style=\"text-align:right\">Amount (BDT)</th></tr></thead>", html);
        Assert.Contains("<tr style=\"height:7mm\"><td style=\"text-align:left\">ROW-1</td><td style=\"text-align:left\">Item number 1</td><td style=\"text-align:right\">1,000.50</td></tr>", html);
        Assert.Contains("<td style=\"text-align:right\">3,001.50</td></tr>", html);
        Assert.Equal(3, html.Split("<tr style=\"height:7mm\">").Length - 1);
    }

    [Fact]
    public void A_band_with_a_table_flows_and_what_is_below_the_table_follows_it()
    {
        // The table's end line is 40 + 8 + 7 = 55 mm. The title (y 4) and the name (y 30) are above it; the note (y 70) is below.
        var template = Tables.Template(root: r => Samples.Elements(r).Add(JsonNode.Parse(
            """{ "id": "note", "type": "text", "x": 0, "y": 70, "width": 100, "height": 8, "text": "Prepared by accounts" }""")));

        string html = ReportHtml.Build(template, Tables.Data(2));

        Assert.Contains("<div class=\"ur-band ur-flow\" style=\"min-height:120mm\" data-band=\"body\"><div class=\"ur-part\" style=\"height:40mm\">", html);
        int title = html.IndexOf("data-el=\"title\"", StringComparison.Ordinal), name = html.IndexOf("data-el=\"name\"", StringComparison.Ordinal);
        int table = html.IndexOf("<table class=\"ur-table", StringComparison.Ordinal), note = html.IndexOf("data-el=\"note\"", StringComparison.Ordinal);
        Assert.True(title < table && name < table && table < note);
        // Below the table: a part as tall as what it holds (the note ends at 78 mm, 23 mm under the end line), with its
        // elements moved up by the end line, so the note prints 70 - 55 = 15 mm under the last row however many rows there are.
        Assert.Contains("</table>\n<div class=\"ur-part\" style=\"height:23mm\"><div class=\"ur-shift\" style=\"top:-55mm\"><div class=\"ur-el ur-text ur-va-top\" data-el=\"note\" style=\"left:0mm;top:70mm;", html);
    }

    [Fact]
    public void With_nothing_below_the_table_the_part_below_takes_no_room()
    {
        string html = ReportHtml.Build(Tables.Template(), Tables.Data(2));
        Assert.Contains("</table>\n<div class=\"ur-part\" style=\"height:0mm\">", html);
    }

    [Fact]
    public void A_band_without_a_table_is_kept_whole_as_before()
    {
        string html = ReportHtml.Build(TemplateValidator.Validate(Samples.Valid).Template!, Tables.Data(1));
        Assert.Contains("<div class=\"ur-band\" style=\"min-height:120mm\" data-band=\"body\"><div class=\"ur-el", html);
        Assert.DoesNotContain("ur-part\"", html);
    }

    [Theory]
    [InlineData("""{ "items": "none" }""")]
    [InlineData("""{ }""")]
    public void Without_a_list_the_table_prints_its_header_and_the_render_carries_a_warning(string data)
    {
        var rendered = ReportHtml.Render(Tables.Template(), JsonDocument.Parse(data).RootElement);

        Assert.Contains("<th style=\"text-align:left\">Code</th>", rendered.Html);
        Assert.DoesNotContain("<td", rendered.Html);
        var warning = Assert.Single(rendered.Warnings);
        Assert.Equal("bands[0].elements[2]", warning.Path);
        Assert.Equal("The data has no list at 'items', so the table has no rows.", warning.Message);
    }

    [Fact]
    public void An_empty_list_is_a_table_with_no_rows_and_no_warning()
    {
        var rendered = ReportHtml.Render(Tables.Template(), Tables.Data(0));
        Assert.DoesNotContain("<td", rendered.Html);
        Assert.Empty(rendered.Warnings);
    }

    [Fact]
    public void Cell_values_are_data_and_never_markup()
    {
        var data = JsonDocument.Parse("""{ "items": [ { "code": "<script>alert(1)</script>", "name": "a & b", "amount": "n/a" } ] }""").RootElement;
        string html = ReportHtml.Build(Tables.Template(), data);

        Assert.DoesNotContain("<script", html);
        Assert.Contains("<td style=\"text-align:left\">&lt;script&gt;alert(1)&lt;/script&gt;</td><td style=\"text-align:left\">a &amp; b</td><td style=\"text-align:right\">n/a</td>", html);
    }

    [Fact]
    public void A_cell_reads_its_own_row_only()
    {
        // "currency" is in the whole data, not in the row: a cell that asks for it prints nothing rather than a value from elsewhere.
        var template = Tables.Template(t => t["columns"]![1]!["value"] = "{{name}} {{currency}}|");
        Assert.Contains("<td style=\"text-align:left\">Item number 1 |</td>", ReportHtml.Build(template, Tables.Data(1)));
    }

    [ChromeFact]
    public async Task A_few_rows_in_a_body_that_fills_the_page_stay_on_one_page_with_what_is_below_them()
    {
        // The designer keeps the body as tall as the page allows: 235 mm here. The table grows by two rows (14 mm);
        // the note below it must move down by that much and stay on the page, not jump to a second one.
        var template = TemplateValidator.Validate(Bands.Json(change: root =>
        {
            root["bands"]![1]!["height"] = 235;
            var elements = root["bands"]![1]!["elements"]!.AsArray();
            elements.Add(JsonNode.Parse(Tables.Items));
            elements.Add(JsonNode.Parse("""{ "id": "note", "type": "text", "x": 0, "y": 70, "width": 100, "height": 8, "text": "TAILNOTE" }"""));
        })).Template!;
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());
        const double mm = 72 / 25.4;
        async Task<(int Pages, double NoteTop)> Print(int rows)
        {
            using var document = PdfDocument.Open(await renderer.RenderAsync(ReportHtml.Build(template, Tables.Data(rows)), CancellationToken.None));
            var page = document.GetPage(1);
            var note = page.GetWords().FirstOrDefault(w => w.Text == "TAILNOTE");
            return (document.NumberOfPages, note is null ? double.NaN : (page.Height - note.BoundingBox.Top) / mm);
        }

        var one = await Print(1);
        var three = await Print(3);

        Assert.Equal(1, one.Pages);
        Assert.Equal(1, three.Pages);
        Assert.Equal(one.NoteTop + 2 * 7, three.NoteTop, tolerance: 0.4);
    }

    [ChromeFact]
    public async Task A_long_table_runs_over_pages_with_its_header_on_each_and_no_row_cut_or_lost()
    {
        // With a page header (20 mm) and footer (12 mm), each page has 235 mm for the body, from 35 to 270 mm down the sheet.
        var template = TemplateValidator.Validate(Bands.Json(change: root =>
        {
            var elements = root["bands"]![1]!["elements"]!.AsArray();
            elements.Add(JsonNode.Parse(Tables.Items));
            elements.Add(JsonNode.Parse("""{ "id": "note", "type": "text", "x": 0, "y": 70, "width": 100, "height": 8, "text": "TAILNOTE" }"""));
        })).Template!;
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());

        var pdf = await renderer.RenderAsync(ReportHtml.Build(template, Tables.Data(100)), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        const double mm = 72 / 25.4;
        Assert.True(document.NumberOfPages >= 4, $"{document.NumberOfPages} pages");
        var seen = new List<int>();
        double lastRowBottom = 0, noteTop = 0;
        for (int number = 1; number <= document.NumberOfPages; number++)
        {
            var page = document.GetPage(number);
            var words = page.GetWords().ToList();
            double Top(UglyToad.PdfPig.Content.Word word) => (page.Height - word.BoundingBox.Top) / mm;
            double Bottom(UglyToad.PdfPig.Content.Word word) => (page.Height - word.BoundingBox.Bottom) / mm;
            string text = string.Join(" ", words.Select(w => w.Text));

            Assert.Contains("HDR Finance", text);
            Assert.Contains($"Page {number} of {document.NumberOfPages}", text);

            var rows = words.Where(w => w.Text.StartsWith("ROW-")).ToList();
            seen.AddRange(rows.Select(w => int.Parse(w.Text[4..])));
            if (rows.Count > 0)
            {
                // The column header is on every page that has rows, above the first of them.
                var header = Assert.Single(words, w => w.Text == "Code");
                Assert.True(Top(header) < Top(rows[0]));
                // From the second page on, it is the first thing under the page header.
                if (number > 1) Assert.InRange(Top(header), 35, 35 + 4);
                // No row reaches into the page header or the page footer.
                Assert.All(rows, row => Assert.InRange(Top(row), 35, 270 - 4));
                // A cell keeps its padding inside the page frame: the text starts 1.5 mm in from the table's left edge,
                // which is the left margin, 12 mm. The same holds for the header cell above it.
                Assert.All(rows, row => Assert.Equal(12 + 1.5, row.BoundingBox.Left / mm, tolerance: 0.4));
                Assert.Equal(12 + 1.5, header.BoundingBox.Left / mm, tolerance: 0.4);
                // The amount is set to the right, and ends 1.5 mm in from the table's right edge, 198 mm.
                var line = rows[0];
                var amount = words.Where(w => Math.Abs(Top(w) - Top(line)) < 0.5).OrderBy(w => w.BoundingBox.Left).Last();
                Assert.Equal(198 - 1.5, amount.BoundingBox.Right / mm, tolerance: 0.4);
                lastRowBottom = rows.Max(Bottom);
            }
            if (words.FirstOrDefault(w => w.Text == "TAILNOTE") is { } note)
            {
                Assert.Equal(document.NumberOfPages, number);
                noteTop = Top(note);
            }
        }

        // Every row once, in order.
        Assert.Equal(Enumerable.Range(1, 100), seen);

        // The note was designed 15 mm under the table's end line, so it follows the last row at the same distance
        // however many rows there are. With one row the table is exactly as tall as designed, and the note is where
        // the designer shows it: 70 mm down the body, which starts 35 mm down the sheet.
        var single = await renderer.RenderAsync(ReportHtml.Build(template, Tables.Data(1)), CancellationToken.None);
        using var one = PdfDocument.Open(single);
        var only = one.GetPage(1);
        Assert.Equal(1, one.NumberOfPages);
        double rowBottom = (only.Height - only.GetWords().First(w => w.Text == "ROW-1").BoundingBox.Bottom) / mm;
        double designed = (only.Height - only.GetWords().First(w => w.Text == "TAILNOTE").BoundingBox.Top) / mm;
        Assert.InRange(designed, 35 + 70 - 0.5, 35 + 70 + 2.5);
        Assert.Equal(designed - rowBottom, noteTop - lastRowBottom, tolerance: 0.4);
    }
}
