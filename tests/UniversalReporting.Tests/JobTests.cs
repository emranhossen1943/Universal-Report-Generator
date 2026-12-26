using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReportApi.Data;
using ReportApi.Endpoints;
using ReportApi.Jobs;
using ReportContracts;

namespace UniversalReporting.Tests;

public class JobTests : IClassFixture<ApiFactory>
{
    readonly ApiFactory _factory;
    readonly HttpClient _a;
    readonly HttpClient _b;

    public JobTests(ApiFactory factory)
    {
        _factory = factory;
        _a = factory.Client(ApiFactory.TenantAKey);
        _b = factory.Client(ApiFactory.TenantBKey);
    }

    static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");
    static async Task<JsonNode> Json(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    async Task<string> Publish(bool withTable = false)
    {
        string key = "job-" + Guid.NewGuid().ToString("N")[..10];
        string json = Samples.With(root =>
        {
            root["key"] = key;
            if (withTable) Samples.Elements(root).Add(JsonNode.Parse(Tables.Items));
        });
        Assert.Equal(HttpStatusCode.Created, (await _a.PostAsync("/api/v1/templates", Body(json))).StatusCode);
        await _a.PostAsync($"/api/v1/templates/{key}/publish", null);
        return key;
    }

    /// <summary>Asks for the job's status until it is over.</summary>
    async Task<JsonNode> Finished(string id, HttpClient? client = null)
    {
        for (int i = 0; i < 200; i++)
        {
            var status = await Json(await (client ?? _a).GetAsync($"/api/v1/jobs/{id}"));
            if (status["status"]!.GetValue<string>() is not ("queued" or "running")) return status;
            await Task.Delay(50);
        }
        throw new TimeoutException("The job did not finish.");
    }

    [Fact]
    public async Task A_batch_is_accepted_at_once_and_its_documents_come_back_in_one_archive()
    {
        string key = await Publish();
        var response = await _a.PostAsync("/api/v1/jobs", Body($$"""
            { "template": "{{key}}", "items": [
                { "name": "Asha Rahman", "data": { "department": "Finance" } },
                { "name": "Bilal Khan", "data": { "department": "Sales" } },
                { "data": { "department": "Legal" } } ] }
            """));
        var accepted = await Json(response);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        string id = accepted["id"]!.GetValue<string>();
        Assert.Equal($"/api/v1/jobs/{id}", response.Headers.Location!.ToString());
        Assert.Equal((3, key, 1, "pdf"), (accepted["total"]!.GetValue<int>(), accepted["template"]!.GetValue<string>(), accepted["version"]!.GetValue<int>(), accepted["format"]!.GetValue<string>()));

        var done = await Finished(id);
        Assert.Equal(("succeeded", 3, 0), (done["status"]!.GetValue<string>(), done["done"]!.GetValue<int>(), done["failed"]!.GetValue<int>()));
        Assert.Equal($"/api/v1/jobs/{id}/output", done["outputUrl"]!.GetValue<string>());
        Assert.NotNull(done["expiresAt"]);

        var output = await _a.GetAsync($"/api/v1/jobs/{id}/output");
        Assert.Equal("application/zip", output.Content.Headers.ContentType!.MediaType);
        using var zip = new ZipArchive(await output.Content.ReadAsStreamAsync());
        // Each document has its item's name; one without a name has its number.
        Assert.Equal(new[] { "0003.pdf", "Asha Rahman.pdf", "Bilal Khan.pdf" }, zip.Entries.Select(e => e.FullName).Order().ToArray());
        using var reader = new StreamReader(zip.GetEntry("Asha Rahman.pdf")!.Open());
        Assert.StartsWith("%PDF", await reader.ReadToEndAsync());
    }

    [Fact]
    public async Task One_document_is_its_own_file_and_a_spreadsheet_job_gives_spreadsheets()
    {
        string key = await Publish(withTable: true);
        var response = await _a.PostAsync("/api/v1/jobs", Body($$"""
            { "template": "{{key}}", "format": "xlsx", "items": [ { "name": "december", "data": { "items": [ { "code": "A", "name": "Basic", "amount": 100 } ] } } ] }
            """));
        string id = (await Json(response))["id"]!.GetValue<string>();
        var done = await Finished(id);

        Assert.Equal("succeeded", done["status"]!.GetValue<string>());
        Assert.Equal($"{key}-december.xlsx", done["outputFileName"]!.GetValue<string>());
        var output = await _a.GetAsync($"/api/v1/jobs/{id}/output");
        var sheet = new XLWorkbook(new MemoryStream(await output.Content.ReadAsByteArrayAsync())).Worksheets.Single();
        Assert.Contains(sheet.CellsUsed(), c => c.GetString() == "Basic");
    }

    [Fact]
    public async Task A_document_that_fails_is_named_and_the_others_are_still_delivered()
    {
        string key = await Publish();
        _factory.Renderer.FailOn = "Salary report: BROKEN";
        try
        {
            var response = await _a.PostAsync("/api/v1/jobs", Body($$"""
                { "template": "{{key}}", "items": [ { "name": "good", "data": { "department": "Fine" } }, { "name": "bad", "data": { "department": "BROKEN" } } ] }
                """));
            var done = await Finished((await Json(response))["id"]!.GetValue<string>());

            Assert.Equal(("partial", 1, 1), (done["status"]!.GetValue<string>(), done["done"]!.GetValue<int>(), done["failed"]!.GetValue<int>()));
            var failure = done["failures"]![0]!;
            Assert.Equal((2, "bad", "The PDF renderer could not produce the document."), (failure["item"]!.GetValue<int>(), failure["name"]!.GetValue<string>(), failure["message"]!.GetValue<string>()));
            using var zip = new ZipArchive(await (await _a.GetAsync(done["outputUrl"]!.GetValue<string>())).Content.ReadAsStreamAsync());
            Assert.Equal("good.pdf", Assert.Single(zip.Entries).FullName);
        }
        finally { _factory.Renderer.FailOn = null; }
    }

    [Fact]
    public async Task When_every_document_fails_the_job_fails_and_has_no_output()
    {
        string key = await Publish();
        _factory.Renderer.FailOn = "Salary report: BROKEN";
        try
        {
            var response = await _a.PostAsync("/api/v1/jobs", Body($$"""{ "template": "{{key}}", "items": [ { "data": { "department": "BROKEN" } } ] }"""));
            string id = (await Json(response))["id"]!.GetValue<string>();
            var done = await Finished(id);

            Assert.Equal("failed", done["status"]!.GetValue<string>());
            Assert.Null(done["outputUrl"]);
            Assert.Equal(HttpStatusCode.Conflict, (await _a.GetAsync($"/api/v1/jobs/{id}/output")).StatusCode);
        }
        finally { _factory.Renderer.FailOn = null; }
    }

    [Fact]
    public async Task A_job_belongs_to_its_tenant()
    {
        string key = await Publish();
        var response = await _a.PostAsync("/api/v1/jobs", Body($$"""{ "template": "{{key}}", "items": [ { "data": {} } ] }"""));
        string id = (await Json(response))["id"]!.GetValue<string>();
        await Finished(id);

        Assert.Equal(HttpStatusCode.NotFound, (await _b.GetAsync($"/api/v1/jobs/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _b.GetAsync($"/api/v1/jobs/{id}/output")).StatusCode);
        // And another tenant cannot queue a job for this tenant's template.
        Assert.Equal(HttpStatusCode.NotFound, (await _b.PostAsync("/api/v1/jobs", Body($$"""{ "template": "{{key}}", "items": [ { "data": {} } ] }"""))).StatusCode);
    }

    [Fact]
    public async Task The_output_expires_and_the_data_the_host_sent_is_never_stored()
    {
        string key = await Publish();
        var response = await _a.PostAsync("/api/v1/jobs", Body($$"""{ "template": "{{key}}", "items": [ { "data": { "department": "SECRET-PAYROLL-FIGURE" } } ] }"""));
        string id = (await Json(response))["id"]!.GetValue<string>();
        await Finished(id);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            var row = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == Guid.Parse(id));
            // Nothing in the job's record holds what was sent: only what happened to it, and the rendered output.
            Assert.DoesNotContain("SECRET-PAYROLL-FIGURE", System.Text.Json.JsonSerializer.Serialize(new { row.TemplateKey, row.FailuresJson, row.OutputFileName, row.WebhookUrl, row.WebhookResult, row.Status }));
        }

        // A day and a minute later the sweep has run.
        await JobCleanup.SweepAsync(_factory.Services.GetRequiredService<IServiceScopeFactory>(), DateTime.UtcNow.AddHours(24).AddMinutes(1), CancellationToken.None);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            var row = await db.Jobs.SingleAsync(j => j.Id == Guid.Parse(id));
            Assert.Null(row.Output);
            row.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);   // as the clock will have it by then
            await db.SaveChangesAsync();
        }
        var gone = await _a.GetAsync($"/api/v1/jobs/{id}/output");
        Assert.Equal(HttpStatusCode.Gone, gone.StatusCode);
        Assert.Null((await Json(await _a.GetAsync($"/api/v1/jobs/{id}")))["outputUrl"]);
    }

