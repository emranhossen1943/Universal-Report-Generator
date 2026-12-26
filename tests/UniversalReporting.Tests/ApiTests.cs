using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ReportApi.Data;
using ReportRenderers.Pdf;

namespace UniversalReporting.Tests;

/// <summary>A renderer that records the HTML it was given, so tests need no browser.</summary>
public sealed class RecordingPdfRenderer : IPdfRenderer
{
    public string Name => "Recording";
    public string? LastHtml { get; private set; }
    public TimeSpan Delay { get; set; } = TimeSpan.Zero;

    /// <summary>A document whose HTML holds this text fails, as when the renderer cannot print it.</summary>
    public string? FailOn { get; set; }

    public async Task<byte[]> RenderAsync(string html, CancellationToken cancellationToken)
    {
        LastHtml = html;
        if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
        if (FailOn is not null && html.Contains(FailOn)) throw new PdfRenderException("The renderer failed.");
        return Encoding.ASCII.GetBytes("%PDF-1.4 recorded");
    }
}

/// <summary>Stands in for the hosts webhooks are sent to, and keeps what was sent.</summary>
public sealed class RecordingHooks : HttpMessageHandler
{
    public List<(string Url, string Body)> Calls { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (Calls) Calls.Add((request.RequestUri!.ToString(), body));
        return new HttpResponseMessage(HttpStatusCode.NoContent);
    }
}

/// <summary>The API hosted in memory on a private SQLite database, with two tenants.
/// The database is a file, so the job worker and the requests can each have a connection of their own.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string TenantAKey = "test-key-tenant-a-0000001";
    public const string TenantBKey = "test-key-tenant-b-0000002";

    readonly string _database = Path.Combine(Path.GetTempPath(), $"universal-reporting-tests-{Guid.NewGuid():N}.db");
    public RecordingPdfRenderer Renderer { get; } = new();
    public RecordingHooks Hooks { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ApiKeys:0:Key"] = TenantAKey, ["ApiKeys:0:TenantId"] = "tenant-a", ["ApiKeys:0:Name"] = "Tenant A",
            ["ApiKeys:1:Key"] = TenantBKey, ["ApiKeys:1:TenantId"] = "tenant-b", ["ApiKeys:1:Name"] = "Tenant B",
            ["Pdf:TimeoutSeconds"] = "1",
            ["Jobs:MaxItems"] = "5", ["Jobs:ItemTimeoutSeconds"] = "1", ["Jobs:WebhookHosts:0"] = "hooks.test"
        }));
        builder.ConfigureServices(services =>
        {
            foreach (var registration in services.Where(d =>
                         d.ServiceType == typeof(DbContextOptions<ReportingDbContext>) ||
                         d.ServiceType == typeof(IDbContextOptionsConfiguration<ReportingDbContext>) ||
                         d.ServiceType == typeof(IPdfRenderer)).ToList())
                services.Remove(registration);

            services.AddDbContext<ReportingDbContext>(db => db.UseSqlite($"Data Source={_database}"));
            services.AddSingleton<IPdfRenderer>(Renderer);
            services.AddHttpClient("webhooks").ConfigurePrimaryHttpMessageHandler(() => Hooks);
        });
    }

    public HttpClient Client(string? apiKey = TenantAKey)
    {
        var client = CreateClient();
        if (apiKey is not null) client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        try { File.Delete(_database); } catch (IOException) { /* a temporary file; the system clears it */ }
    }
}

public class ApiTests : IClassFixture<ApiFactory>
{
    readonly ApiFactory _factory;
    readonly HttpClient _a;
    readonly HttpClient _b;

    public ApiTests(ApiFactory factory)
    {
        _factory = factory;
        _a = factory.Client();
        _b = factory.Client(ApiFactory.TenantBKey);
    }

    // Every test uses its own key, so tests do not depend on each other.
    static string NewKey() => "t-" + Guid.NewGuid().ToString("N")[..12];

