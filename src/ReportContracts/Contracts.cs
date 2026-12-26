using System.Text.Json;

namespace ReportContracts;

// Request and response shapes of the REST API, as documented in docs/api-contract.md.
// A template document itself is plain JSON described by schema/template.schema.json.

public sealed record Issue(string Path, string Message);

/// <summary>Every error answer, sent as application/problem+json. Errors is set when there is something to point at.</summary>
public sealed record ApiProblem(string Type, string Title, int Status, string? Detail, string? CorrelationId, IReadOnlyList<Issue>? Errors);

/// <summary>ArchivedAt is set for a template that has been archived: it is hidden and cannot be rendered until it is restored.</summary>
public sealed record TemplateSummary(
    string Key, string Name, string? Description, int DraftRevision, int? PublishedVersion,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? ArchivedAt = null);

public sealed record TemplateDetail(
    string Key, string Name, string? Description, int DraftRevision, int? PublishedVersion,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, JsonElement Draft, IReadOnlyList<Issue> Warnings, DateTimeOffset? ArchivedAt = null);

/// <summary>Body of POST /api/v1/templates/{key}/duplicate: the key and name of the copy.</summary>
public sealed record DuplicateRequest
{
    public required string Key { get; init; }
    public string? Name { get; init; }
}

public sealed record TemplateList(IReadOnlyList<TemplateSummary> Items, int Total, int Page, int PageSize);

public sealed record PublishedVersion(string Key, int Version, DateTimeOffset PublishedAt);

public sealed record VersionSummary(int Version, DateTimeOffset PublishedAt);

public sealed record VersionList(IReadOnlyList<VersionSummary> Items);

public sealed record TemplateVersionDetail(string Key, int Version, DateTimeOffset PublishedAt, JsonElement Template);

/// <summary>Body of POST /api/v1/reports/render.</summary>
public sealed record RenderRequest
{
    public required string Template { get; init; }
    public int? Version { get; init; }
    public string Format { get; init; } = "pdf";
    public string? Locale { get; init; }
    public string? TimeZone { get; init; }
    public JsonElement? Data { get; init; }
}

/// <summary>Body of POST /api/v1/reports/preview.</summary>
public sealed record PreviewRequest
{
    public required JsonElement Template { get; init; }
    public JsonElement? Data { get; init; }
    public string Format { get; init; } = "pdf";
    public string? Locale { get; init; }
    public string? TimeZone { get; init; }
}

/// <summary>An image in the asset library. Width and height are in pixels.</summary>
public sealed record AssetInfo(string Key, string FileName, string ContentType, int Width, int Height, int SizeBytes, DateTimeOffset CreatedAt);

public sealed record AssetList(IReadOnlyList<AssetInfo> Items);

/// <summary>Source is "built-in" or "uploaded". File is where the font is served from, under /api/v1/fonts/.</summary>
public sealed record FontInfo(string Family, int Weight, string Style, string File, string Source = "built-in");

public sealed record FontList(IReadOnlyList<FontInfo> Items);

/// <summary>A template to start a new one from.</summary>
public sealed record StarterInfo(string Key, string Name, string? Description);

public sealed record StarterList(IReadOnlyList<StarterInfo> Items);

public sealed record Health(string Status, string PdfRenderer);

/// <summary>Body of POST /api/v1/jobs: one template, many sets of data, one document for each.</summary>
public sealed record JobRequest
{
    public required string Template { get; init; }
    public int? Version { get; init; }
    public string Format { get; init; } = "pdf";
    public string? Locale { get; init; }
    public string? TimeZone { get; init; }
    public required IReadOnlyList<JobItem> Items { get; init; }
    /// <summary>An address to call when the job has finished. Its host must be on the service's list of allowed webhook hosts.</summary>
    public string? Webhook { get; init; }
}

/// <summary>One document of a job: its data and the name of its file.</summary>
public sealed record JobItem
{
    public string? Name { get; init; }
    public JsonElement? Data { get; init; }
}

public sealed record JobFailure(int Item, string Name, string Message);

/// <summary>
/// Status is queued, running, succeeded, partial (some documents failed; the output holds the rest) or failed.
/// OutputUrl is set while there is an output to download.
/// </summary>
public sealed record JobStatus(
    string Id, string Status, string Template, int Version, string Format, int Total, int Done, int Failed,
    DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt, DateTimeOffset? ExpiresAt,
    string? OutputUrl, string? OutputFileName, string? Webhook, IReadOnlyList<JobFailure> Failures);
