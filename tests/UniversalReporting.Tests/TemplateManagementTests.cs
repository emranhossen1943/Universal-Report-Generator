using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace UniversalReporting.Tests;

public class TemplateManagementTests : IClassFixture<ApiFactory>
{
    readonly HttpClient _a;
    readonly HttpClient _b;

    public TemplateManagementTests(ApiFactory factory)
    {
        _a = factory.Client(ApiFactory.TenantAKey);
        _b = factory.Client(ApiFactory.TenantBKey);
    }

    static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");
    static async Task<JsonNode> Json(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    static string NewKey() => "mgmt-" + Guid.NewGuid().ToString("N")[..10];

    async Task<string> Create(bool publish = true)
    {
        string key = NewKey();
        Assert.Equal(HttpStatusCode.Created, (await _a.PostAsync("/api/v1/templates", Body(Samples.WithKey(key)))).StatusCode);
        if (publish) await _a.PostAsync($"/api/v1/templates/{key}/publish", null);
        return key;
    }

    async Task<List<string>> Keys(string query = "") =>
        (await Json(await _a.GetAsync("/api/v1/templates?pageSize=200" + query)))["items"]!.AsArray().Select(t => t!["key"]!.GetValue<string>()).ToList();

    [Fact]
    public async Task A_copy_has_the_design_of_its_source_and_a_life_of_its_own()
    {
        string source = await Create(), copyKey = NewKey();

        var response = await _a.PostAsync($"/api/v1/templates/{source}/duplicate", Body($$"""{ "key": "{{copyKey}}", "name": "Payslip, new layout" }"""));
        var copy = await Json(response);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"/api/v1/templates/{copyKey}", response.Headers.Location!.ToString());
        Assert.Equal((copyKey, "Payslip, new layout", 1), (copy["key"]!.GetValue<string>(), copy["name"]!.GetValue<string>(), copy["draftRevision"]!.GetValue<int>()));
        Assert.Null(copy["publishedVersion"]);   // the copy starts unpublished
        Assert.Equal(copyKey, copy["draft"]!["key"]!.GetValue<string>());
        Assert.Equal("Salary report: {{department}}", copy["draft"]!["bands"]![0]!["elements"]![0]!["text"]!.GetValue<string>());

        // Without a name, the copy says what it is.
        string second = NewKey();
        var unnamed = await Json(await _a.PostAsync($"/api/v1/templates/{source}/duplicate", Body($$"""{ "key": "{{second}}" }""")));
        Assert.Equal("Employee Salary Report (copy)", unnamed["name"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("Not A Key", (HttpStatusCode)422)]
    [InlineData("", (HttpStatusCode)422)]
    public async Task A_copy_needs_a_key_that_can_be_used(string key, HttpStatusCode expected)
    {
        string source = await Create();
        Assert.Equal(expected, (await _a.PostAsync($"/api/v1/templates/{source}/duplicate", Body($$"""{ "key": "{{key}}" }"""))).StatusCode);
    }

    [Fact]
    public async Task A_copy_cannot_take_a_key_in_use_or_be_made_from_another_tenants_template()
    {
        string source = await Create(), other = await Create();
        Assert.Equal(HttpStatusCode.Conflict, (await _a.PostAsync($"/api/v1/templates/{source}/duplicate", Body($$"""{ "key": "{{other}}" }"""))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _b.PostAsync($"/api/v1/templates/{source}/duplicate", Body($$"""{ "key": "{{NewKey()}}" }"""))).StatusCode);
    }

    [Fact]
    public async Task An_archived_template_leaves_the_list_cannot_be_changed_or_rendered_and_comes_back_whole()
    {
        string key = await Create();

        Assert.Equal(HttpStatusCode.NoContent, (await _a.DeleteAsync($"/api/v1/templates/{key}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _a.DeleteAsync($"/api/v1/templates/{key}")).StatusCode);   // archiving twice is the same as once

        Assert.DoesNotContain(key, await Keys());
        Assert.Contains(key, await Keys("&archived=true"));
        var detail = await Json(await _a.GetAsync($"/api/v1/templates/{key}"));
        Assert.NotNull(detail["archivedAt"]);

        var render = await _a.PostAsync("/api/v1/reports/render", Body($$"""{ "template": "{{key}}", "data": {} }"""));
        Assert.Equal(HttpStatusCode.Gone, render.StatusCode);
        Assert.Equal("The template is archived.", (await Json(render))["title"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Gone, (await _a.PostAsync("/api/v1/jobs", Body($$"""{ "template": "{{key}}", "items": [ {} ] }"""))).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await _a.PostAsync($"/api/v1/templates/{key}/publish", null)).StatusCode);
        var save = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/templates/{key}/draft") { Content = Body(Samples.WithKey(key)) };
        save.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
        Assert.Equal(HttpStatusCode.Gone, (await _a.SendAsync(save)).StatusCode);

        var restored = await _a.PostAsync($"/api/v1/templates/{key}/restore", null);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.Null((await Json(restored))["archivedAt"]);
        Assert.Contains(key, await Keys());
        Assert.Equal(HttpStatusCode.OK, (await _a.PostAsync("/api/v1/reports/render", Body($$"""{ "template": "{{key}}", "data": {} }"""))).StatusCode);
        Assert.Equal(1, (await Json(await _a.GetAsync($"/api/v1/templates/{key}")))["publishedVersion"]!.GetValue<int>());
    }

    [Fact]
    public async Task One_tenant_cannot_archive_or_restore_anothers_template()
    {
        string key = await Create();
        Assert.Equal(HttpStatusCode.NotFound, (await _b.DeleteAsync($"/api/v1/templates/{key}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _b.PostAsync($"/api/v1/templates/{key}/restore", null)).StatusCode);
        Assert.Contains(key, await Keys());
    }

    [Fact]
    public async Task The_list_can_be_searched_and_paged()
    {
        string marker = Guid.NewGuid().ToString("N")[..8];
        foreach (string name in new[] { "alpha", "beta", "gamma" })
        {
            string json = Samples.With(root => { root["key"] = $"{name}-{marker}"; root["name"] = $"Report {name} {marker}"; });
            await _a.PostAsync("/api/v1/templates", Body(json));
        }

        var all = await Json(await _a.GetAsync($"/api/v1/templates?search={marker}"));
        Assert.Equal(3, all["total"]!.GetValue<int>());
        var page = await Json(await _a.GetAsync($"/api/v1/templates?search={marker}&pageSize=2&page=2"));
        Assert.Equal((3, 2, 2, 1), (page["total"]!.GetValue<int>(), page["page"]!.GetValue<int>(), page["pageSize"]!.GetValue<int>(), page["items"]!.AsArray().Count));
        var one = await Json(await _a.GetAsync($"/api/v1/templates?search=beta-{marker}"));
        Assert.Equal($"beta-{marker}", Assert.Single(one["items"]!.AsArray())!["key"]!.GetValue<string>());
    }
}
