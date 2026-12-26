using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Phase0;
using Fonts = Phase0.Fonts;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

// Phase 0 proof of concept: render three report types on two engines and record what happened.
// Output goes to poc/phase0/out (not committed). Run verify.py afterwards to check the PDFs themselves.

bool extrasOnly = args.Contains("extras");
var outDir = Path.GetFullPath(args.FirstOrDefault(a => a != "extras") ?? Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "out"));
Directory.CreateDirectory(outDir);
var results = new Dictionary<string, object?>();
void Save(string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(outDir, name), bytes);
void Log(string message) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");

QuestReports.Init();
await using var chromium = await ChromiumRenderer.StartAsync(Path.Combine(outDir, "html"));
var gotenberg = new GotenbergClient(Environment.GetEnvironmentVariable("GOTENBERG_URL") ?? "http://localhost:3000");
bool gotenbergUp = await gotenberg.IsUpAsync();

results["environment"] = new
{
    runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
    os = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
    processors = Environment.ProcessorCount,
    chromium = chromium.Version,
    playwright = typeof(Microsoft.Playwright.IPlaywright).Assembly.GetName().Version?.ToString(),
    questPdf = typeof(Document).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
    closedXml = typeof(ClosedXML.Excel.XLWorkbook).Assembly.GetName().Version?.ToString(),
    gotenberg = gotenbergUp ? gotenberg.BaseUrl : "not running; Chromium leg used local Chrome only",
    fonts = Fonts.All.Select(f => new { f.Family, file = Path.GetFileName(f.Path), sizeKb = new FileInfo(f.Path).Length / 1024 })
};
Log($"Chromium {chromium.Version}; Gotenberg {(gotenbergUp ? "up" : "not running")}");

// ------------------------------------------------------------------ extras: two targeted experiments (dotnet run -- extras)

