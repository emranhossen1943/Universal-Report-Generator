using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ReportApi.Data;
using ReportApi.Jobs;
using ReportContracts;
using ReportEngine;
using ReportTemplate;

namespace ReportApi.Endpoints;

/// <summary>
/// Queued jobs: many documents from one template in one request. The request returns at once with a job to ask
/// about; the documents are made in the background and can be downloaded for a while afterwards.
/// </summary>
public static partial class JobEndpoints
{
    public static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    static readonly JsonElement EmptyObject = JsonDocument.Parse("{}").RootElement.Clone();

    [GeneratedRegex(@"[^A-Za-z0-9 _.\-]+")]
    private static partial Regex Unsafe();

    [GeneratedRegex(@"\.{2,}")]
    private static partial Regex Dots();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    public static void Map(RouteGroupBuilder api)
    {
        var jobs = api.MapGroup("/jobs").WithTags("Jobs");
        jobs.MapPost("/", Submit)
            .Describe("Make many documents from one template", "Answers at once with a job. Ask for its status until it has finished, then download the output: one file, or a zip of them.")
            .JsonBody<JobRequest>(ApiDocs.Examples.Job).Produces<JobStatus>(202).Fails(404, 409, 410, 413, 422, 503);
        jobs.MapGet("/{id:guid}", Get).Describe("How far a job is").Produces<JobStatus>().Fails(404);
        jobs.MapGet("/{id:guid}/output", Output)
            .Describe("Download what a job made", "Kept for a while after the job has finished; its status says until when.")
            .ReturnsFile("application/zip", "application/pdf", ReportRenderers.Excel.ExcelReport.ContentType).Fails(404, 409, 410);
    }

    static async Task<IResult> Submit(HttpContext http, ReportingDbContext db, TenantContext tenant, JobQueue queue, JobOptions options, CancellationToken ct)
    {
        string? body = await TemplateEndpoints.ReadBody(http, ReportEndpoints.MaxRenderBytes, ct);
        if (body is null)
            return Problems.Result(http, 413, "too-large", $"A job request can be at most {ReportEndpoints.MaxRenderBytes / 1024 / 1024} MB.");
        JobRequest? request;
        try { request = JsonSerializer.Deserialize<JobRequest>(body, Web); }
        catch (JsonException) { request = null; }
        if (request is null || string.IsNullOrWhiteSpace(request.Template) || request.Items is null)
            return Problems.Validation(http, "The request is not valid.", [new Issue("", "Send a JSON object with 'template' and 'items'.")]);

        var issues = new List<Issue>();
        string format = request.Format.ToLowerInvariant();
        if (format is not ("pdf" or "xlsx")) issues.Add(new Issue("format", "Must be 'pdf' or 'xlsx'."));
        if (request.Items.Count == 0) issues.Add(new Issue("items", "Send at least one item."));
        if (request.Items.Count > options.MaxItems) issues.Add(new Issue("items", $"A job can make at most {options.MaxItems} documents. Split the batch."));
        for (int i = 0; i < request.Items.Count && issues.Count < 20; i++)
            if (request.Items[i]?.Data is { ValueKind: not JsonValueKind.Object and not JsonValueKind.Null })
                issues.Add(new Issue($"items[{i}].data", "Must be a JSON object."));
        if (!FormatOptions.TryCreate(request.TimeZone, out var formats))
            issues.Add(new Issue("timeZone", "Is not a time zone this service knows. Use a name such as Asia/Dhaka, Europe/London or UTC."));
        if (request.Webhook is not null && WebhookProblem(request.Webhook, options) is { } webhookProblem)
            issues.Add(new Issue("webhook", webhookProblem));
        if (issues.Count > 0) return Problems.Validation(http, "The request is not valid.", issues);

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

        // What cannot work for any document is refused now, not after the host has stopped waiting.
        var validation = TemplateValidator.Validate(json);
        if (!validation.IsValid)
            return Problems.Validation(http, "The published template is no longer valid.", validation.Errors.Select(e => new Issue(e.Path, e.Message)));
        var unsupported = ReportHtml.NotSupportedYet(validation.Template!);
        if (format == "pdf" && unsupported.Count > 0)
            return Problems.Validation(http, "The template uses features that are not rendered yet.", unsupported.Select(f => new Issue(f.Path, f.Message)));
        if (format == "xlsx" && !validation.Template!.Bands.Any(b => b.Elements.Any(e => e is TableElement)))
            return Problems.Validation(http, "The template cannot be made into a spreadsheet.", [new Issue("format", "The template has no table. A spreadsheet is made from a table's rows.")]);

        var row = new JobEntity
        {
            Id = Guid.NewGuid(), TenantId = tenant.TenantId, TemplateKey = request.Template, Version = version, Format = format,
            Status = "queued", Total = request.Items.Count, WebhookUrl = request.Webhook, CreatedAtUtc = DateTime.UtcNow
        };
        db.Jobs.Add(row);
        await db.SaveChangesAsync(ct);

        // The data is copied out of the request, which is about to end, and kept in memory until the job has run.
        var items = FileNames(request.Items).Zip(request.Items, (name, item) => (name, item?.Data is { ValueKind: JsonValueKind.Object } data ? data.Clone() : EmptyObject)).ToList();
        if (!queue.TryAdd(new QueuedJob(row.Id, tenant.TenantId, validation.Template!, format, formats, items)))
        {
            db.Jobs.Remove(row);
            await db.SaveChangesAsync(ct);
            http.Response.Headers.RetryAfter = "30";
            return Problems.Result(http, 503, "queue-full", "Too many jobs are waiting. Send this one again in a little while.");
        }
        return Results.Accepted($"/api/v1/jobs/{row.Id}", Status(row));
    }

