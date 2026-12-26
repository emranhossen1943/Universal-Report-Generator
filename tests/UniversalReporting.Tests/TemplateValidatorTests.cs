using System.Text.Json.Nodes;
using ReportTemplate;

namespace UniversalReporting.Tests;

public class TemplateValidatorTests
{
    static ValidationResult Validate(Action<JsonObject> change) => TemplateValidator.Validate(Samples.With(change));

    static void AssertError(ValidationResult result, string path, string messagePart)
    {
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Path == path && e.Message.Contains(messagePart, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_valid_template_passes_with_no_warnings()
    {
        var result = TemplateValidator.Validate(Samples.Valid);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Warnings);
        Assert.Equal("employee-salary", result.Template!.Key);
        Assert.IsType<TextElement>(result.Template.Bands[0].Elements[0]);
    }

    [Fact]
    public void Text_that_is_not_json_is_rejected() =>
        AssertError(TemplateValidator.Validate("{ not json"), "", "not valid JSON");

    [Fact]
    public void A_missing_required_property_is_named() =>
        AssertError(Validate(root => root.Remove("name")), "name", "'name' is required");

    [Fact]
    public void An_unknown_property_is_rejected() =>
        AssertError(Validate(root => root["script"] = "alert(1)"), "script", "'script' is not a known property");

    [Theory]
    [InlineData("Employee Salary")]
    [InlineData("employee_salary")]
    [InlineData("-employee")]
    public void A_key_must_be_a_lowercase_slug(string key) =>
        AssertError(Validate(root => root["key"] = key), "key", "expected format");

    [Fact]
    public void A_width_of_zero_is_rejected() =>
        AssertError(Validate(root => Samples.Element(root, 0)["width"] = 0), "bands[0].elements[0].width", "greater than 0");

    [Fact]
    public void An_overflow_mode_outside_the_list_is_rejected() =>
        AssertError(Validate(root => Samples.Element(root, 0)["overflow"] = "wrap"), "bands[0].elements[0].overflow", "clip, shrink, grow");

    [Fact]
    public void An_unknown_element_type_is_rejected() =>
        AssertError(Validate(root => Samples.Element(root, 0)["type"] = "chart"), "bands[0].elements[0]", "unknown 'type'");

    [Fact]
    public void Executable_content_has_nowhere_to_live() =>
        AssertError(Validate(root => Samples.Element(root, 0)["onRender"] = "fetch('http://x')"), "bands[0].elements[0].onRender", "not a known property");

    [Fact]
    public void A_newer_schema_version_is_refused_instead_of_guessed_at() =>
        AssertError(Validate(root => root["schemaVersion"] = "2.0"), "schemaVersion", "newer than this service understands");

    [Fact]
    public void Ids_must_be_unique_across_the_template() =>
        AssertError(Validate(root => Samples.Element(root, 1)["id"] = "title"), "bands[0].elements[1].id", "used more than once");

    [Fact]
    public void A_template_needs_a_body_band() =>
        AssertError(Validate(root => root["bands"]![0]!["type"] = "pageHeader"), "bands", "at least one body band");

    [Fact]
    public void Only_one_page_header_is_allowed()
    {
        var result = Validate(root =>
        {
            var bands = root["bands"]!.AsArray();
            bands.Add(JsonNode.Parse("""{ "id": "h1", "type": "pageHeader", "height": 10, "elements": [] }"""));
            bands.Add(JsonNode.Parse("""{ "id": "h2", "type": "pageHeader", "height": 10, "elements": [] }"""));
        });
        AssertError(result, "bands", "only one page header");
    }

    [Fact]
    public void A_custom_page_needs_its_dimensions() =>
        AssertError(Validate(root => root["page"]!["size"] = "Custom"), "page", "needs both 'width' and 'height'");

    [Fact]
    public void Margins_must_leave_a_printable_area() =>
        AssertError(Validate(root => { root["page"]!["margins"]!["left"] = 110; root["page"]!["margins"]!["right"] = 110; }), "page.margins", "no printable area");

    [Theory]
    [InlineData("Total {{sum(amount)}}", "not supported yet")]
    [InlineData("Empty {{}}", "is empty")]
    [InlineData("Open {{employee.name", "never closed")]
    [InlineData("Rows {{items[].amount}}", "only works inside a table")]
    public void A_placeholder_that_cannot_be_resolved_is_rejected(string text, string messagePart) =>
        AssertError(Validate(root => Samples.Element(root, 0)["text"] = text), "bands[0].elements[0].text", messagePart);

    [Theory]
    [InlineData("{{department}}")]
    [InlineData("{{ employee.name }}")]
    [InlineData("{{items[0].amount}}")]
    [InlineData("No placeholder at all, with a single { brace }")]
    public void Supported_placeholders_are_accepted(string text) =>
        Assert.True(Validate(root => Samples.Element(root, 0)["text"] = text).IsValid);

    [Fact]
    public void An_element_beyond_the_printable_width_is_a_warning_not_an_error()
    {
        var result = Validate(root => Samples.Element(root, 0)["width"] = 190);

        Assert.True(result.IsValid);
        var warning = Assert.Single(result.Warnings);
        Assert.Equal("bands[0].elements[0]", warning.Path);
        Assert.Contains("4 mm beyond the printable width", warning.Message);
    }

    [Fact]
    public void An_element_below_its_band_is_a_warning() =>
        Assert.Contains(Validate(root => Samples.Element(root, 1)["y"] = 118).Warnings, w => w.Message.Contains("6 mm below its band"));

    [Fact]
    public void Elements_that_are_not_rendered_yet_are_still_valid_to_save()
    {
        var result = Validate(root =>
        {
            var elements = Samples.Elements(root);
            elements.Add(JsonNode.Parse("""{ "id": "logo", "type": "image", "x": 0, "y": 40, "width": 20, "height": 20, "source": { "kind": "asset", "value": "logo" } }"""));
            elements.Add(JsonNode.Parse("""{ "id": "rule", "type": "line", "x": 0, "y": 62, "length": 186, "direction": "horizontal", "stroke": { "width": 0.3, "color": "#333333" } }"""));
            elements.Add(JsonNode.Parse("""{ "id": "box", "type": "rectangle", "x": 0, "y": 64, "width": 40, "height": 10, "fill": "#eeeeee" }"""));
            elements.Add(JsonNode.Parse("""
                { "id": "attendance", "type": "table", "x": 0, "y": 80, "width": 186, "data": "items",
                  "columns": [
                    { "id": "c1", "kind": "value", "header": "Name", "value": "{{name}}", "width": 40 },
                    { "id": "c2", "kind": "pivot", "over": "days", "header": "{{key}}", "value": "{{value}}", "width": 6, "total": "count" }
                  ],
                  "groups": [ { "field": "region", "header": "Region: {{region}}", "subtotal": true } ],
                  "grandTotal": true }
                """));
        });

        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => $"{e.Path}: {e.Message}")));
        Assert.Equal(6, result.Template!.Bands[0].Elements.Count);
        Assert.IsType<TableElement>(result.Template.Bands[0].Elements[5]);
    }

    [Fact]
    public void A_table_column_of_an_unknown_kind_is_rejected()
    {
        var result = Validate(root => Samples.Elements(root).Add(JsonNode.Parse("""
            { "id": "t", "type": "table", "x": 0, "y": 80, "width": 186, "data": "items",
              "columns": [ { "id": "c1", "kind": "formula", "header": "Name", "value": "{{name}}", "width": 40 } ] }
            """)));
        Assert.False(result.IsValid);
    }
}
