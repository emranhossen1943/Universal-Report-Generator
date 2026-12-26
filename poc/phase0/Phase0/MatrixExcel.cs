using ClosedXML.Excel;

namespace Phase0;

/// <summary>
/// The matrix report as Excel, built from the table's structure: typed dates and numbers, a merged
/// month header, frozen panes and live total formulas. Nothing is derived from page coordinates.
/// </summary>
public static class MatrixExcel
{
    public static byte[] Build(IReadOnlyList<DateOnly> days, IReadOnlyList<AttendanceRow> rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(days[0].ToString("MMM yyyy"));

        const int headRow1 = 3, headRow2 = 4, firstDataRow = 5, firstDayCol = 4;
        int lastDayCol = firstDayCol + days.Count - 1, pCol = lastDayCol + 1;

        ws.Cell(1, 1).Value = "Day-wise Attendance";
        ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        ws.Range(1, 1, 1, pCol + 2).Merge();
        ws.Cell(2, 1).Value = "Month";
        ws.Cell(2, 2).Value = days[0].ToDateTime(TimeOnly.MinValue);   // a real date, not text
        ws.Cell(2, 2).Style.DateFormat.Format = "mmmm yyyy";

        ws.Cell(headRow1, 1).Value = "No"; ws.Range(headRow1, 1, headRow2, 1).Merge();
        ws.Cell(headRow1, 2).Value = "ID"; ws.Range(headRow1, 2, headRow2, 2).Merge();
        ws.Cell(headRow1, 3).Value = "Name"; ws.Range(headRow1, 3, headRow2, 3).Merge();
        ws.Cell(headRow1, firstDayCol).Value = days[0].ToString("MMMM yyyy");
        ws.Range(headRow1, firstDayCol, headRow1, lastDayCol).Merge();
        ws.Cell(headRow1, pCol).Value = "Totals";
        ws.Range(headRow1, pCol, headRow1, pCol + 2).Merge();

        for (int i = 0; i < days.Count; i++)
        {
            var cell = ws.Cell(headRow2, firstDayCol + i);
            cell.Value = days[i].ToDateTime(TimeOnly.MinValue);         // typed date shown as the day number
            cell.Style.DateFormat.Format = "d";
            if (days[i].DayOfWeek == DayOfWeek.Friday) ws.Column(firstDayCol + i).Style.Fill.BackgroundColor = XLColor.FromHtml("#E3E7EC");
        }
        ws.Cell(headRow2, pCol).Value = "P"; ws.Cell(headRow2, pCol + 1).Value = "A"; ws.Cell(headRow2, pCol + 2).Value = "L";

        var header = ws.Range(headRow1, 1, headRow2, pCol + 2);
        header.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(XLColor.FromHtml("#1F3A5F"))
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center);

        for (int r = 0; r < rows.Count; r++)
        {
            int row = firstDataRow + r;
            ws.Cell(row, 1).Value = r + 1;                               // number
            ws.Cell(row, 2).Value = rows[r].EmployeeId;
            ws.Cell(row, 3).Value = rows[r].Name;
            for (int i = 0; i < days.Count; i++)
            {
                var status = rows[r].Days[days[i]];
                var cell = ws.Cell(row, firstDayCol + i);
                cell.Value = status;
                if (status == "A") cell.Style.Font.SetBold().Font.SetFontColor(XLColor.FromHtml("#B00020"));
                else if (status == "L") cell.Style.Font.SetBold().Font.SetFontColor(XLColor.FromHtml("#8A5A00"));
            }
            string range = $"{ws.Cell(row, firstDayCol).Address}:{ws.Cell(row, lastDayCol).Address}";
            ws.Cell(row, pCol).FormulaA1 = $"COUNTIF({range},\"P\")";    // totals stay live in Excel
            ws.Cell(row, pCol + 1).FormulaA1 = $"COUNTIF({range},\"A\")";
            ws.Cell(row, pCol + 2).FormulaA1 = $"COUNTIF({range},\"L\")";
        }

        int lastRow = firstDataRow + rows.Count - 1;
        var body = ws.Range(firstDataRow, firstDayCol, lastRow, pCol + 2);
        body.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Range(headRow1, 1, lastRow, pCol + 2).Style.Border.SetInsideBorder(XLBorderStyleValues.Thin).Border.SetOutsideBorder(XLBorderStyleValues.Thin);

        ws.SheetView.FreezeRows(headRow2);
        ws.SheetView.FreezeColumns(3);
        ws.Column(1).Width = 5; ws.Column(2).Width = 9; ws.Column(3).Width = 24;
        for (int c = firstDayCol; c <= lastDayCol; c++) ws.Column(c).Width = 3.6;
        for (int c = pCol; c <= pCol + 2; c++) ws.Column(c).Width = 5;
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ws.PageSetup.FitToPages(1, 0);
        ws.PageSetup.SetRowsToRepeatAtTop(headRow1, headRow2);

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>Reopens the workbook and reports what a typed renderer must guarantee.</summary>
    public static object Inspect(byte[] workbook, int dayCount, int rowCount)
    {
        using var wb = new XLWorkbook(new MemoryStream(workbook));
        var ws = wb.Worksheets.First();
        var dayHeaders = Enumerable.Range(4, dayCount).Select(c => ws.Cell(4, c)).ToList();
        var totals = Enumerable.Range(5, rowCount).Select(r => ws.Cell(r, 4 + dayCount)).ToList();
        return new
        {
            sheet = ws.Name,
            mergedRanges = ws.MergedRanges.Count,
            monthCellType = ws.Cell(2, 2).DataType.ToString(),
            dayHeadersTypedAsDate = dayHeaders.Count(c => c.DataType == XLDataType.DateTime),
            dayHeaderCount = dayHeaders.Count,
            rowNumbersTypedAsNumber = Enumerable.Range(5, rowCount).Count(r => ws.Cell(r, 1).DataType == XLDataType.Number),
            totalFormulaCells = totals.Count(c => c.HasFormula),
            firstTotalValue = totals[0].Value.ToString(),
            frozenRows = ws.SheetView.SplitRow,
            frozenColumns = ws.SheetView.SplitColumn,
            sizeKb = workbook.Length / 1024
        };
    }
}