if (extrasOnly)
{
    var extras = new Dictionary<string, object?>();
    var card = HtmlReports.AdmitCards(SampleData.Candidates(1));

    // 1. Where does Chromium's fixed cost per document go?
    var blankUrl = chromium.Stage("overhead", "<!DOCTYPE html><html><body><p>x</p></body></html>", "blank.html");
    var plainUrl = chromium.Stage("overhead", card.Replace(Fonts.FontFaceCss(), ""), "card-system-fonts.html");
    var cardUrl = chromium.Stage("overhead", card, "card.html");
    extras["chromiumOverhead"] = new
    {
        blankPageNewTabMs = (await TimeAsync(() => chromium.PdfAsync(blankUrl), 10)).MedianMs,
        cardWithoutFontFilesNewTabMs = (await TimeAsync(() => chromium.PdfAsync(plainUrl), 10)).MedianMs,
        cardWithFontFilesNewTabMs = (await TimeAsync(() => chromium.PdfAsync(cardUrl), 10)).MedianMs,
        cardWithFontFilesReusedTabMs = await chromium.MedianOnReusedPageAsync(cardUrl, 10),
        blankPageReusedTabMs = await chromium.MedianOnReusedPageAsync(blankUrl, 10)
    };

    // 2. Does a group heading stay with its first row at a page break? 240 groups of two rows each.
    var small = SampleData.Sales(480, seed: 9).Select((r, i) => r with { Region = $"Group {i / 2:000}" }).ToList();
    Save("many-groups.chromium.pdf", await chromium.PdfAsync(chromium.Stage("many-groups", HtmlReports.GroupedSales(small))));
    Save("many-groups.questpdf.pdf", QuestReports.GroupedSales(small));
    Save("long-table-5000.questpdf.pdf", QuestReports.GroupedSales(SampleData.Sales(5000, seed: 5)));

    File.WriteAllText(Path.Combine(outDir, "extras.json"), JsonSerializer.Serialize(extras, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine(JsonSerializer.Serialize(extras, new JsonSerializerOptions { WriteIndented = true }));
    return;
}

// ------------------------------------------------------------------ data

var one = SampleData.Candidates(1);
var batch = SampleData.Candidates(200);
var sales = SampleData.Sales(600);
var (days, attendance) = SampleData.Attendance(120);
var blocks = HtmlReports.WrapBlocks();
var longSales = SampleData.Sales(5000, seed: 5);
var fontAssets = Fonts.AsAssets();

// ------------------------------------------------------------------ the report cases

var cases = new (string Name, string Html, Func<byte[]> Quest, int WarmRuns)[]
{
    ("admit-card", HtmlReports.AdmitCards(one), () => QuestReports.AdmitCards(one), 5),
    ("admit-card-legal", HtmlReports.AdmitCards(one, "8.5in 14in"), () => QuestReports.AdmitCards(one, new PageSize(8.5f, 14f, Unit.Inch)), 3),
    ("admit-cards-200", HtmlReports.AdmitCards(batch), () => QuestReports.AdmitCards(batch), 3),
    ("grouped-sales", HtmlReports.GroupedSales(sales), () => QuestReports.GroupedSales(sales), 5),
    ("attendance-matrix", HtmlReports.AttendanceMatrix(days, attendance), () => QuestReports.AttendanceMatrix(days, attendance), 5),
    ("wrap-test", HtmlReports.WrapTest(blocks), () => QuestReports.WrapTest(blocks), 1),
    ("long-table-5000", HtmlReports.GroupedSales(longSales), () => QuestReports.GroupedSales(longSales), 1),
};

var timings = new List<object>();
var urls = new Dictionary<string, string>();
foreach (var (name, html, quest, warmRuns) in cases)
{
    var url = urls[name] = chromium.Stage(name, html);
    var (chromePdf, chromeCold, chromeWarm) = await TimeAsync(() => chromium.PdfAsync(url), warmRuns);
    Save($"{name}.chromium.pdf", chromePdf);

    long? gotCold = null, gotWarm = null; int? gotKb = null;
    if (gotenbergUp)
    {
        var (gotPdf, c, w) = await TimeAsync(() => gotenberg.HtmlToPdfAsync(html, fontAssets), warmRuns);
        Save($"{name}.gotenberg.pdf", gotPdf);
        (gotCold, gotWarm, gotKb) = (c, w, gotPdf.Length / 1024);
    }

    var (questPdf, questCold, questWarm) = await TimeAsync(() => Task.FromResult(quest()), warmRuns);
    Save($"{name}.questpdf.pdf", questPdf);

    timings.Add(new
    {
        report = name, htmlKb = Encoding.UTF8.GetByteCount(html) / 1024,
        chromium = new { firstMs = chromeCold, medianMs = chromeWarm, pdfKb = chromePdf.Length / 1024 },
        gotenberg = gotenbergUp ? new { firstMs = gotCold, medianMs = gotWarm, pdfKb = gotKb } : null,
        questPdf = new { firstMs = questCold, medianMs = questWarm, pdfKb = questPdf.Length / 1024 }
    });
    Log($"{name}: chromium {chromeWarm} ms, questpdf {questWarm} ms");
}
results["timings"] = timings;

// ------------------------------------------------------------------ wrap test: what the browser shows on screen

File.WriteAllText(Path.Combine(outDir, "wrap-test.browser-lines.json"), await chromium.MeasureLinesAsync(urls["wrap-test"]));
File.WriteAllText(Path.Combine(outDir, "wrap-test.blocks.json"), JsonSerializer.Serialize(blocks));

// ------------------------------------------------------------------ tagged (accessible) PDF from Chromium

Save("grouped-sales.chromium.tagged.pdf", await chromium.PdfAsync(urls["grouped-sales"], tagged: true));

// ------------------------------------------------------------------ Excel from the same data

var workbook = MatrixExcel.Build(days, attendance);
Save("attendance-matrix.xlsx", workbook);
results["excel"] = MatrixExcel.Inspect(workbook, days.Count, attendance.Count);
Log("excel written and re-read");

// ------------------------------------------------------------------ network isolation

{
    int before = chromium.BlockedRequests;
    var html = "<!DOCTYPE html><html><head><link rel='stylesheet' href='http://example.invalid/site.css'></head><body>" +
               "<p>Template that tries to reach the network.</p><img src='https://example.invalid/pixel.png' alt='x'></body></html>";
    var pdf = await chromium.PdfAsync(chromium.Stage("network-test", html));
    results["networkIsolation"] = new { outboundRequestsAttempted = 2, blocked = chromium.BlockedRequests - before, renderStillSucceeded = pdf.Length > 0 };
    Log($"network test: blocked {chromium.BlockedRequests - before} of 2");
}

// ------------------------------------------------------------------ cancelling a render that exceeds its budget

{
    var (cancelled, elapsedMs, detail) = await chromium.PdfWithBudgetAsync(urls["long-table-5000"], TimeSpan.FromMilliseconds(400));
    var sw = Stopwatch.StartNew();
    var after = await chromium.PdfAsync(urls["admit-card"]);
    var cancellable = typeof(GenerateExtensions).GetMethods()
        .Where(m => m.Name.StartsWith("GeneratePdf") && m.GetParameters().Any(p => p.ParameterType == typeof(CancellationToken)))
        .Select(m => m.ToString()).ToList();
    results["cancellation"] = new
    {
        chromium = new { budgetMs = 400, cancelled, returnedAfterMs = elapsedMs, detail, nextRenderOk = after.Length > 0, nextRenderMs = sw.ElapsedMilliseconds },
        questPdf = new { generatePdfOverloadsWithCancellationToken = cancellable.Count, note = cancellable.Count == 0 ? "GeneratePdf is synchronous and takes no CancellationToken; a budget needs a separate worker process" : string.Join("; ", cancellable) }
    };
    Log($"cancellation: chromium cancelled={cancelled} after {elapsedMs} ms; questpdf token overloads={cancellable.Count}");
}

// ------------------------------------------------------------------ batch: 200 separate documents

{
    var htmls = batch.Select(c => HtmlReports.AdmitCards([c])).ToList();
    var batchUrls = htmls.Select((h, i) => chromium.Stage("batch", h, $"doc-{i:000}.html")).ToList();

    var sw = Stopwatch.StartNew();
    foreach (var u in batchUrls) await chromium.PdfAsync(u);
    long chromeSeq = sw.ElapsedMilliseconds;

    sw.Restart();
    using (var gate = new SemaphoreSlim(4))
        await Task.WhenAll(batchUrls.Select(async u => { await gate.WaitAsync(); try { await chromium.PdfAsync(u); } finally { gate.Release(); } }));
    long chromePar = sw.ElapsedMilliseconds;
    var (chromeProcs, chromeMb) = ChromiumRenderer.BrowserMemory();

    long? gotSeq = null, gotPar = null;
    if (gotenbergUp)
    {
        sw.Restart();
        foreach (var h in htmls) await gotenberg.HtmlToPdfAsync(h, fontAssets);
        gotSeq = sw.ElapsedMilliseconds;
        sw.Restart();
        using var gate = new SemaphoreSlim(4);
        await Task.WhenAll(htmls.Select(async h => { await gate.WaitAsync(); try { await gotenberg.HtmlToPdfAsync(h, fontAssets); } finally { gate.Release(); } }));
        gotPar = sw.ElapsedMilliseconds;
    }

    using var self = Process.GetCurrentProcess();
    self.Refresh();
    double beforeMb = self.WorkingSet64 / 1024d / 1024d;
    sw.Restart();
    foreach (var c in batch) QuestReports.AdmitCards([c]);
    long questSeq = sw.ElapsedMilliseconds;
    sw.Restart();
    Parallel.ForEach(batch, new ParallelOptions { MaxDegreeOfParallelism = 4 }, c => QuestReports.AdmitCards([c]));
    long questPar = sw.ElapsedMilliseconds;
    self.Refresh();

    results["batch200"] = new
    {
        documents = batch.Count,
        chromium = new { sequentialMs = chromeSeq, parallel4Ms = chromePar, perDocumentMs = chromeSeq / (double)batch.Count, browserProcesses = chromeProcs, browserWorkingSetMb = Math.Round(chromeMb) },
        gotenberg = gotenbergUp ? new { sequentialMs = gotSeq, parallel4Ms = gotPar } : null,
        questPdf = new { sequentialMs = questSeq, parallel4Ms = questPar, perDocumentMs = questSeq / (double)batch.Count, hostWorkingSetBeforeMb = Math.Round(beforeMb), hostPeakWorkingSetMb = Math.Round(self.PeakWorkingSet64 / 1024d / 1024d) }
    };
    Log($"batch 200: chromium {chromeSeq} ms seq / {chromePar} ms x4; questpdf {questSeq} ms seq / {questPar} ms x4");
}

File.WriteAllText(Path.Combine(outDir, "results.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
Log($"done: {outDir}");
return;

// First run (includes start-up costs), then the median of the warm runs.
static async Task<(byte[] Pdf, long FirstMs, long MedianMs)> TimeAsync(Func<Task<byte[]>> render, int warmRuns)
{
    var sw = Stopwatch.StartNew();
    var pdf = await render();
    long first = sw.ElapsedMilliseconds;
    var warm = new List<long>();
    for (int i = 0; i < warmRuns; i++)
    {
        sw.Restart();
        pdf = await render();
        warm.Add(sw.ElapsedMilliseconds);
    }
    warm.Sort();
    return (pdf, first, warm.Count == 0 ? first : warm[warm.Count / 2]);
}
