using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ReportEngine;
using ReportTemplate;

namespace UniversalReporting.Tests;

public static class Pictures
{
    /// <summary>A real 4 x 3 pixel PNG.</summary>
    public const string PngBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAQAAAADCAIAAAA7ljmRAAAAEElEQVR42mOQt4qHIwacHAClVwihL0QooQAAAABJRU5ErkJggg==";
    public static readonly byte[] Png = Convert.FromBase64String(PngBase64);
    public const string PngDataUri = "data:image/png;base64," + PngBase64;

    /// <summary>The start of a JPEG file, as far as the frame header that holds its size (32 x 16).</summary>
    public static readonly byte[] JpegHeader =
    [
        0xFF, 0xD8,                                                                                           // start of image
        0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00,   // JFIF segment
        0xFF, 0xC0, 0x00, 0x11, 0x08, 0x00, 0x10, 0x00, 0x20, 0x03, 0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01,   // frame: height 16, width 32
        0xFF, 0xD9
    ];

    public const string Image = """{ "id": "logo", "type": "image", "x": 0, "y": 40, "width": 30, "height": 22.5, "source": { "kind": "asset", "value": "company-logo" } }""";
    public const string Photo = """{ "id": "photo", "type": "image", "x": 150, "y": 40, "width": 34, "height": 41, "source": { "kind": "field", "value": "employee.photo" }, "fit": "cover" }""";
    public const string Line = """{ "id": "rule", "type": "line", "x": 0, "y": 26, "length": 186, "direction": "horizontal", "stroke": { "width": 0.4, "color": "#1f3a5f" } }""";
}

public class ImageInspectorTests
{
    [Fact]
    public void A_png_is_recognised_with_its_size()
    {
        var info = ImageInspector.Inspect(Pictures.Png);
        Assert.Equal(new ImageInfo("image/png", 4, 3), info);
    }

    [Fact]
    public void A_jpeg_is_recognised_with_its_size()
    {
        var info = ImageInspector.Inspect(Pictures.JpegHeader);
        Assert.Equal(new ImageInfo("image/jpeg", 32, 16), info);
    }

    [Theory]
    [InlineData("GIF89a\u0001\u0000\u0001\u0000 and the rest of a gif file, long enough to be read")]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>")]
    [InlineData("<!DOCTYPE html><html><body>not an image at all</body></html>")]
    [InlineData("")]
    public void Anything_else_is_refused(string content) =>
        Assert.Null(ImageInspector.Inspect(Encoding.Latin1.GetBytes(content)));

    [Fact]
    public void A_file_is_judged_by_its_content_not_its_label()
    {
        var disguised = Encoding.ASCII.GetBytes("<script>alert(1)</script>").Concat(Pictures.Png).ToArray();
        Assert.Null(ImageInspector.Inspect(disguised));
    }

    [Fact]
    public void An_image_over_the_size_limit_is_refused()
    {
        var huge = new byte[ImageInspector.MaxBytes + 1];
        Pictures.Png.CopyTo(huge, 0);
        Assert.Null(ImageInspector.Inspect(huge));
    }

    [Fact]
    public void An_inline_image_is_decoded() =>
        Assert.Equal(Pictures.Png, ImageInspector.FromDataUri(Pictures.PngDataUri)!.Bytes);

    [Theory]
    [InlineData("https://example.com/photo.png")]
    [InlineData("file:///etc/passwd")]
    [InlineData("data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==")]
    [InlineData("data:image/svg+xml;base64,PHN2Zy8+")]
    [InlineData("data:image/png;base64,not-base64!")]
    [InlineData("data:image/png;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==")]   // labelled PNG, but the bytes are a script
    public void An_address_or_a_disguised_payload_is_never_accepted_as_an_inline_image(string value) =>
        Assert.Null(ImageInspector.FromDataUri(value));
}

public class ImageAndLineValidationTests
{
    static ValidationResult With(string elementJson, Action<JsonObject>? change = null) => TemplateValidator.Validate(Samples.With(root =>
    {
        var element = JsonNode.Parse(elementJson)!.AsObject();
        change?.Invoke(element);
        Samples.Elements(root).Add(element);
    }));

    [Fact]
    public void Image_and_line_elements_are_valid() =>
        Assert.True(TemplateValidator.Validate(Samples.With(root =>
        {
            Samples.Elements(root).Add(JsonNode.Parse(Pictures.Image));
            Samples.Elements(root).Add(JsonNode.Parse(Pictures.Photo));
            Samples.Elements(root).Add(JsonNode.Parse(Pictures.Line));
        })).IsValid);

    [Theory]
    [InlineData("Company Logo.png")]
    [InlineData("../secrets")]
    [InlineData("https://example.com/logo.png")]
    public void A_library_image_must_be_named_by_a_key(string value)
    {
        var result = With(Pictures.Image, image => image["source"]!["value"] = value);
        Assert.Contains(result.Errors, e => e.Path == "bands[0].elements[2].source.value" && e.Message.Contains("key of an image"));
    }

