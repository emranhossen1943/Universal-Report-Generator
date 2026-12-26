using ReportTemplate;

namespace ReportEngine;

/// <summary>
/// How a table becomes CSS. The designer canvas has the same mapping in TypeScript
/// (apps/designer-web/src/lib/tableCss.ts). Both are tested against schema/fixtures/table-parity.json.
/// </summary>
public static class TableCss
{
    public const string DefaultLines = "rows";
    public const double DefaultStrokeWidth = 0.2;
    public const string DefaultStrokeColor = "#555555";
    public const string DefaultStrokeStyle = "solid";
    public const string DefaultTotalLabel = "Total";
    public const double DefaultCellPadding = 1.5;

    /// <summary>The header row is bold unless the table's header style says otherwise.</summary>
    static readonly TextStyle HeaderDefault = new() { FontWeight = "bold" };

    public static string Classes(TableElement table) =>
        $"ur-table ur-lines-{table.Lines ?? DefaultLines}" + (table.RepeatHeader == false ? " ur-once" : "");

    /// <summary>The table's own style, without its position: the engine lets it flow, the canvas places it.</summary>
    public static string Declarations(TableElement table) =>
        $"width:{ElementCss.Number(table.Width)}mm;" +
        $"--ur-line:{ElementCss.Number(table.Stroke?.Width ?? DefaultStrokeWidth)}mm {table.Stroke?.Style ?? DefaultStrokeStyle} {table.Stroke?.Color ?? DefaultStrokeColor};" +
        $"--ur-head-fill:{table.HeaderFill ?? "transparent"};--ur-pad:{ElementCss.Number(table.CellPadding ?? DefaultCellPadding)}mm";

    /// <summary>Column widths in mm, scaled so that together they are exactly as wide as the table.</summary>
    public static IReadOnlyList<double> ColumnWidths(TableElement table)
    {
        double total = table.Columns.Sum(c => c.Width);
        return table.Columns.Select(c => total > 0 ? c.Width * table.Width / total : 0).ToList();
    }

    public static double HeaderHeight(TableElement table) => table.HeaderHeight ?? TableElement.DefaultHeaderHeight;

    public static double RowHeight(TableElement table) => table.RowHeight ?? TableElement.DefaultRowHeight;

    public static string HeaderFont(TableElement table, Template template) =>
        Font((table.HeaderStyle ?? new TextStyle()).Over(HeaderDefault).Over(template.DefaultStyle ?? new TextStyle()).Over(TextStyle.Fallback));

    public static string BodyFont(TableElement table, Template template) =>
        Font((table.BodyStyle ?? new TextStyle()).Over(template.DefaultStyle ?? new TextStyle()).Over(TextStyle.Fallback));

    /// <summary>Whether the header row is bold, for renderers that do not read CSS.</summary>
    public static bool HeaderIsBold(TableElement table, Template template) =>
        (table.HeaderStyle ?? new TextStyle()).Over(HeaderDefault).Over(template.DefaultStyle ?? new TextStyle()).Over(TextStyle.Fallback).FontWeight == "bold";

    public static string CellDeclarations(TableColumn column) => $"text-align:{column.Align ?? "left"}";

    /// <summary>The font of a row group. Alignment is not here: each column has its own.</summary>
    static string Font(TextStyle style) =>
        $"font-family:'{style.FontFamily}';font-size:{ElementCss.Number(style.FontSize ?? 10)}pt;" +
        $"font-weight:{(style.FontWeight == "bold" ? 700 : 400)};font-style:{(style.Italic == true ? "italic" : "normal")};" +
        $"text-decoration:{(style.Underline == true ? "underline" : "none")};color:{style.Color};" +
        $"line-height:{ElementCss.Number(style.LineHeight ?? 1.3)}";
}
