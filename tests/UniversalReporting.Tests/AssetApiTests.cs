using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace UniversalReporting.Tests;

public class AssetApiTests : IClassFixture<ApiFactory>
{
    readonly ApiFactory _factory;
    readonly HttpClient _a;
    readonly HttpClient _b;

    public AssetApiTests(ApiFactory factory)
    {
        _factory = factory;
        _a = factory.Client();
        _b = factory.Client(ApiFactory.TenantBKey);
    }

    static string NewKey() => "img-" + Guid.NewGuid().ToString("N")[..12];

    static ByteArrayContent File(byte[] bytes, string type = "image/png")
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        return content;
    }

    static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    static async Task<JsonNode> Json(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

    static string TemplateWithImage(string templateKey, string assetKey) => Samples.With(root =>
    {
        root["key"] = templateKey;
        Samples.Elements(root).Add(JsonNode.Parse(Pictures.Image.Replace("company-logo", assetKey)));
    });

    [Fact]
    public async Task An_image_can_be_uploaded_listed_and_downloaded()
    {
        string key = NewKey();

        var created = await _a.PutAsync($"/api/v1/assets/{key}?name=C:%5Cscans%5CCompany%20Logo.png", File(Pictures.Png));
        var info = await Json(created);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("image/png", info["contentType"]!.GetValue<string>());
        Assert.Equal(4, info["width"]!.GetValue<int>());
        Assert.Equal(3, info["height"]!.GetValue<int>());
        Assert.Equal("Company Logo.png", info["fileName"]!.GetValue<string>());   // a display name only: the path is dropped

        var list = await Json(await _a.GetAsync("/api/v1/assets"));
        Assert.Contains(list["items"]!.AsArray(), item => item!["key"]!.GetValue<string>() == key);

        var download = await _a.GetAsync($"/api/v1/assets/{key}");
        Assert.Equal("image/png", download.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", download.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(Pictures.Png, await download.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task An_image_is_never_replaced()
    {
        string key = NewKey();
        await _a.PutAsync($"/api/v1/assets/{key}", File(Pictures.Png));

        var again = await _a.PutAsync($"/api/v1/assets/{key}", File(Pictures.Png));

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains("never replaced", (await Json(again))["detail"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_declared_type_is_ignored_and_the_content_decides()
    {
        var script = Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>");
        Assert.Equal((HttpStatusCode)422, (await _a.PutAsync($"/api/v1/assets/{NewKey()}", File(script, "image/png"))).StatusCode);

        // A real PNG sent with the wrong label is stored as what it is.
        var created = await _a.PutAsync($"/api/v1/assets/{NewKey()}", File(Pictures.Png, "application/octet-stream"));
        Assert.Equal("image/png", (await Json(created))["contentType"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("Company Logo")]
    [InlineData("-logo")]
    [InlineData("LOGO")]
    public async Task An_image_key_must_be_a_lowercase_slug(string key) =>
        Assert.Equal((HttpStatusCode)422, (await _a.PutAsync($"/api/v1/assets/{Uri.EscapeDataString(key)}", File(Pictures.Png))).StatusCode);

    [Fact]
    public async Task An_image_over_the_size_limit_is_refused()
    {
        var huge = new byte[2 * 1024 * 1024 + 1];
        Pictures.Png.CopyTo(huge, 0);
        Assert.Equal((HttpStatusCode)422, (await _a.PutAsync($"/api/v1/assets/{NewKey()}", File(huge))).StatusCode);
    }

    [Fact]
    public async Task One_tenants_images_are_invisible_to_another()
    {
        string key = NewKey();
        await _a.PutAsync($"/api/v1/assets/{key}", File(Pictures.Png));

        Assert.Equal(HttpStatusCode.NotFound, (await _b.GetAsync($"/api/v1/assets/{key}")).StatusCode);
        Assert.DoesNotContain((await Json(await _b.GetAsync("/api/v1/assets")))["items"]!.AsArray(), item => item!["key"]!.GetValue<string>() == key);
        Assert.Equal(HttpStatusCode.Created, (await _b.PutAsync($"/api/v1/assets/{key}", File(Pictures.JpegHeader))).StatusCode);   // the key is free for tenant B

        // Tenant B's template with that key gets tenant B's image, never tenant A's.
        string templateKey = "t-" + key;
        await _b.PostAsync("/api/v1/templates", Body(TemplateWithImage(templateKey, key)));
        await _b.PostAsync($"/api/v1/templates/{templateKey}/publish", null);
        await _b.PostAsync("/api/v1/reports/render", Body($$"""{ "template": "{{templateKey}}", "format": "pdf", "data": {} }"""));
        Assert.Contains("src=\"data:image/jpeg;base64,", _factory.Renderer.LastHtml);
        Assert.DoesNotContain(Pictures.PngBase64, _factory.Renderer.LastHtml);
    }

    [Fact]
    public async Task A_template_warns_about_an_image_that_is_not_in_the_library_until_it_is_uploaded()
    {
        string assetKey = NewKey(), templateKey = "t-" + assetKey;

        var created = await Json(await _a.PostAsync("/api/v1/templates", Body(TemplateWithImage(templateKey, assetKey))));
        Assert.Contains($"'{assetKey}' is not in the asset library", created["warnings"]![0]!["message"]!.GetValue<string>());

        await _a.PutAsync($"/api/v1/assets/{assetKey}", File(Pictures.Png));

        var reloaded = await Json(await _a.GetAsync($"/api/v1/templates/{templateKey}"));
        Assert.Empty(reloaded["warnings"]!.AsArray());
    }

    [Fact]
    public async Task Render_embeds_library_images_and_counts_the_ones_it_could_not_show()
    {
        string assetKey = NewKey(), templateKey = "t-" + assetKey;
        await _a.PostAsync("/api/v1/templates", Body(TemplateWithImage(templateKey, assetKey)));
        await _a.PostAsync($"/api/v1/templates/{templateKey}/publish", null);
        var request = $$"""{ "template": "{{templateKey}}", "format": "pdf", "data": {} }""";

        // Before the upload the report still renders, with the image's place empty and a warning counted.
        var before = await _a.PostAsync("/api/v1/reports/render", Body(request));
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal("1", before.Headers.GetValues("X-Render-Warnings").Single());
        Assert.DoesNotContain("<img", _factory.Renderer.LastHtml);

        await _a.PutAsync($"/api/v1/assets/{assetKey}", File(Pictures.Png));

        var after = await _a.PostAsync("/api/v1/reports/render", Body(request));
        Assert.False(after.Headers.Contains("X-Render-Warnings"));
        Assert.Contains($"src=\"{Pictures.PngDataUri}\"", _factory.Renderer.LastHtml);
    }

    [Fact]
    public async Task Preview_shows_an_image_sent_inline_in_the_data()
    {
        string template = Samples.With(root =>
        {
            root["key"] = "t-" + NewKey();
            Samples.Elements(root).Add(JsonNode.Parse(Pictures.Photo));
            Samples.Elements(root).Add(JsonNode.Parse(Pictures.Line));
        });
        var body = Body($$"""{ "template": {{template}}, "data": { "employee": { "photo": "{{Pictures.PngDataUri}}" } }, "format": "html" }""");

        string html = await (await _a.PostAsync("/api/v1/reports/preview", body)).Content.ReadAsStringAsync();

        Assert.Contains($"src=\"{Pictures.PngDataUri}\"", html);
        Assert.Contains("class=\"ur-el ur-line\"", html);
    }
}
