# 0006: The table

- **Status:** Done.
- **Date:** 24 December 2026

## What was built

| Part | What it does |
| --- | --- |
| Engine | Prints a table: a header row, then one row for every entry of a list in the data. The table runs over as many pages as it needs. |
| Layout | What lies below a table on the design page moves down as the table grows and keeps its distance from the last row. |
| Validation | A band holds one table. The table's `data` names one list. Column ids are unique in the table. Placeholders and format patterns in columns are checked. |
| Designer | A list in the data fields can be dragged onto the page and becomes a table with a column for each of its fields. A **Table** item in the toolbox does the same for the first list. The property panel sets the list, the columns (heading, text, width, alignment, format, order), the lines, the heights and the header. |
| Shared fixture | `schema/fixtures/table-parity.json`, run by both test suites. |

Not built, and refused by name at render time: groups and subtotals, column totals and the
grand total row, and columns generated from the data.

## How it prints

Four things were measured on real pages before any code was written, with the page header and
footer of decision 0004 in place.

| Question | Result |
| --- | --- |
| Does a table inside the page frame repeat its own header row on every page? | Yes. On pages 2 and after, the header row is the first thing under the page header. |
| Can a row be kept whole? | Yes, with `break-inside: avoid` on the row. A row whose text wrapped moved to the next page whole. |
| Is the header row left alone at the bottom of a page? | No. With room for the header but not for a row, Chromium started the table on the next page. |
| Does what follows the table stay together? | Yes. A block that did not fit after the last row moved to the next page whole. |

A band with a table is printed as three things one after another: what is above the table's
end line, the table, and what is below. Decision 0004 found that positioned elements cannot be
trusted inside a box that is cut by a page break. Here the two positioned parts are each kept
whole, and only the table, which is ordinary flowing content, is cut.

Two faults showed up in the end-to-end run, and both are now covered by tests.

**A note under a three-row table went to a second page.** The part below the table was made
as tall as the rest of the band. The designer keeps the body as tall as the page, so that part
was almost a page tall and any growth pushed it over. It is now as tall as what it holds.

**Cells lost their padding inside the page frame.** The frame is itself a table, and its rule
for its own cells also matched the cells of a table inside it. The rule now names the frame's
own cells only.

## As run

A list was dragged from the data fields onto the page, the amount column given the format
`#,##0.00`, the header row shaded, a note placed below the table and a page number added. The
template was published and rendered by the sample host.

| Text | Canvas, sample data | PDF, same three rows |
| --- | --- | --- |
| "Description", header | 13.49, 54.87 mm | 13.40, 54.97 mm |
| "Basic salary", row 1 | 13.49, 62.44 mm | 13.40, 62.38 mm |
| "40,000.00", row 1, right edge | 196.50 mm | 196.40 mm |
| "Medical allowance", row 3 | 13.49, 76.44 mm | 13.40, 76.40 mm |
| "Prepared by accounts", below | 21.99, 101.86 mm | 21.90, 101.80 mm |

Positions are of the letters, from the top-left corner of the sheet. They agree to within
0.1 mm. The note was designed 73 mm down the body; with three rows it is 14 mm lower, on the
canvas and in the PDF.

With 80 rows, one of them several lines long, the PDF had three pages: rows 1 to 29, 30 to 61 and
62 to 80. The column headings were at the top of pages 2 and 3, every row was printed once and
in order, no row was cut, the note followed the last row at its designed distance, and the
footer read "Page 1 of 3" to "Page 3 of 3".

## Choices

| Choice | Reason |
| --- | --- |
| The browser breaks the table, not the engine | Chromium already keeps rows whole, repeats the header and avoids a stranded header. The engine would have to measure text to do the same, and would get wrapped rows wrong. |
| A table counts as its header and one row on the design page | That is what the designer shows, so the "end line" that decides what is below the table is a line the user can see. It does not depend on the sample data. |
| What is below the table follows it | A total or a signature belongs under the last row, wherever that falls. It is the behaviour banded report tools call "push down". |
| One table per band | Two tables in a band could both grow, and what is below could follow only one of them. A second table goes in another body band. |
| A cell reads its own row only | If a cell fell back to the whole data, a row that lacks a field would silently print a value from elsewhere. An empty cell is the honest result. |
| Column widths are scaled to the table's width | Resizing the table on the page keeps the columns in proportion, and a template whose widths do not add up still prints. In the inspector a column's width is what prints; changing it changes the table's width. |
| A list is dragged to the page as a whole | It is the shortest path from data to a table, and it needs no dialog. The columns it makes are a start; each can be changed. |
| The canvas builds the table with the engine's classes and measures its height | The table then looks the same as in the PDF, and the elements below it can be moved by exactly what it grew. |
| A missing list is a warning, not an error | The report still says something useful, and a host can check `X-Render-Warnings`. |
| The toolbox names the first list | A table without a list has nothing to show. Starting bound to real data gives a table that already works. |

## Known limitations

- No groups, subtotals, totals or generated columns yet. No row numbers.
- One render is limited to a few seconds. In the Phase 0 test, 5,000 rows took 13 seconds, so a
  table of that size needs the queued jobs that are planned.
- A row taller than a page is cut, because nothing else can be done with it.
- The canvas shows at most 40 sample rows and one page; a long table runs off the bottom of the
  design page. The PDF preview shows the real page breaks.
- Column widths are set in the inspector. They cannot be dragged on the page yet.
- With sample data showing, an element dragged across the table's end line jumps by what the
  table has grown, and one dropped below a grown table lands lower by that amount. With field
  names showing, positions are exact.
- The designer lays out one body band, so one table per template for now. The engine and the
  API accept several body bands, each with a table.
- A column has one alignment and one format. There is no style per cell, no merged cells and
  no alternating row shade.

## Next small step

Totals: a column's `total` and the table's grand total row, with exact decimal sums, then
groups with subtotals. After that the salary and attendance reports from the survey can be
rebuilt in the designer and compared with the originals.
