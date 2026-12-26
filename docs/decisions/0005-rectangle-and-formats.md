# 0005: Rectangle, and number and date formats

- **Status:** Done.
- **Date:** 24 December 2026

## What was built

| Part | What it does |
| --- | --- |
| Rectangle | A box with a border, a fill and rounded corners, in the engine and on the canvas. |
| Formats | A text element's `format` pattern shows its values as numbers, money or dates. |
| Time zone | `timeZone` in a render or preview request sets the zone that moments are shown in. |
| Validation | A pattern that cannot be read is refused when the template is saved, with a sentence that says what to write instead. An unknown time zone is refused at render. |
| Designer | A **Rectangle** in the toolbox and its property panel. A "Numbers and dates" section on a text: a list of common forms, the pattern behind the chosen one, and what it does to the element's own sample value. |
| Shared fixtures | `schema/fixtures/format-parity.json`: 74 values and 25 unreadable patterns, run by both test suites. Three rectangle cases added to `style-parity.json`. |

## As run

A payslip was made in the designer: a filled rectangle, the amount as `BDT #,##,##0.00` and
the issue date as `ddd, d MMM yyyy`. It was published and rendered by the sample host, which
sends `timeZone: Asia/Dhaka`, with its own data.

| | Designer, sample data | PDF from the host |
| --- | --- | --- |
| Amount | 50000 shown as `BDT 50,000.00` | 1234567.891 printed as `BDT 12,34,567.89` |
| Date | 2026-12-24 shown as `Thu, 24 Dec 2026` | 2027-01-31T19:30:00Z printed as `Mon, 1 Feb 2027` |
| Rectangle position | 31.50, 21.50 mm | 31.49, 21.70 mm |
| Rectangle size | 60.00 x 30.00 mm | 59.80 x 29.90 mm |
| Fill | #e8ecf0 | #e8ecf0 |

The date moved to the next day because 19:30 UTC is 01:30 in Dhaka. Positions are measured
from the top-left corner of the sheet; the rectangle is within 0.2 mm.

## Choices

| Choice | Reason |
| --- | --- |
| One pattern per text element | The inspector needs one control, and a pattern reads the same in a template file. A text with words and a value, such as "Net pay: {{amount}}", works because the pattern changes values only. |
| A value the pattern does not suit prints as sent | A text can hold a name and an amount. Refusing the report, or printing nothing, for the name would make formats unusable in mixed text. |
| `#` or `0` makes a number pattern; anything else is a date pattern | The same rule spreadsheets use, so there is no second setting to keep in step with the pattern. |
| Grouping comes from the pattern | `#,##0` and `#,##,##0` say exactly where the separators go. Lakh and crore grouping needs no language setting and prints the same everywhere. |
| Our own formatter, in C# and in TypeScript | The .NET runtime and the browser each have a formatter, but they take their rules from different versions of the same data and do not always agree. Two small formatters run against one fixture do. |
| Numbers are worked on as decimal digits | Money must not pick up binary rounding: 1.005 to two decimals is 1.01. The engine reads the digits exactly as sent, however many there are. |
| Halves round away from zero | It is the rounding people expect on an invoice or a payslip. |
| Dates arrive as ISO 8601 | One unambiguous form. 03/04/2026 means two different days in two countries. |
| A date with no time, or a time with no offset, is never moved | A date of birth must not change with the reader's time zone. Only a value that names a moment is converted. |
| Time zones are named the IANA way | `Asia/Dhaka` works on every server. A Windows name works only on Windows, so it is refused. |
| The border is drawn inside the box | The box is then exactly as wide and tall as its numbers say, whatever the border's thickness. |
| A new rectangle goes behind what is in its band | A box frames or shades other elements. In front, it would cover them and take their clicks. |
| The toolbox is one name per row | Four names no longer fit two to a row, and the table will be the fifth. |

## Known limitations

- Month and weekday names, the decimal point and the separator are English. `locale` in a
  request is accepted and has no effect yet. Bengali digits and names also need a Bengali font,
  which is not embedded yet.
- A text has one pattern. A text with both an amount and a date can format only one of them;
  put them in two text elements. Per-value formats come with the function set.
- The designer's canvas and its preview show moments in UTC. A host that sends a `timeZone`
  gets that zone. The template cannot carry a default zone yet.
- In the designer's sample view, a number passes through the browser's number type, so one with
  more than about 15 significant digits can differ in its last digits from the PDF. The PDF is exact.
- Table columns have a `format` in the schema. It is not checked or applied until the table is built.
- A rectangle has no shadow, gradient or see-through fill, and cannot be rotated.
- A dashed or dotted border follows Chromium's dash lengths, which depend on the thickness.

## Next small step

The table: rows from the data, column headers repeated on every page, and page breaks between
rows. It is the element most of the surveyed reports need, and the first one that makes a
report grow past one page on its own.
