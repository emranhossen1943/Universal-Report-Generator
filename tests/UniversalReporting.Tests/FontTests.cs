using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ReportEngine;
using ReportRenderers.Pdf;
using ReportTemplate;

namespace UniversalReporting.Tests;

public class FontRegistryTests
{
    static readonly JsonElement Data = JsonDocument.Parse("""{ "department": "Finance", "employee": { "name": "আয়েশা রহমান" } }""").RootElement;

    static Template WithFont(string family, Action<JsonObject>? change = null) => TemplateValidator.Validate(Samples.With(root =>
    {
        Samples.Element(root, 1)["style"] = new JsonObject { ["fontFamily"] = family };
        change?.Invoke(root);
    })).Template!;

    [Theory]
    [InlineData(new byte[] { 0x77, 0x4F, 0x46, 0x32, 0, 1, 0, 0, 0, 0, 0, 0 }, "woff2")]
    [InlineData(new byte[] { 0x77, 0x4F, 0x46, 0x46, 0, 1, 0, 0, 0, 0, 0, 0 }, "woff")]
    [InlineData(new byte[] { 0x4F, 0x54, 0x54, 0x4F, 0, 1, 0, 0, 0, 0, 0, 0 }, "otf")]
    [InlineData(new byte[] { 0, 1, 0, 0, 0, 12, 0, 0, 0, 0, 0, 0 }, "ttf")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 }, null)]   // a PNG
    [InlineData(new byte[] { 0x3C, 0x73, 0x76, 0x67, 0x3E, 0, 0, 0, 0, 0, 0, 0 }, null)]             // "<svg>"
    [InlineData(new byte[] { 0, 1, 0, 0 }, null)]                                                    // too short to be a font
    public void A_font_is_known_by_its_first_bytes_not_by_its_name(byte[] bytes, string? expected) =>
        Assert.Equal(expected, FontFile.FormatOf(bytes));

    [Fact]
    public void A_document_carries_only_the_fonts_it_uses()
    {
        string plain = ReportHtml.Build(TemplateValidator.Validate(Samples.Valid).Template!, Data);
        Assert.Contains("font-family:'Noto Sans';", plain);
        Assert.DoesNotContain("@font-face{font-family:'Noto Sans Bengali'", plain);

        string bengali = ReportHtml.Build(WithFont("Noto Sans Bengali"), Data);
        Assert.Contains("@font-face{font-family:'Noto Sans Bengali';font-style:normal;font-weight:400;", bengali);
        Assert.Contains("@font-face{font-family:'Noto Sans';", bengali);   // the title is still in the default font
        Assert.Contains(">আয়েশা রহমান</div>", bengali);
    }

    [Fact]
    public void The_bengali_family_covers_bengali_script_and_the_latin_letters_and_digits_that_go_with_it()
    {
        var faces = FontRegistry.Faces.Where(f => f.Family == "Noto Sans Bengali").ToList();
        Assert.Equal(4, faces.Count);
        Assert.Contains(faces, f => f.UnicodeRange.Contains("U+0980-09FE") && f.Weight == 400);
        Assert.Contains(faces, f => f.UnicodeRange.Contains("U+0000-00FF") && f.Weight == 700);
        Assert.All(faces, f => Assert.True(FontRegistry.Read(f.File)!.Length > 5000));
    }

    [Fact]
    public void A_font_the_tenant_uploaded_is_embedded_when_the_template_uses_it()
    {
        var uploaded = new FontFile("Corporate Serif", 700, true, "ttf", [0, 1, 0, 0, 9, 9, 9, 9, 9, 9, 9, 9]);
        var rendered = ReportHtml.Render(WithFont("Corporate Serif"), Data, fonts: [uploaded, new FontFile("Unused", 400, false, "woff2", [1, 2, 3])]);

        Assert.Contains("@font-face{font-family:'Corporate Serif';font-style:italic;font-weight:700;font-display:block;src:url(data:font/ttf;base64,AAEAAAkJCQkJCQkJ) format('truetype')}", rendered.Html);
        Assert.DoesNotContain("'Unused'", rendered.Html);
        Assert.Empty(rendered.Warnings);
    }

    [Fact]
    public void A_font_that_is_neither_built_in_nor_uploaded_gives_a_warning_and_the_report_still_renders()
    {
        var rendered = ReportHtml.Render(WithFont("SutonnyMJ", root => root["defaultStyle"] = new JsonObject { ["fontFamily"] = "Missing Sans" }), Data);

        Assert.Contains(">Salary report: Finance</div>", rendered.Html);
        Assert.Equal(
            ["The font 'Missing Sans' is not built in and has not been uploaded, so text set in it is printed in another font.",
             "The font 'SutonnyMJ' is not built in and has not been uploaded, so text set in it is printed in another font."],
            rendered.Warnings.Select(w => w.Message).ToArray());
    }

    [Fact]
    public void The_fonts_of_a_template_include_its_default_its_texts_and_its_tables()
    {
        var template = TemplateValidator.Validate(Samples.With(root =>
        {
            root["defaultStyle"] = new JsonObject { ["fontFamily"] = "Base" };
            Samples.Element(root, 0)["style"]!["fontFamily"] = "Title";
            var table = JsonNode.Parse(Tables.Items)!.AsObject();
            table["headerStyle"] = new JsonObject { ["fontFamily"] = "Head" };
            table["bodyStyle"] = new JsonObject { ["fontFamily"] = "Rows" };
            Samples.Elements(root).Add(table);
        })).Template!;
        Assert.Equal(new[] { "Base", "Head", "Rows", "Title" }, ReportHtml.FontFamilies(template).Order().ToArray());
    }

    [ChromeFact]
    public async Task Bengali_text_is_printed_with_the_bengali_font_embedded_in_the_pdf()
    {
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());
        var pdf = await renderer.RenderAsync(ReportHtml.Build(WithFont("Noto Sans Bengali"), Data), CancellationToken.None);

        string raw = Encoding.Latin1.GetString(pdf);
        Assert.Contains("NotoSansBengali", raw);   // the font travels inside the file: it prints the same on a machine without it
        Assert.Contains("NotoSans-Bold", raw);     // the title, in the default font
    }

    [ChromeFact]
    public async Task An_uploaded_font_is_used_and_embedded_in_the_pdf()
    {
        // A real font file stands in for the tenant's own: the bold Bengali face, uploaded under another name.
        byte[] file = FontRegistry.Read("noto-sans-bengali-bengali-700-normal.woff2")!;
        var fonts = new[] { new FontFile("Tenant Bangla", 400, false, "woff2", file) };
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());

        var pdf = await renderer.RenderAsync(ReportHtml.Render(WithFont("Tenant Bangla"), Data, fonts: fonts).Html, CancellationToken.None);

        Assert.Contains("NotoSansBengali-Bold", Encoding.Latin1.GetString(pdf));
    }
}