    [Fact]
    public async Task The_host_is_told_when_the_job_is_over_at_an_address_the_service_allows()
    {
        string key = await Publish();
        var response = await _a.PostAsync("/api/v1/jobs", Body($$"""{ "template": "{{key}}", "webhook": "https://hooks.test/reports/done", "items": [ { "data": { "department": "PRIVATE" } } ] }"""));
        string id = (await Json(response))["id"]!.GetValue<string>();
        await Finished(id);

        JsonNode? status = null;
        for (int i = 0; i < 100 && (status = await Json(await _a.GetAsync($"/api/v1/jobs/{id}")))["webhook"] is null; i++) await Task.Delay(50);
        Assert.Equal("Delivered, answer 204.", status!["webhook"]!.GetValue<string>());
        (string url, string body) = _factory.Hooks.Calls.Single(c => c.Body.Contains(id));
        Assert.Equal("https://hooks.test/reports/done", url);
        Assert.Contains("\"status\":\"succeeded\"", body);
        Assert.DoesNotContain("PRIVATE", body);   // the call says what happened, not what was sent
    }

    [Theory]
    [InlineData("https://elsewhere.example/hook", "is not on this service's list")]
    [InlineData("http://hooks.test/hook", "Must use https")]
    [InlineData("ftp://hooks.test/hook", "full web address")]
    [InlineData("not an address", "full web address")]
    public async Task A_webhook_to_an_address_the_service_does_not_allow_is_refused(string webhook, string reason)
    {
        string key = await Publish();
        var response = await _a.PostAsync("/api/v1/jobs", Body($$"""{ "template": "{{key}}", "webhook": "{{webhook}}", "items": [ { "data": {} } ] }"""));
        var problem = await Json(response);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.Equal("webhook", problem["errors"]![0]!["path"]!.GetValue<string>());
        Assert.Contains(reason, problem["errors"]![0]!["message"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("""{ "template": "KEY", "items": [] }""", "items", "at least one")]
    [InlineData("""{ "template": "KEY", "items": [ {}, {}, {}, {}, {}, {} ] }""", "items", "at most 5")]
    [InlineData("""{ "template": "KEY", "format": "docx", "items": [ {} ] }""", "format", "'pdf' or 'xlsx'")]
    [InlineData("""{ "template": "KEY", "items": [ { "data": [1, 2] } ] }""", "items[0].data", "JSON object")]
    [InlineData("""{ "template": "KEY", "timeZone": "Mars/Olympus", "items": [ {} ] }""", "timeZone", "time zone")]
    [InlineData("""{ "template": "KEY", "format": "xlsx", "items": [ {} ] }""", "format", "has no table")]
    public async Task A_job_that_cannot_work_is_refused_before_it_is_queued(string body, string path, string reason)
    {
        string key = await Publish();
        var response = await _a.PostAsync("/api/v1/jobs", Body(body.Replace("KEY", key)));
        var problem = await Json(response);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.Contains(problem["errors"]!.AsArray(), e => e!["path"]!.GetValue<string>() == path && e["message"]!.GetValue<string>().Contains(reason));
    }

    [Fact]
    public async Task A_job_for_a_template_that_is_missing_or_unpublished_is_refused()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _a.PostAsync("/api/v1/jobs", Body("""{ "template": "no-such-template", "items": [ {} ] }"""))).StatusCode);