    static async Task<IResult> Get(Guid id, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        // Everything but the output itself, which can be large.
        var row = await db.Jobs.AsNoTracking().Where(j => j.Id == id && j.TenantId == tenant.TenantId)
            .Select(j => new JobEntity
            {
                Id = j.Id, TenantId = j.TenantId, TemplateKey = j.TemplateKey, Version = j.Version, Format = j.Format, Status = j.Status, Total = j.Total, Done = j.Done,
                Failed = j.Failed, FailuresJson = j.FailuresJson, OutputFileName = j.OutputFileName, OutputContentType = j.OutputContentType, WebhookUrl = j.WebhookUrl,
                WebhookResult = j.WebhookResult, CreatedAtUtc = j.CreatedAtUtc, StartedAtUtc = j.StartedAtUtc, FinishedAtUtc = j.FinishedAtUtc, ExpiresAtUtc = j.ExpiresAtUtc
            }).FirstOrDefaultAsync(ct);
        return row is null ? Problems.NotFound(http, "The job") : Results.Ok(Status(row));
    }

    static async Task<IResult> Output(Guid id, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var row = await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id && j.TenantId == tenant.TenantId, ct);
        if (row is null) return Problems.NotFound(http, "The job");
        if (row.FinishedAtUtc is null)
            return Problems.Result(http, 409, "not-finished", "The job has not finished yet.", "Ask for its status, and download the output once it has succeeded.");
        if (row.OutputFileName is null)
            return Problems.Result(http, 409, "no-output", "The job produced no output.", "Every document failed. The job's status says why.");
        if (row.Output is null || row.ExpiresAtUtc < DateTime.UtcNow)
            return Problems.Result(http, 410, "expired", "The output of this job has expired.", "Outputs are kept for a limited time. Send the job again.");
        http.Response.Headers.ContentDisposition = $"attachment; filename=\"{row.OutputFileName}\"";
        return Results.Bytes(row.Output, row.OutputContentType!);
    }

    /// <summary>The job as the API shows it. The output's address is given only while there is an output to fetch.</summary>
    public static JobStatus Status(JobEntity row)
    {
        var failures = row.FailuresJson is null ? [] : JsonSerializer.Deserialize<List<JobFailure>>(row.FailuresJson, Web) ?? [];
        bool downloadable = row.OutputFileName is not null && row.ExpiresAtUtc > DateTime.UtcNow;
        return new JobStatus(
            row.Id.ToString(), row.Status, row.TemplateKey, row.Version, row.Format, row.Total, row.Done, row.Failed,
            Utc(row.CreatedAtUtc), Utc(row.StartedAtUtc), Utc(row.FinishedAtUtc), Utc(row.ExpiresAtUtc),
            downloadable ? $"/api/v1/jobs/{row.Id}/output" : null, row.OutputFileName, row.WebhookResult, failures);
    }

    static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    static DateTimeOffset? Utc(DateTime? value) => value is null ? null : Utc(value.Value);

    /// <summary>
    /// A file name for every document: the item's own name made safe, or its number. No two are the same,
    /// and none can step out of the archive they are put in.
    /// </summary>
    public static IReadOnlyList<string> FileNames(IReadOnlyList<JobItem> items)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>();
        for (int i = 0; i < items.Count; i++)
        {
            string cleaned = Spaces().Replace(Dots().Replace(Unsafe().Replace(items[i]?.Name ?? "", " "), "."), " ").Trim(' ', '.');
            if (cleaned.Length > 80) cleaned = cleaned[..80].Trim(' ', '.');
            string name = cleaned.Length == 0 ? (i + 1).ToString("0000") : cleaned;
            string unique = name;
            for (int n = 2; !used.Add(unique); n++) unique = $"{name}-{n}";
            names.Add(unique);
        }
        return names;
    }

    /// <summary>
    /// Why a webhook address is refused, or null when it may be used. The service only calls hosts its operator
    /// has listed, over HTTPS, so a job cannot be used to make it call an address inside its own network.
    /// </summary>
    static string? WebhookProblem(string address, JobOptions options)
    {
        if (address.Length > 500 || !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            return "Must be a full web address, such as https://example.com/hooks/reports.";
        if (options.WebhookHosts.Length == 0)
            return "Webhooks are switched off on this service. Ask its operator to list your host under Jobs:WebhookHosts, or poll the job's status.";
        if (!options.WebhookHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            return $"The host '{uri.Host}' is not on this service's list of webhook hosts.";
        if (uri.Scheme == "http" && !uri.IsLoopback)
            return "Must use https.";
        return null;
    }
}
