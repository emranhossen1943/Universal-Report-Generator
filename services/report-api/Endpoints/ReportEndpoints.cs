using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ReportApi.Data;
using ReportContracts;
using ReportEngine;
using ReportRenderers.Excel;
using ReportRenderers.Pdf;
using ReportTemplate;

namespace ReportApi.Endpoints;

public static class ReportEndpoints
{
    public const int MaxRenderBytes = 10 * 1024 * 1024;
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    static readonly JsonElement EmptyObject = JsonDocument.Parse("{}").RootElement.Clone();

    public static void Map(RouteGroupBuilder api)
    {
        var reports = api.MapGroup("/reports").WithTags("Rendering");
        reports.MapPost("/render", Render)
            .Describe("Render a published template", "Give the template's key and your data; the answer is the file. Without a version, the latest published one is used. The data is used once and never stored.")
            .JsonBody<RenderRequest>(ApiDocs.Examples.Render).ReturnsFile("application/pdf", ExcelReport.ContentType).Fails(400, 404, 409, 410, 413, 422, 502, 504);
        reports.MapPost("/preview", Preview)
            .Describe("Render a template sent in the request", "Nothing has to be saved or published first. Without data, the template's own sample data is used. The format can also be html.")
            .JsonBody<PreviewRequest>(ApiDocs.Examples.Preview).ReturnsFile("application/pdf", ExcelReport.ContentType, "text/html").Fails(400, 413, 422, 502, 504);
    }

    /// <summary>Renders a published template with the data in the request. The data is used once and never stored or logged.</summary>
    static async Task<IResult> Render(HttpContext http, ReportingDbContext db, TenantContext tenant, IPdfRenderer renderer, PdfRendererOptions options, CancellationToken ct)
    {
        var (request, failure) = await ReadJson<RenderRequest>(http, ct);
        if (failure is not null) return failure;

        string format = request!.Format.ToLowerInvariant();
        if (format is not ("pdf" or "xlsx"))
            return Problems.Validation(http, "The request is not valid.", [new Issue("format", "Must be 'pdf' or 'xlsx'.")]);
        if (request.Data is { ValueKind: not JsonValueKind.Object and not JsonValueKind.Null })
            return Problems.Validation(http, "The request is not valid.", [new Issue("data", "Must be a JSON object.")]);
        if (!FormatOptions.TryCreate(request.TimeZone, out var formats))
            return Problems.Validation(http, "The request is not valid.", [UnknownTimeZone(request.TimeZone)]);

        var template = await db.Templates.AsNoTracking()
            .Where(t => t.TenantId == tenant.TenantId && t.Key == request.Template)
            .Select(t => new { t.Id, t.PublishedVersion, t.ArchivedAtUtc }).FirstOrDefaultAsync(ct);
        if (template is null) return Problems.NotFound(http, "The template");
        if (template.ArchivedAtUtc is not null) return TemplateEndpoints.Archived(http);

        if ((request.Version ?? template.PublishedVersion) is not int version)
            return Problems.Result(http, 409, "not-published", "The template has no published version yet.", "Publish it in the designer first.");

        string? json = await db.TemplateVersions.AsNoTracking()
            .Where(v => v.TemplateId == template.Id && v.Version == version).Select(v => v.Json).FirstOrDefaultAsync(ct);
        if (json is null) return Problems.NotFound(http, "The template version");

        var validation = TemplateValidator.Validate(json);   // also the place where older versions are upgraded on load
        if (!validation.IsValid)
            return Problems.Validation(http, "The published template is no longer valid.", validation.Errors.Select(e => new Issue(e.Path, e.Message)));

        var data = request.Data is { ValueKind: JsonValueKind.Object } supplied ? supplied : EmptyObject;
        http.Response.Headers["X-Template-Version"] = version.ToString();
        if (format == "xlsx") return Spreadsheet(http, validation.Template!, data, formats, $"{request.Template}-v{version}.xlsx");

        var result = await Pdf(http, db, tenant, validation.Template!, data, formats, renderer, options, ct);
        if (result.Failure is not null) return result.Failure;

        http.Response.Headers.ContentDisposition = $"inline; filename=\"{request.Template}-v{version}.pdf\"";
        return Results.Bytes(result.Pdf!, "application/pdf");
    }

