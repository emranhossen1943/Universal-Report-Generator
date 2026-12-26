using System.Text.Json;
using System.Text.Json.Nodes;
using ReportEngine;
using ReportRenderers.Pdf;
using ReportTemplate;
using UglyToad.PdfPig;

namespace UniversalReporting.Tests;

/// <summary>Templates with a 20 mm page header and a 12 mm page footer around the sample body.</summary>
public static class Bands
{
    public const string Header = """
        { "id": "header", "type": "pageHeader", "height": 20, "elements": [
            { "id": "h-title", "type": "text", "x": 0, "y": 2, "width": 120, "height": 8, "text": "HDR {{department}}" },
            { "id": "h-rule", "type": "line", "x": 0, "y": 18, "length": 186, "direction": "horizontal" } ] }
        """;

    public const string Footer = """
        { "id": "footer", "type": "pageFooter", "height": 12, "elements": [
            { "id": "f-note", "type": "text", "x": 0, "y": 3, "width": 100, "height": 6, "text": "FTR note" },
            { "id": "f-page", "type": "text", "x": 120, "y": 3, "width": 66, "height": 6, "text": "Page {{page}} of {{pages}}",
              "style": { "align": "right", "fontWeight": "bold" } } ] }
        """;

    /// <summary>The sample template with the given bands before and after its body.</summary>
    public static string Json(string? header = Header, string? footer = Footer, Action<JsonObject>? change = null) => Samples.With(root =>
    {
        var bands = root["bands"]!.AsArray();
        if (header is not null) bands.Insert(0, JsonNode.Parse(header));
        if (footer is not null) bands.Add(JsonNode.Parse(footer));
        change?.Invoke(root);
    });

    public static Template Template(string? header = Header, string? footer = Footer, Action<JsonObject>? change = null) =>
        TemplateValidator.Validate(Json(header, footer, change)).Template ?? throw new InvalidOperationException("The template is not valid.");
}

public class HeaderFooterValidationTests
{
    static ValidationResult Validate(string? header = Bands.Header, string? footer = Bands.Footer, Action<JsonObject>? change = null) =>
        TemplateValidator.Validate(Bands.Json(header, footer, change));

    [Fact]
    public void A_template_with_a_header_and_a_footer_is_valid()
    {
        var result = Validate();
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Message)));
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void The_header_must_come_first_and_the_footer_last()
    {
        var result = Validate(change: root =>
        {
            var bands = root["bands"]!.AsArray();
            var header = bands[0]!; bands.RemoveAt(0); bands.Add(header);   // header moved to the end, after the footer
        });
        Assert.Contains(result.Errors, e => e.Message == "The page header must be the first band.");
        Assert.Contains(result.Errors, e => e.Message == "The page footer must be the last band.");
    }

    [Fact]
    public void The_header_and_footer_must_leave_room_for_the_body()
    {
        var result = Validate(change: root => { root["bands"]![0]!["height"] = 200; root["bands"]![2]!["height"] = 60; });
        Assert.Contains(result.Errors, e => e.Path == "bands" && e.Message.Contains("260 mm of a 267 mm page"));
    }

    [Theory]
    [InlineData(true, 240, "240 mm tall, but a page has 235 mm")]   // 267 printable, less 20 header and 12 footer
    [InlineData(false, 300, "300 mm tall, but a page has 267 mm")]
    public void A_body_band_must_fit_on_one_page(bool withBands, double height, string expected)
    {
        var result = withBands
            ? Validate(change: root => root["bands"]![1]!["height"] = height)
            : Validate(header: null, footer: null, change: root => root["bands"]![0]!["height"] = height);
        Assert.Contains(result.Errors, e => e.Path == $"bands[{(withBands ? 1 : 0)}].height" && e.Message.Contains(expected));
    }

    [Fact]
    public void A_body_band_may_fill_the_page_exactly() =>
        Assert.True(Validate(change: root => root["bands"]![1]!["height"] = 235).IsValid);

    [Fact]
    public void A_band_holds_one_text_with_page_numbers()
    {
        var result = Validate(change: root => root["bands"]![2]!["elements"]!.AsArray().Add(JsonNode.Parse(
            """{ "id": "f-page-2", "type": "text", "x": 60, "y": 3, "width": 40, "height": 6, "text": "{{page}}" }""")));
        Assert.Contains(result.Errors, e => e.Path == "bands[2].elements[2].text" && e.Message.Contains("one text with page numbers"));
    }

    [Fact]
    public void A_header_and_a_footer_can_each_number_the_pages() =>
        Assert.True(Validate(change: root => root["bands"]![0]!["elements"]![0]!["text"] = "Sheet {{page}}").IsValid);

    [Fact]
    public void A_table_cannot_sit_in_a_header_or_footer()
    {
        var result = Validate(change: root => root["bands"]![0]!["elements"]!.AsArray().Add(JsonNode.Parse(
            """{ "id": "t", "type": "table", "x": 0, "y": 0, "width": 186, "data": "items", "columns": [ { "id": "c", "kind": "value", "header": "A", "value": "{{a}}", "width": 40 } ] }""")));
        Assert.Contains(result.Errors, e => e.Path == "bands[0].elements[2]" && e.Message.Contains("belongs in a body band"));
    }

    [Theory]
    [InlineData("x';background:url(http://example.invalid/)")]
    [InlineData("Noto Sans}@import 'http://example.invalid/x.css';")]
    [InlineData("</style><script>alert(1)</script>")]
    public void A_font_family_is_a_plain_name_and_cannot_carry_css(string family)
    {
        var result = TemplateValidator.Validate(Samples.With(root => root["defaultStyle"] = new JsonObject { ["fontFamily"] = family }));
        Assert.Contains(result.Errors, e => e.Path == "defaultStyle.fontFamily");
    }
}

