using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;

namespace UniversalReporting.Tests;

/// <summary>The OpenAPI document and the Swagger page that reads it.</summary>
public class ApiDocsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    async Task<JsonObject> Document()
    {
        var response = await factory.Client(apiKey: null).GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
    }

    static IEnumerable<(string Name, JsonObject Operation)> Operations(JsonObject document) =>
        from path in document["paths"]!.AsObject()
        from operation in path.Value!.AsObject()
        select ($"{operation.Key.ToUpperInvariant()} {path.Key}", operation.Value!.AsObject());

    static string Example(JsonObject document, string path, string method = "post") =>
        document["paths"]![path]![method]!["requestBody"]!["content"]!["application/json"]!["example"]!.ToJsonString();

    static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    [Fact]
    public async Task EveryRouteSaysWhatItDoesAndAnswers()
    {
        var operations = Operations(await Document()).ToList();
        Assert.True(operations.Count >= 25, $"Only {operations.Count} routes are described.");
        foreach (var (name, operation) in operations)
        {
            Assert.False(string.IsNullOrWhiteSpace(operation["summary"]?.GetValue<string>()), $"{name} has no summary.");
            Assert.True(operation["responses"]!.AsObject().Any(r => r.Key.StartsWith('2')), $"{name} does not say what it answers.");
        }
    }

    [Fact]
    public async Task EveryRouteButHealthAsksForTheKey()
    {
        var document = await Document();
        var scheme = document["components"]!["securitySchemes"]!["ApiKey"]!;
        Assert.Equal("X-Api-Key", scheme["name"]!.GetValue<string>());
        Assert.Equal("header", scheme["in"]!.GetValue<string>());
        foreach (var (name, operation) in Operations(document))
        {
            bool asks = operation["security"] is JsonArray { Count: > 0 } security && security[0]!.AsObject().ContainsKey("ApiKey");
            Assert.True(asks == !name.EndsWith("/health"), $"{name}: asks for the key is {asks}.");
        }
    }

    [Fact]
    public async Task RoutesThatReadTheBodyThemselvesStillDescribeIt()
    {
        var operations = Operations(await Document()).Where(o => o.Name.StartsWith("PUT") || o.Name is "POST /api/v1/reports/render" or "POST /api/v1/reports/preview" or "POST /api/v1/jobs" or "POST /api/v1/templates").ToList();
        Assert.Equal(7, operations.Count);
        Assert.All(operations, o => Assert.NotEmpty(o.Operation["requestBody"]!["content"]!.AsObject()));
    }

    [Fact]
    public async Task TheExamplesWorkAsTheyAreInTheOrderThePageGives()
    {
        var document = await Document();
        var client = factory.Client();

        var created = await client.PostAsync("/api/v1/templates", Json(Example(document, "/api/v1/templates")));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Empty(JsonNode.Parse(await created.Content.ReadAsStringAsync())!["warnings"]!.AsArray());

        var save = new HttpRequestMessage(HttpMethod.Put, "/api/v1/templates/hello-report/draft") { Content = Json(Example(document, "/api/v1/templates/{key}/draft", "put")) };
        save.Headers.TryAddWithoutValidation("If-Match", "\"1\"");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(save)).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsync("/api/v1/templates/hello-report/publish", null)).StatusCode);

        var rendered = await client.PostAsync("/api/v1/reports/render", Json(Example(document, "/api/v1/reports/render")));
        Assert.Equal(HttpStatusCode.OK, rendered.StatusCode);
        Assert.False(rendered.Headers.Contains("X-Render-Warnings"));
        Assert.Contains("Bill for Example Traders", factory.Renderer.LastHtml);
        Assert.Contains("2,050.50", factory.Renderer.LastHtml);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/v1/reports/preview", Json(Example(document, "/api/v1/reports/preview")))).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync("/api/v1/jobs", Json(Example(document, "/api/v1/jobs")))).StatusCode);
    }

    [Fact]
    public async Task ErrorsHaveTheShapeTheDocumentGives()
    {
        var shape = (await Document())["components"]!["schemas"]!["ApiProblem"]!["properties"]!.AsObject().Select(p => p.Key).Order();
        var response = await factory.Client().PostAsync("/api/v1/templates", Json("{}"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(shape, JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject().Select(p => p.Key).Order());
    }

    [Fact]
    public async Task ThePageIsOffUnlessSwitchedOn()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await factory.Client(apiKey: null).GetAsync("/swagger/index.html")).StatusCode);

        using var on = factory.WithWebHostBuilder(builder => builder.UseSetting("Swagger:Enabled", "true"));
        var client = on.CreateClient();
        var page = await client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        string html = await page.Content.ReadAsStringAsync() + await client.GetStringAsync("/swagger/index.js");
        Assert.Contains("/openapi/v1.json", html);
        Assert.DoesNotContain(ApiFactory.TenantAKey, html);

        // The page opens without a key; the routes behind it still ask for one.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/templates")).StatusCode);
    }
}
