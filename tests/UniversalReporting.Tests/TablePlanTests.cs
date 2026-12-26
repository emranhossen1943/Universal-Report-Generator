using System.Text.Json;
using System.Text.Json.Nodes;
using ReportEngine;
using ReportRenderers.Pdf;
using ReportTemplate;
using UglyToad.PdfPig;

namespace UniversalReporting.Tests;

public class TablePlanTests
{
    public static IEnumerable<object[]> Cases() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "table-plan-parity.json")))!["cases"]!.AsArray()
            .Select(c => new object[] { c!["name"]!.GetValue<string>(), c.ToJsonString() });

    static TableElement Table(JsonNode element) =>
        (TableElement)(TemplateValidator.Validate(Samples.With(root =>
        {
            var elements = Samples.Elements(root);
            elements.Clear();
            elements.Add(element.DeepClone());
        })) is { IsValid: true } valid ? valid.Template!.Bands[0].Elements[0] : throw new InvalidOperationException("The table is not valid: " + element["id"]));

    /// <summary>A plan in the fixture's own shape, with the values a cell has by default left out, so the two can be compared as text.</summary>
    static string Shape(TablePlan plan)
    {
        JsonObject Cell(PlanCell cell)
        {
            var node = new JsonObject { ["text"] = cell.Text };
            if (cell.ColSpan != 1) node["colSpan"] = cell.ColSpan;
            if (cell.RowSpan != 1) node["rowSpan"] = cell.RowSpan;
            return node;
        }
        return new JsonObject
        {
            ["hasList"] = plan.HasList,
            ["columns"] = new JsonArray(plan.Columns.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["width"] = ElementCss.Number(c.Width), ["align"] = c.Align }).ToArray()),
            ["header"] = new JsonArray(plan.Header.Select(row => (JsonNode)new JsonArray(row.Select(c => (JsonNode)Cell(c)).ToArray())).ToArray()),
            ["rows"] = new JsonArray(plan.Rows.Select(row => (JsonNode)new JsonObject
            {
                ["kind"] = row.Kind, ["level"] = row.Level, ["break"] = row.BreakBefore,
                ["cells"] = new JsonArray(row.Cells.Select(c => (JsonNode)Cell(c)).ToArray())
            }).ToArray())
        }.ToJsonString();
    }

    /// <summary>The designer builds the same plans in TypeScript (tablePlan.test.ts).</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_table_is_planned_as_the_shared_fixture_expects(string name, string caseJson)
    {
        var testCase = JsonNode.Parse(caseJson)!;
        using var data = JsonDocument.Parse(testCase["data"]!.ToJsonString());

        var plan = TablePlanner.Build(Table(testCase["table"]!), data.RootElement, FormatOptions.Default);

        Assert.True(testCase["expected"]!.ToJsonString() == Shape(plan), $"{name}\nexpected {testCase["expected"]!.ToJsonString()}\nactual   {Shape(plan)}");
    }

    [Fact]
    public void A_cell_that_shows_one_field_keeps_its_value_for_a_spreadsheet()
    {
        var table = Table(JsonNode.Parse("""
            { "id": "t", "type": "table", "x": 0, "y": 0, "width": 100, "data": "items", "grandTotal": true, "columns": [
                { "id": "a", "kind": "value", "header": "A", "value": "{{amount}}", "width": 1, "format": "#,##0.00", "total": "sum" },
                { "id": "d", "kind": "value", "header": "D", "value": "{{on}}", "width": 1, "format": "dd/MM/yyyy" },
                { "id": "n", "kind": "value", "header": "N", "value": "No. {{amount}}", "width": 1 },
                { "id": "c", "kind": "value", "header": "C", "value": "{{code}}", "width": 1, "total": "count" } ] }
            """)!);
        var data = JsonDocument.Parse("""{ "items": [ { "amount": 1234.5, "on": "2026-12-24T20:00:00Z", "code": "0012" }, { "amount": "0.25", "on": "soon", "code": "x" } ] }""").RootElement;
        Assert.True(FormatOptions.TryCreate("Asia/Dhaka", out var dhaka));

        var plan = TablePlanner.Build(table, data, dhaka);

        var first = plan.Rows[0].Cells;
        Assert.Equal(("1,234.50", "1234.5"), (first[0].Text, first[0].Number));
        Assert.Equal(("25/12/2026", new DateTime(2026, 12, 25, 2, 0, 0)), (first[1].Text, first[1].Date!.Value));   // moved to Dhaka time
        Assert.Null(first[2].Number);                    // words around the value: text
        Assert.Null(first[3].Number);                    // a code sent as text, in a column with no number format: text, zeros kept
        var second = plan.Rows[1].Cells;
        Assert.Equal("0.25", second[0].Number);
        Assert.Null(second[1].Date);                     // not a date: printed as sent
        Assert.Null(second[3].Number);
        // The total row: the sum, the label over the two columns that have no total, and the count.
        var total = plan.Rows[2].Cells;
        Assert.Equal(("1,234.75", "1234.75"), (total[0].Text, total[0].Number));
        Assert.Equal(("Total", 2), (total[1].Text, total[1].ColSpan));
        Assert.Equal("2", total[2].Number);
    }
}

