# 0009: Excel output

- **Status:** Done.
- **Date:** 24 December 2026

## What was built

| Part | What it does |
| --- | --- |
| Renderer | `src/ReportRenderers.Excel`: a workbook made from a template and data, with ClosedXML (MIT licence). |
| API | `"format": "xlsx"` on a render, a preview and a job. |
| Designer | **Export → Excel file**, made from the draft and the sample data. |

## As run

The matrix acceptance report was rendered as a spreadsheet by the sample host with 40 people.

| | Result |
| --- | --- |
| Header | "Day of the month" merged over the 31 day columns, the days beneath it |
| Row numbers and counts | Numbers, not text |
| Marks (`P`, `A`, `L`) | Text |
| Total row | 1083, 85 and 72, equal to the sums of the data |

## Decisions

| Decision | Why |
| --- | --- |
| A spreadsheet is made from what the report says, not from where things sit | A page layout converted cell by cell gives merged cells nobody can sort or sum. People open the Excel file to work with the rows. |
| Numbers and dates are real values with the column's format | So they can be summed, sorted and filtered. The pattern is converted to an Excel number format. |
| Text is a number only when its column has a number format | Otherwise a code such as `0012` would lose its zeros. |
| Totals are values, not formulas | They are worked out exactly, the same as the PDF's. A formula would use binary floating point and could differ in the last digit. |
| Cell text is always written as text | A value that starts with `=` must not become a formula in the reader's spreadsheet. |
| A template without a table is refused | A letter has nothing to put in rows. The answer is `422` with that reason. |

## Known limitations

- One worksheet. Pictures, lines, boxes, page numbers and the page footer are left out.
- Column widths come from the template's widths. Row heights are Excel's own.
- The header rows stay in view while scrolling. There are no formulas and no print setup.
- The designer's Export button was checked through the API only; the browser download itself
  was not clicked in the end-to-end run.
