using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using ReportApi.Data;
using ReportContracts;
using ReportTemplate;

namespace ReportApi.Endpoints;

public static class TemplateEndpoints
{
    public const int MaxTemplateBytes = 2 * 1024 * 1024;

    public static void Map(RouteGroupBuilder api)
    {
        var templates = api.MapGroup("/templates").WithTags("Templates");
        templates.MapPost("/", Create)
            .Describe("Create a template", "The body is the whole template document. It starts as a draft, which applications cannot render until it is published.")
            .JsonBody<JsonElement>(ApiDocs.Examples.Template).Produces<TemplateDetail>(201).Fails(409, 413, 422);
        templates.MapGet("/", List).Describe("List templates", "Newest first. Archived ones are listed only with archived=true, and then on their own.").Produces<TemplateList>().Fails();
        templates.MapGet("/{key}", Get).Describe("Get a template and its draft", "The ETag header holds the draft's revision, which saving needs.").Produces<TemplateDetail>().Fails(404);
        templates.MapPut("/{key}/draft", SaveDraft)
            .Describe("Save the draft", "Replaces the whole draft. Published versions do not change.")
            .RequiresHeader("If-Match", "The revision being replaced, from the ETag of the last read or save. If someone saved in between, the answer is 412.", "\"1\"")
            .JsonBody<JsonElement>(ApiDocs.Examples.Template).Produces<TemplateDetail>().Fails(404, 410, 412, 413, 422, 428);
        templates.MapPost("/{key}/publish", Publish).Describe("Publish the draft", "Makes the draft the next numbered version, which applications get from then on.").Produces<PublishedVersion>(201).Fails(404, 409, 410);
        templates.MapGet("/{key}/versions", Versions).Describe("List published versions").Produces<VersionList>().Fails(404);
        templates.MapGet("/{key}/versions/{version:int}", Version).Describe("Get one published version").Produces<TemplateVersionDetail>().Fails(404);
        templates.MapPost("/{key}/duplicate", Duplicate).Describe("Copy a template", "Makes a new, unpublished template from the draft.").Produces<TemplateDetail>(201).Fails(404, 409, 422);
        templates.MapDelete("/{key}", Archive).Describe("Archive a template", "It can no longer be rendered. Nothing is deleted, and it can be restored.").Produces(204).Fails(404);
        templates.MapPost("/{key}/restore", Restore).Describe("Restore an archived template").Produces<TemplateDetail>().Fails(404);
    }

    // ------------------------------------------------------------------ handlers

    static async Task<IResult> Create(HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var (document, failure) = await ReadDocument(http, ct);
        if (failure is not null) return failure;

        var template = document!.Result.Template!;
        if (await db.Templates.AnyAsync(t => t.TenantId == tenant.TenantId && t.Key == template.Key, ct))
            return Problems.Result(http, 409, "key-in-use", $"A template with the key '{template.Key}' already exists.");

        var now = DateTime.UtcNow;
        var entity = new TemplateEntity
        {
            Id = Guid.NewGuid(), TenantId = tenant.TenantId, Key = template.Key, Name = template.Name, Description = template.Description,
            DraftJson = document.Json, DraftRevision = 1, CreatedAtUtc = now, UpdatedAtUtc = now
        };
        db.Templates.Add(entity);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            return Problems.Result(http, 409, "key-in-use", $"A template with the key '{template.Key}' already exists.");
        }

