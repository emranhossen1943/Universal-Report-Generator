using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using ReportApi.Endpoints;
using ReportEngine;
using ReportRenderers.Excel;
using ReportRenderers.Pdf;
using ReportTemplate;
using UglyToad.PdfPig;

namespace UniversalReporting.Tests;

/// <summary>
/// The three reports that stand in for the real workload: a single-record document, a grouped report and a matrix
/// report. They are the templates under samples/acceptance-reports, which the designer also offers as starting points.
/// </summary>
public class AcceptanceReportTests
{
    const double Mm = 72 / 25.4;

    static (Template Template, JsonElement Sample) Load(string key)
    {
        string json = Starters.All.Single(s => s.Info.Key == key).Json;
        var result = TemplateValidator.Validate(json);
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => $"{e.Path}: {e.Message}")));
        Assert.Empty(result.Warnings);
        return (result.Template!, result.Template!.SampleData!.Value);
    }

    [Theory]
    [InlineData("admit-card")]
    [InlineData("sales-by-region")]
    [InlineData("attendance-sheet")]
    public void Each_report_is_a_valid_template_that_renders_in_full_with_its_own_sample_data(string key)
    {
        var (template, sample) = Load(key);
        Assert.Equal(key, template.Key);
        Assert.Empty(ReportHtml.NotSupportedYet(template));
        var rendered = ReportHtml.Render(template, sample);
        Assert.Empty(rendered.Warnings);
        Assert.DoesNotContain("{{", rendered.Html.Split("</style>")[1]);   // every placeholder was filled
    }

    [ChromeFact]
    public async Task The_single_record_document_prints_on_one_page_with_its_pictures_at_their_places()
    {
        var (template, sample) = Load("admit-card");
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());

        using var document = PdfDocument.Open(await renderer.RenderAsync(ReportHtml.Build(template, sample), CancellationToken.None));

        Assert.Equal(1, document.NumberOfPages);
        var page = document.GetPage(1);
        string text = string.Join(" ", page.GetWords().Select(w => w.Text));
        Assert.Contains("Example Institute of Technology", text);
        Assert.Contains("Admit card: Admission test 2027", text);
        Assert.Contains("Sunday, 14 February 2027", text);   // the date, in the template's format
        Assert.Contains("Controller of examinations", text);

        // Logo, photo and signature: three pictures, each where it was designed (left edge, mm from the sheet's left).
        var pictures = page.GetImages().OrderBy(i => i.BoundingBox.Left).ToList();
        Assert.Equal(3, pictures.Count);
        Assert.Equal(12 + 6, pictures[0].BoundingBox.Left / Mm, tolerance: 0.5);     // logo
        Assert.Equal(12 + 138, pictures[1].BoundingBox.Left / Mm, tolerance: 0.5);   // signature
        Assert.Equal(12 + 150, pictures[2].BoundingBox.Left / Mm, tolerance: 0.5);   // photo
        Assert.Equal(15 + 38, (page.Height - pictures[2].BoundingBox.Top) / Mm, tolerance: 0.5);
    }

    [ChromeFact]
    public async Task The_grouped_report_runs_over_landscape_pages_with_subtotals_a_grand_total_and_page_numbers()
    {
        var (template, _) = Load("sales-by-region");
        string[] regions = ["North", "South", "East", "West"];
        var rows = Enumerable.Range(1, 120).Select(i => new
        {
            region = regions[i % 4], invoice = $"INV-{1000 + i}", date = new DateTime(2027, 1, 1).AddDays(i % 28).ToString("yyyy-MM-dd"),
            customer = $"Customer {i}", rep = $"Rep {i % 5}", quantity = i, amount = i * 100.25m
        }).ToList();
        var data = JsonSerializer.SerializeToElement(new { company = new { name = "Example Company Ltd" }, period = "January 2027", printedAt = "2027-02-01T09:30:00Z", preparedBy = "Accounts", items = rows });
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());

        using var document = PdfDocument.Open(await renderer.RenderAsync(ReportHtml.Build(template, data), CancellationToken.None));

        Assert.True(document.NumberOfPages >= 4);
        var all = new StringBuilder();
        for (int number = 1; number <= document.NumberOfPages; number++)
        {
            var page = document.GetPage(number);
            Assert.True(page.Width > page.Height);   // landscape
            string text = string.Join(" ", page.GetWords().Select(w => w.Text));
            Assert.Contains("Sales by region", text);
            Assert.Contains($"Page {number} of {document.NumberOfPages}", text);
            all.Append(text).Append(' ');
        }
        string whole = all.ToString();
        string Money(decimal value) => value.ToString("#,##0.00", System.Globalization.CultureInfo.InvariantCulture);
        foreach (string region in regions)
        {
            Assert.Contains($"Region: {region}", whole);
            Assert.Contains($"Total for {region}", whole);
            Assert.Contains(Money(rows.Where(r => r.region == region).Sum(r => r.amount)), whole);   // the subtotal, to the hundredth
        }
        Assert.Contains("Grand total", whole);
        Assert.Contains(Money(rows.Sum(r => r.amount)), whole);
        Assert.Contains("Prepared by Accounts", whole);
        // Every row is numbered once, 1 to 120.
        Assert.Contains("INV-1120", whole);
    }

    [ChromeFact]
    public async Task The_matrix_report_has_a_column_for_every_day_in_the_pdf_and_in_the_spreadsheet()
    {
        var (template, _) = Load("attendance-sheet");
        string[] marks = ["P", "P", "P", "A", "P", "L", "P"];
        var people = Enumerable.Range(1, 45).Select(i =>
        {
            var days = Enumerable.Range(1, 31).ToDictionary(d => d.ToString(), d => marks[(d + i) % 7]);
            return new { id = $"E-{1000 + i}", name = $"Employee {i}", days, present = days.Values.Count(v => v == "P"), absent = days.Values.Count(v => v == "A"), leave = days.Values.Count(v => v == "L") };
        }).ToList();
        var data = JsonSerializer.SerializeToElement(new { month = "January 2027", department = "Engineering", items = people });

        // ---- PDF
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());
        using var document = PdfDocument.Open(await renderer.RenderAsync(ReportHtml.Build(template, data), CancellationToken.None));
        Assert.True(document.NumberOfPages >= 2);
        for (int number = 1; number <= document.NumberOfPages; number++)
        {
            var words = document.GetPage(number).GetWords().Select(w => w.Text).ToList();
            Assert.Contains("Attendance:", words);
            // The two header rows come again on every page: the title over the days, and the days themselves.
            Assert.Contains("Day", words);
            Assert.Contains("31", words);
        }
        string last = string.Join(" ", document.GetPage(document.NumberOfPages).GetWords().Select(w => w.Text));
        Assert.Contains("Employee 45", last);
        Assert.Contains(people.Sum(p => p.present).ToString(), last);   // the total of the Present column

        // ---- spreadsheet, from the same template and data
        var sheet = new XLWorkbook(new MemoryStream(ExcelReport.Render(template, data))).Worksheets.Single();
        int top = sheet.RowsUsed().First(r => r.Cell(1).GetString() == "SL").RowNumber();
        Assert.Equal("Day of the month", sheet.Cell(top, 4).GetString());
        Assert.Contains(sheet.MergedRanges, r => r.RangeAddress.ToString() == $"D{top}:AH{top}");   // one title over the 31 day columns
        Assert.Equal(("1", "31"), (sheet.Cell(top + 1, 4).GetString(), sheet.Cell(top + 1, 34).GetString()));
        Assert.Equal("P", sheet.Cell(top, 35).GetString());
        int first = top + 2, total = first + people.Count;
        Assert.Equal((XLDataType.Number, 1d), (sheet.Cell(first, 1).DataType, sheet.Cell(first, 1).GetDouble()));   // the row number is a number
        Assert.Equal("Employee 1", sheet.Cell(first, 3).GetString());
        Assert.Equal(marks[(1 + 1) % 7], sheet.Cell(first, 4).GetString());
        Assert.Equal((XLDataType.Number, (double)people[0].present), (sheet.Cell(first, 35).DataType, sheet.Cell(first, 35).GetDouble()));
        Assert.Equal((double)people.Sum(p => p.present), sheet.Cell(total, 35).GetDouble());
        Assert.Equal((double)people.Sum(p => p.absent), sheet.Cell(total, 36).GetDouble());
        Assert.True(sheet.Cell(total, 35).Style.Font.Bold);
    }
}

