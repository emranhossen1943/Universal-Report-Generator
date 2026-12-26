using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReportTemplate;

// The template model mirrors schema/template.schema.json. Lengths are millimetres, font sizes are points.
// Enumerated values stay as strings because the schema, not this model, is what constrains them.

public sealed record Template
{
    public required string SchemaVersion { get; init; }
    public required string Key { get; init; }
    public required string Name { get; init; }
    public string? Description { get; init; }
    public required PageSetup Page { get; init; }
    public TextStyle? DefaultStyle { get; init; }
    public JsonElement? SampleData { get; init; }
    public required IReadOnlyList<Band> Bands { get; init; }
}

public sealed record PageSetup
{
    public required string Size { get; init; }
    public double? Width { get; init; }
    public double? Height { get; init; }
    public required string Orientation { get; init; }
    public required Margins Margins { get; init; }
}

public sealed record Margins(double Top, double Right, double Bottom, double Left);

public sealed record Band
{
    public required string Id { get; init; }
    public required string Type { get; init; }
    public required double Height { get; init; }
    public required IReadOnlyList<Element> Elements { get; init; }
}

public static class BandTypes
{
    public const string PageHeader = "pageHeader";
    public const string Body = "body";
    public const string PageFooter = "pageFooter";
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextElement), "text")]
[JsonDerivedType(typeof(ImageElement), "image")]
[JsonDerivedType(typeof(LineElement), "line")]
[JsonDerivedType(typeof(RectangleElement), "rectangle")]
[JsonDerivedType(typeof(TableElement), "table")]
public abstract record Element
{
    public required string Id { get; init; }
    public required double X { get; init; }
    public required double Y { get; init; }

    /// <summary>The element type as written in a template, for messages.</summary>
    [JsonIgnore]
    public abstract string TypeName { get; }

    /// <summary>Right edge in mm, when the element has a fixed width.</summary>
    [JsonIgnore]
    public abstract double? Right { get; }

    /// <summary>Bottom edge in mm, when the element has a fixed height.</summary>
    [JsonIgnore]
    public abstract double? Bottom { get; }
}

public sealed record TextElement : Element
{
    public required double Width { get; init; }
    public required double Height { get; init; }
    public required string Text { get; init; }
    public string? Overflow { get; init; }
    public string? Format { get; init; }
    public TextStyle? Style { get; init; }

    public override string TypeName => "text";
    public override double? Right => X + Width;
    public override double? Bottom => Y + Height;
}

public static class OverflowModes
{
    public const string Clip = "clip";
    public const string Shrink = "shrink";
    public const string Grow = "grow";
}

public sealed record ImageElement : Element
{
    public required double Width { get; init; }
    public required double Height { get; init; }
    public required ImageSource Source { get; init; }
    public string? Fit { get; init; }

    public override string TypeName => "image";
    public override double? Right => X + Width;
    public override double? Bottom => Y + Height;
}

public sealed record ImageSource(string Kind, string Value);

public static class ImageSourceKinds
{
    /// <summary>An image in the tenant's asset library, named by its key.</summary>
    public const string Asset = "asset";
    /// <summary>An image sent inline in the data, found at a field path.</summary>
    public const string Field = "field";
}

public sealed record LineElement : Element
{
    public required double Length { get; init; }
    public required string Direction { get; init; }
    public Stroke? Stroke { get; init; }

    public override string TypeName => "line";
    public override double? Right => Direction == "horizontal" ? X + Length : X;
    public override double? Bottom => Direction == "vertical" ? Y + Length : Y;
}

public sealed record RectangleElement : Element
{
    public required double Width { get; init; }
    public required double Height { get; init; }
    public Stroke? Stroke { get; init; }
    public string? Fill { get; init; }
    public double? Radius { get; init; }

    public override string TypeName => "rectangle";
    public override double? Right => X + Width;
    public override double? Bottom => Y + Height;
}

/// <summary>A table: one row per entry of a list in the data, with optional groups, subtotals, totals and generated columns.</summary>
public sealed record TableElement : Element
{
    public const double DefaultHeaderHeight = 8;
    public const double DefaultRowHeight = 7;

    public required double Width { get; init; }
    public required string Data { get; init; }
    public required IReadOnlyList<TableColumn> Columns { get; init; }
    public IReadOnlyList<TableGroup>? Groups { get; init; }
    public bool? GrandTotal { get; init; }
    public string? TotalLabel { get; init; }
    public bool? RepeatHeader { get; init; }
    public double? HeaderHeight { get; init; }
    public double? RowHeight { get; init; }
    public double? CellPadding { get; init; }
    public string? Lines { get; init; }
    public Stroke? Stroke { get; init; }
    public string? HeaderFill { get; init; }
    public TextStyle? HeaderStyle { get; init; }
    public TextStyle? BodyStyle { get; init; }

