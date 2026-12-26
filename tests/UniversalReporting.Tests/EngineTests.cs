using System.Text.Json;
using System.Text.Json.Nodes;
using ReportEngine;
using ReportTemplate;

namespace UniversalReporting.Tests;

public class EngineTests
{
    static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    static Template Template(Action<JsonObject>? change = null) =>
        TemplateValidator.Validate(change is null ? Samples.Valid : Samples.With(change)).Template
        ?? throw new InvalidOperationException("The sample template is not valid.");

    static readonly JsonElement Data = Json("""
        { "department": "Engineering", "employee": { "name": "Example Employee", "active": true },
          "items": [ { "amount": 50000 }, { "amount": 1234.5 } ], "empty": null }
        """);

    // ------------------------------------------------------------------ data binding

    [Theory]
    [InlineData("department", "Engineering")]
    [InlineData("employee.name", "Example Employee")]
    [InlineData("employee.active", "true")]
    [InlineData("items[0].amount", "50000")]
    [InlineData("items[1].amount", "1234.5")]
    public void A_path_resolves_to_its_value(string path, string expected) =>
        Assert.Equal(expected, DataBinder.Resolve(Data, path));

    [Theory]
    [InlineData("missing")]
    [InlineData("employee.missing")]
    [InlineData("items[9].amount")]
    [InlineData("department.name")]
    [InlineData("empty")]
    [InlineData("employee")]
    public void A_path_with_no_printable_value_gives_empty_text(string path) =>
        Assert.Equal("", DataBinder.Resolve(Data, path));

    // ------------------------------------------------------------------ HTML

    [Fact]
    public void The_page_rule_carries_the_size_and_margins_in_millimetres()
    {
        string html = ReportHtml.Build(Template(), Data);

        Assert.Contains("@page{size:210mm 297mm;margin:15mm 12mm 15mm 12mm}", html);
        Assert.Contains("body{width:186mm}", html);
    }

    [Fact]
    public void Landscape_turns_the_page()
    {
        string html = ReportHtml.Build(Template(root => root["page"]!["orientation"] = "landscape"), Data);
        Assert.Contains("@page{size:297mm 210mm;", html);
    }

    [Fact]
    public void A_custom_page_uses_its_own_dimensions()
    {
        string html = ReportHtml.Build(Template(root =>
        {
            root["page"]!["size"] = "Custom"; root["page"]!["width"] = 215.9; root["page"]!["height"] = 355.6;
        }), Data);
        Assert.Contains("@page{size:215.9mm 355.6mm;", html);
    }

    [Fact]
    public void Elements_are_placed_at_their_coordinates_with_values_bound()
    {
        string html = ReportHtml.Build(Template(), Data);

        Assert.Contains("left:0mm;top:4mm;width:186mm;height:12mm;", html);
        Assert.Contains(">Salary report: Engineering</div>", html);
        Assert.Contains("left:10mm;top:30mm;width:100mm;height:8mm;", html);
        Assert.Contains(">Example Employee</div>", html);
    }

    [Fact]
    public void Values_from_data_are_never_treated_as_markup()
    {
        var hostile = Json("""{ "department": "<script>alert(1)</script><img src=x onerror=y>", "employee": { "name": "A & B" } }""");

        string html = ReportHtml.Build(Template(), hostile);

        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("A &amp; B", html);
    }

    [Fact]
    public void Markup_typed_into_a_template_text_is_printed_as_text()
    {
        string html = ReportHtml.Build(Template(root => Samples.Element(root, 0)["text"] = "<b>Bold?</b>"), Data);
        Assert.Contains("&lt;b&gt;Bold?&lt;/b&gt;", html);
    }

    [Fact]
    public void The_fonts_are_embedded_so_the_document_needs_no_other_file()
    {
        string html = ReportHtml.Build(Template(), Data);

        Assert.Contains("@font-face{font-family:'Noto Sans'", html);
        Assert.Contains("src:url(data:font/woff2;base64,", html);
        Assert.DoesNotContain("http://", html);
        Assert.DoesNotContain("https://", html);
    }

    [Fact]
    public void Features_that_are_not_rendered_yet_are_refused_by_name()
    {
        var template = Template(root =>
        {
            Samples.Element(root, 0)["overflow"] = "shrink";
        });

        var ex = Assert.Throws<NotSupportedYetException>(() => ReportHtml.Build(template, Data));

        Assert.Equal(
            ["bands[0].elements[0].overflow"],
            ex.Features.Select(f => f.Path).ToArray());
        Assert.Equal("Shrinking text to fit is not rendered yet. Use clip or grow.", ex.Features[0].Message);
    }

    // ------------------------------------------------------------------ canvas parity

    public static IEnumerable<object[]> ParityCases() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "style-parity.json")))!["cases"]!.AsArray()
            .Select(c => new object[] { c!["name"]!.GetValue<string>(), c.ToJsonString() });

    /// <summary>The designer runs the same cases against its TypeScript mapping (elementCss.test.ts).</summary>
    [Theory]
    [MemberData(nameof(ParityCases))]
    public void An_element_becomes_the_css_the_shared_fixture_expects(string name, string caseJson)
    {
        var testCase = JsonNode.Parse(caseJson)!;
        var template = Template(root =>
        {
            if (testCase["defaultStyle"] is JsonObject style) root["defaultStyle"] = style.DeepClone();
            var elements = Samples.Elements(root);
            elements.Clear();
            elements.Add(testCase["element"]!.DeepClone());
        });
        var element = template.Bands[0].Elements[0];

        Assert.True(testCase["classes"]!.GetValue<string>() == ElementCss.Classes(element, template), name);
        Assert.Equal(testCase["style"]!.GetValue<string>(), ElementCss.Declarations(element, template));
    }

    [Fact]
    public void Every_registered_font_file_can_be_read()
    {
        Assert.NotEmpty(FontRegistry.Faces);
        foreach (var face in FontRegistry.Faces)
        {
            var bytes = FontRegistry.Read(face.File);
            Assert.NotNull(bytes);
            Assert.Equal("wOF2", System.Text.Encoding.ASCII.GetString(bytes!, 0, 4));
        }
        Assert.Null(FontRegistry.Read("../appsettings.json"));
        Assert.Null(FontRegistry.Read("unknown.woff2"));
    }
}
