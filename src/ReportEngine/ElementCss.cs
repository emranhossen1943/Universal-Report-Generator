using System.Globalization;
using ReportTemplate;

namespace ReportEngine;

/// <summary>
/// How an element becomes CSS. The designer canvas has the same mapping in TypeScript
/// (apps/designer-web/src/lib/elementCss.ts). Both are tested against schema/fixtures/style-parity.json,
/// so the canvas and the PDF cannot drift apart unnoticed.
/// </summary>
public static class ElementCss
{
    /// <summary>The rules shared by the PDF and the designer canvas. Served to the designer as-is.</summary>
    public const string Stylesheet = """
        .ur-band{position:relative;box-sizing:border-box}
        .ur-el{position:absolute;box-sizing:border-box;margin:0;padding:0}
        .ur-text{display:flex;flex-direction:column;overflow:hidden;white-space:pre-wrap;overflow-wrap:break-word;font-kerning:normal}
        .ur-text.ur-grow{overflow:visible}
        .ur-va-top{justify-content:flex-start}
        .ur-va-middle{justify-content:center}
        .ur-va-bottom{justify-content:flex-end}
        .ur-image{display:block;object-position:center;border:0}
        .ur-fit-contain{object-fit:contain}
        .ur-fit-cover{object-fit:cover}
        .ur-fit-stretch{object-fit:fill}
        .ur-line{box-sizing:content-box;border:0 solid}
        .ur-table{border-collapse:collapse;border-spacing:0;table-layout:fixed;margin:0;padding:0}
        .ur-table th,.ur-table td{box-sizing:border-box;padding:0.6mm var(--ur-pad);overflow:hidden;vertical-align:middle;white-space:pre-wrap;overflow-wrap:break-word;font:inherit;text-align:left}
        .ur-table tr{break-inside:avoid}
        .ur-table thead th{background-color:var(--ur-head-fill)}
        .ur-table.ur-once thead{display:table-row-group}
        .ur-lines-rows th,.ur-lines-rows td{border-bottom:var(--ur-line)}
        .ur-lines-grid th,.ur-lines-grid td{border:var(--ur-line)}
        .ur-table tr.ur-total{break-before:avoid}
        .ur-table .ur-total td{font-weight:700;border-top:var(--ur-line)}
        .ur-table tr.ur-group{break-after:avoid}
        .ur-table .ur-group td{font-weight:700}
        .ur-table tr.ur-break{break-before:page}
        """;

    public const double DefaultStrokeWidth = 0.3;
    public const string DefaultStrokeColor = "#111111";
    public const string DefaultStrokeStyle = "solid";
    public const string DefaultImageFit = "contain";

    /// <summary>At most three decimals, halves rounded away from zero. The designer formats numbers the same way.</summary>
    public static string Number(double value) => Math.Round(value, 3, MidpointRounding.AwayFromZero).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The CSS classes of an element that this engine renders.</summary>
    public static string Classes(Element element, Template template) => element switch
    {
        TextElement text => TextClasses(text, Resolve(text, template)),
        ImageElement image => $"ur-el ur-image ur-fit-{image.Fit ?? DefaultImageFit}",
        LineElement => "ur-el ur-line",
        RectangleElement => "ur-el ur-rect",
        _ => throw new NotSupportedException($"Elements of type '{element.TypeName}' have no CSS mapping yet.")
    };

    /// <summary>The inline style of an element that this engine renders. Declaration order is part of the contract with the designer.</summary>
    public static string Declarations(Element element, Template template) => element switch
    {
        TextElement text => TextStyleDeclarations(text, Resolve(text, template)),
        ImageElement image => $"left:{Number(image.X)}mm;top:{Number(image.Y)}mm;width:{Number(image.Width)}mm;height:{Number(image.Height)}mm",
        LineElement line => LineDeclarations(line),
        RectangleElement rectangle => RectangleDeclarations(rectangle),
        _ => throw new NotSupportedException($"Elements of type '{element.TypeName}' have no CSS mapping yet.")
    };

    public static string TextClasses(TextElement element, TextStyle style) =>
        $"ur-el ur-text ur-va-{style.VerticalAlign}" + (element.Overflow == OverflowModes.Grow ? " ur-grow" : "");

    public static string TextStyleDeclarations(TextElement element, TextStyle style)
    {
        string height = element.Overflow == OverflowModes.Grow ? "min-height" : "height";
        return $"left:{Number(element.X)}mm;top:{Number(element.Y)}mm;width:{Number(element.Width)}mm;{height}:{Number(element.Height)}mm;" +
               $"font-family:'{style.FontFamily}';font-size:{Number(style.FontSize ?? 10)}pt;" +
               $"font-weight:{(style.FontWeight == "bold" ? 700 : 400)};font-style:{(style.Italic == true ? "italic" : "normal")};" +
               $"text-decoration:{(style.Underline == true ? "underline" : "none")};color:{style.Color};" +
               $"text-align:{style.Align};line-height:{Number(style.LineHeight ?? 1.3)}";
    }

    /// <summary>
    /// A line starts at (x, y) and runs right or down. It is drawn as one border of a box with no area,
    /// so its thickness grows down (horizontal) or right (vertical) from that point.
    /// </summary>
    static string LineDeclarations(LineElement line)
    {
        string stroke = $"{Number(line.Stroke?.Width ?? DefaultStrokeWidth)}mm {line.Stroke?.Style ?? DefaultStrokeStyle} {line.Stroke?.Color ?? DefaultStrokeColor}";
        return line.Direction == "vertical"
            ? $"left:{Number(line.X)}mm;top:{Number(line.Y)}mm;width:0;height:{Number(line.Length)}mm;border-left:{stroke}"
            : $"left:{Number(line.X)}mm;top:{Number(line.Y)}mm;width:{Number(line.Length)}mm;height:0;border-top:{stroke}";
    }

    /// <summary>
    /// A rectangle is a box with a border and a fill. The border is drawn inside the box (.ur-el is border-box),
    /// so the rectangle is exactly as wide and tall as its width and height say, whatever the border's thickness.
    /// </summary>
    static string RectangleDeclarations(RectangleElement rectangle) =>
        $"left:{Number(rectangle.X)}mm;top:{Number(rectangle.Y)}mm;width:{Number(rectangle.Width)}mm;height:{Number(rectangle.Height)}mm;" +
        $"border:{Number(rectangle.Stroke?.Width ?? DefaultStrokeWidth)}mm {rectangle.Stroke?.Style ?? DefaultStrokeStyle} {rectangle.Stroke?.Color ?? DefaultStrokeColor};" +
        $"background-color:{rectangle.Fill ?? "transparent"};border-radius:{Number(rectangle.Radius ?? 0)}mm";

    /// <summary>The style a text element ends up with: its own, over the template default, over the fallback.</summary>
    public static TextStyle Resolve(TextElement element, Template template) =>
        (element.Style ?? new TextStyle()).Over((template.DefaultStyle ?? new TextStyle()).Over(TextStyle.Fallback));
}