    public override string TypeName => "table";
    public override double? Right => X + Width;
    public override double? Bottom => null;   // a table grows with its rows

    /// <summary>How many header rows the table has: two when a run of generated columns has a title over it.</summary>
    [JsonIgnore]
    public int HeaderRows => Columns.Any(c => c is PivotColumns { Title.Length: > 0 }) ? 2 : 1;

    /// <summary>
    /// How many rows the table shows on the design page below its header: one row of data, a heading and a subtotal
    /// row for each group that has one, and the total row when it has one.
    /// </summary>
    [JsonIgnore]
    public int DesignRows => 1 + (Groups?.Count(g => g.Header != "") ?? 0) + (Groups?.Count(g => g.Subtotal == true) ?? 0) + (GrandTotal == true ? 1 : 0);

    /// <summary>
    /// Where the table ends on the design page. Elements that start at or below this line are "below the table"
    /// and move down as the table grows. The designer draws the same line.
    /// </summary>
    [JsonIgnore]
    public double DesignBottom => Y + (HeaderHeight ?? DefaultHeaderHeight) * HeaderRows + (RowHeight ?? DefaultRowHeight) * DesignRows;
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(ValueColumn), "value")]
[JsonDerivedType(typeof(PivotColumns), "pivot")]
public abstract record TableColumn
{
    public required string Id { get; init; }
    public required string Header { get; init; }
    public required string Value { get; init; }
    public required double Width { get; init; }
    public string? Align { get; init; }
    public string? Format { get; init; }
    public string? Total { get; init; }
}

/// <summary>One column, defined at design time.</summary>
public sealed record ValueColumn : TableColumn;

/// <summary>A run of columns generated from the data: one for every entry of an object or list found on each row.</summary>
public sealed record PivotColumns : TableColumn
{
    public required string Over { get; init; }
    public string? Title { get; init; }
}

/// <summary>Rows with the same value of a field, printed together under a heading and, when asked, above a subtotal.</summary>
public sealed record TableGroup
{
    public required string Field { get; init; }
    public string? Header { get; init; }
    public bool? Subtotal { get; init; }
    public string? SubtotalLabel { get; init; }
    public bool? PageBreakAfter { get; init; }
}

public sealed record Stroke
{
    public double? Width { get; init; }
    public string? Color { get; init; }
    public string? Style { get; init; }
}

public sealed record TextStyle
{
    public string? FontFamily { get; init; }
    public double? FontSize { get; init; }
    public string? FontWeight { get; init; }
    public bool? Italic { get; init; }
    public bool? Underline { get; init; }
    public string? Color { get; init; }
    public string? Align { get; init; }
    public string? VerticalAlign { get; init; }
    public double? LineHeight { get; init; }

    /// <summary>The style every text element starts from when a template sets nothing.</summary>
    public static readonly TextStyle Fallback = new()
    {
        FontFamily = "Noto Sans", FontSize = 10, FontWeight = "normal", Italic = false, Underline = false,
        Color = "#111111", Align = "left", VerticalAlign = "top", LineHeight = 1.3
    };

    /// <summary>This style with every unset property taken from <paramref name="parent"/>.</summary>
    public TextStyle Over(TextStyle parent) => new()
    {
        FontFamily = FontFamily ?? parent.FontFamily,
        FontSize = FontSize ?? parent.FontSize,
        FontWeight = FontWeight ?? parent.FontWeight,
        Italic = Italic ?? parent.Italic,
        Underline = Underline ?? parent.Underline,
        Color = Color ?? parent.Color,
        Align = Align ?? parent.Align,
        VerticalAlign = VerticalAlign ?? parent.VerticalAlign,
        LineHeight = LineHeight ?? parent.LineHeight
    };
}

/// <summary>Page dimensions after orientation, in millimetres.</summary>
public readonly record struct PageGeometry(double Width, double Height, Margins Margins)
{
    public double PrintableWidth => Width - Margins.Left - Margins.Right;
    public double PrintableHeight => Height - Margins.Top - Margins.Bottom;

    public static PageGeometry For(PageSetup page)
    {
        var (w, h) = page.Size switch
        {
            "A4" => (210d, 297d),
            "Letter" => (215.9, 279.4),
            "Legal" => (215.9, 355.6),
            _ => (page.Width ?? 210d, page.Height ?? 297d)
        };
        // Named sizes are stored portrait. A custom size is taken as given, then turned if it disagrees with the orientation.
        bool landscape = page.Orientation == "landscape";
        if (landscape != w > h) (w, h) = (h, w);
        return new PageGeometry(w, h, page.Margins);
    }
}

public static class TemplateJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowOutOfOrderMetadataProperties = true,   // "type" need not be the first property of an element
        ReadCommentHandling = JsonCommentHandling.Disallow
    };

    public static Template Deserialize(string json) =>
        JsonSerializer.Deserialize<Template>(json, Options) ?? throw new JsonException("The template is empty.");
}
