using System.Text.RegularExpressions;
using ReportContracts;
using ReportEngine;
using ReportTemplate;

namespace ReportApi.Endpoints;

/// <summary>What the designer needs so that its canvas lays text out exactly as the engine does.</summary>
public static partial class DesignerEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var designer = api.MapGroup("").WithTags("Designer support");

        // Templates to start from. Each is a whole template with sample data; the designer gives it a new key and name.
        designer.MapGet("/designer/starters", () => Results.Ok(new StarterList(Starters.All.Select(s => s.Info).ToList())))
            .Describe("List the templates a new one can start from").Produces<StarterList>().Fails();
        designer.MapGet("/designer/starters/{key}", (string key, HttpContext http) =>
            Starters.All.Where(s => s.Info.Key == key).Select(s => s.Json).FirstOrDefault() is { } json
                ? Results.Content(json, "application/json; charset=utf-8")
                : Problems.NotFound(http, "The starter template"))
            .Describe("Get one starter template", "A whole template with sample data.").Produces<System.Text.Json.JsonElement>().Fails(404);

        designer.MapGet("/schema/template.json", () => Results.Content(TemplateValidator.SchemaJson(), "application/schema+json; charset=utf-8"))
            .Describe("The JSON Schema of a template").Produces<System.Text.Json.JsonElement>(200, "application/schema+json").Fails();
    }
}

/// <summary>The starter templates built into the service: the acceptance reports under samples/acceptance-reports.</summary>
public static class Starters
{
    const string Prefix = "starters/", Suffix = ".template.json";

    public static readonly IReadOnlyList<(StarterInfo Info, string Json)> All = Load();

    static List<(StarterInfo, string)> Load()
    {
        var assembly = typeof(Starters).Assembly;
        var starters = new List<(StarterInfo, string)>();
        foreach (string name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix) && n.EndsWith(Suffix)).Order(StringComparer.Ordinal))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            string json = reader.ReadToEnd();
            using var document = System.Text.Json.JsonDocument.Parse(json);
            var root = document.RootElement;
            starters.Add((new StarterInfo(name[Prefix.Length..^Suffix.Length], root.GetProperty("name").GetString()!,
                root.TryGetProperty("description", out var description) ? description.GetString() : null), json));
        }
        return starters;
    }
}
