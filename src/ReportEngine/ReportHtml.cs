using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ReportTemplate;

namespace ReportEngine;

/// <summary>Reads values out of the data a host application sent.</summary>
public static partial class DataBinder
{
    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*)(?:\[([0-9]+)\])?$")]
    private static partial Regex Segment();

    /// <summary>The value at <paramref name="path"/> as text. A missing field, null, an object or a list gives empty text.</summary>
    public static string Resolve(JsonElement data, string path) => Text(Find(data, path));

    /// <summary>The value at <paramref name="path"/>, or an undefined value when the data has nothing there.</summary>
    public static JsonElement Find(JsonElement data, string path)
    {
        var current = data;
        foreach (var segment in path.Split('.'))
        {
            var match = Segment().Match(segment);
            if (!match.Success || current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(match.Groups[1].Value, out current))
                return default;
            if (match.Groups[2].Success)
            {
                int index = int.Parse(match.Groups[2].Value);
                if (current.ValueKind != JsonValueKind.Array || index >= current.GetArrayLength()) return default;
                current = current[index];
            }
        }
        return current;
    }

    /// <summary>A value as it prints when no format applies: text and numbers as sent, nothing for null, objects and lists.</summary>
    public static string Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => ""
    };
}

/// <summary>Thrown when a template is valid but uses something this version of the engine does not render yet.</summary>
public sealed class NotSupportedYetException(IReadOnlyList<ValidationIssue> features)
    : Exception("The template uses features that are not rendered yet.")
{
    public IReadOnlyList<ValidationIssue> Features { get; } = features;
}

/// <summary>The HTML of a report, and what could not be shown in it.</summary>
public sealed record RenderedDocument(string Html, IReadOnlyList<ValidationIssue> Warnings);

/// <summary>
/// Turns a template and data into HTML with print CSS, which Chromium prints to PDF and the designer shows as a preview.
/// It renders text, image, line, rectangle and table elements, in body bands and in page header and footer bands.
/// Everything else is refused by name, never skipped silently.
/// </summary>
public static class ReportHtml
{
    /// <summary>What <paramref name="template"/> uses that is not rendered yet. Empty when it can be rendered in full.</summary>
    public static IReadOnlyList<ValidationIssue> NotSupportedYet(Template template)
    {
        var issues = new List<ValidationIssue>();
        for (int b = 0; b < template.Bands.Count; b++)
        {
            var band = template.Bands[b];
            for (int e = 0; e < band.Elements.Count; e++)
            {
                string path = $"bands[{b}].elements[{e}]";
                switch (band.Elements[e])
                {
                    case TextElement text:
                        if (text.Overflow == OverflowModes.Shrink)
                            issues.Add(new($"{path}.overflow", "Shrinking text to fit is not rendered yet. Use clip or grow."));
                        break;
                    case ImageElement or LineElement or RectangleElement:
                        break;
                    case TableElement:
                        break;
                    case var other:
                        issues.Add(new(path, $"Elements of type '{other.TypeName}' are not rendered yet."));
                        break;
                }
            }
        }
        return issues;
    }

    /// <summary>The keys of the library images <paramref name="template"/> uses, so the caller can load them.</summary>
    public static IReadOnlyCollection<string> AssetKeys(Template template) =>
        template.Bands.SelectMany(b => b.Elements).OfType<ImageElement>()
            .Where(i => i.Source.Kind == ImageSourceKinds.Asset).Select(i => i.Source.Value).ToHashSet(StringComparer.Ordinal);

    /// <summary>The HTML alone, for callers that have no images to supply and no use for warnings.</summary>
    public static string Build(Template template, JsonElement data, FormatOptions? options = null) => Render(template, data, options: options).Html;

