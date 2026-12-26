using System.Text.Json;
using ReportTemplate;

namespace ReportEngine;

/// <summary>One cell of a planned table: what it prints, how many columns and rows it covers, and its value when it holds exactly one.</summary>
public sealed record PlanCell(string Text, int ColSpan = 1, int RowSpan = 1)
{
    /// <summary>The cell's number as exact decimal text, when it holds one number. A spreadsheet gets this, not the formatted text.</summary>
    public string? Number { get; init; }

    /// <summary>The cell's date, already in the request's time zone, when it holds one date.</summary>
    public DateTime? Date { get; init; }

    /// <summary>The pattern the text was made with.</summary>
    public string? Format { get; init; }
}

/// <summary>A column as it prints: a column of the template, or one of the columns a pivot generated.</summary>
public sealed record PlanColumn(string Id, double Width, string Align);

/// <summary>
/// A row of the body. Kind is "row", "group" (a group's heading), "subtotal" or "total".
/// Level is the group's depth, 1 for the outermost. BreakBefore starts a new page before the row.
/// </summary>
public sealed record PlanRow(string Kind, int Level, IReadOnlyList<PlanCell> Cells, bool BreakBefore = false);

/// <summary>
/// A table with its data bound: columns expanded, rows grouped, totals worked out. Every renderer prints from this,
/// so the PDF, the spreadsheet and the designer's canvas agree on what the table says.
/// The designer builds the same plan in TypeScript (apps/designer-web/src/lib/tablePlan.ts); both are tested
/// against schema/fixtures/table-plan-parity.json.
/// </summary>
public sealed record TablePlan(IReadOnlyList<PlanColumn> Columns, IReadOnlyList<IReadOnlyList<PlanCell>> Header, IReadOnlyList<PlanRow> Rows, bool HasList);

public static class TablePlanner
{
    public const string DefaultSubtotalLabel = "Subtotal";

    /// <summary>A printed column: the template column it comes from and, for a generated column, the key of its entries.</summary>
    sealed record Slot(TableColumn Column, string? Key, JsonElement FirstRow, FormatPattern? Format, string? Field);

    public static TablePlan Build(TableElement table, JsonElement data, FormatOptions options)
    {
        var list = DataBinder.Find(data, table.Data);
        bool hasList = list.ValueKind == JsonValueKind.Array;
        var rows = hasList ? list.EnumerateArray().ToList() : [];

        // ---- columns: a pivot becomes one column for every key found on any row, in the order the keys first appear
        var slots = new List<Slot>();
        foreach (var column in table.Columns)
        {
            var format = column.Format is null ? null : FormatPattern.Parse(column.Format, out _);
            string? field = Placeholders.SingleField(column.Value);
            if (column is not PivotColumns pivot)
            {
                slots.Add(new Slot(column, null, default, format, field));
                continue;
            }
            var seen = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (var row in rows)
                foreach (string key in Keys(DataBinder.Find(row, pivot.Over)))
                    if (seen.TryAdd(key, row)) order.Add(key);
            slots.AddRange(order.Select(key => new Slot(column, key, seen[key], format, field)));
        }

        double defined = slots.Sum(s => s.Column.Width);
        var columns = slots
            .Select(s => new PlanColumn(s.Key is null ? s.Column.Id : $"{s.Column.Id}:{s.Key}", defined > 0 ? s.Column.Width * table.Width / defined : 0, s.Column.Align ?? "left"))
            .ToList();

        // ---- header: one row, or two when a run of generated columns has a title over it
        bool titled = slots.Any(s => s.Key is not null && s.Column is PivotColumns { Title.Length: > 0 });
        var top = new List<PlanCell>();
        var second = new List<PlanCell>();
        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            if (slot.Key is null)
            {
                top.Add(new PlanCell(ReportHtml.Text(slot.Column.Header, data, null, options), 1, titled ? 2 : 1));
                continue;
            }
            string heading = Text(slot.Column.Header, slot, slot.FirstRow, null, options);
            if (slot.Column is PivotColumns { Title.Length: > 0 } pivot)
            {
                if (i == 0 || !ReferenceEquals(slots[i - 1].Column, slot.Column))
                    top.Add(new PlanCell(ReportHtml.Text(pivot.Title!, data, null, options), slots.Count(s => ReferenceEquals(s.Column, slot.Column))));
                second.Add(new PlanCell(heading));
            }
            else top.Add(new PlanCell(heading, 1, titled ? 2 : 1));
        }
        IReadOnlyList<IReadOnlyList<PlanCell>> header = titled ? [top, second] : [top];

        // ---- body
        var body = new List<PlanRow>();
        var groups = table.Groups ?? [];
        int labelAt = slots.FindIndex(s => s.Column.Total is null);
        bool breakNext = false;
        int rowNumber = 0;   // rows are numbered as they print, through every group, from 1

        // The label covers its column and those after it, up to the first column that has a total: "Total" in a ledger.
        int labelSpan = labelAt < 0 ? 0 : slots.Skip(labelAt).TakeWhile(s => s.Column.Total is null).Count();

