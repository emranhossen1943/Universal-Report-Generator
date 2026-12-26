using System.Globalization;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using ReportEngine;
using ReportTemplate;

namespace ReportRenderers.Excel;

/// <summary>Thrown when a template has nothing a spreadsheet can be made from.</summary>
public sealed class NoTableException() : Exception("The template has no table. A spreadsheet is made from a table's rows.");

/// <summary>
/// Makes a spreadsheet from a template and data. It is built from what the report says, not from where things sit
/// on the page: each table becomes rows and columns with real numbers and dates, its header cells merged as in the
/// PDF, and the texts above and below it become rows of their own. Pictures, lines and boxes are left out.
/// </summary>
public static class ExcelReport
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>Texts within this many millimetres of each other vertically stand on one row of the sheet, side by side.</summary>
    const double SameLine = 2;

    public static byte[] Render(Template template, JsonElement data, FormatOptions? options = null)
    {
        options ??= FormatOptions.Default;
        var bodies = template.Bands.Where(b => b.Type == BandTypes.Body).ToList();
        if (!bodies.Any(b => b.Elements.Any(e => e is TableElement))) throw new NoTableException();

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(SheetName(template.Name));
        int row = 1;

        // The page header's words come first, once: a spreadsheet has no pages to repeat them on.
        if (template.Bands.FirstOrDefault(b => b.Type == BandTypes.PageHeader) is { } header)
            row = WriteTexts(sheet, row, header.Elements.OfType<TextElement>().Where(t => !HasPageNumbers(t)), template, data, options);

        foreach (var band in bodies)
        {
            var table = band.Elements.OfType<TableElement>().FirstOrDefault();
            var texts = band.Elements.OfType<TextElement>().ToList();
            if (table is null)
            {
                row = WriteTexts(sheet, row, texts, template, data, options);
                continue;
            }
            row = WriteTexts(sheet, row, texts.Where(t => t.Y < table.DesignBottom), template, data, options);
            row = WriteTable(sheet, row, table, template, data, options) + 1;
            row = WriteTexts(sheet, row, texts.Where(t => t.Y >= table.DesignBottom), template, data, options);
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    static bool HasPageNumbers(TextElement text) =>
        Placeholders.Parse(text.Text, out _).Any(p => p is TextPart.PageNumber or TextPart.PageCount);

    /// <summary>Writes texts in reading order: top to bottom, and left to right for those on one line. Returns the next free row.</summary>
    static int WriteTexts(IXLWorksheet sheet, int row, IEnumerable<TextElement> texts, Template template, JsonElement data, FormatOptions options)
    {
        var ordered = texts.OrderBy(t => t.Y).ThenBy(t => t.X).ToList();
        if (ordered.Count == 0) return row;

        double lineY = double.NegativeInfinity;
        int column = 1;
        bool wrote = false;
        foreach (var text in ordered)
        {
            string value = ReportHtml.Text(text, data, options);
            if (value.Trim().Length == 0) continue;
            if (wrote && text.Y - lineY >= SameLine) { row++; column = 1; }
            if (column == 1) lineY = text.Y;

            var cell = sheet.Cell(row, column++);
            WriteValue(cell, Typed(text, data, options), value);
            var style = ElementCss.Resolve(text, template);
            cell.Style.Font.Bold = style.FontWeight == "bold";
            cell.Style.Font.Italic = style.Italic == true;
            wrote = true;
        }
        return wrote ? row + 2 : row;   // a blank row after the block
    }

    /// <summary>A text that shows one field keeps that field's value, so "{{amount}}" on its own is a number in the sheet.</summary>
    static PlanCell Typed(TextElement text, JsonElement data, FormatOptions options)
    {
        var cell = new PlanCell("") { Format = text.Format };
        if (Placeholders.SingleField(text.Text) is not { } field) return cell;
        var value = DataBinder.Find(data, field);
        var format = text.Format is null ? null : FormatPattern.Parse(text.Format, out _);
        if (ValueFormatter.TypedNumberOf(value, format) is { } number && ExactDecimal.TryParse(number, out var exact))
            return cell with { Number = exact.ToString() };
        if (format is FormatPattern.Date && value.ValueKind == JsonValueKind.String && ValueFormatter.TryReadDate(value.GetString()!.Trim(), options.TimeZone, out var moment))
            return cell with { Date = moment };
        return cell;
    }

    /// <summary>Writes a table. Returns its last row.</summary>
    static int WriteTable(IXLWorksheet sheet, int row, TableElement table, Template template, JsonElement data, FormatOptions options)
    {
        var plan = TablePlanner.Build(table, data, options);
        int columns = plan.Columns.Count;
        if (columns == 0) return row;
        int first = row;

        for (int c = 0; c < columns; c++)
        {
            // A sheet's column width is counted in characters of its default font: about 7 pixels each, plus 5 of padding.
            double pixels = plan.Columns[c].Width * 96 / 25.4;
            sheet.Column(c + 1).Width = Math.Max(sheet.Column(c + 1).Width, Math.Clamp((pixels - 5) / 7, 4, 120));
        }

        // ---- header rows, with the same merged cells as in the PDF
        var taken = new HashSet<(int Row, int Column)>();
        for (int h = 0; h < plan.Header.Count; h++)
        {
            int column = 1;
            foreach (var cell in plan.Header[h])
            {
                while (taken.Contains((h, column))) column++;
                var range = sheet.Range(row + h, column, row + h + cell.RowSpan - 1, column + cell.ColSpan - 1);
                if (cell.ColSpan > 1 || cell.RowSpan > 1) range.Merge();
                range.FirstCell().Value = cell.Text;
                range.Style.Alignment.Horizontal = cell.ColSpan > 1 ? XLAlignmentHorizontalValues.Center : Horizontal(plan.Columns[column - 1].Align);
                for (int r = 0; r < cell.RowSpan; r++)
                    for (int c = 0; c < cell.ColSpan; c++)
                        taken.Add((h + r, column + c));
                column += cell.ColSpan;
            }
        }
        var headerRange = sheet.Range(row, 1, row + plan.Header.Count - 1, columns);
        headerRange.Style.Font.Bold = TableCss.HeaderIsBold(table, template);
        headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        if (table.HeaderFill is { } fill) headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml(fill);
        row += plan.Header.Count;
        if (first == 1 || sheet.SheetView.SplitRow == 0) sheet.SheetView.FreezeRows(row - 1);   // the header stays in view while scrolling

        // ---- body
        foreach (var planRow in plan.Rows)
        {
            int column = 1;
            foreach (var cell in planRow.Cells)
            {
                var target = sheet.Cell(row, column);
                WriteValue(target, cell, cell.Text);
                target.Style.Alignment.Horizontal = cell.ColSpan > 1 ? XLAlignmentHorizontalValues.Left : Horizontal(plan.Columns[column - 1].Align);
                if (cell.ColSpan > 1) sheet.Range(row, column, row, column + cell.ColSpan - 1).Merge();
                column += cell.ColSpan;
            }
            if (planRow.Kind != "row") sheet.Range(row, 1, row, columns).Style.Font.Bold = true;
            row++;
        }

        // ---- lines, as the table has them
        var all = sheet.Range(first, 1, row - 1, columns);
        string lines = table.Lines ?? TableCss.DefaultLines;
        if (lines == "grid")
        {
            all.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            all.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        }
        else if (lines == "rows")
        {
            all.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        }
        return row - 1;
    }

    /// <summary>A number goes in as a number and a date as a date, each with the format the template gave it; anything else as text.</summary>
    static void WriteValue(IXLCell target, PlanCell cell, string text)
    {
        var pattern = cell.Format is null ? null : FormatPattern.Parse(cell.Format, out _);
        if (cell.Number is { } number && double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value))
        {
            target.Value = value;
            if (pattern is FormatPattern.Number numeric) target.Style.NumberFormat.Format = ExcelFormats.Number(numeric);
        }
        else if (cell.Date is { } date && pattern is FormatPattern.Date dates)
        {
            target.Value = date;
            target.Style.NumberFormat.Format = ExcelFormats.Date(dates);
        }
        else
        {
            target.SetValue(text);   // as text, so "0012" keeps its zeros and "=1+1" is not a formula
        }
    }

    static XLAlignmentHorizontalValues Horizontal(string align) => align switch
    {
        "right" => XLAlignmentHorizontalValues.Right,
        "center" => XLAlignmentHorizontalValues.Center,
        _ => XLAlignmentHorizontalValues.Left
    };

    /// <summary>A sheet name is at most 31 characters and cannot hold : \ / ? * [ ].</summary>
    static string SheetName(string name)
    {
        string cleaned = new string(name.Select(c => ":\\/?*[]".Contains(c) ? ' ' : c).ToArray()).Trim().Trim('\'');
        return cleaned.Length == 0 ? "Report" : cleaned.Length > 31 ? cleaned[..31].Trim() : cleaned;
    }
}