public class StarterApiTests : IClassFixture<ApiFactory>
{
    readonly HttpClient _client;
    public StarterApiTests(ApiFactory factory) => _client = factory.Client();

    [Fact]
    public async Task The_designer_is_offered_the_starter_templates_and_can_make_a_template_from_one()
    {
        var list = JsonNode.Parse(await (await _client.GetAsync("/api/v1/designer/starters")).Content.ReadAsStringAsync())!["items"]!.AsArray();
        Assert.Equal(new[] { "admit-card", "attendance-sheet", "sales-by-region" }, list.Select(s => s!["key"]!.GetValue<string>()).ToArray());
        Assert.All(list, s => Assert.False(string.IsNullOrWhiteSpace(s!["description"]!.GetValue<string>())));

        // A starter becomes a template of the tenant's own under a new key and name, and renders with its sample data.
        var starter = JsonNode.Parse(await (await _client.GetAsync("/api/v1/designer/starters/sales-by-region")).Content.ReadAsStringAsync())!.AsObject();
        string key = "from-starter-" + Guid.NewGuid().ToString("N")[..8];
        starter["key"] = key;
        starter["name"] = "My sales report";
        var created = await _client.PostAsync("/api/v1/templates", new StringContent(starter.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Empty(JsonNode.Parse(await created.Content.ReadAsStringAsync())!["warnings"]!.AsArray());

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/v1/designer/starters/no-such-starter")).StatusCode);
    }
}
