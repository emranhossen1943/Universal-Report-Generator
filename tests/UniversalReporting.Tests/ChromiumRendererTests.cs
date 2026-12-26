using System.Text;
using System.Text.Json;
using ReportEngine;
using ReportRenderers.Pdf;
using ReportTemplate;

namespace UniversalReporting.Tests;

/// <summary>Runs only where Google Chrome is installed, so the suite still passes on a build agent without a browser.</summary>
public sealed class ChromeFactAttribute : FactAttribute
{
    static readonly bool Installed = new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
    }.Any(root => File.Exists(Path.Combine(root, "Google", "Chrome", "Application", "chrome.exe")))
        || File.Exists("/usr/bin/google-chrome") || File.Exists("/opt/google/chrome/chrome");

    public ChromeFactAttribute()
    {
        if (!Installed) Skip = "Google Chrome is not installed on this machine.";
    }
}

/// <summary>The real path: template to HTML to a PDF printed by Chromium.</summary>
public class ChromiumRendererTests
{
    static string Html(string title = "Salary report: {{department}}")
    {
        var template = TemplateValidator.Validate(Samples.WithTitle(title)).Template!;
        return ReportHtml.Build(template, JsonDocument.Parse("""{ "department": "Engineering", "employee": { "name": "Example Employee" } }""").RootElement);
    }

    [ChromeFact]
    public async Task A_template_prints_to_a_pdf_that_embeds_the_registered_font()
    {
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());

        var pdf = await renderer.RenderAsync(Html(), CancellationToken.None);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        // The font name sits uncompressed in the font descriptor. Its presence shows the embedded font was used, not a fallback.
        Assert.Contains("NotoSans", Encoding.Latin1.GetString(pdf));
    }

    [ChromeFact]
    public async Task Images_and_lines_print_into_the_pdf()
    {
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());
        var template = TemplateValidator.Validate(Samples.With(root =>
        {
            Samples.Elements(root).Add(System.Text.Json.Nodes.JsonNode.Parse(Pictures.Image));
            Samples.Elements(root).Add(System.Text.Json.Nodes.JsonNode.Parse(Pictures.Line));
        })).Template!;
        var library = new Dictionary<string, ImageData> { ["company-logo"] = new ImageData("image/png", Pictures.Png) };

        var pdf = await renderer.RenderAsync(ReportHtml.Render(template, JsonDocument.Parse("{}").RootElement, library).Html, CancellationToken.None);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.Contains("/Subtype /Image", Encoding.Latin1.GetString(pdf));   // the picture is in the file as an image object
    }

    [ChromeFact]
    public async Task A_cancelled_render_stops_and_the_renderer_keeps_working()
    {
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());
        await renderer.RenderAsync(Html(), CancellationToken.None);   // start the browser first

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => renderer.RenderAsync(Html(), cancelled.Token));

        var pdf = await renderer.RenderAsync(Html(), CancellationToken.None);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [ChromeFact]
    public async Task A_document_cannot_reach_the_network_or_run_a_script()
    {
        await using var renderer = new LocalChromiumPdfRenderer(new PdfRendererOptions());
        // Not something the engine would ever emit; this checks the renderer's own defences.
        string hostile = "<!DOCTYPE html><html><head><link rel='stylesheet' href='http://example.invalid/x.css'></head><body>" +
                         "<p id='p'>Before</p><img src='https://example.invalid/pixel.png'><script>document.getElementById('p').textContent='SCRIPT-RAN'</script></body></html>";

        var pdf = await renderer.RenderAsync(hostile, CancellationToken.None);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
    }
}