public class FontApiTests : IClassFixture<ApiFactory>
{
    readonly ApiFactory _factory;
    readonly HttpClient _a;
    readonly HttpClient _b;

    public FontApiTests(ApiFactory factory)
    {
        _factory = factory;
        _a = factory.Client(ApiFactory.TenantAKey);
        _b = factory.Client(ApiFactory.TenantBKey);
    }

    static readonly byte[] TrueType = [0, 1, 0, 0, 0, 12, 0, 128, 0, 3, 0, 64, 1, 2, 3, 4];
    static ByteArrayContent File(byte[] bytes) => new(bytes);
    static async Task<JsonNode> Json(HttpResponseMessage response) => JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    static string NewFamily() => "Corporate " + Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public async Task An_uploaded_font_joins_the_built_in_ones_and_is_served_back_as_it_was_sent()
    {
        string family = NewFamily();
        var response = await _a.PutAsync($"/api/v1/fonts/{Uri.EscapeDataString(family)}?weight=700&italic=true&name=corporate-bold-italic.ttf", File(TrueType));
        var created = await Json(response);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal((family, 700, "italic", "uploaded"), (created["family"]!.GetValue<string>(), created["weight"]!.GetValue<int>(), created["style"]!.GetValue<string>(), created["source"]!.GetValue<string>()));

        var list = (await Json(await _a.GetAsync("/api/v1/fonts")))["items"]!.AsArray();
        Assert.Contains(list, f => f!["family"]!.GetValue<string>() == "Noto Sans" && f["source"]!.GetValue<string>() == "built-in");
        Assert.Contains(list, f => f!["family"]!.GetValue<string>() == "Noto Sans Bengali");
        Assert.Contains(list, f => f!["family"]!.GetValue<string>() == family);

        var file = await _a.GetAsync($"/api/v1/fonts/{created["file"]!.GetValue<string>()}");
        Assert.Equal("font/ttf", file.Content.Headers.ContentType!.MediaType);
        Assert.Equal(TrueType, await file.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task A_font_is_never_replaced_and_another_face_of_the_family_can_be_added()
    {
        string family = NewFamily();
        Assert.Equal(HttpStatusCode.Created, (await _a.PutAsync($"/api/v1/fonts/{Uri.EscapeDataString(family)}", File(TrueType))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _a.PutAsync($"/api/v1/fonts/{Uri.EscapeDataString(family)}", File(TrueType))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await _a.PutAsync($"/api/v1/fonts/{Uri.EscapeDataString(family)}?weight=700", File(TrueType))).StatusCode);
    }

    [Theory]
    [InlineData("Noto Sans", "", "built-in font")]
    [InlineData("noto sans bengali", "", "built-in font")]
    [InlineData("Bad'Name", "", "letters, digits")]
    [InlineData("Fine Name", "?weight=500", "400 for the regular")]
    public async Task A_font_that_cannot_be_taken_is_refused_with_the_reason(string family, string query, string reason)
    {
        var response = await _a.PutAsync($"/api/v1/fonts/{Uri.EscapeDataString(family)}{query}", File(TrueType));
        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.Contains(reason, (await Json(response))["errors"]![0]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_file_that_is_not_a_font_is_refused_whatever_it_is_called()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52];
        var response = await _a.PutAsync($"/api/v1/fonts/{Uri.EscapeDataString(NewFamily())}?name=really-a-font.ttf", File(png));
        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.Contains("TrueType, OpenType, WOFF or WOFF2", (await Json(response))["errors"]![0]!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task One_tenants_fonts_are_not_seen_or_served_to_another()
    {
        string family = NewFamily();
        var created = await Json(await _a.PutAsync($"/api/v1/fonts/{Uri.EscapeDataString(family)}", File(TrueType)));

        Assert.DoesNotContain((await Json(await _b.GetAsync("/api/v1/fonts")))["items"]!.AsArray(), f => f!["family"]!.GetValue<string>() == family);
        Assert.Equal(HttpStatusCode.NotFound, (await _b.GetAsync($"/api/v1/fonts/{created["file"]!.GetValue<string>()}")).StatusCode);
        Assert.DoesNotContain(family, await (await _b.GetAsync("/api/v1/designer/stylesheet")).Content.ReadAsStringAsync());
        // The other tenant may use the same family name for a font of its own.
        Assert.Equal(HttpStatusCode.Created, (await _b.PutAsync($"/api/v1/fonts/{Uri.EscapeDataString(family)}", File(TrueType))).StatusCode);
    }

    [Fact]
    public async Task The_designer_and_the_renderer_both_get_the_uploaded_font()
    {
        string family = NewFamily();
        var created = await Json(await _a.PutAsync($"/api/v1/fonts/{Uri.EscapeDataString(family)}", File(TrueType)));

        // The designer's stylesheet loads it from the address the designer asked for.
        string css = await (await _a.GetAsync("/api/v1/designer/stylesheet?fontBase=/api/reporting/fonts")).Content.ReadAsStringAsync();
        Assert.Contains($"@font-face{{font-family:'{family}';font-style:normal;font-weight:400;font-display:block;src:url(/api/reporting/fonts/{created["file"]!.GetValue<string>()}) format('truetype')}}", css);

        // A render of a template set in it embeds the font, and gives no warning.
        string template = Samples.With(root => root["defaultStyle"] = new JsonObject { ["fontFamily"] = family });
        var preview = await _a.PostAsync("/api/v1/reports/preview", new StringContent($$"""{ "template": {{template}}, "format": "html" }""", Encoding.UTF8, "application/json"));
        string html = await preview.Content.ReadAsStringAsync();
        Assert.Contains($"@font-face{{font-family:'{family}';", html);
        Assert.Contains("src:url(data:font/ttf;base64,", html);
        Assert.False(preview.Headers.Contains("X-Render-Warnings"));

        // The same template for a tenant that has not uploaded it renders with a warning.
        var other = await _b.PostAsync("/api/v1/reports/preview", new StringContent($$"""{ "template": {{template}}, "format": "html" }""", Encoding.UTF8, "application/json"));
        Assert.Equal("1", other.Headers.GetValues("X-Render-Warnings").Single());
    }
}