    [Theory]
    [InlineData("employee photo")]
    [InlineData("items[].photo")]
    [InlineData("{{employee.photo}}")]
    public void A_data_image_must_be_named_by_a_field_path(string value)
    {
        var result = With(Pictures.Photo, image => image["source"]!["value"] = value);
        Assert.Contains(result.Errors, e => e.Path == "bands[0].elements[2].source.value" && e.Message.Contains("field path"));
    }

    [Fact]
    public void An_image_source_of_an_unknown_kind_is_rejected() =>
        Assert.False(With(Pictures.Image, image => image["source"]!["kind"] = "url").IsValid);

    [Fact]
    public void A_line_needs_a_positive_length_and_a_known_direction()
    {
        Assert.False(With(Pictures.Line, line => line["length"] = 0).IsValid);
        Assert.False(With(Pictures.Line, line => line["direction"] = "diagonal").IsValid);
    }

    [Fact]
    public void A_line_past_the_printable_width_is_a_warning()
    {
        var result = With(Pictures.Line, line => line["length"] = 200);
        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w => w.Message.Contains("14 mm beyond the printable width"));
    }
}

public class ImageAndLineRenderingTests
{
    static readonly JsonElement NoData = JsonDocument.Parse("{}").RootElement;

    static Template Template(params string[] elements) => TemplateValidator.Validate(Samples.With(root =>
    {
        foreach (var element in elements) Samples.Elements(root).Add(JsonNode.Parse(element));
    })).Template ?? throw new InvalidOperationException("The sample template is not valid.");

    static readonly Dictionary<string, ImageData> Library = new() { ["company-logo"] = new ImageData("image/png", Pictures.Png) };

    [Fact]
    public void The_library_keys_a_template_uses_are_listed() =>
        Assert.Equal(["company-logo"], ReportHtml.AssetKeys(Template(Pictures.Image, Pictures.Photo, Pictures.Line)));

    [Fact]
    public void A_library_image_is_embedded_in_the_document()
    {
        var rendered = ReportHtml.Render(Template(Pictures.Image), NoData, Library);

        Assert.Empty(rendered.Warnings);
        Assert.Contains("<img class=\"ur-el ur-image ur-fit-contain\" data-el=\"logo\" style=\"left:0mm;top:40mm;width:30mm;height:22.5mm\" " +
                        $"src=\"{Pictures.PngDataUri}\" alt=\"\">", rendered.Html);
    }

    [Fact]
    public void A_missing_library_image_leaves_its_place_empty_and_says_so()
    {
        var rendered = ReportHtml.Render(Template(Pictures.Image), NoData, assets: null);

        Assert.DoesNotContain("<img", rendered.Html);
        var warning = Assert.Single(rendered.Warnings);
        Assert.Equal("bands[0].elements[2]", warning.Path);
        Assert.Contains("'company-logo' is not in the asset library", warning.Message);
    }

    [Fact]
    public void An_image_sent_inline_in_the_data_is_embedded()
    {
        var data = JsonDocument.Parse($$"""{ "employee": { "photo": "{{Pictures.PngDataUri}}" } }""").RootElement;

        var rendered = ReportHtml.Render(Template(Pictures.Photo), data);

        Assert.Empty(rendered.Warnings);
        Assert.Contains($"class=\"ur-el ur-image ur-fit-cover\" data-el=\"photo\"", rendered.Html);
        Assert.Contains($"src=\"{Pictures.PngDataUri}\"", rendered.Html);
    }

    [Theory]
    [InlineData("""{ "employee": { "photo": "https://example.com/photo.png" } }""", "not an inline PNG or JPEG")]
    [InlineData("""{ "employee": { "photo": "data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==" } }""", "not an inline PNG or JPEG")]
    [InlineData("""{ "employee": { "photo": "\"><script>alert(1)</script>" } }""", "not an inline PNG or JPEG")]
    [InlineData("""{ "employee": { } }""", "has no image at 'employee.photo'")]
    public void Data_that_is_not_an_inline_image_is_never_put_in_the_document(string json, string reason)
    {
        var rendered = ReportHtml.Render(Template(Pictures.Photo), JsonDocument.Parse(json).RootElement);

        Assert.DoesNotContain("<img", rendered.Html);
        Assert.DoesNotContain("example.com", rendered.Html);
        Assert.DoesNotContain("<script", rendered.Html);
        Assert.Contains(reason, Assert.Single(rendered.Warnings).Message);
    }

    [Fact]
    public void A_line_is_drawn_as_a_border_of_a_box_with_no_area()
    {
        string html = ReportHtml.Build(Template(Pictures.Line), NoData);
        Assert.Contains("<div class=\"ur-el ur-line\" data-el=\"rule\" style=\"left:0mm;top:26mm;width:186mm;height:0;border-top:0.4mm solid #1f3a5f\"></div>", html);
    }

    [Fact]
    public void Elements_are_written_in_template_order_so_later_ones_sit_on_top()
    {
        string html = ReportHtml.Render(Template(Pictures.Line, Pictures.Image), NoData, Library).Html;
        Assert.True(html.IndexOf("data-el=\"rule\"", StringComparison.Ordinal) < html.IndexOf("data-el=\"logo\"", StringComparison.Ordinal));
    }
}