    /// <summary>The font families <paramref name="template"/> sets text in, so the caller can load the ones a tenant uploaded.</summary>
    public static IReadOnlyCollection<string> FontFamilies(Template template)
    {
        string standard = template.DefaultStyle?.FontFamily ?? TextStyle.Fallback.FontFamily!;
        var families = new HashSet<string>(StringComparer.Ordinal) { standard };
        foreach (var element in template.Bands.SelectMany(b => b.Elements))
        {
            if (element is TextElement { Style.FontFamily: { } own }) families.Add(own);
            if (element is TableElement table)
            {
                if (table.HeaderStyle?.FontFamily is { } header) families.Add(header);
                if (table.BodyStyle?.FontFamily is { } body) families.Add(body);
            }
        }
        return families;
    }

    /// <summary>
    /// Renders the document. <paramref name="assets"/> holds the library images by key. An image that cannot be shown
    /// leaves its place empty and adds a warning; one bad picture never fails a whole report.
    /// <paramref name="options"/> carries the time zone that dates with a time are shown in.
    /// <paramref name="fonts"/> holds the fonts the tenant uploaded. A family that is neither built in nor uploaded
    /// is printed in another font, and the render carries a warning.
    /// </summary>
    public static RenderedDocument Render(Template template, JsonElement data, IReadOnlyDictionary<string, ImageData>? assets = null, FormatOptions? options = null,
        IReadOnlyList<FontFile>? fonts = null)
    {
        var unsupported = NotSupportedYet(template);
        if (unsupported.Count > 0) throw new NotSupportedYetException(unsupported);

        var page = PageGeometry.For(template.Page);
        var m = page.Margins;
        var context = new Context(template, data, assets, page, [], options ?? FormatOptions.Default);
        string N(double v) => ElementCss.Number(v);

        var header = template.Bands.FirstOrDefault(b => b.Type == BandTypes.PageHeader);
        var footer = template.Bands.FirstOrDefault(b => b.Type == BandTypes.PageFooter);

        var families = FontFamilies(template);
        foreach (string family in families.Where(f => !FontRegistry.IsBuiltIn(f) && !(fonts ?? []).Any(u => u.Family == f)).Order(StringComparer.Ordinal))
            context.Warnings.Add(new("fonts", $"The font '{family}' is not built in and has not been uploaded, so text set in it is printed in another font."));

        // The one text in a header or footer that carries page numbers is printed by the page's own margin box,
        // because only there does the browser know the page it is on. Everything else is ordinary positioned content.
        var marginBoxes = new StringBuilder();
        var preload = new StringBuilder();
        foreach (var band in new[] { header, footer })
        {
            if (band is null) continue;
            var numbered = band.Elements.OfType<TextElement>().FirstOrDefault(HasPageNumbers);
            if (numbered is null) continue;
            marginBoxes.Append(PageNumberBox(numbered, band, context));
            var style = ElementCss.Resolve(numbered, template);
            // A font used only in a margin box is not loaded in time for printing unless the document itself uses it.
            preload.Append($"<span style=\"font-family:'{style.FontFamily}';font-weight:{(style.FontWeight == "bold" ? 700 : 400)};")
                   .Append($"font-style:{(style.Italic == true ? "italic" : "normal")}\">.</span>");
        }

        var html = new StringBuilder();
        html.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\">")
            .Append("<title>").Append(WebUtility.HtmlEncode(template.Name)).Append("</title><style>\n")
            .Append(FontRegistry.InlineCss(families, fonts))
            .Append($"@page{{size:{N(page.Width)}mm {N(page.Height)}mm;margin:{N(m.Top)}mm {N(m.Right)}mm {N(m.Bottom)}mm {N(m.Left)}mm{(marginBoxes.Length > 0 ? ";" + marginBoxes : "")}}}\n")
            .Append($"html,body{{margin:0;padding:0}}\nbody{{width:{N(page.PrintableWidth)}mm}}\n")
            .Append(ElementCss.Stylesheet).Append('\n')
            // A header or footer is fixed to the page, which makes the browser repeat it on every page.
            // The table's head and foot hold empty space of the same height, so body content never runs under them.
            .Append($".ur-repeat{{position:fixed;left:0;width:{N(page.PrintableWidth)}mm;overflow:hidden}}\n")
            // The frame's own cells only: a table inside it keeps the padding and alignment of its cells.
            .Append($".ur-frame{{border-collapse:collapse;border-spacing:0;width:{N(page.PrintableWidth)}mm}}")
            .Append(".ur-frame>thead>tr>td,.ur-frame>tbody>tr>td,.ur-frame>tfoot>tr>td{padding:0;vertical-align:top}\n")
            // A band is never cut in two by a page break: one that does not fit in what is left of a page starts the next.
            // A band with a table is the exception. Its rows flow over pages, and the parts above and below stay whole.
            .Append(".ur-band{break-inside:avoid}.ur-band.ur-flow{break-inside:auto}\n")
            .Append(".ur-part{position:relative;break-inside:avoid}.ur-shift{position:absolute;left:0;width:100%;height:0}\n")
            .Append(".ur-preload{position:absolute;width:0;height:0;overflow:hidden}\n")
            .Append("</style></head><body>\n");

