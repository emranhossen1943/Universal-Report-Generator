# 0008: Groups, made columns and row numbers

- **Status:** Done.
- **Date:** 24 December 2026

## What was built

| Part | What it does |
| --- | --- |
| Groups | Rows with the same value of a field print together under a heading, with a subtotal row after each group. Groups nest, and a group can end with a page break. |
| Made columns | A `pivot` column stands for one column per entry of an object or list on the rows: one per day, one per product. An optional title spans them, in a second header row. |
| Row numbers | `{{#}}` in a cell is the number of the row, counted as the rows print. |
| Table plan | One description of a table's columns and rows, built from the template and the data. The PDF, the spreadsheet and the designer's canvas are all drawn from it. |
| Cell padding | `cellPadding` on a table, so a month of days fits across a page. |
| Designer | Groups and their subtotals, pivot columns and the total row are set in the table's panel and shown on the canvas with the sample data. |
| Shared fixture | `schema/fixtures/table-plan-parity.json`: 11 cases, run by both test suites. |

## As run

The grouped acceptance report was rendered by the sample host with 90 invoices in four
regions, sent unsorted.

| | Result |
| --- | --- |
| Pages | 5, A4 landscape, each with the header and "Page n of 5" |
| Headings and subtotals | One for each region. Each subtotal equals the sum of that region's amounts to the hundredth |
| Grand total | 2,586,670.00, equal to the sum of the 90 amounts |
| Row numbers | 1 to 90, continuing through the groups |

The matrix report with 40 people made 31 day columns under one title, on two pages, with
both header rows repeated on the second.

## Decisions

| Decision | Why |
| --- | --- |
| Rows are gathered by value, not by where they stand | A host should not have to sort. Groups print in the order their values first appear, and rows keep their order inside a group. |
| One plan, three consumers | Groups and made columns are the place where the canvas, the PDF and the spreadsheet would drift apart. A shared plan with a shared fixture leaves each of them only the drawing. |
| A heading is never the last line of a page | `break-after: avoid` on the heading row. A sweep test renders group sizes around a page boundary to hold it. |
| Made columns follow the order a browser lists keys in | The canvas builds the plan in JavaScript and the engine in C#. Whole-number keys first, in number order, is what JavaScript does, so the engine does the same. |
| The total label spans to the first column with a total | With a narrow row-number column first, "Grand total" in one cell wrapped onto three lines. |
| `{{#}}` and not a function | Row numbers are the one calculation nearly every list report needs. It needs no expression language. |

## Known limitations

- A group is by one field. A group by a calculation, such as the month of a date, needs the
  host to send that field.
- Rows inside a group cannot be sorted by the template.
- Headings and subtotals have the look of the total row. They have no style of their own.
- Made columns all have one width, and a table has no automatic font shrinking: for many
  columns the designer lowers the cell padding and the font size by hand.
- One table in a band.