public class GroupedTableRenderingTests
{
    static readonly JsonElement Sales = JsonDocument.Parse("""
        { "year": 2026, "items": [
            { "region": "North", "rep": "Asha", "sales": 1200.5, "months": { "Jan": 500, "Feb": 700.5 } },
            { "region": "South", "rep": "Bilal", "sales": 800, "months": { "Jan": 800 } },
            { "region": "North", "rep": "Chitra", "sales": 300, "months": { "Feb": 300 } } ] }
        """).RootElement;

    static Template Grouped(Action<JsonObject>? change = null) => TemplateValidator.Validate(Samples.With(root =>
    {
        var table = JsonNode.Parse("""
            { "id": "sales", "type": "table", "x": 0, "y": 40, "width": 186, "data": "items", "grandTotal": true,
              "groups": [ { "field": "region", "header": "Region: {{region}}", "subtotal": true, "subtotalLabel": "{{region}} total" } ],
              "columns": [
                { "id": "rep", "kind": "value", "header": "Rep", "value": "{{rep}}", "width": 86 },
                { "id": "months", "kind": "pivot", "over": "months", "title": "Sales in {{year}}", "header": "{{key}}", "value": "{{value}}", "width": 30, "align": "right", "format": "#,##0.00", "total": "sum" },
                { "id": "sales", "kind": "value", "header": "All", "value": "{{sales}}", "width": 40, "align": "right", "format": "#,##0.00", "total": "sum" } ] }
            """)!.AsObject();
        change?.Invoke(table);
        Samples.Elements(root).Add(table);
    })).Template ?? throw new InvalidOperationException("The template is not valid.");

    [Fact]
    public void A_title_spans_the_generated_columns_and_the_other_headers_span_both_header_rows()
    {
        string html = ReportHtml.Build(Grouped(), Sales);

        Assert.Contains("<tr style=\"height:8mm\"><th rowspan=\"2\" style=\"text-align:left\">Rep</th><th colspan=\"2\" style=\"text-align:center\">Sales in 2026</th><th rowspan=\"2\" style=\"text-align:right\">All</th></tr>" +
                        "<tr style=\"height:8mm\"><th style=\"text-align:right\">Jan</th><th style=\"text-align:right\">Feb</th></tr></thead>", html);
        // Four columns in all: 86 + 30 + 30 + 40 = 186.
        Assert.Contains("<colgroup><col style=\"width:86mm\"><col style=\"width:30mm\"><col style=\"width:30mm\"><col style=\"width:40mm\"></colgroup>", html);
    }

    [Fact]
    public void Groups_print_a_heading_their_rows_and_a_subtotal_and_the_table_ends_with_the_grand_total()
    {
        string html = ReportHtml.Build(Grouped(), Sales);

        Assert.Contains("<tr class=\"ur-group ur-level-1\" style=\"height:7mm\"><td colspan=\"4\" style=\"text-align:left\">Region: North</td></tr>", html);
        Assert.Contains("<tr style=\"height:7mm\"><td style=\"text-align:left\">Asha</td><td style=\"text-align:right\">500.00</td><td style=\"text-align:right\">700.50</td><td style=\"text-align:right\">1,200.50</td></tr>", html);
        // Chitra has no January figure: the cell is empty, and the subtotal adds what is there.
        Assert.Contains("<td style=\"text-align:left\">Chitra</td><td style=\"text-align:right\"></td><td style=\"text-align:right\">300.00</td>", html);
        Assert.Contains("<tr class=\"ur-total ur-subtotal ur-level-1\" style=\"height:7mm\"><td style=\"text-align:left\">North total</td><td style=\"text-align:right\">500.00</td><td style=\"text-align:right\">1,000.50</td><td style=\"text-align:right\">1,500.50</td></tr>", html);
        Assert.Contains("<tr class=\"ur-total\" style=\"height:7mm\"><td style=\"text-align:left\">Total</td><td style=\"text-align:right\">1,300.00</td><td style=\"text-align:right\">1,000.50</td><td style=\"text-align:right\">2,300.50</td></tr>", html);
        // North's rows come together although Bilal's row stands between them in the data.
        Assert.True(html.IndexOf(">Chitra<", StringComparison.Ordinal) < html.IndexOf(">Bilal<", StringComparison.Ordinal));
    }

