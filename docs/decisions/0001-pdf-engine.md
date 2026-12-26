# 0001: PDF rendering engine

- **Status:** Proposed. Awaiting the project owner's confirmation. The Gotenberg leg was run on 26 December 2026 and
  passed: see [0015](0015-gotenberg-verified.md).
- **Date:** 24 December 2026
- **Phase:** 0, technical validation
- **Evidence:** `poc/phase0` (code), `poc/phase0/out/results.json` and `verify.json` (generated, not committed)

## Recommendation

Use **HTML with print CSS, printed by headless Chromium**, as the PDF engine.

Both engines passed every layout test, so the choice does not rest on capability. It rests on
four things that matter for a drag-and-drop designer shared across clients:

1. **The PDF breaks lines exactly where the browser does.** 120 of 120 text blocks matched,
   against 118 of 120 for QuestPDF. A designer canvas runs in a browser, so this is the
   difference between "what you see is what prints" and occasional surprises.
2. **No licence per client.** QuestPDF needs a paid licence for most client companies and its
   terms restrict use as a standalone PDF API, which a shared reporting service resembles.
3. **It tolerates imperfect templates.** QuestPDF throws an exception when content does not
   fit. Users of a visual designer will create such templates daily.
4. **A render can be cancelled.** Closing the tab stopped a render in under half a second and
   the browser kept working. QuestPDF's `GeneratePdf` takes no cancellation token.

The cost is speed. QuestPDF was faster in every case, from 1.3 times on a 200-page document to
about 25 times on a single page, and used far less memory. Three measures
keep that cost acceptable, and all three were measured here:

- Keep tabs open and reuse them: a single document drops from about 450 ms to about 200 ms.
- Render a batch as one document and split it afterwards: 200 pages took 2.2 s as one
  document, against 81 s as 200 separate renders.
- Run four renders at a time: the 200 separate renders took 25 s instead of 81 s.

Keep the PDF renderer behind an interface. If a client later needs raw speed and holds a
QuestPDF licence, a second renderer can be added without touching templates.

## What was tested

Three report types, built twice: once as HTML for Chromium and once with QuestPDF. All data
was invented.

| Case | Type | Exercises |
| --- | --- | --- |
| Admit card | Single-record document | Fixed positions in mm, logo, photo, signature, Bengali |
| Admit card on 8.5 x 14 in | Same | Custom page size |
| 200 admit cards | Batch | One page per record |
| Grouped sales, 600 rows | Grouped report | Groups, subtotals, grand total, repeated header, "Page X of Y" |
| Attendance matrix, 120 rows | Matrix report | One column per day, generated from the data |
| 144 text blocks | Wrap test | Line breaks against the browser |
| Long table, 5,000 rows | Scale | Time, page breaks, cancellation |

Environment: Windows 11, 12 logical processors, .NET 10.0.16, Chrome 160.0.8195.44 driven by
Playwright 1.66.1, QuestPDF 2026.9.2 under its evaluation licence, ClosedXML 0.105.1. Debug
build. Timings are medians of warm runs on one developer machine and moved by up to 30%
between runs, so read them as orders of magnitude.

## Results

### Layout and correctness

| Test | Chromium | QuestPDF |
| --- | --- | --- |
| Fixed-position document renders as designed | Pass | Pass |
| Custom page size (215.9 x 355.6 mm) | Pass | Pass |
| A4 page size | 209.9 x 297.0 mm | 210.0 x 297.0 mm, only when declared in mm |
| Table header repeated on every page (23 and 180 pages) | Pass | Pass |
| "Page X of Y" correct on every page | Pass | Pass |
| Subtotals add up to the grand total printed | Pass | Pass |
| Group heading kept with its rows, 240 groups | Pass, 0 left alone | Pass, 0 left alone |
| Group heading kept with its rows, 180-page table | Pass, 0 left alone | 1 left alone at a page end |
| 31 day columns generated from data | Pass, 3 pages | Pass, 4 pages |
| Unicode Bengali with conjuncts | Renders correctly | Renders correctly |
| Legacy Bengali fonts (SutonnyMJ, Kalpurush ANSI) | Renders correctly | Renders correctly |
| All fonts embedded in the PDF | Yes | Yes |

Notes:

- Chromium keeps a heading with its rows through the CSS rule `break-after: avoid`. QuestPDF
  needs a hand-set minimum height (`EnsureSpace`). Inside a table that did not fully work:
  with 34 points and with 40 points, the same heading was left alone on page 112.
- QuestPDF's built-in A4 is rounded to 595 x 842 points, 0.1 mm narrower than ISO A4. A
  186 mm block on that page raised a layout exception. Declaring the page as 210 x 297 mm
  fixed it. Chromium's A4 is also 595 points wide but does not fail on it.
- In the HTML version, a title placed outside the table head does not repeat on later pages.
  A repeated page header has to live in the table head, as the grouped report does.
- Bengali was judged correct by reading the rendered output. A native reader should confirm.

