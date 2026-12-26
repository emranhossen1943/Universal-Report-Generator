using System.IO.Compression;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using ReportApi.Data;
using ReportApi.Endpoints;
using ReportContracts;
using ReportEngine;
using ReportRenderers.Excel;
using ReportRenderers.Pdf;
using ReportTemplate;

namespace ReportApi.Jobs;

public sealed class JobOptions
{
    /// <summary>The most documents one job may ask for.</summary>
    public int MaxItems { get; set; } = 500;
    /// <summary>The most jobs that may wait at once. Beyond it a new job is refused until one has run.</summary>
    public int MaxQueued { get; set; } = 100;
    /// <summary>Time allowed for one document of a job. Longer than an inline render, because nobody is waiting on the line.</summary>
    public int ItemTimeoutSeconds { get; set; } = 60;
    /// <summary>How long a finished job's output can be downloaded.</summary>
    public double OutputHours { get; set; } = 24;
    /// <summary>Hosts a webhook may be sent to. Empty means webhooks are off.</summary>
    public string[] WebhookHosts { get; set; } = [];
}

/// <summary>What a job needs to run. It is held in memory only, so the data a host sent is never written to disk.</summary>
public sealed record QueuedJob(Guid Id, string TenantId, Template Template, string Format, FormatOptions Formats, IReadOnlyList<(string Name, JsonElement Data)> Items);

/// <summary>The line of jobs waiting to run.</summary>
public sealed class JobQueue(JobOptions options)
{
    readonly Channel<QueuedJob> _channel = Channel.CreateBounded<QueuedJob>(new BoundedChannelOptions(options.MaxQueued) { SingleReader = true });

    public bool TryAdd(QueuedJob job) => _channel.Writer.TryWrite(job);

    public IAsyncEnumerable<QueuedJob> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

/// <summary>
/// Runs queued jobs, one at a time, so inline renders keep most of the renderer to themselves.
/// Each document is rendered on its own: one that fails is noted and the rest go on.
/// </summary>
public sealed class JobWorker(JobQueue queue, IServiceScopeFactory scopes, IPdfRenderer renderer, JobOptions options, IHttpClientFactory http, ILogger<JobWorker> log)
    : BackgroundService
{
    public const string RestartMessage = "The service restarted before this job finished. Send it again.";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await FailInterruptedAsync(stoppingToken);
        await foreach (var job in queue.ReadAllAsync(stoppingToken))
        {
            try { await RunAsync(job, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                // The message of an unexpected error may hold anything, so it is logged by type only and not stored.
                log.LogError("Job {JobId} stopped on an unexpected {Error}", job.Id, ex.GetType().Name);
                await FinishAsync(job.Id, "failed", null, null, null, [new JobFailure(0, "", "The job stopped on an unexpected error.")], CancellationToken.None);
            }
        }
    }

    /// <summary>Jobs that were waiting or running when the service last stopped cannot be resumed: their data was only in memory.</summary>
    async Task FailInterruptedAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var interrupted = await db.Jobs.Where(j => j.Status == "queued" || j.Status == "running").ToListAsync(ct);
        foreach (var job in interrupted)
        {
            job.Status = "failed";
            job.FinishedAtUtc = DateTime.UtcNow;
            job.FailuresJson = JsonSerializer.Serialize(new[] { new JobFailure(0, "", RestartMessage) }, JobEndpoints.Web);
        }
        if (interrupted.Count > 0) await db.SaveChangesAsync(ct);
    }

    async Task RunAsync(QueuedJob job, CancellationToken ct)
    {
        IReadOnlyDictionary<string, ImageData> assets;
        IReadOnlyList<FontFile> fonts;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
            var row = await db.Jobs.FirstOrDefaultAsync(j => j.Id == job.Id, ct);
            if (row is null) return;
            row.Status = "running";
            row.StartedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            assets = await AssetEndpoints.LoadAsync(db, job.TenantId, ReportHtml.AssetKeys(job.Template), ct);
            fonts = await FontEndpoints.LoadAsync(db, job.TenantId, ReportHtml.FontFamilies(job.Template), ct);
        }

