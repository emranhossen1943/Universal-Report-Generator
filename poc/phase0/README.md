# Phase 0 proof of concept

Renders three report types on two PDF engines and checks the results, so the engine can be
chosen on evidence. The findings are in `docs/decisions/0001-pdf-engine.md`.

This is throwaway code. It is not the start of the product.

## What it renders

| Case | Type | Exercises |
| --- | --- | --- |
| `admit-card` | Single-record document | Fixed positions in mm, logo, photo, signature, Bengali in two encodings |
| `admit-card-legal` | Same, on 8.5 x 14 in | Custom page size |
| `admit-cards-200` | 200 records in one PDF | One page per record |
| `grouped-sales` | Grouped report, 600 rows | Groups, subtotals, grand total, repeated header, "Page X of Y" |
| `attendance-matrix` | Matrix report, 120 rows | One column per day, generated from the data |
| `wrap-test` | 144 text blocks | Line breaks compared with the browser |
| `long-table-5000` | 5,000 rows | Scale and cancellation |

The matrix report is also written as Excel (`attendance-matrix.xlsx`).

All data is invented. No names, figures or layouts come from a real system.

## Engines

- **Chromium:** HTML with print CSS, printed by headless Chrome through Playwright. It uses the
  Chrome already installed on the machine.
- **Gotenberg:** the same HTML posted to a Gotenberg container. This leg runs only when one
  answers on `GOTENBERG_URL` (default `http://localhost:3000`).
- **QuestPDF:** the same reports built with QuestPDF's own layout engine, under its
  evaluation licence. That licence covers internal testing only, for up to 60 days.

## Run it

Needs the .NET 10 runtime, Google Chrome, and Python with `pymupdf` and `pypdf`.

``` text
cd poc/phase0/Phase0
dotnet run                      # writes ../out/*.pdf, attendance-matrix.xlsx and results.json
cd ..
python verify.py                # reads the PDFs, writes out/verify.json and out/preview/*.png
```

To include the Gotenberg leg, start the container first:

``` text
docker run --rm -p 3000:3000 gotenberg/gotenberg:8
```

Set `QUESTPDF_DEBUG=1` to get QuestPDF's detailed layout errors. It slows rendering, so leave
it off when reading timings.

## Fonts

Fonts are read from the machine at run time and are not copied into the repository:

- Arial, for Latin text.
- Kalpurush, for Unicode Bengali.
- Kalpurush ANSI and SutonnyMJ, for legacy non-Unicode Bengali. A missing font is skipped.

The `out/` folder is ignored by git because the PDFs embed those fonts.