public class HeaderFooterRenderingTests
{
    static readonly JsonElement Data = JsonDocument.Parse("""{ "department": "Finance" }""").RootElement;

    [Fact]
    public void A_template_without_bands_around_the_body_is_rendered_as_before()
    {
        string html = ReportHtml.Build(Bands.Template(header: null, footer: null), Data);
        Assert.DoesNotContain("<table", html);
        Assert.DoesNotContain("class=\"ur-band ur-repeat\"", html);
        Assert.DoesNotContain("@top-left", html);
        Assert.DoesNotContain("@bottom-left", html);
    }

    [Fact]
    public void The_header_and_footer_are_fixed_to_the_page_and_space_is_kept_for_them_on_every_page()
    {
        string html = ReportHtml.Build(Bands.Template(), Data);

        Assert.Contains("<div class=\"ur-band ur-repeat\" style=\"top:0;height:20mm\" data-band=\"header\">", html);
        Assert.Contains("<div class=\"ur-band ur-repeat\" style=\"bottom:0;height:12mm\" data-band=\"footer\">", html);
        Assert.Contains("<thead><tr><td><div style=\"height:20mm\"></div></td></tr></thead>", html);
        Assert.Contains("<tfoot><tr><td><div style=\"height:12mm\"></div></td></tr></tfoot>", html);

        // The body sits inside the frame, after the reserved space.
        int body = html.IndexOf("data-band=\"body\"", StringComparison.Ordinal);
        Assert.True(html.IndexOf("<tbody>", StringComparison.Ordinal) < body && body < html.IndexOf("</tbody>", StringComparison.Ordinal));
    }

    [Fact]
    public void Header_and_footer_elements_are_bound_and_placed_like_any_other()
    {
        string html = ReportHtml.Build(Bands.Template(), Data);
        Assert.Contains(">HDR Finance</div>", html);
        Assert.Contains("data-el=\"h-rule\" style=\"left:0mm;top:18mm;width:186mm;height:0;border-top:0.3mm solid #111111\"", html);
        Assert.Contains(">FTR note</div>", html);
    }

    [Fact]
    public void The_text_with_page_numbers_is_printed_by_the_page_exactly_where_its_element_sits()
    {
        string html = ReportHtml.Build(Bands.Template(), Data);

        // Footer 12 mm, bottom margin 15 mm; element at x 120, y 3, 66 x 6 mm: the box is pulled up over the band,
        // then padded 3 mm from its top, 120 mm from the left, and 12 + 15 - 3 - 6 = 18 mm from the bottom.
        Assert.Contains("@bottom-left{content:\"Page \" counter(page) \" of \" counter(pages);margin-top:-12mm;padding:3mm 0mm 18mm 120mm;" +
                        "font-family:'Noto Sans';font-size:10pt;font-weight:700;font-style:normal;text-decoration:none;color:#111111;" +
                        "text-align:right;vertical-align:top;line-height:1.3;white-space:pre-wrap;overflow-wrap:break-word}", html);
        Assert.DoesNotContain("data-el=\"f-page\"", html);   // not printed a second time as an ordinary element
        // The bold face is used nowhere else in this document, so it is loaded on purpose before printing.
        Assert.Contains("<div class=\"ur-preload\" aria-hidden=\"true\"><span style=\"font-family:'Noto Sans';font-weight:700;font-style:normal\">.</span></div>", html);
    }