        string extension = job.Format == "xlsx" ? "xlsx" : "pdf";
        var files = new List<(string Name, byte[] Content)>();
        var failures = new List<JobFailure>();
        for (int i = 0; i < job.Items.Count; i++)
        {
            var (name, data) = job.Items[i];
            try
            {
                byte[] content;
                if (job.Format == "xlsx")
                {
                    content = ExcelReport.Render(job.Template, data, job.Formats);
                }
                else
                {
                    string html = ReportHtml.Render(job.Template, data, assets, job.Formats, fonts).Html;
                    using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    budget.CancelAfter(TimeSpan.FromSeconds(options.ItemTimeoutSeconds));
                    content = await renderer.RenderAsync(html, budget.Token);
                }
                files.Add(($"{name}.{extension}", content));
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                failures.Add(new JobFailure(i + 1, name, $"The document took longer than {options.ItemTimeoutSeconds} seconds and was cancelled."));
            }
            catch (PdfRenderException)
            {
                failures.Add(new JobFailure(i + 1, name, "The PDF renderer could not produce the document."));
            }
            catch (NoTableException)
            {
                failures.Add(new JobFailure(i + 1, name, "The template has no table, so it cannot be made into a spreadsheet."));
            }
            catch (NotSupportedYetException ex)
            {
                failures.Add(new JobFailure(i + 1, name, string.Join(" ", ex.Features.Select(f => f.Message))));
            }
            await ProgressAsync(job.Id, files.Count, failures.Count, ct);
        }

        // One document is its own file. Several are zipped.
        byte[]? output = null;
        string? fileName = null, contentType = null;
        if (files.Count == 1 && job.Items.Count == 1)
        {
            output = files[0].Content;
            fileName = $"{job.Template.Key}-{files[0].Name}";
            contentType = job.Format == "xlsx" ? ExcelReport.ContentType : "application/pdf";
        }
        else if (files.Count > 0)
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var (name, content) in files)
                {
                    await using var entry = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
                    await entry.WriteAsync(content, ct);
                }
            }
            output = stream.ToArray();
            fileName = $"{job.Template.Key}-{job.Id.ToString("N")[..8]}.zip";
            contentType = "application/zip";
        }

        string status = files.Count == 0 ? "failed" : failures.Count == 0 ? "succeeded" : "partial";
        await FinishAsync(job.Id, status, output, fileName, contentType, failures, ct);
    }

    async Task ProgressAsync(Guid id, int done, int failed, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        if (await db.Jobs.FirstOrDefaultAsync(j => j.Id == id, ct) is not { } row) return;
        row.Done = done;
        row.Failed = failed;
        await db.SaveChangesAsync(ct);
    }

    async Task FinishAsync(Guid id, string status, byte[]? output, string? fileName, string? contentType, IReadOnlyList<JobFailure> failures, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        if (await db.Jobs.FirstOrDefaultAsync(j => j.Id == id, ct) is not { } row) return;
        row.Status = status;
        row.Failed = failures.Count(f => f.Item > 0);
        row.FailuresJson = failures.Count > 0 ? JsonSerializer.Serialize(failures, JobEndpoints.Web) : null;
        row.Output = output;
        row.OutputFileName = fileName;
        row.OutputContentType = contentType;
        row.FinishedAtUtc = DateTime.UtcNow;
        row.ExpiresAtUtc = output is null ? null : row.FinishedAtUtc.Value.AddHours(options.OutputHours);
        await db.SaveChangesAsync(ct);

        if (row.WebhookUrl is null) return;
        row.WebhookResult = await CallWebhookAsync(row);
        await db.SaveChangesAsync(CancellationToken.None);
    }

    /// <summary>Tells the host the job is over. The call carries the job's status, never its data or its output.</summary>
    async Task<string> CallWebhookAsync(JobEntity row)
    {
        try
        {
            using var client = http.CreateClient("webhooks");
            using var response = await client.PostAsJsonAsync(row.WebhookUrl, JobEndpoints.Status(row), JobEndpoints.Web);
            return response.IsSuccessStatusCode ? $"Delivered, answer {(int)response.StatusCode}." : $"Not accepted, answer {(int)response.StatusCode}.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return "Not delivered: the address did not answer.";
        }
    }
}

/// <summary>Removes the output of jobs past their time, and the record of jobs a week older than that.</summary>
public sealed class JobCleanup(IServiceScopeFactory scopes, ILogger<JobCleanup> log) : BackgroundService
{
    static readonly TimeSpan Every = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Every);
        do
        {
            try { await SweepAsync(scopes, DateTime.UtcNow, stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning("Cleaning up finished jobs failed with {Error}", ex.GetType().Name); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public static async Task SweepAsync(IServiceScopeFactory scopes, DateTime now, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var expired = await db.Jobs.Where(j => j.Output != null && j.ExpiresAtUtc != null && j.ExpiresAtUtc < now).ToListAsync(ct);
        foreach (var job in expired) job.Output = null;
        var old = await db.Jobs.Where(j => j.CreatedAtUtc < now.AddDays(-8)).ToListAsync(ct);
        db.Jobs.RemoveRange(old);
        if (expired.Count > 0 || old.Count > 0) await db.SaveChangesAsync(ct);
    }
}
