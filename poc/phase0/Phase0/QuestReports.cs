using System.Globalization;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Phase0;

/// <summary>The same three report types built with QuestPDF's own layout engine, for comparison.</summary>
public static class QuestReports
{
    const Unit Mm = Unit.Millimetre;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    // QuestPDF's built-in A4 is rounded to 595 x 842 points, 0.1 mm narrower than ISO A4.
    // The template model works in millimetres, so the page is declared in millimetres too.
    static readonly PageSize A4 = new(210, 297, Mm);

    const string Navy = "#1f3a5f", Pale = "#eef2f7", Grey = "#555555";

    static string N(decimal v) => v.ToString("#,##0.00", Inv);
    static string N(int v) => v.ToString("#,##0", Inv);

    public static void Init()
    {
        // Evaluation licence: internal proof of concept only, not production use.
        QuestPDF.Settings.License = LicenseType.Evaluation;
        // Slower, but names the element that failed to fit. Off by default so timings stay honest.
        QuestPDF.Settings.EnableDetailedLayoutErrors = Environment.GetEnvironmentVariable("QUESTPDF_DEBUG") == "1";
        foreach (var f in Fonts.All)
        {
            using var stream = File.OpenRead(f.Path);
            FontManager.RegisterFontFromStream(stream);
        }
    }

    // ---------------------------------------------------------------- 1. single-record document

