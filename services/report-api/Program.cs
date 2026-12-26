using Microsoft.EntityFrameworkCore;
using ReportApi;
using ReportApi.Data;
using ReportApi.Endpoints;
using ReportApi.Jobs;
using ReportContracts;
using ReportRenderers.Pdf;

var builder = WebApplication.CreateBuilder(args);

// Largest body any route accepts. Template routes apply their own, smaller limit.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = ReportEndpoints.MaxRenderBytes);

builder.Services.AddProblemDetails();
builder.Services.AddApiDocs();
builder.Services.AddScoped<TenantContext>();

// Template storage. SQL Server is the supported database; the model itself is provider-neutral.
builder.Services.AddDbContext<ReportingDbContext>(db =>
    db.UseSqlServer(builder.Configuration["Database:ConnectionString"]));

// PDF renderer: a Gotenberg container in production, a locally installed browser for development.
var pdf = builder.Configuration.GetSection("Pdf").Get<PdfRendererOptions>() ?? new PdfRendererOptions();
builder.Services.AddSingleton(pdf);
if (pdf.Renderer.Equals("Gotenberg", StringComparison.OrdinalIgnoreCase))
{
    // No time limit of its own: each render carries one, and a job's can be longer than the client's default.
    builder.Services.AddHttpClient("gotenberg", client => client.Timeout = Timeout.InfiniteTimeSpan);
    builder.Services.AddSingleton<IPdfRenderer>(services =>
        new GotenbergPdfRenderer(services.GetRequiredService<IHttpClientFactory>().CreateClient("gotenberg"), pdf));
}
else
{
    builder.Services.AddSingleton<IPdfRenderer>(_ => new LocalChromiumPdfRenderer(pdf));
}

// Queued jobs: a line in memory, one worker, and a sweep that removes outputs past their time.
// The options are read when first needed, from the configuration the host ends up with.
builder.Services.AddSingleton(services => services.GetRequiredService<IConfiguration>().GetSection("Jobs").Get<JobOptions>() ?? new JobOptions());
builder.Services.AddSingleton<JobQueue>();
builder.Services.AddHostedService<JobWorker>();
builder.Services.AddHostedService<JobCleanup>();
// Webhooks go only to listed hosts, never follow a redirect, and wait a short time for an answer.
builder.Services.AddHttpClient("webhooks", client => client.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });

var app = builder.Build();

app.UseExceptionHandler();   // unexpected errors become a problem response with no internal detail
app.UseMiddleware<CorrelationMiddleware>();
app.UseMiddleware<ApiKeyMiddleware>();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
    if (!db.Database.IsSqlServer())
        await db.Database.EnsureCreatedAsync();                       // test databases
    else if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
        await db.Database.MigrateAsync();                             // development convenience; production runs migrations on deploy
}

app.UseApiDocs();

var api = app.MapGroup("/api/v1");
api.MapGet("/health", (IPdfRenderer renderer) => Results.Ok(new Health("ok", renderer.Name))).WithTags("Service")
    .Describe("Is the service running", "Also names the PDF renderer in use. Needs no API key.").Produces<Health>();
TemplateEndpoints.Map(api);
ReportEndpoints.Map(api);
AssetEndpoints.Map(api);
JobEndpoints.Map(api);
FontEndpoints.Map(api);
DesignerEndpoints.Map(api);

app.Run();

/// <summary>Exposed so the integration tests can host the API in memory.</summary>
public partial class Program;