        if (header is not null) AppendBand(html, header, context, $"class=\"ur-band ur-repeat\" style=\"top:0;height:{N(header.Height)}mm\"");
        if (footer is not null) AppendBand(html, footer, context, $"class=\"ur-band ur-repeat\" style=\"bottom:0;height:{N(footer.Height)}mm\"");

        bool framed = header is not null || footer is not null;
        if (framed)
        {
            html.Append("<table class=\"ur-frame\">");
            if (header is not null) html.Append($"<thead><tr><td><div style=\"height:{N(header.Height)}mm\"></div></td></tr></thead>");
            if (footer is not null) html.Append($"<tfoot><tr><td><div style=\"height:{N(footer.Height)}mm\"></div></td></tr></tfoot>");
            html.Append("<tbody><tr><td>\n");
        }
        foreach (var band in template.Bands.Where(b => b.Type == BandTypes.Body))
        {
            bool flows = band.Elements.Any(e => e is TableElement);
            AppendBand(html, band, context, $"class=\"ur-band{(flows ? " ur-flow" : "")}\" style=\"min-height:{N(band.Height)}mm\"");
        }
        if (framed) html.Append("</td></tr></tbody></table>\n");
        if (preload.Length > 0) html.Append("<div class=\"ur-preload\" aria-hidden=\"true\">").Append(preload).Append("</div>\n");

