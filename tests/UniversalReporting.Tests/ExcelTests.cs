using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using ReportEngine;
using ReportRenderers.Excel;
using ReportTemplate;

namespace UniversalReporting.Tests;

public class ExcelTests
{
    const string SalesTable = """
        { "id": "sales", "type": "table", "x": 0, "y": 40, "width": 186, "data": "items", "grandTotal": true, "headerFill": "#e8ecf0",
          "groups": [ { "field": "region", "header": "Region: {{region}}", "subtotal": true, "subtotalLabel": "{{region}} total" } ],
          "columns": [
            { "id": "rep", "kind": "value", "header": "Rep", "value": "{{rep}}", "width": 56 },
            { "id": "code", "kind": "value", "header": "Code", "value": "{{code}}", "width": 20 },
            { "id": "since", "kind": "value", "header": "Since", "value": "{{since}}", "width": 30, "format": "dd-MMM-yy" },
            { "id": "months", "kind": "pivot", "over": "months", "title": "Sales in {{year}}", "header": "{{key}}", "value": "{{value}}", "width": 20, "align": "right", "format": "#,##0.00", "total": "sum" },
            { "id": "sales", "kind": "value", "header": "All", "value": "{{sales}}", "width": 40, "align": "right", "format": "BDT #,##,##0.00", "total": "sum" } ] }
        """;

    static readonly JsonElement Sales = JsonDocument.Parse("""
        { "year": 2026, "department": "Sales", "employee": { "name": "=HYPERLINK(\"http://example.invalid\")" }, "items": [
            { "region": "North", "rep": "Asha", "code": "0012", "since": "2019-03-04", "sales": 1200.5, "months": { "Jan": 500, "Feb": 700.5 } },
            { "region": "South", "rep": "=1+1", "code": "A7", "since": "soon", "sales": 12345678.9, "months": { "Jan": 800 } },
            { "region": "North", "rep": "Chitra", "code": "0044", "since": "2021-11-30T20:00:00Z", "sales": "300", "months": { "Feb": 300 } } ] }
        """).RootElement;

    static Template Template(Action<JsonObject>? change = null) => TemplateValidator.Validate(Samples.With(root =>
    {
        Samples.Elements(root).Add(JsonNode.Parse(SalesTable));
        Samples.Elements(root).Add(JsonNode.Parse("""{ "id": "note", "type": "text", "x": 0, "y": 100, "width": 100, "height": 8, "text": "Prepared by accounts" }"""));
        change?.Invoke(root);
    })).Template ?? throw new InvalidOperationException("The template is not valid.");

    static IXLWorksheet Sheet(byte[] workbook) => new XLWorkbook(new MemoryStream(workbook)).Worksheets.Single();

    /// <summary>The row whose first cell holds the given text.</summary>
    static int RowOf(IXLWorksheet sheet, string text) => sheet.RowsUsed().First(r => r.Cell(1).GetString() == text).RowNumber();

    [Fact]
    public void The_texts_above_the_table_come_first_then_the_table_then_the_texts_below()
    {
        var sheet = Sheet(ExcelReport.Render(Template(), Sales));

        Assert.Equal("Employee Salary Report", sheet.Name);
        Assert.Equal("Salary report: Sales", sheet.Cell(1, 1).GetString());
        Assert.True(sheet.Cell(1, 1).Style.Font.Bold);   // the title is bold in the template
        int header = RowOf(sheet, "Rep");
        Assert.True(RowOf(sheet, "Salary report: Sales") < header);
        Assert.True(RowOf(sheet, "Prepared by accounts") > RowOf(sheet, "Total"));
    }

    [Fact]
    public void Header_cells_are_merged_as_in_the_pdf()
    {
        var sheet = Sheet(ExcelReport.Render(Template(), Sales));
        int top = RowOf(sheet, "Rep");

        // Rep, Code, Since and All cover both header rows. The title covers the two generated columns, which stand under it.
        Assert.Equal(new[] { $"A{top}:A{top + 1}", $"B{top}:B{top + 1}", $"C{top}:C{top + 1}", $"D{top}:E{top}", $"F{top}:F{top + 1}" },
            sheet.MergedRanges.Where(r => r.FirstRow().RowNumber() == top).Select(r => r.RangeAddress.ToString()).Order().ToArray());
        Assert.Equal("Sales in 2026", sheet.Cell(top, 4).GetString());
        Assert.Equal(("Jan", "Feb"), (sheet.Cell(top + 1, 4).GetString(), sheet.Cell(top + 1, 5).GetString()));
        Assert.True(sheet.Cell(top, 1).Style.Font.Bold);
        Assert.Equal(XLColor.FromHtml("#e8ecf0"), sheet.Cell(top, 1).Style.Fill.BackgroundColor);
        Assert.Equal(top + 1, sheet.SheetView.SplitRow);   // the header stays in view while scrolling
    }