        string key = "job-" + Guid.NewGuid().ToString("N")[..10];
        await _a.PostAsync("/api/v1/templates", Body(Samples.WithKey(key)));
        Assert.Equal(HttpStatusCode.Conflict, (await _a.PostAsync("/api/v1/jobs", Body($$"""{ "template": "{{key}}", "items": [ {} ] }"""))).StatusCode);
    }

    [Fact]
    public async Task Asking_for_the_output_before_the_job_is_over_says_it_is_not_ready()
    {
        string key = await Publish();
        _factory.Renderer.Delay = TimeSpan.FromMilliseconds(400);
        try
        {
            var response = await _a.PostAsync("/api/v1/jobs", Body($$"""{ "template": "{{key}}", "items": [ { "data": {} } ] }"""));
            string id = (await Json(response))["id"]!.GetValue<string>();

            Assert.Equal(HttpStatusCode.Conflict, (await _a.GetAsync($"/api/v1/jobs/{id}/output")).StatusCode);
            await Finished(id);
            Assert.Equal(HttpStatusCode.OK, (await _a.GetAsync($"/api/v1/jobs/{id}/output")).StatusCode);
        }
        finally { _factory.Renderer.Delay = TimeSpan.Zero; }
    }

    [Fact]
    public void File_names_are_made_safe_and_no_two_are_the_same()
    {
        var names = JobEndpoints.FileNames([
            new JobItem { Name = "../../etc/passwd" }, new JobItem { Name = "Asha" }, new JobItem { Name = "asha" }, new JobItem(), new JobItem { Name = "  " }, new JobItem { Name = "a/b\\c:d" }
        ]);
        Assert.Equal(new[] { "etc passwd", "Asha", "asha-2", "0004", "0005", "a b c d" }, names);
    }
}
