using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ReportApi.Data;
using ReportContracts;
using ReportEngine;
using ReportTemplate;

namespace ReportApi.Endpoints;

/// <summary>
/// The font registry: the fonts built into the engine, and the ones a tenant uploads. The designer loads the same
/// files the engine embeds, so text is measured with the same font on the canvas and in the PDF.
/// An uploaded font is never replaced or deleted, because a published template version may use it.
/// </summary>
public static partial class FontEndpoints
{
    public const int MaxBytes = 5 * 1024 * 1024;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9 _-]{0,99}$")]
    private static partial Regex Family();

    [GeneratedRegex(@"^[A-Za-z0-9_\-./:]{1,200}$")]
    private static partial Regex SafeBase();

    public static void Map(RouteGroupBuilder api)
    {
        var fonts = api.MapGroup("").WithTags("Fonts");
        fonts.MapGet("/fonts", List).Describe("List fonts", "The built-in ones and your own.").Produces<FontList>().Fails();
        fonts.MapPut("/fonts/{family}", Upload)
            .Describe("Upload one face of a font", "TrueType, OpenType, WOFF or WOFF2, at most 5 MB. Weight is 400 or 700. A font is never replaced, so a changed one needs a new family name.")
            .FileBody("application/octet-stream").Produces<FontInfo>(201).Fails(409, 422);
        fonts.MapGet("/fonts/uploaded/{id:guid}", Uploaded).Describe("Download a font you uploaded").ReturnsFile("font/ttf", "font/otf", "font/woff", "font/woff2").Fails(404);
        fonts.MapGet("/fonts/{file}", BuiltIn).Describe("Download a built-in font").ReturnsFile("font/woff2").Fails(404);
        fonts.MapGet("/designer/stylesheet", Stylesheet).Describe("The stylesheet the designer's canvas uses", "The same rules and fonts the PDF is made with.").Produces<string>(200, "text/css").Fails(422);
    }

    static async Task<IResult> List(ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var uploaded = await db.Fonts.AsNoTracking().Where(f => f.TenantId == tenant.TenantId).OrderBy(f => f.Family).ThenBy(f => f.Weight).ThenBy(f => f.Italic)
            .Select(f => new { f.Id, f.Family, f.Weight, f.Italic }).ToListAsync(ct);
        var items = FontRegistry.Faces.Select(f => new FontInfo(f.Family, f.Weight, f.Style, f.File, "built-in"))
            .Concat(uploaded.Select(f => new FontInfo(f.Family, f.Weight, f.Italic ? "italic" : "normal", $"uploaded/{f.Id}", "uploaded")))
            .ToList();
        return Results.Ok(new FontList(items));
    }

    static async Task<IResult> Upload(string family, int? weight, bool? italic, string? name, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var issues = new List<Issue>();
        if (!Family().IsMatch(family)) issues.Add(new Issue("family", "Use letters, digits, spaces and hyphens, at most 100 characters, starting with a letter or digit."));
        else if (FontRegistry.IsBuiltIn(family)) issues.Add(new Issue("family", $"'{family}' is a built-in font. Upload yours under another name."));
        int faceWeight = weight ?? 400;
        if (faceWeight is not (400 or 700)) issues.Add(new Issue("weight", "Must be 400 for the regular face or 700 for the bold one."));
        if (issues.Count > 0) return Problems.Validation(http, "The font cannot be taken.", issues);

        byte[]? bytes = await AssetEndpoints.ReadBytes(http, MaxBytes, ct);
        string? format = bytes is null ? null : FontFile.FormatOf(bytes);
        if (format is null)
            return Problems.Validation(http, "The file cannot be used as a font.", [new Issue("file", $"Upload a TrueType, OpenType, WOFF or WOFF2 font of at most {MaxBytes / 1024 / 1024} MB.")]);

        bool faceItalic = italic == true;
        if (await db.Fonts.AnyAsync(f => f.TenantId == tenant.TenantId && f.Family == family && f.Weight == faceWeight && f.Italic == faceItalic, ct))
            return InUse(http, family);

        var entity = new FontEntity
        {
            Id = Guid.NewGuid(), TenantId = tenant.TenantId, Family = family, Weight = faceWeight, Italic = faceItalic, Format = format,
            FileName = string.IsNullOrWhiteSpace(name) ? $"{family}.{format}" : AssetEndpoints.SafeFileName(name, family, "font/" + format),
            SizeBytes = bytes!.Length, Content = bytes, CreatedAtUtc = DateTime.UtcNow
        };
        db.Fonts.Add(entity);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return InUse(http, family); }
        return Results.Created($"/api/v1/fonts/uploaded/{entity.Id}", new FontInfo(family, faceWeight, faceItalic ? "italic" : "normal", $"uploaded/{entity.Id}", "uploaded"));
    }

    static IResult InUse(HttpContext http, string family) =>
        Problems.Result(http, 409, "font-in-use", $"This face of '{family}' has already been uploaded.",
            "A font is never replaced, so published reports keep printing the same. Upload the new file under another family name.");

    static async Task<IResult> Uploaded(Guid id, HttpContext http, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        var font = await db.Fonts.AsNoTracking().Where(f => f.Id == id && f.TenantId == tenant.TenantId).Select(f => new { f.Format, f.Content }).FirstOrDefaultAsync(ct);
        if (font is null) return Problems.NotFound(http, "The font");
        http.Response.Headers.CacheControl = "private, max-age=86400";   // a font never changes once uploaded
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.Bytes(font.Content, FontFile.Describe(font.Format)!.Value.ContentType);
    }

    static IResult BuiltIn(string file, HttpContext http)
    {
        var bytes = FontRegistry.Read(file);
        if (bytes is null) return Problems.NotFound(http, "The font");
        http.Response.Headers.CacheControl = "private, max-age=86400";
        return Results.Bytes(bytes, "font/woff2");
    }

    /// <summary>The engine's stylesheet with every font this tenant can use, loaded from <paramref name="fontBase"/>, for the designer's canvas.</summary>
    static async Task<IResult> Stylesheet(HttpContext http, string? fontBase, ReportingDbContext db, TenantContext tenant, CancellationToken ct)
    {
        string from = fontBase ?? "/api/v1/fonts";
        if (!SafeBase().IsMatch(from))
            return Problems.Validation(http, "The request is not valid.", [new Issue("fontBase", "Must be a plain address without quotes or brackets.")]);
        var uploaded = await db.Fonts.AsNoTracking().Where(f => f.TenantId == tenant.TenantId)
            .Select(f => new { f.Id, f.Family, f.Weight, f.Italic, f.Format }).ToListAsync(ct);
        string own = string.Concat(uploaded.Select(f => FontRegistry.UploadedRule(new FontFile(f.Family, f.Weight, f.Italic, f.Format, []), $"{from.TrimEnd('/')}/uploaded/{f.Id}")));
        return Results.Content(FontRegistry.LinkedCss(from) + own + ElementCss.Stylesheet + "\n", "text/css; charset=utf-8");
    }

    /// <summary>The tenant's uploaded fonts in the given families, for embedding in a document.</summary>
    public static async Task<IReadOnlyList<FontFile>> LoadAsync(ReportingDbContext db, string tenantId, IReadOnlyCollection<string> families, CancellationToken ct)
    {
        var wanted = families.Where(f => !FontRegistry.IsBuiltIn(f)).ToList();
        if (wanted.Count == 0) return [];
        var rows = await db.Fonts.AsNoTracking().Where(f => f.TenantId == tenantId && wanted.Contains(f.Family))
            .Select(f => new { f.Family, f.Weight, f.Italic, f.Format, f.Content }).ToListAsync(ct);
        return rows.Select(f => new FontFile(f.Family, f.Weight, f.Italic, f.Format, f.Content)).ToList();
    }
}