    public static byte[] AdmitCards(IReadOnlyList<Candidate> candidates, PageSize? size = null) =>
        Document.Create(doc => doc.Page(page =>
        {
            page.Size(size ?? A4);
            page.MarginVertical(15, Mm);
            page.MarginHorizontal(12, Mm);
            page.DefaultTextStyle(t => t.FontFamily(Fonts.Latin.Family).FontSize(10.5f));
            page.Content().Column(col =>
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (i > 0) col.Item().PageBreak();
                    var candidate = candidates[i];
                    col.Item().Element(e => Card(e, candidate));
                }
            });
        })).GeneratePdf();

    static IContainer At(LayersDescriptor layers, float x, float y, float width) =>
        layers.Layer().OffsetX(x, Mm).OffsetY(y, Mm).Width(width, Mm);

    static void Card(IContainer container, Candidate c) =>
        container.Height(262, Mm).Layers(l =>
        {
            l.PrimaryLayer();
            At(l, 0, 0, 22).Height(22, Mm).Svg(Assets.LogoSvg).FitArea();
            At(l, 26, 1, 160).Text("National Examination Board").FontSize(16).Bold();
            At(l, 26, 9.5f, 160).Text("Office of the Controller of Examinations").FontSize(10);
            At(l, 26, 15.5f, 160).Text("12 Sample Avenue, Example City 1000").FontSize(9).FontColor("#444444");
            At(l, 0, 26, 186).LineHorizontal(0.4f, Mm).LineColor(Navy);
            At(l, 0, 31, 186).AlignCenter().Text("ADMIT CARD").FontSize(14).Bold().LetterSpacing(0.08f);
            At(l, 0, 39, 186).AlignCenter().Text($"{c.Programme}, January 2027").FontSize(11);
            At(l, 152, 48, 34).Height(41, Mm).Border(0.3f, Mm).BorderColor("#333333").Image(Assets.PhotoPng).FitArea();

            Field(l, 50, "Roll number", c.Roll);
            Field(l, 58, "Candidate", c.Name);
            Field(l, 66, "Centre", c.Centre);
            Field(l, 74, "Hall and seat", $"{c.Hall}, seat {c.Seat}");

            At(l, 0, 85, 148).Text(SampleData.BengaliUnicode).FontFamily(Fonts.Bengali.Family).FontSize(11);
            if (Fonts.Has(Fonts.Legacy)) At(l, 0, 95, 70).Text(SampleData.BengaliLegacy).FontFamily(Fonts.Legacy.Family).FontSize(13);
            if (Fonts.Has(Fonts.LegacyFree)) At(l, 76, 95, 70).Text(SampleData.BengaliLegacy).FontFamily(Fonts.LegacyFree.Family).FontSize(13);

            At(l, 0, 106, 186).Table(t =>
            {
                t.ColumnsDefinition(cd => { cd.ConstantColumn(34, Mm); cd.ConstantColumn(40, Mm); cd.RelativeColumn(); });
                foreach (var head in new[] { "Date", "Time", "Paper" })
                    t.Cell().Border(0.2f, Mm).BorderColor("#666666").Background(Pale).PaddingVertical(1.2f, Mm).PaddingHorizontal(2, Mm).Text(head).FontSize(10).Bold();
                foreach (var (date, time, paper) in c.Schedule)
                    foreach (var value in new[] { date.ToString("dd-MMM-yy", Inv), time, paper })
                        t.Cell().Border(0.2f, Mm).BorderColor("#666666").PaddingVertical(1.2f, Mm).PaddingHorizontal(2, Mm).Text(value).FontSize(10);
            });

            At(l, 0, 140, 186).Text($"{SampleData.WrapParagraphs[0]} {SampleData.WrapParagraphs[2]}").LineHeight(1.35f).Justify();
            At(l, 136, 196, 46).Height(14, Mm).Svg(Assets.SignatureSvg).FitArea();
            At(l, 130, 212, 56).LineHorizontal(0.2f, Mm).LineColor("#111111");
            At(l, 130, 214, 56).AlignCenter().Text("Controller of Examinations").FontSize(9);
            At(l, 0, 256, 186).AlignCenter().Text("This document is computer generated.").FontSize(8).FontColor("#666666");
        });

    static void Field(LayersDescriptor l, float top, string label, string value)
    {
        At(l, 0, top, 36).Text(label).FontColor("#444444");
        At(l, 38, top, 110).Text(value).Bold();
    }

    // ---------------------------------------------------------------- 2. grouped report

    public static byte[] GroupedSales(IReadOnlyList<SalesRow> rows) =>
        Document.Create(doc => doc.Page(page =>
        {
            page.Size(A4.Landscape());
            page.MarginTop(10, Mm); page.MarginHorizontal(10, Mm); page.MarginBottom(8, Mm);
            page.DefaultTextStyle(t => t.FontFamily(Fonts.Latin.Family).FontSize(8.5f));

            page.Header().PaddingBottom(3, Mm).BorderBottom(0.4f, Mm).BorderColor(Navy).PaddingBottom(2, Mm).Row(r =>
            {
                r.ConstantItem(13, Mm).Height(13, Mm).Svg(Assets.LogoSvg).FitArea();
                r.ConstantItem(4, Mm);
                r.RelativeItem().AlignMiddle().Column(c =>
                {
                    c.Item().Text("Product-wise Sales Report").FontSize(14).Bold();
                    c.Item().Text("Period 01-Dec-26 to 31-Dec-26. Printed on 24-Dec-26 10:00.").FontSize(9).FontColor("#444444");
                });
            });

            page.Content().PaddingTop(3, Mm).Table(t =>
            {
                t.ColumnsDefinition(c =>
                {
                    c.ConstantColumn(18, Mm); c.RelativeColumn(); c.ConstantColumn(20, Mm); c.ConstantColumn(24, Mm);
                    c.ConstantColumn(24, Mm); c.ConstantColumn(34, Mm); c.ConstantColumn(34, Mm); c.ConstantColumn(26, Mm);
                });

                t.Header(h =>
                {
                    string[] heads = ["Code", "Product", "Pack", "Target qty", "Sales qty", "Target value", "Sales value", "Achieved %"];
                    for (int i = 0; i < heads.Length; i++)
                    {
                        var cell = h.Cell().Background(Navy).PaddingVertical(1.1f, Mm).PaddingHorizontal(1.6f, Mm);
                        (i >= 3 ? cell.AlignRight() : cell).Text(heads[i]).FontColor("#ffffff").Bold();
                    }
                });

                foreach (var g in rows.GroupBy(r => r.Region))
                {
                    // EnsureSpace asks for room for the heading plus one row, so a heading is not left alone at a page end.
                    // The height is a hand-set estimate in points. It did not fully work inside a table: with 34 and with 40,
                    // one heading in the 180-page test was still left alone at a page end. See docs/decisions/0001-pdf-engine.md.
                    t.Cell().ColumnSpan(8).EnsureSpace(40).Background(Pale).PaddingVertical(1.1f, Mm).PaddingHorizontal(1.6f, Mm).Text($"Region: {g.Key}").Bold();
                    foreach (var r in g)
                    {
                        Body(t).Text(r.Code); Body(t).Text(r.Product); Body(t).Text(r.Pack);
                        Body(t).AlignRight().Text(N(r.TargetQty)); Body(t).AlignRight().Text(N(r.SalesQty));
                        Body(t).AlignRight().Text(N(r.TargetValue)); Body(t).AlignRight().Text(N(r.SalesValue));
                        Body(t).AlignRight().Text(N(r.Achievement));
                    }
                    Totals(t, $"Subtotal: {g.Key}", g.ToList(), grand: false);
                }
                Totals(t, "Grand total", rows, grand: true);
            });

            page.Footer().PaddingTop(2, Mm).Row(r =>
            {
                r.RelativeItem().Text("Product-wise sales report").FontSize(8).FontColor(Grey);
                r.RelativeItem().AlignRight().Text(x =>
                {
                    x.DefaultTextStyle(s => s.FontSize(8).FontColor(Grey));
                    x.Span("Page "); x.CurrentPageNumber(); x.Span(" of "); x.TotalPages();
                });
            });
        })).GeneratePdf();

    static IContainer Body(TableDescriptor t) =>
        t.Cell().BorderBottom(0.15f, Mm).BorderColor("#d0d4da").PaddingVertical(1.1f, Mm).PaddingHorizontal(1.6f, Mm);

    static void Totals(TableDescriptor t, string label, IReadOnlyList<SalesRow> list, bool grand)
    {
        decimal tv = list.Sum(x => x.TargetValue), sv = list.Sum(x => x.SalesValue);
        IContainer Cell(uint span = 1)
        {
            IContainer cell = span > 1 ? t.Cell().ColumnSpan(span) : t.Cell();
            var styled = grand ? cell.Background("#dfe6ee").BorderTop(0.5f, Mm).BorderColor(Navy) : cell.BorderTop(0.3f, Mm).BorderBottom(0.3f, Mm).BorderColor("#333333");
            return styled.PaddingVertical(1.1f, Mm).PaddingHorizontal(1.6f, Mm);
        }
        Cell(3).Text(label).Bold();
        foreach (var value in new[] { N(list.Sum(x => x.TargetQty)), N(list.Sum(x => x.SalesQty)), N(tv), N(sv), N(tv == 0 ? 0 : sv / tv * 100m) })
            Cell().AlignRight().Text(value).Bold();
    }

    // ---------------------------------------------------------------- 3. matrix report

    public static byte[] AttendanceMatrix(IReadOnlyList<DateOnly> days, IReadOnlyList<AttendanceRow> rows) =>
        Document.Create(doc => doc.Page(page =>
        {
            page.Size(A4.Landscape());
            page.MarginTop(10, Mm); page.MarginHorizontal(10, Mm); page.MarginBottom(8, Mm);
            page.DefaultTextStyle(t => t.FontFamily(Fonts.Latin.Family).FontSize(7));

            page.Header().PaddingBottom(3, Mm).Column(c =>
            {
                c.Item().Text("Day-wise Attendance").FontSize(13).Bold();
                c.Item().Text($"{days[0].ToString("MMMM yyyy", Inv)}. P present, A absent, L leave, H weekly holiday.").FontSize(8.5f).FontColor("#444444");
            });

            page.Content().Table(t =>
            {
                t.ColumnsDefinition(c =>
                {
                    c.ConstantColumn(8, Mm); c.ConstantColumn(14, Mm); c.ConstantColumn(38, Mm);
                    foreach (var _ in days) c.ConstantColumn(6, Mm);
                    c.ConstantColumn(9, Mm); c.ConstantColumn(9, Mm); c.ConstantColumn(9, Mm);
                });

                t.Header(h =>
                {
                    Head(h.Cell().RowSpan(2), Navy).AlignCenter().AlignMiddle().Text("No").FontColor("#ffffff").Bold();
                    Head(h.Cell().RowSpan(2), Navy).AlignCenter().AlignMiddle().Text("ID").FontColor("#ffffff").Bold();
                    Head(h.Cell().RowSpan(2), Navy).AlignMiddle().Text("Name").FontColor("#ffffff").Bold();
                    Head(h.Cell().ColumnSpan((uint)days.Count), Navy).AlignCenter().Text(days[0].ToString("MMMM yyyy", Inv)).FontColor("#ffffff").Bold();
                    Head(h.Cell().ColumnSpan(3), Navy).AlignCenter().Text("Totals").FontColor("#ffffff").Bold();
                    foreach (var d in days)
                        Head(h.Cell(), d.DayOfWeek == DayOfWeek.Friday ? "#47607f" : Navy).AlignCenter().Text(d.Day.ToString(Inv)).FontColor("#ffffff").Bold();
                    foreach (var total in new[] { "P", "A", "L" })
                        Head(h.Cell(), Navy).AlignCenter().Text(total).FontColor("#ffffff").Bold();
                });

                int no = 0;
                foreach (var r in rows)
                {
                    Grid(t.Cell()).AlignCenter().Text((++no).ToString(Inv));
                    Grid(t.Cell()).AlignCenter().Text(r.EmployeeId);
                    Grid(t.Cell()).Text(r.Name).ClampLines(1);
                    foreach (var d in days)
                    {
                        var s = r.Days[d];
                        var cell = s == "H" ? Grid(t.Cell().Background("#e3e7ec")) : Grid(t.Cell());
                        var text = cell.AlignCenter().Text(s);
                        if (s == "A") text.FontColor("#b00020").Bold();
                        else if (s == "L") text.FontColor("#8a5a00").Bold();
                        else if (s == "H") text.FontColor(Grey);
                    }
                    foreach (var code in new[] { "P", "A", "L" })
                        Grid(t.Cell().Background("#f3f5f8")).AlignCenter().Text(r.Days.Values.Count(v => v == code).ToString(Inv)).Bold();
                }
            });

            page.Footer().PaddingTop(2, Mm).AlignRight().Text(x =>
            {
                x.DefaultTextStyle(s => s.FontSize(7.5f).FontColor(Grey));
                x.Span("Page "); x.CurrentPageNumber(); x.Span(" of "); x.TotalPages();
            });
        })).GeneratePdf();

    static IContainer Head(IContainer cell, string background) =>
        cell.Border(0.15f, Mm).BorderColor("#9aa3ad").Background(background).PaddingVertical(0.7f, Mm).PaddingHorizontal(0.6f, Mm);

    static IContainer Grid(IContainer cell) =>
        cell.Border(0.15f, Mm).BorderColor("#9aa3ad").PaddingVertical(0.7f, Mm).PaddingHorizontal(0.6f, Mm);

    // ---------------------------------------------------------------- wrap test

    public static byte[] WrapTest(IReadOnlyList<HtmlReports.WrapBlock> blocks) =>
        Document.Create(doc => doc.Page(page =>
        {
            page.Size(A4);
            page.Margin(15, Mm);
            page.Content().Column(col =>
            {
                for (int i = 0; i < blocks.Count; i++)
                {
                    if (i > 0) col.Item().PageBreak();
                    var b = blocks[i];
                    col.Item().Width((float)b.WidthMm, Mm).Text(b.Text)
                        .FontFamily(b.Font == "latin" ? Fonts.Latin.Family : Fonts.Bengali.Family)
                        .FontSize((float)b.SizePt).LineHeight(1.3f);
                }
            });
        })).GeneratePdf();
}
