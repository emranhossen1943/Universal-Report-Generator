using System.Net;
using ReportRenderers.Pdf;

namespace UniversalReporting.Tests;

/// <summary>The Gotenberg client against a stand-in for the container: what it sends, how many at once, and how it fails.</summary>
public class GotenbergRendererTests
{
    sealed class Container(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => answer(request, cancellationToken);
    }

    static GotenbergPdfRenderer Renderer(int maxParallel, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) =>
        new(new HttpClient(new Container(answer)), new PdfRendererOptions { GotenbergUrl = "http://pdf.test:3000/", MaxParallel = maxParallel });

    static HttpResponseMessage Pdf() => new(HttpStatusCode.OK) { Content = new ByteArrayContent("%PDF-"u8.ToArray()) };

    [Fact]
    public async Task Sends_the_document_with_the_page_size_from_its_css_and_its_backgrounds()
    {
        string? address = null, body = null;
        var renderer = Renderer(1, async (request, ct) =>
        {
            address = request.RequestUri!.ToString();
            body = await request.Content!.ReadAsStringAsync(ct);
            return Pdf();
        });

        var pdf = await renderer.RenderAsync("<p>হিসাব</p>", CancellationToken.None);

        Assert.Equal("%PDF-"u8.ToArray(), pdf);
        Assert.Equal("http://pdf.test:3000/forms/chromium/convert/html", address);
        Assert.Contains("index.html", body);
        Assert.Contains("<p>হিসাব</p>", body);
        Assert.Contains("preferCssPageSize", body);
        Assert.Contains("printBackground", body);
    }

    [Fact]
    public async Task Never_sends_more_at_once_than_the_limit()
    {
        int now = 0, most = 0;
        var renderer = Renderer(2, async (_, ct) =>
        {
            int running = Interlocked.Increment(ref now);
            lock (this) most = Math.Max(most, running);
            await Task.Delay(30, ct);
            Interlocked.Decrement(ref now);
            return Pdf();
        });

        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => renderer.RenderAsync("<p>x</p>", CancellationToken.None)));

        Assert.Equal(2, most);
    }

    [Fact]
    public async Task A_render_that_runs_out_of_time_while_waiting_is_never_sent_and_the_next_one_works()
    {
        int sent = 0;
        var release = new TaskCompletionSource();
        var renderer = Renderer(1, async (_, _) =>
        {
            Interlocked.Increment(ref sent);
            await release.Task;
            return Pdf();
        });

        var first = renderer.RenderAsync("<p>first</p>", CancellationToken.None);
        using var budget = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => renderer.RenderAsync("<p>waiting</p>", budget.Token));
        Assert.Equal(1, sent);

        release.SetResult();
        await first;
        await renderer.RenderAsync("<p>next</p>", CancellationToken.None);
        Assert.Equal(2, sent);
    }

    [Fact]
    public async Task A_refusal_or_a_missing_container_is_a_render_failure_and_frees_its_place()
    {
        int call = 0;
        var renderer = Renderer(1, (_, _) => ++call switch
        {
            1 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)),
            2 => throw new HttpRequestException("refused"),
            _ => Task.FromResult(Pdf()),
        });

        var refused = await Assert.ThrowsAsync<PdfRenderException>(() => renderer.RenderAsync("<p>x</p>", CancellationToken.None));
        Assert.Contains("503", refused.Message);
        await Assert.ThrowsAsync<PdfRenderException>(() => renderer.RenderAsync("<p>x</p>", CancellationToken.None));
        Assert.NotEmpty(await renderer.RenderAsync("<p>x</p>", CancellationToken.None));
    }
}
