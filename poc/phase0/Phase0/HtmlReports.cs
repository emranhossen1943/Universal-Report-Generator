using System.Globalization;
using System.Net;
using System.Text;

namespace Phase0;

/// <summary>
/// The three report types as HTML with print CSS. This is what the engine would emit for Chromium to print.
/// Fonts are referenced by bare file name and must sit next to the HTML file (or be posted with it).
/// </summary>
public static class HtmlReports
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string E(string s) => WebUtility.HtmlEncode(s);
    static string N(decimal v) => v.ToString("#,##0.00", Inv);
    static string N(int v) => v.ToString("#,##0", Inv);

    static string Shell(string title, string css, string body) =>
        $"<!DOCTYPE html><html lang='en'><head><meta charset='utf-8'><title>{E(title)}</title><style>\n{Fonts.FontFaceCss()}\n" +
        "*{box-sizing:border-box} html,body{margin:0;padding:0} body{font-family:'PocLatin',sans-serif;color:#111}\n" +
        $"{css}\n</style></head><body>\n{body}\n</body></html>";

    // ---------------------------------------------------------------- 1. single-record document

    /// <summary>Admit card: fixed positions in millimetres inside the printable area, one record per page.</summary>
    public static string AdmitCards(IEnumerable<Candidate> candidates, string pageSize = "A4")
    {
        const string css = """
            @page { size: __SIZE__; margin: 15mm 12mm 15mm 12mm; }
            body { font-size: 10.5pt; }
            .doc { position: relative; width: 186mm; height: 262mm; overflow: hidden; break-after: page; }
            .doc:last-child { break-after: auto; }
            .a { position: absolute; }
            .org { font-size: 16pt; font-weight: 700; } .sub { font-size: 10pt; } .addr { font-size: 9pt; color: #444; }
            .rule { left: 0; top: 26mm; width: 186mm; border-top: 0.4mm solid #1f3a5f; }
            .title { left: 0; top: 31mm; width: 186mm; text-align: center; font-size: 14pt; font-weight: 700; letter-spacing: 0.4mm; }
            .prog { left: 0; top: 39mm; width: 186mm; text-align: center; font-size: 11pt; }
            .photo { left: 152mm; top: 48mm; width: 34mm; height: 41mm; border: 0.3mm solid #333; object-fit: cover; }
            .lbl { left: 0; width: 36mm; color: #444; } .val { left: 38mm; width: 110mm; font-weight: 700; }
            .bn { font-family: 'PocBengali'; font-size: 11pt; } .lg { font-family: 'PocLegacy'; font-size: 13pt; } .lgf { font-family: 'PocLegacyFree'; font-size: 13pt; }
            table.sch { border-collapse: collapse; width: 186mm; font-size: 10pt; }
            table.sch th, table.sch td { border: 0.2mm solid #666; padding: 1.2mm 2mm; text-align: left; }
            table.sch th { background: #eef2f7; }
            .note { left: 0; top: 140mm; width: 186mm; line-height: 1.35; text-align: justify; }
            .sig { left: 136mm; top: 196mm; width: 46mm; height: 14mm; }
            .sigline { left: 130mm; top: 212mm; width: 56mm; border-top: 0.2mm solid #111; }
            .sigcap { left: 130mm; top: 214mm; width: 56mm; text-align: center; font-size: 9pt; }
            .foot { left: 0; top: 256mm; width: 186mm; font-size: 8pt; color: #666; text-align: center; }
            """;

        var sb = new StringBuilder();
        foreach (var c in candidates)
        {
            sb.Append("<section class='doc'>");
            sb.Append($"<img class='a' style='left:0;top:0;width:22mm;height:22mm' src='{Assets.SvgDataUri(Assets.LogoSvg)}' alt='Logo'>");
            sb.Append("<div class='a org' style='left:26mm;top:1mm;width:160mm'>National Examination Board</div>");
            sb.Append("<div class='a sub' style='left:26mm;top:9.5mm;width:160mm'>Office of the Controller of Examinations</div>");
            sb.Append("<div class='a addr' style='left:26mm;top:15.5mm;width:160mm'>12 Sample Avenue, Example City 1000</div>");
            sb.Append("<div class='a rule'></div><div class='a title'>ADMIT CARD</div>");
            sb.Append($"<div class='a prog'>{E(c.Programme)}, January 2027</div>");
            sb.Append($"<img class='a photo' src='{Assets.PhotoDataUri}' alt='Photo'>");
            Field(sb, 50, "Roll number", c.Roll); Field(sb, 58, "Candidate", c.Name);
            Field(sb, 66, "Centre", c.Centre); Field(sb, 74, "Hall and seat", $"{c.Hall}, seat {c.Seat}");
            sb.Append($"<div class='a bn' style='left:0;top:85mm;width:148mm'>{E(SampleData.BengaliUnicode)}</div>");
            if (Fonts.Has(Fonts.Legacy)) sb.Append($"<div class='a lg' style='left:0;top:95mm;width:70mm'>{E(SampleData.BengaliLegacy)}</div>");
            if (Fonts.Has(Fonts.LegacyFree)) sb.Append($"<div class='a lgf' style='left:76mm;top:95mm;width:70mm'>{E(SampleData.BengaliLegacy)}</div>");
            sb.Append("<div class='a' style='left:0;top:106mm;width:186mm'><table class='sch'><tr><th style='width:34mm'>Date</th><th style='width:40mm'>Time</th><th>Paper</th></tr>");
            foreach (var (date, time, paper) in c.Schedule)
                sb.Append($"<tr><td>{date.ToString("dd-MMM-yy", Inv)}</td><td>{E(time)}</td><td>{E(paper)}</td></tr>");
            sb.Append("</table></div>");
            sb.Append($"<div class='a note'>{E(SampleData.WrapParagraphs[0])} {E(SampleData.WrapParagraphs[2])}</div>");
            sb.Append($"<img class='a sig' src='{Assets.SvgDataUri(Assets.SignatureSvg)}' alt='Signature'>");
            sb.Append("<div class='a sigline'></div><div class='a sigcap'>Controller of Examinations</div>");
            sb.Append("<div class='a foot'>This document is computer generated.</div>");
            sb.Append("</section>\n");
        }
        return Shell("Admit card", css.Replace("__SIZE__", pageSize), sb.ToString());

        static void Field(StringBuilder sb, int top, string label, string value)
        {
            sb.Append($"<div class='a lbl' style='top:{top}mm'>{E(label)}</div><div class='a val' style='top:{top}mm'>{E(value)}</div>");
        }
    }

    // ---------------------------------------------------------------- 2. grouped report

    /// <summary>Sales report grouped by region, with subtotals, a grand total, a repeated header and "Page X of Y".</summary>
    public static string GroupedSales(IReadOnlyList<SalesRow> rows)
    {
        const string css = """
            @page { size: A4 landscape; margin: 10mm 10mm 14mm 10mm;
                    @bottom-left { content: "Product-wise sales report"; font: 8pt 'PocLatin'; color: #555; }
                    @bottom-right { content: "Page " counter(page) " of " counter(pages); font: 8pt 'PocLatin'; color: #555; } }
            body { font-size: 8.5pt; }
            table.grid { width: 277mm; border-collapse: collapse; table-layout: fixed; }
            thead { display: table-header-group; }
            tr { break-inside: avoid; }
            th, td { padding: 1.1mm 1.6mm; overflow: hidden; }
            tr.rh th { padding: 0 0 3mm 0; text-align: left; font-weight: 400; }
            .rhbox { display: flex; align-items: center; gap: 4mm; border-bottom: 0.4mm solid #1f3a5f; padding-bottom: 2mm; }
            .rhbox img { width: 13mm; height: 13mm; } .t1 { font-size: 14pt; font-weight: 700; } .t2 { font-size: 9pt; color: #444; }
            tr.ch th { background: #1f3a5f; color: #fff; font-weight: 700; text-align: left; }
            th.n, td.n { text-align: right; font-variant-numeric: tabular-nums; }
            tbody tr.r td { border-bottom: 0.15mm solid #d0d4da; }
            tr.gh td { background: #eef2f7; font-weight: 700; break-after: avoid; }
            tr.st td { font-weight: 700; border-top: 0.3mm solid #333; border-bottom: 0.3mm solid #333; }
            tr.gt td { font-weight: 700; font-size: 9.5pt; background: #dfe6ee; border-top: 0.5mm solid #1f3a5f; }
            """;

        var sb = new StringBuilder("<table class='grid'><colgroup><col style='width:18mm'><col><col style='width:20mm'><col style='width:24mm'><col style='width:24mm'><col style='width:34mm'><col style='width:34mm'><col style='width:26mm'></colgroup><thead>");
        sb.Append($"<tr class='rh'><th colspan='8'><div class='rhbox'><img src='{Assets.SvgDataUri(Assets.LogoSvg)}' alt='Logo'><div><div class='t1'>Product-wise Sales Report</div>");
        sb.Append("<div class='t2'>Period 01-Dec-26 to 31-Dec-26. Printed on 24-Dec-26 10:00.</div></div></div></th></tr>");
        sb.Append("<tr class='ch'><th>Code</th><th>Product</th><th>Pack</th><th class='n'>Target qty</th><th class='n'>Sales qty</th><th class='n'>Target value</th><th class='n'>Sales value</th><th class='n'>Achieved %</th></tr></thead>");

        foreach (var g in rows.GroupBy(r => r.Region))
        {
            sb.Append($"<tbody><tr class='gh'><td colspan='8'>Region: {E(g.Key)}</td></tr>");
            foreach (var r in g)
                sb.Append($"<tr class='r'><td>{E(r.Code)}</td><td>{E(r.Product)}</td><td>{E(r.Pack)}</td><td class='n'>{N(r.TargetQty)}</td><td class='n'>{N(r.SalesQty)}</td><td class='n'>{N(r.TargetValue)}</td><td class='n'>{N(r.SalesValue)}</td><td class='n'>{N(r.Achievement)}</td></tr>");
            sb.Append(TotalRow("st", $"Subtotal: {g.Key}", g));
            sb.Append("</tbody>\n");
        }
        sb.Append("<tbody>").Append(TotalRow("gt", "Grand total", rows)).Append("</tbody></table>");
        return Shell("Product-wise sales report", css, sb.ToString());

        static string TotalRow(string cls, string label, IEnumerable<SalesRow> g)
        {
            var list = g.ToList();
            decimal tv = list.Sum(x => x.TargetValue), sv = list.Sum(x => x.SalesValue);
            return $"<tr class='{cls}'><td colspan='3'>{E(label)}</td><td class='n'>{N(list.Sum(x => x.TargetQty))}</td><td class='n'>{N(list.Sum(x => x.SalesQty))}</td><td class='n'>{N(tv)}</td><td class='n'>{N(sv)}</td><td class='n'>{N(tv == 0 ? 0 : sv / tv * 100m)}</td></tr>";
        }
    }

    // ---------------------------------------------------------------- 3. matrix report

    /// <summary>Day-wise attendance: one column per day, generated from the data.</summary>
    public static string AttendanceMatrix(IReadOnlyList<DateOnly> days, IReadOnlyList<AttendanceRow> rows)
    {
        const string css = """
            @page { size: A4 landscape; margin: 10mm 10mm 13mm 10mm;
                    @bottom-right { content: "Page " counter(page) " of " counter(pages); font: 7.5pt 'PocLatin'; color: #555; } }
            body { font-size: 7pt; }
            h1 { font-size: 13pt; margin: 0 0 1mm 0; } p.sub { margin: 0 0 3mm 0; font-size: 8.5pt; color: #444; }
            table.mx { border-collapse: collapse; table-layout: fixed; width: 273mm; }
            thead { display: table-header-group; } tr { break-inside: avoid; }
            th, td { border: 0.15mm solid #9aa3ad; padding: 0.7mm 0.6mm; text-align: center; overflow: hidden; white-space: nowrap; }
            th { background: #1f3a5f; color: #fff; font-weight: 700; }
            td.l, th.l { text-align: left; padding-left: 1.2mm; }
            .hol { background: #e3e7ec; color: #555; } th.hol { background: #47607f; color: #fff; }
            .A { color: #b00020; font-weight: 700; } .L { color: #8a5a00; font-weight: 700; }
            td.t { font-weight: 700; background: #f3f5f8; }
            """;

        var sb = new StringBuilder("<h1>Day-wise Attendance</h1>");
        sb.Append($"<p class='sub'>{days[0].ToString("MMMM yyyy", Inv)}. P present, A absent, L leave, H weekly holiday.</p>");
        sb.Append("<table class='mx'><colgroup><col style='width:8mm'><col style='width:14mm'><col style='width:38mm'>");
        foreach (var _ in days) sb.Append("<col style='width:6mm'>");
        sb.Append("<col style='width:9mm'><col style='width:9mm'><col style='width:9mm'></colgroup><thead><tr>");
        sb.Append("<th rowspan='2'>No</th><th rowspan='2'>ID</th><th rowspan='2' class='l'>Name</th>");
        sb.Append($"<th colspan='{days.Count}'>{days[0].ToString("MMMM yyyy", Inv)}</th><th colspan='3'>Totals</th></tr><tr>");
        foreach (var d in days) sb.Append($"<th class='{(d.DayOfWeek == DayOfWeek.Friday ? "hol" : "")}'>{d.Day}</th>");
        sb.Append("<th>P</th><th>A</th><th>L</th></tr></thead><tbody>");

        int no = 0;
        foreach (var r in rows)
        {
            sb.Append($"<tr><td>{++no}</td><td>{E(r.EmployeeId)}</td><td class='l'>{E(r.Name)}</td>");
            foreach (var d in days)
            {
                var s = r.Days[d];
                sb.Append($"<td class='{(s == "H" ? "hol" : s)}'>{s}</td>");
            }
            sb.Append($"<td class='t'>{r.Days.Values.Count(v => v == "P")}</td><td class='t'>{r.Days.Values.Count(v => v == "A")}</td><td class='t'>{r.Days.Values.Count(v => v == "L")}</td></tr>");
        }
        sb.Append("</tbody></table>");
        return Shell("Day-wise attendance", css, sb.ToString());
    }

    // ---------------------------------------------------------------- wrap test

    public sealed record WrapBlock(int Id, string Font, string Text, double WidthMm, double SizePt);

    public static List<WrapBlock> WrapBlocks()
    {
        var blocks = new List<WrapBlock>();
        int id = 0;
        foreach (var text in SampleData.WrapParagraphs)
            foreach (var w in new[] { 60d, 80, 100, 120 })
                foreach (var s in new[] { 8d, 9, 10, 11, 12 })
                    blocks.Add(new WrapBlock(id++, "latin", text, w, s));
        if (Fonts.Has(Fonts.Bengali))
            foreach (var text in SampleData.WrapParagraphsBengali)
                foreach (var w in new[] { 60d, 80, 100, 120 })
                    foreach (var s in new[] { 10d, 12 })
                        blocks.Add(new WrapBlock(id++, "bengali", text, w, s));
        return blocks;
    }

    /// <summary>One text block per page, so line breaks can be read back from the PDF without ambiguity.</summary>
    public static string WrapTest(IEnumerable<WrapBlock> blocks)
    {
        const string css = """
            @page { size: A4; margin: 15mm; }
            .blk { break-after: page; line-height: 1.3; overflow-wrap: normal; hyphens: manual; }
            .latin { font-family: 'PocLatin'; } .bengali { font-family: 'PocBengali'; }
            """;
        var sb = new StringBuilder();
        foreach (var b in blocks)
            sb.Append($"<div class='blk {b.Font}' data-id='{b.Id}' style='width:{b.WidthMm.ToString(Inv)}mm;font-size:{b.SizePt.ToString(Inv)}pt'>{E(b.Text)}</div>\n");
        return Shell("Wrap test", css, sb.ToString());
    }

    /// <summary>A long plain table used for the timing and cancellation tests.</summary>
    public static string LongTable(int rowCount) => GroupedSales(SampleData.Sales(rowCount, seed: 5));
}
