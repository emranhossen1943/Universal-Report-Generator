using System.Text.Json.Nodes;

namespace UniversalReporting.Tests;

/// <summary>Template documents for the tests, built from one valid base so each test changes a single thing.</summary>
public static class Samples
{
    public const string Valid = """
        {
          "schemaVersion": "1.0",
          "key": "employee-salary",
          "name": "Employee Salary Report",
          "page": { "size": "A4", "orientation": "portrait", "margins": { "top": 15, "right": 12, "bottom": 15, "left": 12 } },
          "sampleData": { "department": "Engineering", "employee": { "name": "Example Employee" }, "items": [ { "amount": 50000 } ] },
          "bands": [
            {
              "id": "body", "type": "body", "height": 120,
              "elements": [
                { "id": "title", "type": "text", "x": 0, "y": 4, "width": 186, "height": 12, "text": "Salary report: {{department}}",
                  "style": { "fontSize": 18, "fontWeight": "bold" } },
                { "id": "name", "type": "text", "x": 10, "y": 30, "width": 100, "height": 8, "text": "{{employee.name}}" }
              ]
            }
          ]
        }
        """;

    /// <summary>The valid template after <paramref name="change"/> has edited it.</summary>
    public static string With(Action<JsonObject> change)
    {
        var root = JsonNode.Parse(Valid)!.AsObject();
        change(root);
        return root.ToJsonString();
    }

    public static JsonArray Elements(JsonObject root) => root["bands"]![0]!["elements"]!.AsArray();

    public static JsonObject Element(JsonObject root, int index) => Elements(root)[index]!.AsObject();

    public static string WithKey(string key) => With(root => root["key"] = key);

    public static string WithTitle(string text, string key = "employee-salary") => With(root =>
    {
        root["key"] = key;
        Element(root, 0)["text"] = text;
    });
}
