using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Phase0;

/// <summary>
/// Prints HTML to PDF with headless Chromium, driven through Playwright against the Chrome already installed
/// on this machine. Gotenberg wraps the same engine behind an HTTP API; see <see cref="GotenbergClient"/>.
/// </summary>
public sealed class ChromiumRenderer : IAsyncDisposable
{
    readonly IPlaywright _playwright;
    readonly IBrowser _browser;
    readonly IBrowserContext _context;
    readonly string _workDir;
    int _blocked;

    ChromiumRenderer(IPlaywright playwright, IBrowser browser, IBrowserContext context, string workDir)
    {
        _playwright = playwright; _browser = browser; _context = context; _workDir = workDir;
    }

    public string Version => _browser.Version;
    public int BlockedRequests => _blocked;

    public static async Task<ChromiumRenderer> StartAsync(string workDir)
    {
        var playwright = await Playwright.CreateAsync();
        var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Channel = "chrome", Headless = true });
        var context = await browser.NewContextAsync();
        var renderer = new ChromiumRenderer(playwright, browser, context, workDir);
        // The renderer must never reach the network: templates and data are untrusted input.
        await context.RouteAsync(new Regex("^https?://", RegexOptions.IgnoreCase), async route =>
        {
            Interlocked.Increment(ref renderer._blocked);
            await route.AbortAsync();
        });
        return renderer;
    }

    /// <summary>Writes the HTML and the font files into a folder and returns the file URL of the page.</summary>
    public string Stage(string name, string html, string fileName = "index.html")
    {
        var dir = Path.Combine(_workDir, name);
        Directory.CreateDirectory(dir);
        foreach (var f in Fonts.All)
        {
            var target = Path.Combine(dir, f.FileName);
            if (!File.Exists(target)) File.Copy(f.Path, target);
        }
        var file = Path.Combine(dir, fileName);
        File.WriteAllText(file, html, new UTF8Encoding(false));
        return new Uri(file).AbsoluteUri;
    }

    public async Task<byte[]> PdfAsync(string url, bool tagged = false)
    {
        var page = await _context.NewPageAsync();
        try
        {
            await page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.Load });
            await page.EvaluateAsync("() => document.fonts.ready.then(() => document.fonts.size)");
            return await page.PdfAsync(new PagePdfOptions { PreferCSSPageSize = true, PrintBackground = true, Tagged = tagged });
        }
        finally
        {
            if (!page.IsClosed) await page.CloseAsync();
        }
    }

    /// <summary>Median render time when one tab is kept open and navigated again, instead of opening a new tab each time.</summary>
    public async Task<long> MedianOnReusedPageAsync(string url, int runs)
    {
        var page = await _context.NewPageAsync();
        try
        {
            var times = new List<long>();
            for (int i = 0; i <= runs; i++)
            {
                var sw = Stopwatch.StartNew();
                await page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.Load });
                await page.EvaluateAsync("() => document.fonts.ready.then(() => document.fonts.size)");
                await page.PdfAsync(new PagePdfOptions { PreferCSSPageSize = true, PrintBackground = true });
                if (i > 0) times.Add(sw.ElapsedMilliseconds);   // the first pass warms the tab
            }
            times.Sort();
            return times[times.Count / 2];
        }
        finally
        {
            await page.CloseAsync();
        }
    }

    /// <summary>
    /// Starts a render and abandons it after <paramref name="budget"/> by closing its page.
    /// Returns what happened, and proves the browser is still usable afterwards.
    /// </summary>
    public async Task<(bool Cancelled, long ElapsedMs, string Detail)> PdfWithBudgetAsync(string url, TimeSpan budget)
    {
        var page = await _context.NewPageAsync();
        var sw = Stopwatch.StartNew();
        try
        {
            var render = Task.Run(async () =>
            {
                await page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.Load });
                return await page.PdfAsync(new PagePdfOptions { PreferCSSPageSize = true, PrintBackground = true });
            });
            var winner = await Task.WhenAny(render, Task.Delay(budget));
            if (winner == render)
            {
                var bytes = await render;
                return (false, sw.ElapsedMilliseconds, $"finished inside the budget ({bytes.Length / 1024} KB)");
            }
            await page.CloseAsync();
            try { await render; return (true, sw.ElapsedMilliseconds, "page closed; render returned anyway"); }
            catch (Exception ex) { return (true, sw.ElapsedMilliseconds, "render aborted: " + ex.GetType().Name); }
        }
        finally
        {
            if (!page.IsClosed) await page.CloseAsync();
        }
    }

    /// <summary>Line breaks of every .blk element as the browser lays them out on screen, which is what a designer canvas shows.</summary>
    public async Task<string> MeasureLinesAsync(string url)
    {
        const string script = """
            () => [...document.querySelectorAll('.blk')].map(el => {
              const node = el.firstChild, text = node.textContent, range = document.createRange();
              const lines = []; let lastTop = null, current = '';
              const re = /\S+/g; let m;
              while ((m = re.exec(text))) {
                range.setStart(node, m.index); range.setEnd(node, m.index + m[0].length);
                const top = Math.round(range.getClientRects()[0].top);
                if (lastTop !== null && Math.abs(top - lastTop) > 2) { lines.push(current.trim()); current = ''; }
                current += ' ' + m[0]; lastTop = top;
              }
              if (current) lines.push(current.trim());
              return { id: Number(el.dataset.id), lines };
            })
            """;
        var page = await _context.NewPageAsync();
        try
        {
            await page.SetViewportSizeAsync(1400, 900);
            await page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.Load });
            await page.EvaluateAsync("() => document.fonts.ready.then(() => document.fonts.size)");
            var result = await page.EvaluateAsync<JsonElement>(script);
            return result.GetRawText();
        }
        finally
        {
            await page.CloseAsync();
        }
    }

    /// <summary>Working set of the headless browser and all of its child processes, in megabytes.</summary>
    public static (int Processes, double Megabytes) BrowserMemory()
    {
        const string script =
            "$p = Get-CimInstance Win32_Process -Filter \"Name='chrome.exe'\" | Select-Object ProcessId, ParentProcessId, CommandLine, WorkingSetSize; " +
            "$ids = New-Object 'System.Collections.Generic.HashSet[int]'; " +
            "foreach ($r in $p) { if ($r.CommandLine -match 'playwright' -and $r.CommandLine -notmatch '--type=') { [void]$ids.Add([int]$r.ProcessId) } }; " +
            "$more = $true; while ($more) { $more = $false; foreach ($x in $p) { if ($ids.Contains([int]$x.ParentProcessId) -and -not $ids.Contains([int]$x.ProcessId)) { [void]$ids.Add([int]$x.ProcessId); $more = $true } } }; " +
            "$sum = ($p | Where-Object { $ids.Contains([int]$_.ProcessId) } | Measure-Object WorkingSetSize -Sum).Sum; \"$($ids.Count) $sum\"";
        try
        {
            var psi = new ProcessStartInfo("powershell") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("-NoProfile"); psi.ArgumentList.Add("-Command"); psi.ArgumentList.Add(script);
            using var proc = Process.Start(psi)!;
            var output = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit(20000);
            var parts = output.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 2 && double.TryParse(parts[1], out var bytes) ? (int.Parse(parts[0]), bytes / 1024 / 1024) : (0, 0);
        }
        catch
        {
            return (0, 0);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _context.CloseAsync();
        await _browser.CloseAsync();
        _playwright.Dispose();
    }
}

/// <summary>
/// Client for a running Gotenberg container (Chromium behind an HTTP API). Used only when one answers on
/// <c>GOTENBERG_URL</c> or http://localhost:3000, so the same reports can be re-run against it.
/// </summary>
public sealed class GotenbergClient(string baseUrl)
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public string BaseUrl => baseUrl;

    public async Task<bool> IsUpAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var response = await Http.GetAsync($"{baseUrl}/health", cts.Token);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<byte[]> HtmlToPdfAsync(string html, IReadOnlyDictionary<string, byte[]> assets, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(html)), "files", "index.html");
        foreach (var (name, bytes) in assets) form.Add(new ByteArrayContent(bytes), "files", name);
        form.Add(new StringContent("true"), "preferCssPageSize");
        form.Add(new StringContent("true"), "printBackground");
        using var response = await Http.PostAsync($"{baseUrl}/forms/chromium/convert/html", form, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
}