        return new RenderedDocument(html.Append("</body></html>\n").ToString(), context.Warnings);
    }

    sealed record Context(Template Template, JsonElement Data, IReadOnlyDictionary<string, ImageData>? Assets, PageGeometry Page, List<ValidationIssue> Warnings, FormatOptions Format);

    static int IndexOf(Template template, Band band)
    {
        for (int i = 0; i < template.Bands.Count; i++) if (ReferenceEquals(template.Bands[i], band)) return i;
        return -1;
    }

    static bool HasPageNumbers(TextElement text) =>
        Placeholders.Parse(text.Text, out _).Any(p => p is TextPart.PageNumber or TextPart.PageCount);

    static void AppendBand(StringBuilder html, Band band, Context context, string bandAttributes)
    {
        int b = IndexOf(context.Template, band);
        html.Append($"<div {bandAttributes} data-band=\"{WebUtility.HtmlEncode(band.Id)}\">");

        var table = band.Elements.OfType<TableElement>().FirstOrDefault();
        if (table is null)
        {
            AppendElements(html, band, b, context, _ => true);
        }
        else
        {
            // The band becomes three things one after another: what is above the table's end line, the table itself,
            // and what is below. The table grows with its rows; what is below follows it at the designed distance.
            string N(double v) => ElementCss.Number(Math.Max(0, v));
            html.Append($"<div class=\"ur-part\" style=\"height:{N(table.Y)}mm\">");
            AppendElements(html, band, b, context, e => e.Y < table.DesignBottom);
            html.Append("</div>\n");
            AppendTable(html, table, $"bands[{b}].elements[{band.Elements.ToList().IndexOf(table)}]", context);
            // The part below is as tall as what it holds, not as the rest of the band: the empty remainder of a band
            // that fills the page is not content, and must not push the part onto another page when the table grows.
            double below = band.Elements.Where(e => e is not TableElement && e.Y >= table.DesignBottom)
                .Select(e => (e.Bottom ?? e.Y) - table.DesignBottom).DefaultIfEmpty(0).Max();
            html.Append($"<div class=\"ur-part\" style=\"height:{N(below)}mm\">")
                .Append($"<div class=\"ur-shift\" style=\"top:-{N(table.DesignBottom)}mm\">");
            AppendElements(html, band, b, context, e => e.Y >= table.DesignBottom);
            html.Append("</div></div>");
        }
        html.Append("</div>\n");
    }

    /// <summary>
    /// A table in the flow of the page. The browser breaks it between rows, never inside one, and prints the
    /// header rows again at the top of every page the table reaches.
    /// </summary>
    static void AppendTable(StringBuilder html, TableElement table, string path, Context context)
    {
        string N(double v) => ElementCss.Number(v);
        var plan = TablePlanner.Build(table, context.Data, context.Format);
        if (!plan.HasList) context.Warnings.Add(new(path, $"The data has no list at '{table.Data}', so the table has no rows."));

        html.Append($"<table class=\"{TableCss.Classes(table)}\" data-el=\"{WebUtility.HtmlEncode(table.Id)}\" ")
            .Append($"style=\"margin-left:{N(table.X)}mm;{WebUtility.HtmlEncode(TableCss.Declarations(table))}\"><colgroup>");
        foreach (var column in plan.Columns) html.Append($"<col style=\"width:{N(column.Width)}mm\">");
        html.Append($"</colgroup>\n<thead style=\"{WebUtility.HtmlEncode(TableCss.HeaderFont(table, context.Template))}\">");

        // A cell that spans several columns is a title over them, and is centred. Any other takes its column's alignment.
        string headerHeight = N(TableCss.HeaderHeight(table));
        foreach (var row in plan.Header)
        {
            html.Append($"<tr style=\"height:{headerHeight}mm\">");
            AppendCells(html, "th", row, plan.Columns, plan.Header.Count > 1 ? Occupied(plan, row) : null);
            html.Append("</tr>");
        }
        html.Append($"</thead>\n<tbody style=\"{WebUtility.HtmlEncode(TableCss.BodyFont(table, context.Template))}\">");

        string rowHeight = N(TableCss.RowHeight(table));
        foreach (var row in plan.Rows)
        {
            string classes = row.Kind switch
            {
                "group" => $"ur-group ur-level-{row.Level}",
                "subtotal" => $"ur-total ur-subtotal ur-level-{row.Level}",
                "total" => "ur-total",
                _ => ""
            } + (row.BreakBefore ? " ur-break" : "");
            html.Append(classes.Length > 0 ? $"<tr class=\"{classes.Trim()}\" style=\"height:{rowHeight}mm\">" : $"<tr style=\"height:{rowHeight}mm\">");
            AppendCells(html, "td", row.Cells, plan.Columns, null);
            html.Append("</tr>\n");
        }
        html.Append("</tbody></table>\n");
    }

    /// <summary>
    /// For the second header row: the columns its cells stand in. The first row's cells that cover both rows
    /// take their columns, and the second row's cells fill the ones left over.
    /// </summary>
    static IReadOnlyList<int>? Occupied(TablePlan plan, IReadOnlyList<PlanCell> row)
    {
        if (ReferenceEquals(row, plan.Header[0])) return null;
        var free = new List<int>();
        int column = 0;
        foreach (var cell in plan.Header[0])
        {
            if (cell.RowSpan == 1) free.AddRange(Enumerable.Range(column, cell.ColSpan));
            column += cell.ColSpan;
        }
        return free;
    }

    static void AppendCells(StringBuilder html, string tag, IReadOnlyList<PlanCell> cells, IReadOnlyList<PlanColumn> columns, IReadOnlyList<int>? positions)
    {
        int column = 0;
        for (int i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            int at = positions is null ? column : positions[i];
            // A header cell over several columns is a title, and is centred. A body cell over several columns is a
            // heading or a label, and starts at the left. Any other cell takes its column's alignment.
            string align = cell.ColSpan > 1 ? (tag == "th" ? "center" : "left") : at < columns.Count ? columns[at].Align : "left";
            html.Append($"<{tag}")
                .Append(cell.ColSpan > 1 ? $" colspan=\"{cell.ColSpan}\"" : "")
                .Append(cell.RowSpan > 1 ? $" rowspan=\"{cell.RowSpan}\"" : "")
                .Append($" style=\"text-align:{align}\">").Append(WebUtility.HtmlEncode(cell.Text)).Append($"</{tag}>");
            column += cell.ColSpan;
        }
    }

    /// <summary>The positioned elements of a band that <paramref name="include"/> picks, in template order. Tables are placed by the band.</summary>
    static void AppendElements(StringBuilder html, Band band, int b, Context context, Func<Element, bool> include)
    {
        bool repeats = band.Type != BandTypes.Body;
        for (int e = 0; e < band.Elements.Count; e++)
        {
            var element = band.Elements[e];
            if (element is TableElement || !include(element)) continue;
            string attributes = $"class=\"{ElementCss.Classes(element, context.Template)}\" data-el=\"{WebUtility.HtmlEncode(element.Id)}\" " +
                                $"style=\"{WebUtility.HtmlEncode(ElementCss.Declarations(element, context.Template))}\"";
            switch (element)
            {
                case TextElement text when repeats && HasPageNumbers(text):
                    break;   // printed by the page's margin box, see PageNumberBox
                case TextElement text:
                    html.Append($"<div {attributes}>").Append(WebUtility.HtmlEncode(Text(text, context.Data, context.Format))).Append("</div>");
                    break;
                case ImageElement image:
                    var picture = Image(image, context.Data, context.Assets, out string? problem);
                    if (picture is null) context.Warnings.Add(new($"bands[{b}].elements[{e}]", problem!));
                    else html.Append($"<img {attributes} src=\"{picture.ToDataUri()}\" alt=\"\">");
                    break;
                case LineElement or RectangleElement:
                    html.Append($"<div {attributes}></div>");
                    break;
            }
        }
    }

    /// <summary>
    /// The @page margin box that prints a text with page numbers exactly where its element sits in the band.
    /// The box is stretched over the band with a negative margin, then padded so its content area is the element's rectangle.
    /// </summary>
    static string PageNumberBox(TextElement element, Band band, Context context)
    {
        var style = ElementCss.Resolve(element, context.Template);
        var page = context.Page;
        string N(double v) => ElementCss.Number(Math.Max(0, v));
        bool header = band.Type == BandTypes.PageHeader;

        double left = element.X, right = page.PrintableWidth - element.X - element.Width;
        string geometry = header
            ? $"margin-bottom:-{N(band.Height)}mm;padding:{N(page.Margins.Top + element.Y)}mm {N(right)}mm {N(band.Height - element.Y - element.Height)}mm {N(left)}mm"
            : $"margin-top:-{N(band.Height)}mm;padding:{N(element.Y)}mm {N(right)}mm {N(band.Height + page.Margins.Bottom - element.Y - element.Height)}mm {N(left)}mm";

        var format = Pattern(element);
        var content = new StringBuilder();
        foreach (var part in Placeholders.Parse(element.Text, out _))
        {
            content.Append(part switch
            {
                TextPart.PageNumber => "counter(page) ",
                TextPart.PageCount => "counter(pages) ",
                TextPart.Field field => CssString(ValueFormatter.Apply(format, DataBinder.Find(context.Data, field.Path), context.Format)) + " ",
                TextPart.Literal literal => CssString(literal.Value) + " ",
                _ => ""
            });
        }

        return $"@{(header ? "top" : "bottom")}-left{{content:{content.ToString().TrimEnd()};{geometry};" +
               $"font-family:'{style.FontFamily}';font-size:{ElementCss.Number(style.FontSize ?? 10)}pt;" +
               $"font-weight:{(style.FontWeight == "bold" ? 700 : 400)};font-style:{(style.Italic == true ? "italic" : "normal")};" +
               $"text-decoration:{(style.Underline == true ? "underline" : "none")};color:{style.Color};" +
               $"text-align:{style.Align};vertical-align:{style.VerticalAlign};line-height:{ElementCss.Number(style.LineHeight ?? 1.3)};" +
               "white-space:pre-wrap;overflow-wrap:break-word}";
    }

    /// <summary>
    /// A value as a CSS string. Quotes, backslashes and line breaks are escaped, and so are angle brackets:
    /// the string sits inside a style element, where "&lt;/style" would otherwise end the stylesheet.
    /// </summary>
    public static string CssString(string value)
    {
        var css = new StringBuilder("\"");
        foreach (char c in value)
        {
            if (c is '"' or '\\') css.Append('\\').Append(c);
            else if (c is '<' or '>' or '&' || char.IsControl(c)) css.Append('\\').Append(((int)c).ToString("X")).Append(' ');
            else css.Append(c);
        }
        return css.Append('"').ToString();
    }

    /// <summary>The picture for an image element, or null with the reason it cannot be shown.</summary>
    static ImageData? Image(ImageElement image, JsonElement data, IReadOnlyDictionary<string, ImageData>? assets, out string? problem)
    {
        problem = null;
        if (image.Source.Kind == ImageSourceKinds.Asset)
        {
            if (assets is not null && assets.TryGetValue(image.Source.Value, out var asset)) return asset;
            problem = $"The image '{image.Source.Value}' is not in the asset library, so its place is empty.";
            return null;
        }

        string value = DataBinder.Resolve(data, image.Source.Value);
        if (value.Length == 0)
        {
            problem = $"The data has no image at '{image.Source.Value}', so its place is empty.";
            return null;
        }
        var inline = ImageInspector.FromDataUri(value);
        if (inline is null)
            problem = $"The data at '{image.Source.Value}' is not an inline PNG or JPEG image of at most {ImageInspector.MaxBytes / 1024 / 1024} MB, so its place is empty. Addresses are not fetched.";
        return inline;
    }

    /// <summary>The element's format pattern, read. Saving a template checks the pattern, so one that cannot be read is left out.</summary>
    static FormatPattern? Pattern(TextElement element) => element.Format is null ? null : FormatPattern.Parse(element.Format, out _);

    /// <summary>The text of an element with every placeholder replaced by its value, in the element's format.</summary>
    public static string Text(TextElement element, JsonElement data, FormatOptions? options = null) =>
        Text(element.Text, data, Pattern(element), options);

    /// <summary>
    /// The text with every placeholder replaced by its value. Values are data, so they are never treated as markup.
    /// The format applies to each value it suits: a number pattern to numbers, a date pattern to dates.
    /// </summary>
    public static string Text(string text, JsonElement data, FormatPattern? format = null, FormatOptions? options = null) =>
        Text(text, path => DataBinder.Find(data, path), format, options);

    /// <summary>The same, with the caller deciding what each path names. A table's generated columns use it for "key" and "value".</summary>
    public static string Text(string text, Func<string, JsonElement> resolve, FormatPattern? format = null, FormatOptions? options = null, int? rowNumber = null)
    {
        var result = new StringBuilder();
        foreach (var part in Placeholders.Parse(text, out _))
        {
            result.Append(part switch
            {
                TextPart.Literal literal => literal.Value,
                TextPart.RowNumber => rowNumber?.ToString() ?? "",   // only a table's rows have a number
                TextPart.Field field => ValueFormatter.Apply(format, resolve(field.Path), options ?? FormatOptions.Default),
                _ => ""   // page counters print only from a header or footer band
            });
        }
        return result.ToString();
    }
}
