# Universal Reporting Platform

Design a report once by dragging elements onto a page. Any application can then fill it with
its own data and get a PDF or an Excel file back over REST.

**Status:** the first release as the [brief](brief.md) defines it is built, and every item of
its definition of done has been run on a development machine. It has not been deployed, and
two things are untested: sign-in against a real identity provider, and Bengali text read by a
native reader. See [What is not built](#what-is-not-built) and
[What is not verified](#what-is-not-verified).

## What it does

**In the designer**

1. Sign in, and create a template from a blank page or from one of three built-in reports.
2. Drag **Text**, a **Line**, a **Rectangle**, a **data field** or an **image** from your
   library onto the page. Move it, resize it, restyle it. Undo and redo.
3. Drag a **list** from your data onto the page to get a **table**: one row per entry, over as
   many pages as the rows need, with the column headings repeated on each.
4. In a table: column headings, widths, alignment and formats; **row numbers**; **groups** with
   a heading and a **subtotal** each; a **grand total**; and **columns made from the data**, such
   as one per day of a month. Totals are added up exactly.
5. Choose how a number, an amount of money or a date is shown: `1,234,567.50`,
   `BDT 12,34,567.50`, `24 Dec 2026`.
6. Turn on a **header** and a **footer** that print on every page, and drop a **page number**
   in either.
7. Choose the template's **font**, Bengali included, or upload your organisation's own.
8. See the page with field names or with sample data, and preview the exact PDF.
9. Save the draft and publish it as a numbered version. Duplicate, archive and restore
   templates. Export a PDF or an Excel file.

**From an application**

10. Send data with the template's key and receive a **PDF** or an **Excel** file.
11. Send a **job** for many documents at once, follow its progress, and download a zip.

The canvas and the PDF share the same CSS rules and the same font files. In the end-to-end
checks, text widths agreed to 0.01 mm and positions to within 0.4 mm, on every page of a
three-page report, and the cells of a table to within 0.1 mm.

## Run it locally

You need the .NET 10 runtime (SDK 10 or newer), Node.js 20.9 or newer, SQL Server LocalDB and
Google Chrome.

``` text
# 1. The API, on http://localhost:5080. It creates its database on first start.
dotnet run --project services/report-api --launch-profile http
#    Every route can be tried at http://localhost:5080/swagger.

# 2. The designer, on http://localhost:3100.
cd apps/designer-web
cp .env.example .env.local        # then fill it in, see below
npm install
npm run dev

# 3. A host application that renders a published template with its own data.
#    REPORT_API_KEY is the "Sample host" key.
dotnet run --project samples/dotnet-host -- employee-salary-report out.pdf
```

In `.env.local` set `REPORT_API_KEY` to the "Local designer" key, `AUTH_SECRET` to a long
random value, and `AUTH_LOCAL_USER` and `AUTH_LOCAL_PASSWORD` to the account you will sign in
with. The development API keys are in `services/report-api/appsettings.Development.json`.
They are for local use only.

[samples/acceptance-reports](samples/acceptance-reports/README.md) shows how to install the
three built-in reports and render them as PDF, Excel and a batch job.

## Repository layout

``` text
apps/designer-web/          Next.js 16 designer, with sign-in
services/report-api/        ASP.NET Core API: templates, versions, rendering, jobs, fonts, images
src/ReportTemplate/         Template model and validation
src/ReportEngine/           Data binding and layout: template + data -> HTML with print CSS
src/ReportRenderers.Pdf/    HTML -> PDF through Chromium (local browser or Gotenberg)
src/ReportRenderers.Excel/  Template + data -> Excel workbook
src/ReportContracts/        Request and response shapes of the API
schema/                     template.schema.json, the single source of truth, and shared fixtures
samples/dotnet-host/        A host application that calls the API
samples/acceptance-reports/ Three reports with data: also the designer's starting points
tests/                      .NET tests
docs/                       Schema guide, API contract, integration and deployment guides, decisions
poc/phase0/                 Phase 0 proof of concept (throwaway)
```

## Tests

``` text
dotnet test tests/UniversalReporting.Tests      # 506 tests
cd apps/designer-web && npm test                # 257 tests
```

The .NET suite covers validation, the HTML engine, Excel output, the API lifecycle, jobs,
fonts, the image library, tenant isolation, the three acceptance reports and real renders
through Chrome, including multi-page PDFs read back page by page. The Chrome tests are
skipped on a machine without Chrome.

Five fixtures in `schema/fixtures/` are run by both suites: `style-parity.json` (how an
element becomes CSS), `table-parity.json` (how a table does), `format-parity.json` (how a
pattern shows a value), `total-parity.json` (what a column's total comes to) and
`table-plan-parity.json` (which columns and rows a table has: groups, subtotals, made columns,
row numbers). They are what keep the designer's canvas and the engine's output from drifting
apart.

## What is not built

- **Calculations in a template:** arithmetic and `if`. A value such as quantity times rate
  must arrive in the data.
- **Formats in any language but English.** `locale` is accepted and has no effect.
- **Shrinking text to fit its box.** It is refused at render time by name.
- A different header on the first page, and bands that print once at the start or end.
- Laying out several body bands in the designer, and more than one table in a band. The API
  and the engine accept several body bands.
- Images fetched from an address. Send pictures inline, or upload them to the library.
- Roles. Everyone who can sign in to the designer can change every template of the tenant.
- Visual regression images for the acceptance reports. Their tests check text, positions,
  pages and cell values, not pixels.
- Docker files. [The deployment guide](docs/deployment.md) lists the settings; nothing has
  been deployed.
- Everything the brief places after the first release: charts, barcodes, QR codes,
  sub-reports, rich text, conditional formatting, Word and CSV export.

## What is not verified

- **Gotenberg on a server.** In Podman on the development machine it printed the acceptance
  reports the same as local Chrome, at about half the speed
  ([decision 0015](docs/decisions/0015-gotenberg-verified.md)). It has not run on a server.
- **Sign-in through OpenID Connect.** The flow is unit-tested against a stand-in provider and
  has never been run against a real one. The local account was run in a browser.
- **Bengali by a native reader.** Bengali text is shaped and embedded in the PDF; nobody who
  reads the script has checked it.
- **Load.** Limits and timeouts are starting values from Phase 0. Jobs run one at a time, in
  one process.

## Documents

- [Project brief](brief.md)
- [Template schema](docs/template-schema.md)
- [API contract](docs/api-contract.md)
- [Integration guide](docs/integration-guide.md)
- [Deployment guide](docs/deployment.md)
- [Acceptance reports](samples/acceptance-reports/README.md)
- [Decision 0001: PDF engine](docs/decisions/0001-pdf-engine.md)
- [Decision 0002: Phase 1 slice](docs/decisions/0002-phase-1-slice.md)
- [Decision 0003: Image and line elements](docs/decisions/0003-image-and-line.md)
- [Decision 0004: Page header, page footer and page numbers](docs/decisions/0004-header-and-footer.md)
- [Decision 0005: Rectangle, and number and date formats](docs/decisions/0005-rectangle-and-formats.md)
- [Decision 0006: The table](docs/decisions/0006-table.md)
- [Decision 0007: Table totals](docs/decisions/0007-table-totals.md)
- [Decision 0008: Groups, made columns and row numbers](docs/decisions/0008-groups-pivot-and-row-numbers.md)
- [Decision 0009: Excel output](docs/decisions/0009-excel-output.md)
- [Decision 0010: Queued jobs](docs/decisions/0010-queued-jobs.md)
- [Decision 0011: Template management and starting points](docs/decisions/0011-template-management.md)
- [Decision 0012: Sign-in for the designer](docs/decisions/0012-designer-sign-in.md)
- [Decision 0013: Fonts and Bengali](docs/decisions/0013-fonts-and-bengali.md)
- [Decision 0014: Acceptance reports](docs/decisions/0014-acceptance-reports.md)
- [Decision 0015: Gotenberg compared with local Chrome](docs/decisions/0015-gotenberg-verified.md)