        http.Response.Headers.ETag = ETag(entity.DraftRevision);
        return Results.Created($"/api/v1/templates/{entity.Key}", Detail(entity, await Warnings(db, tenant, document.Result, ct)));
    }

    static async Task<IResult> List(ReportingDbContext db, TenantContext tenant, string? search, int? page, int? pageSize, bool? archived, CancellationToken ct)
    {
        int size = Math.Clamp(pageSize ?? 50, 1, 200), number = Math.Max(page ?? 1, 1);
        // Archived templates are listed only when asked for, and then on their own.
        bool wantArchived = archived == true;
        var query = db.Templates.AsNoTracking().Where(t => t.TenantId == tenant.TenantId && (t.ArchivedAtUtc != null) == wantArchived);
        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            query = query.Where(t => t.Key.Contains(term) || t.Name.Contains(term));
        }
        int total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(t => t.UpdatedAtUtc).ThenBy(t => t.Key)
            .Skip((number - 1) * size).Take(size)
            .Select(t => new { t.Key, t.Name, t.Description, t.DraftRevision, t.PublishedVersion, t.CreatedAtUtc, t.UpdatedAtUtc, t.ArchivedAtUtc })
            .ToListAsync(ct);
        var items = rows.Select(t => new TemplateSummary(t.Key, t.Name, t.Description, t.DraftRevision, t.PublishedVersion, Utc(t.CreatedAtUtc), Utc(t.UpdatedAtUtc),
            t.ArchivedAtUtc is null ? null : Utc(t.ArchivedAtUtc.Value))).ToList();
        return Results.Ok(new TemplateList(items, total, number, size));
    }

    static async Task<IResult> Get(string key, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var entity = await db.Templates.AsNoTracking().FirstOrDefaultAsync(t => t.TenantId == tenant.TenantId && t.Key == key, ct);
        if (entity is null) return Problems.NotFound(http, "The template");
        http.Response.Headers.ETag = ETag(entity.DraftRevision);
        return Results.Ok(Detail(entity, await Warnings(db, tenant, TemplateValidator.Validate(entity.DraftJson), ct)));
    }

    static async Task<IResult> SaveDraft(string key, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        string ifMatch = http.Request.Headers.IfMatch.ToString().Trim().Trim('"');
        if (ifMatch.Length == 0)
            return Problems.Result(http, 428, "precondition-required", "Send the draft revision you are replacing in the If-Match header.");

        var (document, failure) = await ReadDocument(http, ct);
        if (failure is not null) return failure;

        var template = document!.Result.Template!;
        if (template.Key != key)
            return Problems.Validation(http, "The template is not valid.", [new Issue("key", $"Must be '{key}', the key in the address. A template's key cannot change.")]);

        var entity = await db.Templates.FirstOrDefaultAsync(t => t.TenantId == tenant.TenantId && t.Key == key, ct);
        if (entity is null) return Problems.NotFound(http, "The template");
        if (entity.ArchivedAtUtc is not null) return Archived(http);

        if (!int.TryParse(ifMatch, out int revision) || revision != entity.DraftRevision)
            return Problems.Result(http, 412, "revision-moved-on", "The draft was saved by someone else since you opened it.",
                $"You sent revision {ifMatch}; the draft is now at revision {entity.DraftRevision}. Reload it and apply your changes again.");

        entity.DraftJson = document.Json;
        entity.Name = template.Name;
        entity.Description = template.Description;
        entity.DraftRevision++;
        entity.UpdatedAtUtc = DateTime.UtcNow;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Result(http, 412, "revision-moved-on", "The draft was saved by someone else since you opened it.");
        }

        http.Response.Headers.ETag = ETag(entity.DraftRevision);
        return Results.Ok(Detail(entity, await Warnings(db, tenant, document.Result, ct)));
    }

    static async Task<IResult> Publish(string key, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var entity = await db.Templates.FirstOrDefaultAsync(t => t.TenantId == tenant.TenantId && t.Key == key, ct);
        if (entity is null) return Problems.NotFound(http, "The template");
        if (entity.ArchivedAtUtc is not null) return Archived(http);

        if (entity.PublishedVersion is int latest)
        {
            string? current = await db.TemplateVersions.AsNoTracking()
                .Where(v => v.TemplateId == entity.Id && v.Version == latest).Select(v => v.Json).FirstOrDefaultAsync(ct);
            if (current == entity.DraftJson)
                return Problems.Result(http, 409, "nothing-to-publish", $"The draft is identical to version {latest}. There is nothing to publish.");
        }

        var version = new TemplateVersionEntity
        {
            Id = Guid.NewGuid(), TemplateId = entity.Id, TenantId = tenant.TenantId,
            Version = (entity.PublishedVersion ?? 0) + 1, Json = entity.DraftJson, PublishedAtUtc = DateTime.UtcNow
        };
        db.TemplateVersions.Add(version);
        entity.PublishedVersion = version.Version;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            return Problems.Result(http, 409, "publish-conflict", "The template was published by someone else at the same moment. Try again.");
        }

        return Results.Created($"/api/v1/templates/{key}/versions/{version.Version}", new PublishedVersion(key, version.Version, Utc(version.PublishedAtUtc)));
    }

    static async Task<IResult> Versions(string key, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var id = await db.Templates.AsNoTracking().Where(t => t.TenantId == tenant.TenantId && t.Key == key).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
        if (id is null) return Problems.NotFound(http, "The template");
        var rows = await db.TemplateVersions.AsNoTracking().Where(v => v.TemplateId == id).OrderByDescending(v => v.Version)
            .Select(v => new { v.Version, v.PublishedAtUtc }).ToListAsync(ct);
        return Results.Ok(new VersionList(rows.Select(v => new VersionSummary(v.Version, Utc(v.PublishedAtUtc))).ToList()));
    }

    static async Task<IResult> Version(string key, int version, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var row = await db.TemplateVersions.AsNoTracking()
            .Where(v => v.TenantId == tenant.TenantId && v.Version == version && db.Templates.Any(t => t.Id == v.TemplateId && t.TenantId == tenant.TenantId && t.Key == key))
            .Select(v => new { v.Version, v.PublishedAtUtc, v.Json }).FirstOrDefaultAsync(ct);
        if (row is null) return Problems.NotFound(http, "The template version");
        return Results.Ok(new TemplateVersionDetail(key, row.Version, Utc(row.PublishedAtUtc), JsonDocument.Parse(row.Json).RootElement.Clone()));
    }

    /// <summary>Makes a new template from another's draft. The copy starts unpublished, at revision 1, with no versions of its own.</summary>
    static async Task<IResult> Duplicate(string key, DuplicateRequest request, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var source = await db.Templates.AsNoTracking().FirstOrDefaultAsync(t => t.TenantId == tenant.TenantId && t.Key == key, ct);
        if (source is null) return Problems.NotFound(http, "The template");

        var draft = JsonNode.Parse(source.DraftJson)!.AsObject();
        draft["key"] = request.Key;
        draft["name"] = string.IsNullOrWhiteSpace(request.Name) ? $"{source.Name} (copy)" : request.Name.Trim();
        string json = draft.ToJsonString();
        var result = TemplateValidator.Validate(json);
        if (!result.IsValid)
            return Problems.Validation(http, "The copy cannot be made.", result.Errors.Select(e => new Issue(e.Path, e.Message)));
        if (await db.Templates.AnyAsync(t => t.TenantId == tenant.TenantId && t.Key == request.Key, ct))
            return Problems.Result(http, 409, "key-in-use", $"A template with the key '{request.Key}' already exists.");

        var now = DateTime.UtcNow;
        var copy = new TemplateEntity
        {
            Id = Guid.NewGuid(), TenantId = tenant.TenantId, Key = request.Key, Name = result.Template!.Name, Description = source.Description,
            DraftJson = json, DraftRevision = 1, CreatedAtUtc = now, UpdatedAtUtc = now
        };
        db.Templates.Add(copy);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            return Problems.Result(http, 409, "key-in-use", $"A template with the key '{request.Key}' already exists.");
        }
        http.Response.Headers.ETag = ETag(copy.DraftRevision);
        return Results.Created($"/api/v1/templates/{copy.Key}", Detail(copy, await Warnings(db, tenant, result, ct)));
    }

    /// <summary>
    /// Archives a template: it leaves the list and can no longer be rendered. Nothing is deleted, so it can be
    /// restored with every version it had.
    /// </summary>
    static async Task<IResult> Archive(string key, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var entity = await db.Templates.FirstOrDefaultAsync(t => t.TenantId == tenant.TenantId && t.Key == key, ct);
        if (entity is null) return Problems.NotFound(http, "The template");
        if (entity.ArchivedAtUtc is null)
        {
            entity.ArchivedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        return Results.NoContent();
    }

    static async Task<IResult> Restore(string key, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var entity = await db.Templates.FirstOrDefaultAsync(t => t.TenantId == tenant.TenantId && t.Key == key, ct);
        if (entity is null) return Problems.NotFound(http, "The template");
        if (entity.ArchivedAtUtc is not null)
        {
            entity.ArchivedAtUtc = null;
            await db.SaveChangesAsync(ct);
        }
        http.Response.Headers.ETag = ETag(entity.DraftRevision);
        return Results.Ok(Detail(entity, await Warnings(db, tenant, TemplateValidator.Validate(entity.DraftJson), ct)));
    }

    /// <summary>The answer to changing or rendering an archived template.</summary>
    public static IResult Archived(HttpContext http) =>
        Problems.Result(http, 410, "archived", "The template is archived.", "Restore it in the designer to change or render it again.");

    // ------------------------------------------------------------------ helpers

    sealed record Document(string Json, ValidationResult Result);

    /// <summary>Reads the request body as a template document and validates it. Returns a failure result when it cannot be accepted.</summary>
    static async Task<(Document?, IResult?)> ReadDocument(HttpContext http, CancellationToken ct)
    {
        string? body = await ReadBody(http, MaxTemplateBytes, ct);
        if (body is null)
            return (null, Problems.Result(http, 413, "too-large", $"A template can be at most {MaxTemplateBytes / 1024 / 1024} MB."));

        var result = TemplateValidator.Validate(body);
        if (!result.IsValid)
            return (null, Problems.Validation(http, "The template is not valid.", result.Errors.Select(e => new Issue(e.Path, e.Message))));

        // Stored without insignificant whitespace, so two saves of the same design compare equal.
        return (new Document(JsonNode.Parse(body)!.ToJsonString(), result), null);
    }

    /// <summary>The body as text, or null when it is larger than <paramref name="maxBytes"/>.</summary>
    public static async Task<string?> ReadBody(HttpContext http, int maxBytes, CancellationToken ct)
    {
        if (http.Request.ContentLength > maxBytes) return null;
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await http.Request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>The template's own warnings, plus one for every image that is not in the tenant's library.</summary>
    static async Task<IReadOnlyList<ValidationIssue>> Warnings(ReportingDbContext db, TenantContext tenant, ValidationResult result, CancellationToken ct) =>
        result.Template is null ? result.Warnings : [.. result.Warnings, .. await AssetEndpoints.MissingAsync(db, tenant.TenantId, result.Template, ct)];

    static TemplateDetail Detail(TemplateEntity e, IReadOnlyList<ValidationIssue> warnings) => new(
        e.Key, e.Name, e.Description, e.DraftRevision, e.PublishedVersion, Utc(e.CreatedAtUtc), Utc(e.UpdatedAtUtc),
        JsonDocument.Parse(e.DraftJson).RootElement.Clone(), warnings.Select(w => new Issue(w.Path, w.Message)).ToList(),
        e.ArchivedAtUtc is null ? null : Utc(e.ArchivedAtUtc.Value));

    static string ETag(int revision) => $"\"{revision}\"";

    static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