    /// <summary>Renders a template sent in the request, saved or not. Used by the designer.</summary>
    static async Task<IResult> Preview(HttpContext http, ReportingDbContext db, TenantContext tenant, IPdfRenderer renderer, PdfRendererOptions options, CancellationToken ct)
    {
        var (request, failure) = await ReadJson<PreviewRequest>(http, ct);
        if (failure is not null) return failure;

        string format = request!.Format.ToLowerInvariant();
        if (format is not ("pdf" or "html" or "xlsx"))
            return Problems.Validation(http, "The request is not valid.", [new Issue("format", "Must be 'pdf', 'xlsx' or 'html'.")]);
        if (!FormatOptions.TryCreate(request.TimeZone, out var formats))
            return Problems.Validation(http, "The request is not valid.", [UnknownTimeZone(request.TimeZone)]);

        var validation = TemplateValidator.Validate(request.Template.GetRawText());
        if (!validation.IsValid)
            return Problems.Validation(http, "The template is not valid.", validation.Errors.Select(e => new Issue("template." + e.Path, e.Message)));

        var template = validation.Template!;
        var data = request.Data is { ValueKind: JsonValueKind.Object } supplied ? supplied
            : template.SampleData is { ValueKind: JsonValueKind.Object } sample ? sample : EmptyObject;

        if (format == "xlsx") return Spreadsheet(http, template, data, formats, $"{template.Key}-preview.xlsx");

        if (format == "html")
        {
            try { return Results.Content((await Document(http, db, tenant, template, data, formats, ct)).Html, "text/html; charset=utf-8"); }
            catch (NotSupportedYetException ex) { return NotSupported(http, ex); }
        }

        var result = await Pdf(http, db, tenant, template, data, formats, renderer, options, ct);
        if (result.Failure is not null) return result.Failure;
        http.Response.Headers.ContentDisposition = $"inline; filename=\"{template.Key}-preview.pdf\"";
        return Results.Bytes(result.Pdf!, "application/pdf");
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Builds the HTML with the tenant's library images loaded. Images that could not be shown are counted in the
    /// X-Render-Warnings header; the report itself still renders.
    /// </summary>
    static async Task<RenderedDocument> Document(HttpContext http, ReportingDbContext db, TenantContext tenant, Template template, JsonElement data, FormatOptions formats, CancellationToken ct)
    {
        var assets = await AssetEndpoints.LoadAsync(db, tenant.TenantId, ReportHtml.AssetKeys(template), ct);
        var fonts = await FontEndpoints.LoadAsync(db, tenant.TenantId, ReportHtml.FontFamilies(template), ct);
        var rendered = ReportHtml.Render(template, data, assets, formats, fonts);
        if (rendered.Warnings.Count > 0) http.Response.Headers["X-Render-Warnings"] = rendered.Warnings.Count.ToString();
        return rendered;
    }

    static async Task<(byte[]? Pdf, IResult? Failure)> Pdf(HttpContext http, ReportingDbContext db, TenantContext tenant, Template template, JsonElement data, FormatOptions formats, IPdfRenderer renderer, PdfRendererOptions options, CancellationToken ct)
    {
        string html;
        try { html = (await Document(http, db, tenant, template, data, formats, ct)).Html; }
        catch (NotSupportedYetException ex) { return (null, NotSupported(http, ex)); }

        // The time budget. A render that runs past it is cancelled, and the renderer stays usable.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
        try
        {
            return (await renderer.RenderAsync(html, budget.Token), null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (null, Problems.Result(http, 504, "render-timeout", "The report took too long to render and was cancelled.",
                $"The limit for one render is {options.TimeoutSeconds} seconds. Large reports will run as queued jobs."));
        }
        catch (PdfRenderException ex)
        {
            http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Rendering").LogError(ex, "PDF renderer failed");
            return (null, Problems.Result(http, 502, "renderer-failed", "The PDF renderer could not produce the document."));
        }
    }

    /// <summary>The report as a spreadsheet: the template's tables with real numbers and dates. It needs no browser, so it has no queue to wait in.</summary>
    static IResult Spreadsheet(HttpContext http, Template template, JsonElement data, FormatOptions formats, string fileName)
    {
        try
        {
            byte[] workbook = ExcelReport.Render(template, data, formats);
            http.Response.Headers.ContentDisposition = $"attachment; filename=\"{fileName}\"";
            return Results.Bytes(workbook, ExcelReport.ContentType);
        }
        catch (NoTableException)
        {
            return Problems.Validation(http, "The template cannot be made into a spreadsheet.",
                [new Issue("format", "The template has no table. A spreadsheet is made from a table's rows, so use 'pdf' for this template.")]);
        }
    }

    /// <summary>Dates with a time are shown in the request's time zone. A name the server does not know is refused, not guessed at.</summary>
    static Issue UnknownTimeZone(string? timeZone) =>
        new("timeZone", $"'{(timeZone is { Length: > 64 } ? timeZone[..64] : timeZone)}' is not a time zone this service knows. Use a name such as Asia/Dhaka, Europe/London or UTC.");

    static IResult NotSupported(HttpContext http, NotSupportedYetException ex) =>
        Problems.Validation(http, "The template uses features that are not rendered yet.", ex.Features.Select(f => new Issue(f.Path, f.Message)));

    static async Task<(T?, IResult?)> ReadJson<T>(HttpContext http, CancellationToken ct) where T : class
    {
        string? body = await TemplateEndpoints.ReadBody(http, MaxRenderBytes, ct);
        if (body is null)
            return (null, Problems.Result(http, 413, "too-large", $"A render request can be at most {MaxRenderBytes / 1024 / 1024} MB."));
        try
        {
            var value = JsonSerializer.Deserialize<T>(body, Web);
            return value is null ? (null, Problems.Result(http, 400, "bad-request", "The request body is empty.")) : (value, null);
        }
        catch (JsonException ex)
        {
            // Only the location is reported. The message itself can quote request data.
            string where = string.IsNullOrEmpty(ex.Path) || ex.Path == "$" ? "" : $" Check '{ex.Path.TrimStart('$', '.')}'.";
            return (null, Problems.Result(http, 400, "bad-request", "The request body is not valid JSON for this operation." + where));
        }
    }
}
