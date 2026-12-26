using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ReportApi.Data;
using ReportContracts;
using ReportEngine;
using ReportTemplate;

namespace ReportApi.Endpoints;

/// <summary>
/// The asset library: images a tenant uploads once and places in templates by key.
/// An image is never replaced or deleted, because a published template version may use it and must keep printing the same.
/// </summary>
public static partial class AssetEndpoints
{
    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex Key();

    public static void Map(RouteGroupBuilder api)
    {
        var assets = api.MapGroup("/assets").WithTags("Assets");
        assets.MapPut("/{key}", Upload)
            .Describe("Upload an image", "A PNG or JPEG of at most 2 MB. The name parameter is the original file name. An image is never replaced, so a changed one needs a new key.")
            .FileBody("image/png", "image/jpeg").Produces<AssetInfo>(201).Fails(409, 422);
        assets.MapGet("/", List).Describe("List images").Produces<AssetList>().Fails();
        assets.MapGet("/{key}", Download).Describe("Download an image").ReturnsFile("image/png", "image/jpeg").Fails(404);
    }

    static async Task<IResult> Upload(string key, string? name, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        if (key.Length > 100 || !Key().IsMatch(key))
            return Problems.Validation(http, "The image key is not valid.", [new Issue("key", "Use lowercase letters, digits and single hyphens, at most 100 characters.")]);

        byte[]? bytes = await ReadBytes(http, ImageInspector.MaxBytes, ct);
        var info = bytes is null ? null : ImageInspector.Inspect(bytes);
        if (info is null)
            return Problems.Validation(http, "The file cannot be used as an image.", [new Issue("file",
                $"Upload a PNG or JPEG of at most {ImageInspector.MaxBytes / 1024 / 1024} MB and {ImageInspector.MaxDimension:N0} pixels a side.")]);

        if (await db.Assets.AnyAsync(a => a.TenantId == tenant.TenantId && a.Key == key, ct))
            return InUse(http, key);

        var entity = new AssetEntity
        {
            Id = Guid.NewGuid(), TenantId = tenant.TenantId, Key = key, FileName = SafeFileName(name, key, info.ContentType),
            ContentType = info.ContentType, Width = info.Width, Height = info.Height, SizeBytes = bytes!.Length, Content = bytes,
            CreatedAtUtc = DateTime.UtcNow
        };
        db.Assets.Add(entity);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return InUse(http, key); }

        return Results.Created($"/api/v1/assets/{key}", Info(entity.Key, entity.FileName, entity.ContentType, entity.Width, entity.Height, entity.SizeBytes, entity.CreatedAtUtc));
    }

    static async Task<IResult> List(ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var rows = await db.Assets.AsNoTracking().Where(a => a.TenantId == tenant.TenantId).OrderByDescending(a => a.CreatedAtUtc).ThenBy(a => a.Key)
            .Select(a => new { a.Key, a.FileName, a.ContentType, a.Width, a.Height, a.SizeBytes, a.CreatedAtUtc }).ToListAsync(ct);
        return Results.Ok(new AssetList(rows.Select(a => Info(a.Key, a.FileName, a.ContentType, a.Width, a.Height, a.SizeBytes, a.CreatedAtUtc)).ToList()));
    }

    static async Task<IResult> Download(string key, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var asset = await db.Assets.AsNoTracking().Where(a => a.TenantId == tenant.TenantId && a.Key == key)
            .Select(a => new { a.ContentType, a.Content }).FirstOrDefaultAsync(ct);
        if (asset is null) return Problems.NotFound(http, "The image");
        http.Response.Headers.XContentTypeOptions = "nosniff";
        http.Response.Headers.CacheControl = "private, max-age=31536000, immutable";   // an image never changes once uploaded
        return Results.Bytes(asset.Content, asset.ContentType);
    }

    // ------------------------------------------------------------------ used by templates and rendering

    /// <summary>The library images with the given keys, ready for the engine. Keys that do not exist are simply absent.</summary>
    public static async Task<IReadOnlyDictionary<string, ImageData>> LoadAsync(ReportingDbContext db, string tenantId, IReadOnlyCollection<string> keys, CancellationToken ct)
    {
        if (keys.Count == 0) return new Dictionary<string, ImageData>();
        var rows = await db.Assets.AsNoTracking().Where(a => a.TenantId == tenantId && keys.Contains(a.Key))
            .Select(a => new { a.Key, a.ContentType, a.Content }).ToListAsync(ct);
        return rows.ToDictionary(a => a.Key, a => new ImageData(a.ContentType, a.Content), StringComparer.Ordinal);
    }

    /// <summary>Warnings for image elements that point at a key the library does not hold.</summary>
    public static async Task<IReadOnlyList<ValidationIssue>> MissingAsync(ReportingDbContext db, string tenantId, Template template, CancellationToken ct)
    {
        var keys = ReportHtml.AssetKeys(template);
        if (keys.Count == 0) return [];
        var known = await db.Assets.AsNoTracking().Where(a => a.TenantId == tenantId && keys.Contains(a.Key)).Select(a => a.Key).ToListAsync(ct);
        var missing = keys.Except(known).ToHashSet(StringComparer.Ordinal);
        if (missing.Count == 0) return [];

        var warnings = new List<ValidationIssue>();
        for (int b = 0; b < template.Bands.Count; b++)
            for (int e = 0; e < template.Bands[b].Elements.Count; e++)
                if (template.Bands[b].Elements[e] is ImageElement { Source.Kind: ImageSourceKinds.Asset } image && missing.Contains(image.Source.Value))
                    warnings.Add(new($"bands[{b}].elements[{e}]", $"The image '{image.Source.Value}' is not in the asset library. Its place will print empty."));
        return warnings;
    }

    // ------------------------------------------------------------------ helpers

    static IResult InUse(HttpContext http, string key) =>
        Problems.Result(http, 409, "key-in-use", $"An image with the key '{key}' already exists.",
            "Images are never replaced, because published templates may use them. Upload the new image under a different key.");

    static AssetInfo Info(string key, string fileName, string contentType, int width, int height, int sizeBytes, DateTime createdAtUtc) =>
        new(key, fileName, contentType, width, height, sizeBytes, new DateTimeOffset(DateTime.SpecifyKind(createdAtUtc, DateTimeKind.Utc)));

    /// <summary>A display name only. It is never used as a path.</summary>
    public static string SafeFileName(string? name, string key, string contentType)
    {
        string fallback = key + (contentType == "image/png" ? ".png" : ".jpg");
        if (string.IsNullOrWhiteSpace(name)) return fallback;
        string leaf = name.Replace('\\', '/').Split('/').Last().Trim();
        string cleaned = new(leaf.Where(c => !char.IsControl(c)).Take(200).ToArray());
        return cleaned.Length == 0 ? fallback : cleaned;
    }

    public static async Task<byte[]?> ReadBytes(HttpContext http, int maxBytes, CancellationToken ct)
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
        return buffer.ToArray();
    }
}
