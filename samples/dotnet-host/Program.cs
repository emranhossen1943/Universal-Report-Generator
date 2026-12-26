using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ReportContracts;

// Sample host application.
//
// This is what any backend does to get a report: fetch its own data, send it with the template key,
// and receive a file. The host never touches the template, and the reporting service never touches the
// host's database.
//
//   One document, as a PDF or a spreadsheet:
//     dotnet run --project samples/dotnet-host -- <template-key> [output] [data.json] [--format pdf|xlsx]
//
//   Many documents in one job (data.json holds a list; each entry is one document's data, or {"name", "data"}):
//     dotnet run --project samples/dotnet-host -- <template-key> [output] <data.json> --job [--format pdf|xlsx]
//
//   Put a template file into the service and publish it, as the designer's Publish button does:
//     dotnet run --project samples/dotnet-host -- --install <template.json>
//
// Settings come from the environment:
//   REPORT_API_URL   where the reporting service listens (default http://localhost:5080)
//   REPORT_API_KEY   this application's API key

var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
string apiUrl = Environment.GetEnvironmentVariable("REPORT_API_URL") ?? "http://localhost:5080";
string? apiKey = Environment.GetEnvironmentVariable("REPORT_API_KEY");

var words = args.Where(a => !a.StartsWith("--")).ToList();
string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : null;
string format = Option("--format") ?? "pdf";
string? install = Option("--install");
bool job = args.Contains("--job");
if (Option("--format") is not null) words.Remove(format);
if (install is not null) words.Remove(install);

if ((words.Count == 0 && install is null) || string.IsNullOrWhiteSpace(apiKey) || (job && words.Count < 3))
{
    Console.Error.WriteLine("Usage: dotnet run --project samples/dotnet-host -- <template-key> [output] [data.json] [--format pdf|xlsx] [--job]");
    Console.Error.WriteLine("       dotnet run --project samples/dotnet-host -- --install <template.json>");
    Console.Error.WriteLine("Set REPORT_API_KEY to this application's API key first. A job needs a data file that holds a list.");
    return 2;
}

using var http = new HttpClient { BaseAddress = new Uri(apiUrl), Timeout = TimeSpan.FromSeconds(60) };
http.DefaultRequestHeaders.Add("X-Api-Key", apiKey);

if (install is not null) return await Install(install);

string templateKey = words[0];
string output = words.Count > 1 ? words[1] : $"{templateKey}.{(job ? "zip" : format)}";

// In a real host this comes from its own database. Here it is a file, or a built-in example.
JsonElement data = words.Count > 2
    ? JsonDocument.Parse(File.ReadAllText(words[2])).RootElement
    : JsonSerializer.SerializeToElement(new
    {
        company = new { name = "Northwind Traders", address = "4 Harbour Road, Port City" },
        employee = new { name = "Farhana Karim", id = "E-2044", department = "Finance" },
        period = "January 2027",
        issuedOn = "2027-01-31",
        amount = 73500,
        items = new object[]
        {
            new { description = "Basic salary", amount = 55000 },
            new { description = "House rent", amount = 15000 },
            new { description = "Medical allowance", amount = 3500 }
        }
    });

return job ? await RunJob() : await RenderOne();

// ------------------------------------------------------------------ one document, answered at once

async Task<int> RenderOne()
{
    var request = new RenderRequest { Template = templateKey, Format = format, Locale = "en-GB", TimeZone = "Asia/Dhaka", Data = data };
    var watch = Stopwatch.StartNew();
    using var response = await http.PostAsJsonAsync("/api/v1/reports/render", request, web);
    if (!response.IsSuccessStatusCode) return await Refused(response);

    var file = await response.Content.ReadAsByteArrayAsync();
    await File.WriteAllBytesAsync(output, file);
    string version = response.Headers.TryGetValues("X-Template-Version", out var values) ? values.First() : "?";
    Console.WriteLine($"Rendered '{templateKey}' version {version}: {file.Length / 1024} KB in {watch.ElapsedMilliseconds} ms -> {Path.GetFullPath(output)}");
    return 0;
}

// ------------------------------------------------------------------ many documents, as a job