    static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    static async Task<JsonNode> Json(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    async Task<string> Create(HttpClient client, string key, string title = "Salary report: {{department}}")
    {
        var response = await client.PostAsync("/api/v1/templates", Body(Samples.WithTitle(title, key)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    static HttpRequestMessage SaveDraft(string key, string json, string? etag)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/templates/{key}/draft") { Content = Body(json) };
        if (etag is not null) request.Headers.TryAddWithoutValidation("If-Match", etag);
        return request;
    }

    static StringContent Render(string key, int? version = null, string data = """{ "department": "Finance" }""") =>
        Body($$"""{ "template": "{{key}}", {{(version is null ? "" : $"\"version\": {version},")}} "format": "pdf", "data": {{data}} }""");

    // ------------------------------------------------------------------ access

    [Fact]
    public async Task Health_needs_no_key()
    {
        var response = await _factory.Client(apiKey: null).GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ok", (await Json(response))["status"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-real-key-000000000")]
    public async Task Every_other_route_needs_a_valid_key(string? key)
    {
        var response = await _factory.Client(key).GetAsync("/api/v1/templates");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task A_correlation_id_is_echoed_or_generated()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/health");
        request.Headers.Add("X-Correlation-Id", "abc-123");
        Assert.Equal("abc-123", (await _a.SendAsync(request)).Headers.GetValues("X-Correlation-Id").Single());

        var generated = (await _a.GetAsync("/api/v1/health")).Headers.GetValues("X-Correlation-Id").Single();
        Assert.Equal(32, generated.Length);
    }

    // ------------------------------------------------------------------ templates

    [Fact]
    public async Task A_template_can_be_created_and_read_back()
    {
        string key = NewKey();
        Assert.Equal("\"1\"", await Create(_a, key));

        var response = await _a.GetAsync($"/api/v1/templates/{key}");
        var detail = await Json(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("\"1\"", response.Headers.ETag!.Tag);
        Assert.Equal(key, detail["key"]!.GetValue<string>());
        Assert.Equal(1, detail["draftRevision"]!.GetValue<int>());
        Assert.Null(detail["publishedVersion"]);
        Assert.Equal("Salary report: {{department}}", detail["draft"]!["bands"]![0]!["elements"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_key_can_be_used_only_once_per_tenant()
    {
        string key = NewKey();
        await Create(_a, key);

        var again = await _a.PostAsync("/api/v1/templates", Body(Samples.WithKey(key)));

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task An_invalid_template_is_refused_with_the_place_and_the_reason()
    {
        string json = Samples.With(root => { root["key"] = NewKey(); Samples.Element(root, 0)["width"] = 0; Samples.Element(root, 1)["text"] = "{{sum(x)}}"; });

        var response = await _a.PostAsync("/api/v1/templates", Body(json));
        var problem = await Json(response);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.Equal("bands[0].elements[0].width", problem["errors"]![0]!["path"]!.GetValue<string>());
        Assert.Contains("greater than 0", problem["errors"]![0]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_list_shows_only_this_tenants_templates_and_can_be_searched()
    {
        string key = NewKey();
        await Create(_a, key);

        var list = await Json(await _a.GetAsync($"/api/v1/templates?search={key}"));
        var other = await Json(await _b.GetAsync($"/api/v1/templates?search={key}"));

        Assert.Equal(1, list["total"]!.GetValue<int>());
        Assert.Equal(key, list["items"]![0]!["key"]!.GetValue<string>());
        Assert.Equal(0, other["total"]!.GetValue<int>());
    }

    // ------------------------------------------------------------------ drafts

    [Fact]
    public async Task Saving_a_draft_needs_the_revision_being_replaced()
    {
        string key = NewKey();
        string etag = await Create(_a, key);
        string edited = Samples.WithTitle("Edited", key);

        Assert.Equal((HttpStatusCode)428, (await _a.SendAsync(SaveDraft(key, edited, etag: null))).StatusCode);

        var saved = await _a.SendAsync(SaveDraft(key, edited, etag));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("\"2\"", saved.Headers.ETag!.Tag);

        // A second editor who still holds revision 1 must not overwrite revision 2.
        var stale = await _a.SendAsync(SaveDraft(key, Samples.WithTitle("Stale edit", key), etag));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal("Edited", (await Json(await _a.GetAsync($"/api/v1/templates/{key}")))["draft"]!["bands"]![0]!["elements"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_draft_cannot_change_its_key()
    {
        string key = NewKey();
        string etag = await Create(_a, key);

        var response = await _a.SendAsync(SaveDraft(key, Samples.WithKey(NewKey()), etag));

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
    }

    [Fact]
    public async Task Warnings_come_back_with_the_saved_draft()
    {
        string key = NewKey();
        string etag = await Create(_a, key);
        string wide = Samples.With(root => { root["key"] = key; Samples.Element(root, 0)["width"] = 190; });

        var detail = await Json(await _a.SendAsync(SaveDraft(key, wide, etag)));

        Assert.Contains("beyond the printable width", detail["warnings"]![0]!["message"]!.GetValue<string>());
    }

    // ------------------------------------------------------------------ publishing

    [Fact]
    public async Task Publishing_creates_numbered_versions_and_refuses_an_unchanged_draft()
    {
        string key = NewKey();
        string etag = await Create(_a, key);

        var first = await _a.PostAsync($"/api/v1/templates/{key}/publish", null);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(1, (await Json(first))["version"]!.GetValue<int>());

        Assert.Equal(HttpStatusCode.Conflict, (await _a.PostAsync($"/api/v1/templates/{key}/publish", null)).StatusCode);

        await _a.SendAsync(SaveDraft(key, Samples.WithTitle("Second edition", key), etag));
        var second = await _a.PostAsync($"/api/v1/templates/{key}/publish", null);
        Assert.Equal(2, (await Json(second))["version"]!.GetValue<int>());

        var versions = await Json(await _a.GetAsync($"/api/v1/templates/{key}/versions"));
        Assert.Equal([2, 1], versions["items"]!.AsArray().Select(v => v!["version"]!.GetValue<int>()).ToArray());
    }

    [Fact]
    public async Task Editing_the_draft_never_changes_a_published_version()
    {
        string key = NewKey();
        string etag = await Create(_a, key, title: "Published wording {{department}}");
        await _a.PostAsync($"/api/v1/templates/{key}/publish", null);

        await _a.SendAsync(SaveDraft(key, Samples.WithTitle("Unfinished edit", key), etag));

        var version = await Json(await _a.GetAsync($"/api/v1/templates/{key}/versions/1"));
        Assert.Equal("Published wording {{department}}", version["template"]!["bands"]![0]!["elements"]![0]!["text"]!.GetValue<string>());

        var render = await _a.PostAsync("/api/v1/reports/render", Render(key));
        Assert.Equal(HttpStatusCode.OK, render.StatusCode);
        Assert.Contains("Published wording Finance", _factory.Renderer.LastHtml);
        Assert.DoesNotContain("Unfinished edit", _factory.Renderer.LastHtml);
    }

    // ------------------------------------------------------------------ rendering

    [Fact]
    public async Task Render_returns_a_pdf_of_the_latest_published_version_with_the_data_bound()
    {
        string key = NewKey();
        await Create(_a, key);
        await _a.PostAsync($"/api/v1/templates/{key}/publish", null);

        var response = await _a.PostAsync("/api/v1/reports/render", Render(key, data: """{ "department": "Sales", "employee": { "name": "R. Karim" } }"""));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("1", response.Headers.GetValues("X-Template-Version").Single());
        Assert.StartsWith("%PDF", await response.Content.ReadAsStringAsync());
        Assert.Contains(">Salary report: Sales</div>", _factory.Renderer.LastHtml);
        Assert.Contains(">R. Karim</div>", _factory.Renderer.LastHtml);
    }

    [Fact]
    public async Task Render_shows_values_in_their_format_and_times_in_the_time_zone_of_the_request()
    {
        string key = NewKey();
        string json = Samples.With(root =>
        {
            root["key"] = key;
            var elements = Samples.Elements(root);
            elements.Add(JsonNode.Parse("""{ "id": "pay", "type": "text", "x": 0, "y": 50, "width": 80, "height": 8, "text": "Net pay {{amount}}", "format": "BDT #,##0.00" }"""));
            elements.Add(JsonNode.Parse("""{ "id": "paid", "type": "text", "x": 0, "y": 60, "width": 80, "height": 8, "text": "{{paidAt}}", "format": "dd/MM/yyyy HH:mm" }"""));
        });
        Assert.Equal(HttpStatusCode.Created, (await _a.PostAsync("/api/v1/templates", Body(json))).StatusCode);
        await _a.PostAsync($"/api/v1/templates/{key}/publish", null);
        string data = """{ "amount": 73500.5, "paidAt": "2026-12-24T18:30:00Z" }""";

        var plain = await _a.PostAsync("/api/v1/reports/render", Body($$"""{ "template": "{{key}}", "data": {{data}} }"""));
        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        Assert.Contains(">Net pay BDT 73,500.50</div>", _factory.Renderer.LastHtml);
        Assert.Contains(">24/12/2026 18:30</div>", _factory.Renderer.LastHtml);   // UTC when the request names no zone

        var dhaka = await _a.PostAsync("/api/v1/reports/render", Body($$"""{ "template": "{{key}}", "timeZone": "Asia/Dhaka", "data": {{data}} }"""));
        Assert.Equal(HttpStatusCode.OK, dhaka.StatusCode);
        Assert.Contains(">25/12/2026 00:30</div>", _factory.Renderer.LastHtml);
    }

    [Theory]
    [InlineData("Mars/Olympus")]
    [InlineData("Bangladesh Standard Time")]   // a Windows name: it would not work on another server
    public async Task Render_refuses_a_time_zone_it_does_not_know(string timeZone)
    {
        string key = NewKey();
        await Create(_a, key);
        await _a.PostAsync($"/api/v1/templates/{key}/publish", null);

        var response = await _a.PostAsync("/api/v1/reports/render", Body($$"""{ "template": "{{key}}", "timeZone": "{{timeZone}}", "data": {} }"""));
        var problem = await Json(response);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.Equal("timeZone", problem["errors"]![0]!["path"]!.GetValue<string>());
        Assert.Contains("Asia/Dhaka", problem["errors"]![0]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task Render_can_pin_an_older_version()
    {
        string key = NewKey();
        string etag = await Create(_a, key, title: "First");
        await _a.PostAsync($"/api/v1/templates/{key}/publish", null);
        await _a.SendAsync(SaveDraft(key, Samples.WithTitle("Second", key), etag));
        await _a.PostAsync($"/api/v1/templates/{key}/publish", null);

        var pinned = await _a.PostAsync("/api/v1/reports/render", Render(key, version: 1));

        Assert.Equal("1", pinned.Headers.GetValues("X-Template-Version").Single());
        Assert.Contains(">First</div>", _factory.Renderer.LastHtml);
        Assert.Equal(HttpStatusCode.NotFound, (await _a.PostAsync("/api/v1/reports/render", Render(key, version: 9))).StatusCode);
    }

    [Fact]
    public async Task Render_refuses_a_template_that_was_never_published()
    {
        string key = NewKey();
        await Create(_a, key);

        Assert.Equal(HttpStatusCode.Conflict, (await _a.PostAsync("/api/v1/reports/render", Render(key))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _a.PostAsync("/api/v1/reports/render", Render(NewKey()))).StatusCode);
    }

    [Theory]
    [InlineData("""{ "template": "x", "format": "docx", "data": {} }""", 422)]
    [InlineData("""{ "template": "x", "format": "pdf", "data": [1, 2] }""", 422)]
    [InlineData("""{ "format": "pdf" }""", 400)]
    [InlineData("""{ not json """, 400)]
    public async Task Render_rejects_a_malformed_request(string body, int status) =>
        Assert.Equal(status, (int)(await _a.PostAsync("/api/v1/reports/render", Body(body))).StatusCode);

    [Fact]
    public async Task Render_names_the_features_it_cannot_render_yet()
    {
        string key = NewKey();
        string json = Samples.With(root =>
        {
            root["key"] = key;
            Samples.Element(root, 0)["overflow"] = "shrink";
        });
        Assert.Equal(HttpStatusCode.Created, (await _a.PostAsync("/api/v1/templates", Body(json))).StatusCode);
        await _a.PostAsync($"/api/v1/templates/{key}/publish", null);

        var response = await _a.PostAsync("/api/v1/reports/render", Render(key));
        var problem = await Json(response);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.Contains("Shrinking text to fit is not rendered yet", problem["errors"]![0]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_render_over_its_time_budget_is_cancelled_with_504()
    {
        string key = NewKey();
        await Create(_a, key);
        await _a.PostAsync($"/api/v1/templates/{key}/publish", null);

        _factory.Renderer.Delay = TimeSpan.FromSeconds(30);
        try
        {
            var response = await _a.PostAsync("/api/v1/reports/render", Render(key));
            Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        }
        finally
        {
            _factory.Renderer.Delay = TimeSpan.Zero;
        }
        Assert.Equal(HttpStatusCode.OK, (await _a.PostAsync("/api/v1/reports/render", Render(key))).StatusCode);
    }

    // ------------------------------------------------------------------ preview

    [Fact]
    public async Task Preview_renders_an_unsaved_template_with_its_sample_data()
    {
        var body = Body($$"""{ "template": {{Samples.WithKey(NewKey())}}, "format": "html" }""");

        var response = await _a.PostAsync("/api/v1/reports/preview", body);
        string html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.Contains(">Salary report: Engineering</div>", html);
    }

    [Fact]
    public async Task Preview_prefers_supplied_data_and_can_return_a_pdf()
    {
        var body = Body($$"""{ "template": {{Samples.WithKey(NewKey())}}, "data": { "department": "Legal" }, "format": "pdf" }""");

        var response = await _a.PostAsync("/api/v1/reports/preview", body);

        Assert.Equal("application/pdf", response.Content.Headers.ContentType!.MediaType);
        Assert.Contains(">Salary report: Legal</div>", _factory.Renderer.LastHtml);
    }

    [Fact]
    public async Task Preview_reports_problems_in_the_unsaved_template()
    {
        var body = Body($$"""{ "template": {{Samples.With(root => root.Remove("page"))}}, "format": "html" }""");

        var response = await _a.PostAsync("/api/v1/reports/preview", body);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.Contains("'page' is required", (await Json(response))["errors"]![0]!["message"]!.GetValue<string>());
    }

    // ------------------------------------------------------------------ tenant isolation

    [Fact]
    public async Task One_tenant_cannot_see_use_or_change_another_tenants_template()
    {
        string key = NewKey();
        string etag = await Create(_a, key, title: "Tenant A only");
        await _a.PostAsync($"/api/v1/templates/{key}/publish", null);

        Assert.Equal(HttpStatusCode.NotFound, (await _b.GetAsync($"/api/v1/templates/{key}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _b.GetAsync($"/api/v1/templates/{key}/versions")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _b.GetAsync($"/api/v1/templates/{key}/versions/1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _b.SendAsync(SaveDraft(key, Samples.WithTitle("Hijack", key), etag))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _b.PostAsync($"/api/v1/templates/{key}/publish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _b.PostAsync("/api/v1/reports/render", Render(key))).StatusCode);

        // The same key is free for tenant B, and the two templates stay separate.
        await Create(_b, key, title: "Tenant B's own");
        Assert.Equal("Tenant A only", (await Json(await _a.GetAsync($"/api/v1/templates/{key}")))["draft"]!["bands"]![0]!["elements"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("Tenant B's own", (await Json(await _b.GetAsync($"/api/v1/templates/{key}")))["draft"]!["bands"]![0]!["elements"]![0]!["text"]!.GetValue<string>());
    }

    // ------------------------------------------------------------------ designer support

    [Fact]
    public async Task The_designer_stylesheet_carries_the_engine_rules_and_font_addresses()
    {
        string css = await _a.GetStringAsync("/api/v1/designer/stylesheet?fontBase=/api/reporting/fonts");

        Assert.Contains(".ur-text{", css);
        Assert.Contains("src:url(/api/reporting/fonts/noto-sans-latin-400-normal.woff2) format('woff2')", css);
        Assert.Equal((HttpStatusCode)422, (await _a.GetAsync("/api/v1/designer/stylesheet?fontBase=x')%7Dbody%7Bdisplay:none")).StatusCode);
    }

    [Fact]
    public async Task Font_files_are_served_by_registered_name_only()
    {
        var fonts = await Json(await _a.GetAsync("/api/v1/fonts"));
        string file = fonts["items"]![0]!["file"]!.GetValue<string>();

        var bytes = await _a.GetByteArrayAsync($"/api/v1/fonts/{file}");

        Assert.Equal("wOF2", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal(HttpStatusCode.NotFound, (await _a.GetAsync("/api/v1/fonts/appsettings.json")).StatusCode);
    }

    [Fact]
    public async Task The_schema_is_published()
    {
        var schema = await Json(await _a.GetAsync("/api/v1/schema/template.json"));
        Assert.Equal("ReportTemplate", schema["title"]!.GetValue<string>());
    }
}
