using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.OpenApi;
using ReportContracts;

namespace ReportApi;

/// <summary>
/// The OpenAPI document at /openapi/v1.json, and the Swagger page at /swagger that reads it.
/// Most handlers read the request body themselves, so what they accept is described here rather than inferred.
/// It is description only: <c>.Accepts</c> is not used, because it would also make routing refuse other content types.
/// </summary>
public static class ApiDocs
{
    const string Scheme = "ApiKey";

    public static void AddApiDocs(this IServiceCollection services) =>
        services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "Universal Reporting API";
            document.Info.Description =
                "Stores report templates and renders them as PDF or Excel with the data you send.\n\n" +
                "Press **Authorize** and enter an API key first. Then try it in this order: create a template, publish it, render it. " +
                "The examples fit together, so they can be sent as they are.";

            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[Scheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Header, Name = "X-Api-Key",
                Description = "The calling application's key, from the service's ApiKeys setting. It decides whose templates you see."
            };
            foreach (var (path, item) in document.Paths)
            {
                if (path.EndsWith("/health", StringComparison.Ordinal)) continue;   // the one route that needs no key
                foreach (var (_, operation) in item.Operations ?? [])
                    operation.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(Scheme, document)] = [] }];
            }
            return Task.CompletedTask;
        }));

    /// <summary>Serves the document always, and the page only where Swagger:Enabled says so. The page never holds a key.</summary>
    public static void UseApiDocs(this WebApplication app)
    {
        app.MapOpenApi();
        if (!app.Configuration.GetValue("Swagger:Enabled", false)) return;
        app.UseSwaggerUI(ui =>
        {
            ui.DocumentTitle = "Universal Reporting API";
            ui.SwaggerEndpoint("/openapi/v1.json", "Version 1");
            ui.DisplayRequestDuration();
            // The page shows a file as text, and saves it damaged, unless it comes as an attachment. A PDF comes "inline", which
            // is right for browsers and stays so in the API; only the page's own copy of the answer is changed.
            ui.UseResponseInterceptor("(res) => { if (res.data instanceof Blob && !/^image/.test(res.headers['content-type'])) " +
                "res.headers['content-disposition'] = (res.headers['content-disposition'] || 'attachment; filename=' + res.url.split('/').pop()).replace(/^inline/, 'attachment'); return res; }");
            ui.DefaultModelsExpandDepth(-1);   // the list of shapes below the routes; each route already shows its own
        });
    }

    // ------------------------------------------------------------------ describing a route

    public static RouteHandlerBuilder Describe(this RouteHandlerBuilder route, string summary, string? description = null)
    {
        route.WithSummary(summary);
        return description is null ? route : route.WithDescription(description);
    }

    /// <summary>The body is JSON of the shape <typeparamref name="T"/>. The example is what the Swagger page sends until it is edited.</summary>
    public static RouteHandlerBuilder JsonBody<T>(this RouteHandlerBuilder route, string example) =>
        route.AddOpenApiOperationTransformer(async (operation, context, ct) =>
        {
            var schema = await context.GetOrCreateSchemaAsync(typeof(T), cancellationToken: ct);
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new() { Schema = schema, Example = JsonNode.Parse(example) } }
            };
        });

    /// <summary>The body is a file, sent as it is and not as a form.</summary>
    public static RouteHandlerBuilder FileBody(this RouteHandlerBuilder route, params string[] contentTypes) =>
        route.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = contentTypes.ToDictionary(type => type, _ => new OpenApiMediaType { Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" } })
            };
            return Task.CompletedTask;
        });

    /// <summary>A header the handler reads from the request itself.</summary>
    public static RouteHandlerBuilder RequiresHeader(this RouteHandlerBuilder route, string name, string description, string example) =>
        route.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            (operation.Parameters ??= []).Add(new OpenApiParameter
            {
                Name = name, In = ParameterLocation.Header, Required = true, Description = description,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String }, Example = JsonValue.Create(example)
            });
            return Task.CompletedTask;
        });

    /// <summary>The answer is a file.</summary>
    public static RouteHandlerBuilder ReturnsFile(this RouteHandlerBuilder route, params string[] contentTypes) =>
        route.WithMetadata(new ProducesResponseTypeMetadata(200, typeof(Stream), contentTypes));

    /// <summary>The problems this route can answer with, on top of 401, which every route with a key can.</summary>
    public static RouteHandlerBuilder Fails(this RouteHandlerBuilder route, params int[] statuses)
    {
        foreach (int status in statuses.Append(401).Order())
            route.WithMetadata(new ProducesResponseTypeMetadata(status, typeof(ApiProblem), ["application/problem+json"]));
        return route;
    }

    // ------------------------------------------------------------------ examples, which the tests send as they are

    public static class Examples
    {
        const string Data = """
            { "customer": "Example Traders", "date": "2027-01-31",
              "items": [ { "description": "Paper, A4", "amount": 1250.5 }, { "description": "Printing", "amount": 800 } ] }
            """;

        public const string Template = $$"""
            {
              "schemaVersion": "1.0",
              "key": "hello-report",
              "name": "Hello report",
              "page": { "size": "A4", "orientation": "portrait", "margins": { "top": 15, "right": 12, "bottom": 15, "left": 12 } },
              "sampleData": {{Data}},
              "bands": [
                { "id": "body", "type": "body", "height": 120, "elements": [
                  { "id": "title", "type": "text", "x": 0, "y": 0, "width": 186, "height": 10, "text": "Bill for {{Open}}customer{{Close}}", "style": { "fontSize": 18, "fontWeight": "bold" } },
                  { "id": "items", "type": "table", "x": 0, "y": 16, "width": 186, "data": "items", "grandTotal": true, "totalLabel": "Total", "columns": [
                    { "id": "description", "kind": "value", "header": "Description", "value": "{{Open}}description{{Close}}", "width": 126 },
                    { "id": "amount", "kind": "value", "header": "Amount", "value": "{{Open}}amount{{Close}}", "width": 60, "align": "right", "format": "#,##0.00", "total": "sum" }
                  ] }
                ] }
              ]
            }
            """;

        public const string Render = $$"""{ "template": "hello-report", "format": "pdf", "timeZone": "Asia/Dhaka", "data": {{Data}} }""";

        public const string Preview = $$"""{ "format": "pdf", "template": {{Template}} }""";

        public const string Job = $$"""
            { "template": "hello-report", "format": "pdf", "items": [ { "name": "bill-1", "data": {{Data}} }, { "name": "bill-2", "data": {{Data}} } ] }
            """;

        const string Open = "{{", Close = "}}";
    }
}