### Line breaks against the browser

The same text, font file, width and size were laid out by Chrome on screen, then printed by
each engine. A block passes when every line ends on the same word.

| Text | Blocks | Chromium PDF | QuestPDF |
| --- | --- | --- | --- |
| Latin, 6 paragraphs x 4 widths x 5 sizes | 120 | 120 identical | 118 identical |
| Bengali, 3 paragraphs x 4 widths x 2 sizes | 24 | 24 with the same line count | 24 with the same line count |

In both QuestPDF differences, one word moved to the next line at 60 mm width. Bengali was
compared by line count only, because text read back from a PDF is unreliable for that script.

### Speed

| Case | Pages | Chromium | QuestPDF |
| --- | --- | --- | --- |
| Admit card, one record | 1 | 456 to 595 ms | 17 to 26 ms |
| 200 admit cards in one PDF | 200 | 2.2 s | 1.7 s |
| Grouped sales, 600 rows | 23 | 1.1 s | 0.46 s |
| Attendance matrix | 3 or 4 | 1.0 s | 0.28 s |
| Long table, 5,000 rows | 180 | 13.3 s | 3.8 s |
| 200 separate documents, one at a time | 200 | 81 s | 3.5 s |
| 200 separate documents, four at a time | 200 | 25 s | 1.1 s |

Where Chromium's fixed cost goes, for one admit card:

| Step | Time |
| --- | --- |
| Blank page in a new tab | about 270 ms |
| Blank page in a reused tab | about 100 ms |
| Admit card in a new tab, fonts loaded from files | about 450 ms |
| Admit card in a reused tab | about 200 ms |

Chromium's cost is per render, not per page: 200 pages in one document cost about 11 ms each.

### Memory and footprint

| Measure | Chromium | QuestPDF |
| --- | --- | --- |
| Working set during four parallel renders | 326 to 382 MB across 6 processes | Host process rose from 254 to 297 MB |
| What must be deployed | A browser (727 MB installed here) and a driver, or a Gotenberg container | About 13 MB of native libraries per platform |

### Safety

| Test | Result |
| --- | --- |
| Template tries to load a stylesheet and an image from the network | Both requests blocked; the render still succeeded |
| Render over its time budget (400 ms on the 5,000-row table) | Cancelled after 489 ms; the next render succeeded |
| QuestPDF cancellation | None. `GeneratePdf` is synchronous with no cancellation token, so a budget would need a separate worker process |

### Accessible PDF

Chromium wrote a tagged PDF with a structure tree when asked. The file grew from 229 KB to
1,857 KB for the 23-page report. QuestPDF's PDF/A and PDF/UA settings were not exercised.

### Excel

The matrix report was written as a workbook by ClosedXML and read back:

- 31 day headers stored as dates, 120 row numbers stored as numbers.
- 120 total cells holding live `COUNTIF` formulas.
- 6 merged header ranges, 4 frozen rows and 3 frozen columns, 24 KB.

## Proposed starting limits

From these measurements, as starting points to tune:

| Limit | Value | Basis |
| --- | --- | --- |
| Inline render | 50 pages or 5 seconds | 23 pages took 1.1 s; 180 pages took 13.3 s |
| Queued job | 1,000 pages or 120 seconds | About 74 ms per page on the long table |
| Parallel renders per browser | 4 | 326 to 382 MB at that level |
| Memory for the browser container | 1 GB | Roughly three times the measured working set |
| Batches of separate documents | Render as one document, then split by page | 2.2 s against 81 s for 200 documents |

## Not tested

- **The Gotenberg container** (since tested, see [0015](0015-gotenberg-verified.md)). Docker Desktop would not start in the session that ran this
  work, so the Chromium leg used the Chrome installed on Windows. Still to measure on the
  container: line breaks against a Windows browser, Bengali rendering with Linux font
  handling, image size, memory, and Gotenberg's own API and limits. The proof of concept
  includes a Gotenberg client and runs that leg automatically when a container answers on
  port 3000.
- **Real reports.** The three cases are invented layouts of each type. The three real
  acceptance reports have not been chosen.
- **A release build on server hardware.** Timings come from a Debug build on one laptop.
- **QuestPDF's licence question.** Whether a shared reporting service counts as a standalone
  PDF API was not put to the vendor. It no longer matters if this recommendation is accepted.

## Consequences

- The engine emits HTML and print CSS. The same HTML serves the designer's fast preview.
- The designer canvas should lay elements out with the same CSS and the same font files, so
  that the canvas, the preview and the PDF agree.
- Fonts are loaded from files per render. A font registry, served to both designer and engine,
  is required from the first release.
- The service needs a browser pool: long-lived tabs, a concurrency limit, a time budget per
  render, and network access blocked.
- Batch generation should produce one document and split it.
- Tagged PDF is available but large. Decide whether it is required before turning it on.

## How to reproduce

See `poc/phase0/README.md`.