    [Fact]
    public void A_group_heading_stays_with_its_first_row_and_a_page_break_is_asked_for_by_a_class()
    {
        string html = ReportHtml.Build(Grouped(t => t["groups"]![0]!["pageBreakAfter"] = true), Sales);

        Assert.Contains(".ur-table tr.ur-group{break-after:avoid}", html);
        Assert.Contains(".ur-table tr.ur-break{break-before:page}", html);
        Assert.Contains("<tr class=\"ur-group ur-level-1 ur-break\" style=\"height:7mm\"><td colspan=\"4\" style=\"text-align:left\">Region: South</td></tr>", html);
        Assert.Equal(1, html.Split(" ur-break\"").Length - 1);   // not before the first group
    }

    [Fact]
    public void The_design_page_counts_the_second_header_row_the_group_rows_and_the_total_row()
    {
        // 40 + 2 header rows of 8 + (1 row + 1 heading + 1 subtotal + 1 total) of 7 = 84 mm.
        var table = (TableElement)Grouped().Bands[0].Elements[2];
        Assert.Equal((2, 4, 84d), (table.HeaderRows, table.DesignRows, table.DesignBottom));
    }

    [ChromeFact]
    public async Task Each_group_starts_a_new_page_when_asked_and_a_heading_is_never_left_at_the_foot_of_a_page()
    {
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());
        Template Make(bool pageBreak) => TemplateValidator.Validate(Samples.With(root =>
        {
            root["bands"]![0]!["height"] = 267;
            Samples.Elements(root).Add(JsonNode.Parse("""
                { "id": "t", "type": "table", "x": 0, "y": 40, "width": 186, "data": "items",
                  "groups": [ { "field": "g", "header": "GROUP-{{g}}", "subtotal": true, "subtotalLabel": "SUB-{{g}}", "pageBreakAfter": BREAK } ],
                  "columns": [ { "id": "n", "kind": "value", "header": "N", "value": "ROW-{{n}}", "width": 100 },
                               { "id": "v", "kind": "value", "header": "V", "value": "{{v}}", "width": 86, "total": "sum" } ] }
                """.Replace("BREAK", pageBreak ? "true" : "false")));
        })).Template!;
        var template = Make(pageBreak: true);

        // Three groups of five rows: one group per page, each with its heading first and its subtotal last.
        var three = JsonSerializer.SerializeToElement(new { items = Enumerable.Range(1, 15).Select(i => new { g = "ABC"[(i - 1) / 5].ToString(), n = i, v = i }) });
        using (var document = PdfDocument.Open(await renderer.RenderAsync(ReportHtml.Build(template, three), CancellationToken.None)))
        {
            Assert.Equal(3, document.NumberOfPages);
            for (int number = 1; number <= 3; number++)
            {
                var words = document.GetPage(number).GetWords().Select(w => w.Text).ToList();
                char g = "ABC"[number - 1];
                Assert.Contains($"GROUP-{g}", words);
                Assert.Contains($"SUB-{g}", words);
                Assert.Equal(5, words.Count(w => w.StartsWith("ROW-")));
            }
        }

        // One long group followed by a short one, without the forced break: sweep the long group's length so its
        // end moves across the foot of the page. The next heading must never be the last thing on a page.
        var flowing = Make(pageBreak: false);
        var stranded = new List<string>();
        for (int rows = 27; rows <= 33; rows++)
        {
            var data = JsonSerializer.SerializeToElement(new
            {
                items = Enumerable.Range(1, rows).Select(i => new { g = "A", n = i, v = 1 }).Concat(Enumerable.Range(1, 3).Select(i => new { g = "B", n = 100 + i, v = 1 }))
            });
            using var document = PdfDocument.Open(await renderer.RenderAsync(ReportHtml.Build(flowing, data), CancellationToken.None));
            for (int number = 1; number <= document.NumberOfPages; number++)
            {
                var words = document.GetPage(number).GetWords().Select(w => w.Text).ToList();
                if (words.Contains("GROUP-B") && !words.Contains("ROW-101")) stranded.Add($"{rows} rows: the heading of group B is on page {number} without its first row");
            }
        }
        Assert.Empty(stranded);
    }
}
