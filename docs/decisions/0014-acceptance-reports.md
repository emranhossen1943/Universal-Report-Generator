# 0014: Acceptance reports

- **Status:** Done.
- **Date:** 24 December 2026

## What was built

The brief asks for three reports that stand in for the real workload. They are in
`samples/acceptance-reports`, with made-up names and figures.

| Report | What it proves |
| --- | --- |
| `admit-card` | A single-record document: letterhead, logo, photo and signature at fixed positions, on one page. |
| `sales-by-region` | A grouped report: headings, subtotals, a grand total and row numbers, in A4 landscape with a repeated header and "Page X of Y". |
| `attendance-sheet` | A matrix report: one column for each day, made from the data, as a PDF and as a spreadsheet. |

The same three files are used three ways:

- **Tests.** `AcceptanceReportTests` validates each, prints each in Chrome, and reads the
  result back: pictures at their designed places, every page's header and page number,
  subtotals and totals to the hundredth, the merged header and cell types of the spreadsheet.
- **Starting points.** The service carries them, and the designer offers them when a template
  is created.
- **Samples.** With data files, and commands for the sample host.

The sample host gained three things to run them: `--install` puts a template file into the
service and publishes it, `--format xlsx` asks for a spreadsheet, and `--job` sends a list of
documents as one job.

## As run

Through the sample host, against the running service:

| Report | Result |
| --- | --- |
| Admit card, five as one job | Five one-page PDFs in a zip, each with three pictures and the candidate's own details. 2.6 seconds |
| Sales by region, 90 invoices | 5 landscape pages. Four subtotals and the grand total equal the data to the hundredth |
| Attendance, 40 people, PDF | 2 pages, 31 day columns, both header rows on each page |
| Attendance, 40 people, Excel | Merged title over the days, numeric counts, totals 1083, 85 and 72 as in the data |

## Decisions

| Decision | Why |
| --- | --- |
| Made-up content, modelled on real reports | The shapes come from reports in use. Their names, people and figures stay out of this repository. |
| The reports check content and positions, not pixels | A test that reads the PDF back says what is wrong when it fails. Pixel comparison needs reference images for each Chromium version. |
| One set of files for tests, starters and samples | A starter that is tested on every build cannot break unnoticed. |

## Known limitations

- No visual regression images.
- The three reports have not been printed on a server. On a development machine, Chrome and Gotenberg print them the
  same (see [0015](0015-gotenberg-verified.md)).
- They have not been compared side by side with the real reports they are modelled on.
