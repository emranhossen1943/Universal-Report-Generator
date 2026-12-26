# 0007: Table totals

- **Status:** Done.
- **Date:** 24 December 2026

## What was built

| Part | What it does |
| --- | --- |
| Engine | A total row after the last row of a table. Each column can show a sum, a count, an average, the lowest or the highest of its values. |
| Arithmetic | Totals are worked out in exact decimal arithmetic, in the engine and in the designer. |
| Validation | A column with a total must show one field and nothing else. A total row with nothing to add up is a warning. |
| Designer | "In the total row" on each column, and a "Total row" section with its label. The canvas shows the total of the sample rows. Switching the row on moves what lies below the table down by one row. |
| Shared fixture | `schema/fixtures/total-parity.json`: 42 cases, run by both test suites. |

## As run

In the salary sheet from decision 0006, the Amount column was set to show a sum and the label
to "Net pay". The template was published as version 2 and rendered by the sample host.

| | Canvas, sample data | PDF, same three rows |
| --- | --- | --- |
| "Net pay" | 13.49, 83.44 mm, bold | 13.40, 83.54 mm, bold |
| "50,000.00", right edge | 196.50 mm | 196.41 mm |
| "Prepared by accounts", below the table | 21.99, 108.86 mm | 21.90, 108.94 mm |

The note below the table is 7 mm lower than before the total row was added, on the canvas and
in the PDF: one row.

The second render had 80 rows whose amounts step by 1250.10 from 1250.17. The PDF had three
pages, the total row came after row 80 on page 3, and it read 4,050,329.60, the figure worked
out separately with Python's decimal type.

## How the total row stays with the rows

Tested on real pages first: with a row count that puts the last row at the foot of a page, the
total row printed alone at the top of the next page. With `break-before: avoid` on the total
row, Chromium moved the last row over with it. A test now prints the table with 28 to 34 rows
and checks that the total row never starts a page on its own.

## Choices

| Choice | Reason |
| --- | --- |
| Exact decimal arithmetic, written in both languages | A payslip that is out by a hundredth is wrong. Binary floating point gives 0.30000000000000004 for 0.1 + 0.2, and the .NET decimal type stops at 28 digits. A whole number with a count of decimal places has no limit and no surprises. |
| Nothing is rounded until the total is shown | Rounding each row and then adding gives a different answer from adding and then rounding. The second is what an auditor expects. |
| An average is divided to 20 more digits than the values have | It is then rounded once, by the column's format. With no format it shows two more decimals than the values. |
| A column with a total shows one field and nothing else | "Net: {{amount}}" is text, and two values in one cell are two numbers. Either way there is no single number per row to add up, so saving says so. |
| Values that are not numbers are left out, not treated as zero or as an error | A cell that says "n/a" should not fail a payroll run, and it should not count towards an average. |
| A count is never formatted | A column of money formatted as BDT #,##0.00 would show "BDT 3.00" for three rows. |
| A column's total prints only with `grandTotal` | The same `total` will feed group subtotals. Whether a total row prints is the table's choice. |
| The label goes in the first column without a total | That is where "Total" stands in a ledger. It needs no setting, and it can be changed. |
| The total row is part of the table on the design page | The end line moves down one row, so a signature that sat under the table still sits under it. |
| Choosing a total switches the total row on | A total that does not show looks like a fault. Taking the last total away switches the row off again. |

## Known limitations

- One total row, at the end. Subtotals per group are not built.
- A total is of one field. A total of a calculation, such as quantity times rate, needs the
  function set.
- Lowest and highest work on numbers only, not on dates or text.
- The total row has the look of the rows, in bold with a line above. It has no style of its own.
- In the designer's sample view a number passes through the browser's number type, so a value
  with more than about 15 significant digits can differ in its last digits from the PDF. The PDF
  is exact. Sending such numbers as text avoids it in both.

## Next small step

Groups: rows with the same value of a field under one heading, with a subtotal row after each
group, using the same totals.