        IReadOnlyList<PlanCell> Totals(IReadOnlyList<JsonElement> over, string label)
        {
            var cells = new List<PlanCell>();
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (i == labelAt)
                {
                    cells.Add(new PlanCell(label, labelSpan));
                    i += labelSpan - 1;
                    continue;
                }
                if (slot.Column.Total is null || slot.Field is null)
                {
                    cells.Add(new PlanCell(""));
                    continue;
                }
                var total = new ColumnTotal(slot.Column.Total);
                foreach (var row in over) total.Add(Resolve(slot, row, slot.Field));
                cells.Add(new PlanCell(total.Text(slot.Format)) { Number = total.Number(), Format = slot.Column.Total == "count" ? null : slot.Column.Format });
            }
            return cells;
        }

        void Emit(IReadOnlyList<JsonElement> over, int level)
        {
            if (level == groups.Count)
            {
                foreach (var row in over)
                {
                    int number = ++rowNumber;
                    body.Add(new PlanRow("row", 0, slots.Select(slot => Cell(slot, row, options, number)).ToList(), breakNext));
                    breakNext = false;
                }
                return;
            }

            var group = groups[level];
            // Rows with the same value are gathered into one group, in the order the values first appear.
            var buckets = new Dictionary<string, List<JsonElement>>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (var row in over)
            {
                string key = DataBinder.Text(DataBinder.Find(row, group.Field));
                if (!buckets.TryGetValue(key, out var bucket))
                {
                    buckets[key] = bucket = [];
                    order.Add(key);
                }
                bucket.Add(row);
            }

            for (int g = 0; g < order.Count; g++)
            {
                var bucket = buckets[order[g]];
                if (group.Header != "")
                {
                    string heading = group.Header is null ? order[g] : ReportHtml.Text(group.Header, bucket[0], null, options);
                    body.Add(new PlanRow("group", level + 1, [new PlanCell(heading, slots.Count)], breakNext));
                    breakNext = false;
                }
                Emit(bucket, level + 1);
                if (group.Subtotal == true)
                    body.Add(new PlanRow("subtotal", level + 1, Totals(bucket, ReportHtml.Text(group.SubtotalLabel ?? DefaultSubtotalLabel, bucket[0], null, options))));
                if (group.PageBreakAfter == true && g < order.Count - 1) breakNext = true;
            }
        }

        if (slots.Count > 0) Emit(rows, 0);
        if (table.GrandTotal == true && slots.Count > 0)
            body.Add(new PlanRow("total", 0, Totals(rows, ReportHtml.Text(table.TotalLabel ?? TableCss.DefaultTotalLabel, data, null, options))));

        return new TablePlan(columns, header, body, hasList);
    }

    /// <summary>
    /// The keys of the entries a pivot makes columns from: the names of an object's properties, or 1, 2, 3 for a list.
    /// An object's keys come in the order a browser gives them, so the designer's canvas makes the same columns:
    /// keys that are whole numbers first, in number order, then the others as they are written.
    /// </summary>
    static IEnumerable<string> Keys(JsonElement entries)
    {
        if (entries.ValueKind == JsonValueKind.Array) return Enumerable.Range(1, entries.GetArrayLength()).Select(i => i.ToString());
        if (entries.ValueKind != JsonValueKind.Object) return [];
        var names = entries.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).ToList();
        return names.Where(IsIndex).OrderBy(uint.Parse).Concat(names.Where(n => !IsIndex(n)));
    }

    /// <summary>A key a browser treats as a list position: 0 or a whole number with no leading zero, below 4,294,967,295.</summary>
    static bool IsIndex(string key) =>
        key.Length is > 0 and <= 10 && key.All(char.IsAsciiDigit) && (key == "0" || key[0] != '0') && uint.TryParse(key, out uint index) && index != uint.MaxValue;

    /// <summary>
    /// The value a path names in a cell. In a generated column, "key" is the entry's key and "value" the entry's
    /// value ("value.status" reaches into it); any other path reads the row, as in an ordinary column.
    /// </summary>
    static JsonElement Resolve(Slot slot, JsonElement row, string path)
    {
        if (slot.Key is null || slot.Column is not PivotColumns pivot) return DataBinder.Find(row, path);
        if (path == "key") return JsonSerializer.SerializeToElement(slot.Key);
        if (path != "value" && !path.StartsWith("value.", StringComparison.Ordinal)) return DataBinder.Find(row, path);

        var entries = DataBinder.Find(row, pivot.Over);
        JsonElement entry = default;
        if (entries.ValueKind == JsonValueKind.Object) entries.TryGetProperty(slot.Key, out entry);
        else if (entries.ValueKind == JsonValueKind.Array && int.TryParse(slot.Key, out int index) && index >= 1 && index <= entries.GetArrayLength()) entry = entries[index - 1];
        return path == "value" ? entry : DataBinder.Find(entry, path["value.".Length..]);
    }

    static string Text(string text, Slot slot, JsonElement row, FormatPattern? format, FormatOptions options, int? rowNumber = null) =>
        ReportHtml.Text(text, path => Resolve(slot, row, path), format, options, rowNumber);

    static PlanCell Cell(Slot slot, JsonElement row, FormatOptions options, int rowNumber)
    {
        var cell = new PlanCell(Text(slot.Column.Value, slot, row, slot.Format, options, rowNumber)) { Format = slot.Column.Format };
        // A column that shows the row's number and nothing else holds a number, for a spreadsheet.
        if (slot.Column.Value.Trim() is "{{#}}" or "{{ # }}") return cell with { Number = rowNumber.ToString(), Format = null };
        if (slot.Field is null) return cell;

        // A cell that shows one field keeps its value, so a spreadsheet can hold a real number or date.
        var value = Resolve(slot, row, slot.Field);
        if (ValueFormatter.TypedNumberOf(value, slot.Format) is { } number && ExactDecimal.TryParse(number, out var exact))
            return cell with { Number = exact.ToString() };
        if (slot.Format is FormatPattern.Date && value.ValueKind == JsonValueKind.String && ValueFormatter.TryReadDate(value.GetString()!.Trim(), options.TimeZone, out var moment))
            return cell with { Date = moment };
        return cell;
    }
}