/// <summary>Turns the template's format patterns into the ones a spreadsheet uses, so a cell shows the same thing as the PDF.</summary>
public static class ExcelFormats
{
    public static string Number(FormatPattern.Number pattern)
    {
        string digits = Digits(pattern);
        string positive = Quote(pattern.Prefix) + digits + Quote(pattern.Suffix);
        // Lakh and crore grouping is not a spreadsheet setting. It is written as one form for each size of number.
        if (pattern.Group == 3 && pattern.SecondaryGroup == 2)
        {
            string tail = Fraction(pattern);
            string P(string whole) => Quote(pattern.Prefix) + whole + tail + Quote(pattern.Suffix);
            return $"[>=10000000]{P("##\\,##\\,##\\,##0")};[>=100000]{P("##\\,##\\,##0")};{P("##,##0")}";
        }
        bool ownNegative = pattern.NegativePrefix != "-" + pattern.Prefix || pattern.NegativeSuffix != pattern.Suffix;
        return ownNegative ? positive + ";" + Quote(pattern.NegativePrefix) + digits + Quote(pattern.NegativeSuffix) : positive;
    }

    static string Digits(FormatPattern.Number pattern)
    {
        string whole = pattern.MinInteger > 0 ? new string('0', pattern.MinInteger) : "#";
        if (pattern.Group > 0) whole = pattern.MinInteger <= 1 ? (pattern.MinInteger == 1 ? "#,##0" : "#,###") : "#," + whole;
        return whole + Fraction(pattern);
    }

