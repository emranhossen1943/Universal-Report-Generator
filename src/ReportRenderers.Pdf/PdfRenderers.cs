using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace ReportRenderers.Pdf;

/// <summary>Prints HTML with print CSS to PDF. The page size and margins come from the document's @page rule.</summary>
public interface IPdfRenderer
{
    string Name { get; }

    /// <summary>
    /// Renders one document. Cancelling <paramref name="cancellationToken"/> abandons the render;
    /// the renderer stays usable afterwards.
    /// </summary>
    Task<byte[]> RenderAsync(string html, CancellationToken cancellationToken);
}

public sealed class PdfRenderException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class PdfRendererOptions
{
    /// <summary>LocalChromium (a browser installed on this machine) or Gotenberg (a container over HTTP).</summary>
    public string Renderer { get; set; } = "LocalChromium";
    /// <summary>An address, not "localhost": on Windows that name can cost two seconds for each new connection.</summary>
    public string GotenbergUrl { get; set; } = "http://127.0.0.1:3000";
    /// <summary>Which installed browser Playwright drives: chrome or msedge.</summary>
    public string BrowserChannel { get; set; } = "chrome";
    public int MaxParallel { get; set; } = 4;
    public int TimeoutSeconds { get; set; } = 5;
}

/// <summary>
/// Headless Chromium on this machine, driven through Playwright. Meant for development and for hosts without
/// a container runtime. It keeps one browser open, limits parallel renders and blocks all network access.
/// </summary>
public sealed class LocalChromiumPdfRenderer(PdfRendererOptions options) : IPdfRenderer, IAsyncDisposable
{
    readonly SemaphoreSlim _parallel = new(Math.Max(1, options.MaxParallel));
    readonly SemaphoreSlim _start = new(1, 1);
    IPlaywright? _playwright;
    IBrowser? _browser;
    IBrowserContext? _context;

    public string Name => $"LocalChromium ({options.BrowserChannel})";

    async Task<IBrowserContext> ContextAsync()
    {
        if (_context is not null) return _context;
        await _start.WaitAsync();
        try
        {
            if (_context is not null) return _context;
            _playwright = await Playwright.CreateAsync();
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Channel = options.BrowserChannel, Headless = true });
            var context = await _browser.NewContextAsync(new BrowserNewContextOptions { JavaScriptEnabled = false });
            // Templates and data are untrusted, so a document must never reach the network.
            await context.RouteAsync(new Regex("^(https?|wss?|ftp):", RegexOptions.IgnoreCase), route => route.AbortAsync());
            return _context = context;
        }
        catch (PlaywrightException ex)
        {
            throw new PdfRenderException($"The local browser '{options.BrowserChannel}' could not be started.", ex);
        }
        finally
        {
            _start.Release();
        }
    }

    public async Task<byte[]> RenderAsync(string html, CancellationToken cancellationToken)
    {
        await _parallel.WaitAsync(cancellationToken);
        try
        {
            var context = await ContextAsync();
            var page = await context.NewPageAsync();
            // Closing the tab is how a render is abandoned. Phase 0 measured this at under half a second.
            await using var registration = cancellationToken.Register(() => _ = page.CloseAsync());
            try
            {
                await page.SetContentAsync(html, new PageSetContentOptions { WaitUntil = WaitUntilState.Load });
                // Fonts are embedded in the document. Wait until they are ready, or text could print in a fallback font.
                await page.EvaluateAsync("() => document.fonts.ready.then(() => document.fonts.size)");
                return await page.PdfAsync(new PagePdfOptions { PreferCSSPageSize = true, PrintBackground = true });
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException("The render was cancelled.", cancellationToken);
            }
            catch (PlaywrightException ex)
            {
                throw new PdfRenderException("The browser failed to print the document.", ex);
            }
            finally
            {
                if (!page.IsClosed) await page.CloseAsync();
            }
        }
        finally
        {
            _parallel.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_context is not null) await _context.CloseAsync();
        if (_browser is not null) await _browser.CloseAsync();
        _playwright?.Dispose();
    }
}

/// <summary>
/// A Gotenberg container: the same Chromium engine behind an HTTP API. The intended production renderer.
/// Blocking scripts and network access is the container's job; docs/deployment.md has the flags.
/// </summary>
public sealed class GotenbergPdfRenderer(HttpClient http, PdfRendererOptions options) : IPdfRenderer
{
    // Renders wait here, not in the container, so one that runs out of time while waiting costs the container nothing.
    readonly SemaphoreSlim _parallel = new(Math.Max(1, options.MaxParallel));

    public string Name => $"Gotenberg ({options.GotenbergUrl})";

    public async Task<byte[]> RenderAsync(string html, CancellationToken cancellationToken)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(html)), "files", "index.html");
        form.Add(new StringContent("true"), "preferCssPageSize");
        form.Add(new StringContent("true"), "printBackground");
        await _parallel.WaitAsync(cancellationToken);
        try
        {
            using var response = await http.PostAsync(options.GotenbergUrl.TrimEnd('/') + "/forms/chromium/convert/html", form, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new PdfRenderException($"Gotenberg answered {(int)response.StatusCode}.");
            return await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new PdfRenderException("Gotenberg could not be reached.", ex);
        }
        finally
        {
            _parallel.Release();
        }
    }
}