    [Fact]
    public void A_header_text_with_page_numbers_is_placed_below_the_top_margin()
    {
        var template = Bands.Template(change: root =>
        {
            var title = root["bands"]![0]!["elements"]![0]!.AsObject();
            title["text"] = "{{department}}, sheet {{page}}";
            title["x"] = 0; title["y"] = 10; title["width"] = 50; title["height"] = 8;
            title["style"] = new JsonObject { ["align"] = "center", ["verticalAlign"] = "middle" };
        });

        string html = ReportHtml.Build(template, Data);

        // Top margin 15 mm, header 20 mm: 15 + 10 from the top, 186 - 50 from the right, 20 - 10 - 8 from the bottom.
        Assert.Contains("@top-left{content:\"Finance\" \", sheet \" counter(page);margin-bottom:-20mm;padding:25mm 136mm 2mm 0mm;", html);
        Assert.Contains("text-align:center;vertical-align:middle;", html);
    }

    [Theory]
    [InlineData("plain", "\"plain\"")]
    [InlineData("say \"hi\" \\ bye", "\"say \\\"hi\\\" \\\\ bye\"")]
    [InlineData("a\nb", "\"a\\A b\"")]
    [InlineData("</style><script>", "\"\\3C /style\\3E \\3C script\\3E \"")]
    public void A_value_becomes_a_css_string_that_cannot_end_the_stylesheet(string value, string expected) =>
        Assert.Equal(expected, ReportHtml.CssString(value));

    [Fact]
    public void Data_printed_beside_a_page_number_cannot_break_out_of_the_stylesheet()
    {
        var template = Bands.Template(change: root => root["bands"]![2]!["elements"]![1]!["text"] = "{{department}} {{page}}");
        var hostile = JsonDocument.Parse("""{ "department": "\"}</style><script>alert(1)</script><style>@page{" }""").RootElement;

        string html = ReportHtml.Build(template, hostile);

        Assert.DoesNotContain("<script", html);
        Assert.Equal(1, html.Split("</style>").Length - 1);   // the stylesheet ends once, where the engine ends it
    }

    const double Mm = 72 / 25.4;

    /// <summary>A body band of the given height holding one marker text, 8 mm tall, at the given y.</summary>
    static JsonNode MarkedBand(string id, double height, double y) => JsonNode.Parse($$"""
        { "id": "{{id}}", "type": "body", "height": {{height.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "elements": [
            { "id": "{{id}}-mark", "type": "text", "x": 0, "y": {{y.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "width": 100, "height": 8, "text": "BODY-{{id}}" } ] }
        """)!;

    /// <summary>The sample template with its body replaced by the given bands, between the header and the footer.</summary>
    static Template WithBodies(bool repeating, params JsonNode[] bodies) =>
        Bands.Template(repeating ? Bands.Header : null, repeating ? Bands.Footer : null, root =>
        {
            var bands = root["bands"]!.AsArray();
            int at = repeating ? 1 : 0;
            bands.RemoveAt(at);
            foreach (var body in bodies.Reverse()) bands.Insert(at, body);
        });

    /// <summary>Where the top of a word is on a page, in mm from the top of the sheet. PDF coordinates start at the bottom.</summary>
    static double Top(UglyToad.PdfPig.Content.Page page, string word) =>
        (page.Height - page.GetWords().First(w => w.Text == word).BoundingBox.Top) / Mm;

    [ChromeFact]
    public async Task A_three_page_report_carries_its_header_footer_and_page_numbers_on_every_page()
    {
        // One page holds 267 - 20 - 12 = 235 mm of body. Two full bands and a shorter one make three pages.
        var template = WithBodies(true, MarkedBand("one", 235, 5), MarkedBand("two", 235, 100), MarkedBand("three", 100, 60));
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());

        var pdf = await renderer.RenderAsync(ReportHtml.Build(template, Data), CancellationToken.None);