    static string Fraction(FormatPattern.Number pattern) =>
        pattern.MaxFraction == 0 ? "" : "." + new string('0', pattern.MinFraction) + new string('#', pattern.MaxFraction - pattern.MinFraction);

    /// <summary>Fixed text goes in quotes. A percent sign stays bare: it means the same in a spreadsheet.</summary>
    static string Quote(string text)
    {
        if (text.Length == 0) return "";
        var result = new StringBuilder();
        var literal = new StringBuilder();
        void Flush()
        {
            if (literal.Length == 0) return;
            result.Append('"').Append(literal.Replace("\"", "\"\"")).Append('"');
            literal.Clear();
        }
        foreach (char c in text)
        {
            if (c == '%') { Flush(); result.Append('%'); }
            else literal.Append(c);
        }
        Flush();
        return result.ToString();
    }

    public static string Date(FormatPattern.Date pattern)
    {
        var result = new StringBuilder();
        foreach (var part in pattern.Parts)
        {
            if (part.Literal is { } literal)
            {
                // Separators a spreadsheet knows stay as they are; anything else is quoted.
                result.Append(literal.All(c => "/-: .,".Contains(c)) ? literal : "\"" + literal.Replace("\"", "\"\"") + "\"");
                continue;
            }
            result.Append((part.Code, part.Count) switch
            {
                ('d', _) => new string('d', part.Count),
                ('M', _) => new string('m', part.Count),
                ('y', 2) => "yy",
                ('y', _) => "yyyy",
                ('H', _) or ('h', _) => new string('h', part.Count),
                ('m', _) => new string('m', part.Count),
                ('s', _) => new string('s', part.Count),
                ('t', _) => "AM/PM",
                _ => ""
            });
        }
        return result.ToString();
    }
}