    [Fact]
    public void Numbers_are_numbers_and_dates_are_dates_each_in_the_format_of_the_template()
    {
        Assert.True(FormatOptions.TryCreate("Asia/Dhaka", out var dhaka));
        var sheet = Sheet(ExcelReport.Render(Template(), Sales, dhaka));
        int asha = RowOf(sheet, "Asha"), chitra = RowOf(sheet, "Chitra");

        // A number with a pattern: a real number, shown by the same pattern.
        Assert.Equal((XLDataType.Number, 500d, "#,##0.00"), (sheet.Cell(asha, 4).DataType, sheet.Cell(asha, 4).GetDouble(), sheet.Cell(asha, 4).Style.NumberFormat.Format));
        Assert.Equal(1200.5, sheet.Cell(asha, 6).GetDouble());
        Assert.Contains("[>=100000]\"BDT \"##\\,##\\,##0.00", sheet.Cell(asha, 6).Style.NumberFormat.Format);   // lakh and crore grouping
        Assert.Equal(300d, sheet.Cell(chitra, 6).GetDouble());   // "300" was sent as text, and is a number here
        // A date with a pattern: a real date. One sent with Z is in the time zone of the request.
        Assert.Equal((XLDataType.DateTime, new DateTime(2019, 3, 4), "dd-mmm-yy"), (sheet.Cell(asha, 3).DataType, sheet.Cell(asha, 3).GetDateTime(), sheet.Cell(asha, 3).Style.NumberFormat.Format));
        Assert.Equal(new DateTime(2021, 12, 1, 2, 0, 0), sheet.Cell(chitra, 3).GetDateTime());
        // A cell with no entry in a generated column is empty.
        Assert.True(sheet.Cell(chitra, 4).IsEmpty());
        Assert.Equal(XLAlignmentHorizontalValues.Right, sheet.Cell(asha, 6).Style.Alignment.Horizontal);
    }

    [Fact]
    public void Text_stays_text_even_when_it_looks_like_a_number_or_a_formula()
    {
        var sheet = Sheet(ExcelReport.Render(Template(), Sales));
        int asha = RowOf(sheet, "Asha"), second = RowOf(sheet, "=1+1");

        Assert.Equal((XLDataType.Text, "0012"), (sheet.Cell(asha, 2).DataType, sheet.Cell(asha, 2).GetString()));   // a code keeps its zeros: it was sent as text and the column has no number format
        Assert.False(sheet.Cell(second, 1).HasFormula);
        Assert.Equal(XLDataType.Text, sheet.Cell(second, 1).DataType);
        Assert.Equal((XLDataType.Text, "soon"), (sheet.Cell(second, 3).DataType, sheet.Cell(second, 3).GetString()));   // not a date: as sent
        Assert.DoesNotContain(sheet.CellsUsed(), c => c.HasFormula);
    }

    [Fact]
    public void Groups_subtotals_and_the_grand_total_are_rows_of_their_own_with_real_numbers()
    {
        var sheet = Sheet(ExcelReport.Render(Template(), Sales));
        int north = RowOf(sheet, "Region: North"), subtotal = RowOf(sheet, "North total"), total = RowOf(sheet, "Total");

        Assert.Contains(sheet.MergedRanges, r => r.RangeAddress.ToString() == $"A{north}:F{north}");
        Assert.True(sheet.Cell(north, 1).Style.Font.Bold);
        // North: Asha 500 + 700.5 and Chitra 300, gathered although another region stands between them in the data.
        Assert.Equal((RowOf(sheet, "Asha"), RowOf(sheet, "Chitra")), (north + 1, north + 2));
        Assert.Equal((500d, 1000.5, 1500.5), (sheet.Cell(subtotal, 4).GetDouble(), sheet.Cell(subtotal, 5).GetDouble(), sheet.Cell(subtotal, 6).GetDouble()));
        Assert.Equal((1300d, 1000.5, 12347179.4), (sheet.Cell(total, 4).GetDouble(), sheet.Cell(total, 5).GetDouble(), sheet.Cell(total, 6).GetDouble()));
        Assert.True(sheet.Cell(total, 6).Style.Font.Bold);
        Assert.Equal(XLDataType.Number, sheet.Cell(total, 6).DataType);
    }

    [Fact]
    public void A_template_with_no_table_cannot_be_a_spreadsheet()
    {
        var template = TemplateValidator.Validate(Samples.Valid).Template!;
        Assert.Throws<NoTableException>(() => ExcelReport.Render(template, Sales));
    }