        using var document = PdfDocument.Open(pdf);
        Assert.Equal(3, document.NumberOfPages);
        for (int number = 1; number <= 3; number++)
        {
            var page = document.GetPage(number);
            var words = page.GetWords().ToList();
            string text = string.Join(" ", words.Select(w => w.Text));
            Assert.Contains("HDR Finance", text);
            Assert.Contains("FTR note", text);
            Assert.Contains($"Page {number} of 3", text);

            Assert.InRange(Top(page, "HDR"), 15 + 2 - 1, 15 + 2 + 3);                       // header: 2 mm below the top margin
            Assert.InRange(Top(page, "FTR"), 297 - 15 - 12 + 3 - 1, 297 - 15 - 12 + 3 + 3); // footer: 3 mm into the band
            Assert.InRange(Top(page, "Page"), 297 - 15 - 12 + 3 - 1, 297 - 15 - 12 + 3 + 3);

            // The right-aligned page number ends at the right margin.
            double right = words.Where(w => w.Text == "3").Max(w => w.BoundingBox.Right) / Mm;
            Assert.InRange(right, 198 - 1, 198 + 0.5);
        }

        // Every band starts where the body starts on its page, so a marker is as far down the page as it is down its band.
        // The first marker gives the distance between a text box and its letters; the others must show the same.
        double lettering = Top(document.GetPage(1), "BODY-one") - (15 + 20 + 5);
        Assert.InRange(lettering, -0.5, 2);
        Assert.Equal(15 + 20 + 100 + lettering, Top(document.GetPage(2), "BODY-two"), tolerance: 0.3);
        Assert.Equal(15 + 20 + 60 + lettering, Top(document.GetPage(3), "BODY-three"), tolerance: 0.3);
    }

    [ChromeFact]
    public async Task Bands_share_a_page_while_they_fit_and_a_band_that_does_not_fit_starts_the_next_page_whole()
    {
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());

        // 100 + 100 mm fit in the 235 mm of one page.
        var together = await renderer.RenderAsync(ReportHtml.Build(WithBodies(true, MarkedBand("one", 100, 5), MarkedBand("two", 100, 40)), Data), CancellationToken.None);
        using (var document = PdfDocument.Open(together))
        {
            Assert.Equal(1, document.NumberOfPages);
            double lettering = Top(document.GetPage(1), "BODY-one") - (15 + 20 + 5);
            Assert.Equal(15 + 20 + 100 + 40 + lettering, Top(document.GetPage(1), "BODY-two"), tolerance: 0.3);
        }

        // 150 + 150 mm do not: the second band is not cut at the page break, it moves to page 2 with everything in it.
        var apart = await renderer.RenderAsync(ReportHtml.Build(WithBodies(true, MarkedBand("one", 150, 5), MarkedBand("two", 150, 140)), Data), CancellationToken.None);
        using (var document = PdfDocument.Open(apart))
        {
            Assert.Equal(2, document.NumberOfPages);
            double lettering = Top(document.GetPage(1), "BODY-one") - (15 + 20 + 5);
            Assert.Equal(15 + 20 + 140 + lettering, Top(document.GetPage(2), "BODY-two"), tolerance: 0.3);
            Assert.Contains("Page 2 of 2", string.Join(" ", document.GetPage(2).GetWords().Select(w => w.Text)));
        }
    }

    [ChromeFact]
    public async Task A_body_that_fills_the_page_exactly_never_spills_onto_an_empty_second_page()
    {
        // The designer keeps the body exactly as tall as the room for it. Browsers round margins to whole pixels,
        // so every one of these would print a blank second page if the fit were not handled.
        (double Top, double Bottom)[] margins = [(15, 15), (10, 10), (12.5, 7.3), (20.1, 9.9), (0, 0), (5, 25.4), (13.3, 13.3), (7.7, 21.2)];
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());
        var spilled = new List<string>();

        foreach (bool repeating in new[] { false, true })
        foreach (var (top, bottom) in margins)
        {
            double space = Math.Round(297 - top - bottom - (repeating ? 32 : 0), 3);
            var template = Bands.Template(repeating ? Bands.Header : null, repeating ? Bands.Footer : null, root =>
            {
                root["page"]!["margins"] = new JsonObject { ["top"] = top, ["right"] = 12, ["bottom"] = bottom, ["left"] = 12 };
                var bands = root["bands"]!.AsArray();
                int at = repeating ? 1 : 0;
                bands.RemoveAt(at);
                bands.Insert(at, MarkedBand("one", space, Math.Round(space - 8, 3)));   // a marker at the very bottom
            });
            var pdf = await renderer.RenderAsync(ReportHtml.Build(template, Data), CancellationToken.None);
            using var document = PdfDocument.Open(pdf);
            if (document.NumberOfPages != 1 || !document.GetPage(1).Text.Contains("BODY-one"))
                spilled.Add($"margins {top}/{bottom}, {(repeating ? "with" : "without")} header and footer: {document.NumberOfPages} pages");
        }

        Assert.Empty(spilled);
    }
}
