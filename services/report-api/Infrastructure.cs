using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ReportContracts;

namespace ReportApi;

// ---------------------------------------------------------------------- tenancy

public sealed class ApiKeyEntry
{
    public string Key { get; set; } = "";
    public string TenantId { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>The tenant the current request acts for. Set once by <see cref="ApiKeyMiddleware"/>.</summary>
public sealed class TenantContext
{
    public string TenantId { get; set; } = "";
    public string ClientName { get; set; } = "";
}

/// <summary>
/// Every /api/v1 route except /health needs an X-Api-Key header. A key belongs to exactly one tenant.
/// Keys are compared by hash in constant time.
/// </summary>
public sealed class ApiKeyMiddleware(RequestDelegate next, IConfiguration configuration)
{
    readonly List<(byte[] Hash, ApiKeyEntry Entry)> _keys =
        (configuration.GetSection("ApiKeys").Get<List<ApiKeyEntry>>() ?? [])
        .Where(k => k.Key.Length >= 16 && k.TenantId.Length > 0)
        .Select(k => (SHA256.HashData(Encoding.UTF8.GetBytes(k.Key)), k)).ToList();

    public async Task InvokeAsync(HttpContext context, TenantContext tenant)
    {
        var path = context.Request.Path;
        if (!path.StartsWithSegments("/api/v1") || path.StartsWithSegments("/api/v1/health"))
        {
            await next(context);
            return;
        }

        var presented = SHA256.HashData(Encoding.UTF8.GetBytes(context.Request.Headers["X-Api-Key"].ToString()));
        ApiKeyEntry? match = null;
        foreach (var (hash, entry) in _keys)
            if (CryptographicOperations.FixedTimeEquals(hash, presented)) match = entry;

        if (match is null)
        {
            await Problems.Write(context, 401, "unauthorized", "The API key is missing or not recognised.",
                "Send a valid key in the X-Api-Key header.");
            return;
        }

        tenant.TenantId = match.TenantId;
        tenant.ClientName = match.Name;
        await next(context);
    }
}

// ---------------------------------------------------------------------- correlation and request log

public sealed partial class CorrelationMiddleware(RequestDelegate next, ILogger<CorrelationMiddleware> logger)
{
    public const string Header = "X-Correlation-Id";

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex Safe();

    public async Task InvokeAsync(HttpContext context, TenantContext tenant)
    {
        string supplied = context.Request.Headers[Header].ToString();
        string id = Safe().IsMatch(supplied) ? supplied : Guid.NewGuid().ToString("N");
        context.Items[Header] = id;
        context.Response.Headers[Header] = id;

        var watch = Stopwatch.StartNew();
        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id }))
        {
            await next(context);
            // Sizes and timings only. Request bodies carry business data and are never logged.
            logger.LogInformation("{Method} {Path} -> {Status} in {Elapsed} ms, tenant {Tenant}, request {RequestBytes} bytes, correlation {CorrelationId}",
                context.Request.Method, context.Request.Path.Value, context.Response.StatusCode, watch.ElapsedMilliseconds,
                tenant.TenantId.Length > 0 ? tenant.TenantId : "-", context.Request.ContentLength ?? 0, id);
        }
    }
}

// ---------------------------------------------------------------------- problem details

public static class Problems
{
    const string TypeBase = "https://universal-reporting/errors/";

    static object Body(HttpContext context, int status, string type, string title, string? detail, IEnumerable<Issue>? errors) => new
    {
        type = TypeBase + type,
        title,
        status,
        detail,
        correlationId = context.Items[CorrelationMiddleware.Header] as string,
        errors = errors?.ToList()
    };

    public static IResult Result(HttpContext context, int status, string type, string title, string? detail = null, IEnumerable<Issue>? errors = null) =>
        Results.Json(Body(context, status, type, title, detail, errors), statusCode: status, contentType: "application/problem+json");

    public static Task Write(HttpContext context, int status, string type, string title, string? detail = null)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(Body(context, status, type, title, detail, null), options: null, contentType: "application/problem+json");
    }

    public static IResult Validation(HttpContext context, string title, IEnumerable<Issue> errors)
    {
        var list = errors.ToList();
        return Result(context, 422, "validation", title, list.Count == 1 ? "1 problem was found." : $"{list.Count} problems were found.", list);
    }

    public static IResult NotFound(HttpContext context, string what) =>
        Result(context, 404, "not-found", $"{what} was not found.");
}