    [Theory]
    [InlineData("#,##0.00", "#,##0.00")]
    [InlineData("0.00", "0.00")]
    [InlineData("#,##0", "#,##0")]
    [InlineData("0.0#", "0.0#")]
    [InlineData("000", "000")]
    [InlineData("0.0%", "0.0%")]
    [InlineData("BDT #,##0.00", "\"BDT \"#,##0.00")]
    [InlineData("#,##0.00 'units'", "#,##0.00\" units\"")]
    [InlineData("#,##0.00;(#,##0.00)", "#,##0.00;\"(\"#,##0.00\")\"")]
    [InlineData("#,##,##0.00", "[>=10000000]##\\,##\\,##\\,##0.00;[>=100000]##\\,##\\,##0.00;##,##0.00")]
    public void A_number_pattern_becomes_the_spreadsheets_own(string pattern, string expected) =>
        Assert.Equal(expected, ExcelFormats.Number((FormatPattern.Number)FormatPattern.Parse(pattern, out _)!));

    [Theory]
    [InlineData("dd/MM/yyyy", "dd/mm/yyyy")]
    [InlineData("d MMMM yyyy", "d mmmm yyyy")]
    [InlineData("dddd, d MMM yy", "dddd, d mmm yy")]
    [InlineData("dd/MM/yyyy HH:mm", "dd/mm/yyyy hh:mm")]
    [InlineData("h:mm tt", "h:mm AM/PM")]
    [InlineData("d MMM yyyy 'at' HH:mm", "d mmm yyyy\" at \"hh:mm")]
    public void A_date_pattern_becomes_the_spreadsheets_own(string pattern, string expected) =>
        Assert.Equal(expected, ExcelFormats.Date((FormatPattern.Date)FormatPattern.Parse(pattern, out _)!));
}

public class ExcelApiTests : IClassFixture<ApiFactory>
{
    readonly ApiFactory _factory;
    readonly HttpClient _client;

    public ExcelApiTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.Client();
    }

    static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    async Task<string> Publish(bool withTable)
    {
        string key = "xlsx-" + Guid.NewGuid().ToString("N")[..10];
        string json = Samples.With(root =>
        {
            root["key"] = key;
            if (withTable) Samples.Elements(root).Add(JsonNode.Parse(Tables.Items));
        });
        Assert.Equal(HttpStatusCode.Created, (await _client.PostAsync("/api/v1/templates", Body(json))).StatusCode);
        await _client.PostAsync($"/api/v1/templates/{key}/publish", null);
        return key;
    }

    [Fact]
    public async Task Render_returns_a_spreadsheet_from_the_same_template_that_gives_the_pdf()
    {
        string key = await Publish(withTable: true);
        string data = """{ "currency": "BDT", "items": [ { "code": "A", "name": "Basic salary", "amount": 40000 }, { "code": "B", "name": "House rent", "amount": 8000.5 } ] }""";

        var pdf = await _client.PostAsync("/api/v1/reports/render", Body($$"""{ "template": "{{key}}", "format": "pdf", "data": {{data}} }"""));
        var xlsx = await _client.PostAsync("/api/v1/reports/render", Body($$"""{ "template": "{{key}}", "format": "xlsx", "data": {{data}} }"""));

        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        Assert.Equal(ExcelReport.ContentType, xlsx.Content.Headers.ContentType!.MediaType);
        Assert.Equal("1", xlsx.Headers.GetValues("X-Template-Version").Single());
        Assert.Contains($"{key}-v1.xlsx", xlsx.Content.Headers.ContentDisposition!.ToString());
        var sheet = new XLWorkbook(new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync())).Worksheets.Single();
        int row = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "B").RowNumber();
        Assert.Equal(("House rent", 8000.5), (sheet.Cell(row, 2).GetString(), sheet.Cell(row, 3).GetDouble()));
        Assert.Equal("Amount (BDT)", sheet.Cell(row - 2, 3).GetString());
    }

    [Fact]
    public async Task A_template_with_no_table_is_refused_as_a_spreadsheet_with_the_reason()
    {
        string key = await Publish(withTable: false);

        var response = await _client.PostAsync("/api/v1/reports/render", Body($$"""{ "template": "{{key}}", "format": "xlsx", "data": {} }"""));
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.Contains("has no table", problem["errors"]![0]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Preview_can_be_a_spreadsheet_too()
    {
        string template = Samples.With(root => Samples.Elements(root).Add(JsonNode.Parse(Tables.Items)));
        var response = await _client.PostAsync("/api/v1/reports/preview", Body($$"""{ "template": {{template}}, "format": "xlsx" }"""));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ExcelReport.ContentType, response.Content.Headers.ContentType!.MediaType);
        Assert.NotEmpty(new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync())).Worksheets);
    }

    [Fact]
    public async Task Another_format_is_refused()
    {
        string key = await Publish(withTable: true);
        var response = await _client.PostAsync("/api/v1/reports/render", Body($$"""{ "template": "{{key}}", "format": "docx", "data": {} }"""));
        Assert.Equal((HttpStatusCode)422, response.StatusCode);
    }
}