async Task<int> RunJob()
{
    if (data.ValueKind != JsonValueKind.Array)
    {
        Console.Error.WriteLine("A job needs a data file that holds a list: one entry for each document.");
        return 2;
    }
    // An entry is the document's data, or {"name": the file's name, "data": its data}.
    var items = data.EnumerateArray().Select(entry =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("data", out var inner) && entry.TryGetProperty("name", out var name)
            ? new JobItem { Name = name.GetString(), Data = inner }
            : new JobItem { Data = entry }).ToList();

    var request = new JobRequest { Template = templateKey, Format = format, Locale = "en-GB", TimeZone = "Asia/Dhaka", Items = items };
    var watch = Stopwatch.StartNew();
    using var accepted = await http.PostAsJsonAsync("/api/v1/jobs", request, web);
    if (!accepted.IsSuccessStatusCode) return await Refused(accepted);
    var status = (await accepted.Content.ReadFromJsonAsync<JobStatus>(web))!;
    Console.WriteLine($"Job {status.Id} accepted: {status.Total} documents.");

    // A real host would give the job a webhook and be called when it finishes. Asking now and then works everywhere.
    while (status.Status is "queued" or "running")
    {
        await Task.Delay(500);
        status = (await http.GetFromJsonAsync<JobStatus>($"/api/v1/jobs/{status.Id}", web))!;
    }
    foreach (var failure in status.Failures) Console.Error.WriteLine($"  Document {failure.Item + 1} ({failure.Name}) failed: {failure.Message}");
    if (status.OutputUrl is null)
    {
        Console.Error.WriteLine($"The job ended as '{status.Status}' with nothing to download.");
        return 1;
    }

    var file = await http.GetByteArrayAsync(status.OutputUrl);
    if (words.Count < 2 || !Path.HasExtension(output)) output = status.OutputFileName ?? output;   // one document comes as itself, several as a zip
    await File.WriteAllBytesAsync(output, file);
    Console.WriteLine($"Job {status.Status}: {status.Done} of {status.Total} documents, {file.Length / 1024} KB in {watch.ElapsedMilliseconds} ms -> {Path.GetFullPath(output)}");
    return status.Status == "succeeded" ? 0 : 1;
}

// ------------------------------------------------------------------ a template file into the service

async Task<int> Install(string path)
{
    string json = await File.ReadAllTextAsync(path);
    string key = JsonNode.Parse(json)!["key"]!.GetValue<string>();
    StringContent Body() => new(json, Encoding.UTF8, "application/json");

    using var existing = await http.GetAsync($"/api/v1/templates/{key}");
    if (existing.StatusCode == HttpStatusCode.NotFound)
    {
        using var created = await http.PostAsync("/api/v1/templates", Body());
        if (!created.IsSuccessStatusCode) return await Refused(created);
    }
    else if (existing.IsSuccessStatusCode)
    {
        // Saving a draft names the revision it replaces, so two people cannot overwrite each other unnoticed.
        var detail = (await existing.Content.ReadFromJsonAsync<TemplateDetail>(web))!;
        using var save = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/templates/{key}/draft") { Content = Body() };
        save.Headers.TryAddWithoutValidation("If-Match", $"\"{detail.DraftRevision}\"");
        using var saved = await http.SendAsync(save);
        if (!saved.IsSuccessStatusCode) return await Refused(saved);
    }
    else return await Refused(existing);

    using var published = await http.PostAsync($"/api/v1/templates/{key}/publish", null);
    if (published.StatusCode == HttpStatusCode.Conflict)
    {
        Console.WriteLine($"'{key}' is already published with this content.");
        return 0;
    }
    if (!published.IsSuccessStatusCode) return await Refused(published);
    Console.WriteLine($"Installed and published '{key}'.");
    return 0;
}

// Errors are problem details: a title, a detail, and for validation problems a list of what to fix.
static async Task<int> Refused(HttpResponseMessage response)
{
    Console.Error.WriteLine($"The reporting service answered {(int)response.StatusCode}.");
    Console.Error.WriteLine(await response.Content.ReadAsStringAsync());
    return 1;
}
