# Universal Reporting Platform: Project Brief

**Revision 2, 24 December 2026.** This revision replaces the first draft, which is kept as
`brief-original.md`. It folds in three reviews: an analysis of the first draft, a survey of
report code in existing host applications, and a check of current rendering engines, licences
and product conventions. Section 19 lists what changed. Items marked **(proposed)** are
recommended defaults that still need the project owner's confirmation; section 17 collects them.

## 1. Project Overview

Build a reusable, web-based **Universal Reporting Platform** that lets developers and business
users design reports visually, save each layout as a portable JSON template, and generate
print-ready **PDF and Excel** output from different applications.

The platform must be reusable across projects. A host application should be able to add
reporting without building its own report designer, PDF generation or Excel export code.

The platform exists to replace per-report code. Existing host applications produce reports
through many separate mechanisms (RDLC, HTML-to-PDF converters, several Excel libraries,
client-side exports), with the same layout often copied across many controllers. Success means
those reports can move onto one template model and one rendering pipeline.

Technology:

- **Designer:** Next.js 16 (the current long-term-support line), React 19, TypeScript.
- **API and engine:** ASP.NET Core Web API on .NET 10.
- **PDF rendering (proposed, confirmed in Phase 0):** the engine emits HTML with print CSS and
  headless Chromium prints it, run as a separate container (Gotenberg).
- **Excel rendering:** built from the report's table structure with typed cells.
- **Integration:** a documented, versioned REST API usable from any backend.

## 2. Main Goals

- Create reports visually with drag-and-drop components.
- Save, version, publish, load, duplicate and manage report templates.
- Bind report elements to data supplied by a host application.
- Produce PDF and Excel from one template.
- Render consistent, multi-page reports, including grouped and pivot tables.
- Preview reports with sample data before exporting or printing.
- Generate single documents inline and large batches as queued jobs.
- Provide one integration model for hosts on different stacks, from .NET Framework to .NET 10,
  with Razor, Angular or React front ends.
- Keep the engine independent of any business domain or host database schema.

## 3. Non-Goals for the First Release

The first release does not require:

- A business intelligence or dashboard platform.
- Direct database connections from the rendering engine to host databases.
- A visual query builder.
- Real-time collaborative editing.
- A multi-tenant SaaS billing system. (Tenant isolation is required; billing is not.)
- Word and CSV export.
- Barcodes, QR codes, charts, sub-reports, rich text and conditional formatting.
- AI-assisted template authoring.
- No-code connectors such as Zapier or Make.

These may be considered in later phases.

## 4. Target Architecture

Use a modular architecture with clear boundaries.

### 4.1 Designer Application

**Technology:** Next.js 16, React 19, TypeScript.

Responsibilities:

- Provide the visual report designer with a page canvas that shows page and band boundaries.
- Support drag, drop, move, resize, align and selection of elements.
- Show a component toolbox, a properties panel, a layers list and a sample-data panel.
- Build a field tree from the sample data so fields are picked, not typed.
- Configure page size, orientation and margins.
- Save drafts and publish versions through the API.
- Show a fast HTML preview while editing and an exact PDF preview on request.
- Show an Integrate tab per template with ready-to-copy request samples.

### 4.2 Report API and Rendering Engine

**Technology:** ASP.NET Core Web API on .NET 10.

The engine is one pipeline with several renderers:

1. **Template model:** load and validate the template JSON against the schema.
2. **Layout engine:** resolve data bindings and expressions, expand groups, subtotals and
   data-driven columns, and apply pagination rules.
3. **Renderers:**
   - **PDF:** HTML with print CSS, printed by headless Chromium.
   - **Excel:** generated from the table structure with typed numbers and dates.
   - **HTML preview:** the same HTML, returned to the designer.

Other responsibilities:

- Manage templates, drafts, published versions, assets and fonts.
- Accept data supplied by a host application.
- Render single documents inline and batches through a job queue.
- Return clear validation and rendering errors.
- Expose versioned REST endpoints and an OpenAPI document.

### 4.3 Template Storage

Store templates as versioned JSON documents. SQL Server can hold templates, metadata, assets
and fonts in the first implementation, behind a repository interface so another database can
be used later.

Do not put a host application's table names or connection details into a template.

### 4.4 Tenancy and Access **(proposed)**

- Every template, asset, font and job belongs to a tenant. The tenant ID is on every row from
  the first migration.
- Each host application calls the API with its own API key, which is bound to one tenant.
- Designer users sign in through OpenID Connect.
- One tenant can never read another tenant's templates, assets, data or output.

### 4.5 Integration Options

1. **REST API (required):** any backend calls the service over HTTP and sends JSON data.
2. **Embedded designer and viewer (later):** by iframe or web component, scoped to one tenant,
   so that Razor, Angular and React hosts can all use it.
3. **.NET client package (later):** a thin REST client targeting .NET Standard 2.0, so that
   .NET Framework hosts can use it. It must not duplicate the rendering engine.

## 5. Core User Experience

The designer follows the layout users know from current template builders:

- **Left panel:** toolbox of report elements, the field tree, and the layers list.
- **Center:** page-based design canvas.
- **Right panel:** properties of the selected element.
- **Data panel:** editable sample JSON, stored with the template. The preview updates as the
  data changes.

The top toolbar provides: new, open, save, duplicate, publish, undo and redo, zoom in and out,
fit page, preview, export PDF, export Excel and page setup.

Conventions to follow:

- Drag a field from the field tree onto the canvas to bind it.
- Use `{{field.path}}` placeholders inside text.
- State repetition and visibility in plain words in the properties panel ("Repeat for each",
  "Show when"), not as hand-written expressions.
- Canvas behaviour: snapping and alignment guides, rulers, multi-select, copy and paste,
  arrow-key movement, layer order, and a visible saved or unsaved state.
- Ship starter templates.

The designer targets desktop screens **(proposed: 1280 px and wider)**. On narrower windows
the side panels collapse.

The UI should be clean, professional, consistent and suitable for business software. Avoid an
overly decorative or generic AI-generated look. Prioritize usability, alignment, typography
and spacing.

## 6. Report Elements

### First release

- Text and static label, with `{{ }}` placeholders.
- Dynamic data field.
- Image and logo.
- Line and basic shapes.
- Table:
  - rows from a bound array;
  - columns fixed at design time or generated from data (one column per day, per product);
  - groups with subtotals, and grand totals;
  - header row repeated on every page; rows kept whole across page breaks.
- Page header and page footer.
- Page number and total page count.

### Later

- Barcode and QR code.
- Charts.
- Sub-report.
- Rich text.
- Conditional formatting.

Each element has a defined JSON schema and a properties panel suited to its type. Every text
element declares what happens when its content is too long: clip, shrink or grow.

## 7. Layout Model **(proposed)**

- A page is made of **bands**: a page header, one or more body bands, and a page footer.
- Elements sit at fixed positions inside their band.
- Bands stack vertically. A band grows when an element inside it grows, and pushes the bands
  below it down.
- Coordinates are measured from the top-left corner of the band's printable area, inside the
  page margins.
- Templates store one canonical unit, millimetres. Showing inches is a designer setting.
- Font sizes are in points.

## 8. Template Format

One **JSON Schema** file is the single source of truth. TypeScript types for the designer are
generated from it, and the API validates every template against it.

A template contains:

- Schema version. Older templates are upgraded on load by versioned upgrade steps.
- A readable key, unique per tenant, that hosts call by; and a name.
- Page configuration: paper size (A4, Letter or custom), orientation and margins.
- Bands and their elements, with positions, styles and formats.
- Sample data.

Example (illustrative only; the final schema is defined in Phase 1). A4 is 210 mm wide, so
12 mm side margins leave 186 mm of printable width.

``` json
{
  "schemaVersion": "1.0",
  "key": "employee-salary",
  "name": "Employee Salary Report",
  "page": {
    "size": "A4",
    "orientation": "portrait",
    "margins": { "top": 15, "right": 12, "bottom": 15, "left": 12 }
  },
  "sampleData": {
    "department": "Engineering",
    "items": [
      { "employeeName": "Example Employee", "salary": 50000 }
    ]
  },
  "bands": [
    {
      "type": "pageHeader",
      "height": 20,
      "elements": [
        {
          "id": "report-title",
          "type": "text",
          "x": 0, "y": 4, "width": 186, "height": 12,
          "text": "Employee Salary Report: {{department}}",
          "overflow": "shrink",
          "style": { "fontSize": 18, "fontWeight": "bold" }
        }
      ]
    },
    {
      "type": "body",
      "elements": [
        {
          "id": "salary-table",
          "type": "table",
          "x": 0, "y": 0, "width": 186,
          "data": "items",
          "columns": [
            { "header": "Employee", "value": "{{employeeName}}", "width": 126 },
            { "header": "Salary", "value": "{{salary}}", "format": "#,##0.00", "align": "right", "width": 60 }
          ],
          "footer": [
            { "label": "Total", "value": "{{sum(salary)}}", "format": "#,##0.00" }
          ]
        }
      ]
    },
    {
      "type": "pageFooter",
      "height": 10,
      "elements": [
        {
          "id": "page-number",
          "type": "text",
          "x": 0, "y": 2, "width": 186, "height": 6,
          "text": "Page {{page}} of {{pages}}",
          "style": { "align": "right" }
        }
      ]
    }
  ]
}
```

Templates never contain executable code.

### Template lifecycle **(proposed)**

- Each template has one editable **draft** and any number of immutable, numbered
  **published versions**.
- Saving changes the draft. Publishing turns the draft into the next version.
- A render request uses the latest published version unless it pins a version number.
- An unfinished edit can therefore never change a production report.

## 9. Data Binding and Expressions

The host application retrieves its own data and sends it to the report service as JSON. The
engine never connects to a host database.

Example render request:

``` json
{
  "template": "employee-salary",
  "version": 3,
  "format": "pdf",
  "locale": "en-GB",
  "timeZone": "Asia/Dhaka",
  "data": {
    "department": "Engineering",
    "items": [
      { "employeeName": "Example Employee", "salary": 50000 }
    ]
  }
}
```

`version` is optional. `format` is `pdf` or `xlsx`.

Binding and expressions:

- Field paths such as `employee.name`, and array paths such as `items[].amount`.
- A fixed, documented function set evaluated by the engine: arithmetic, text functions, `if`,
  `sum` and `count` by group, row number, and number and date formatting.
- A format pattern per field, for example `#,##0.00` and `dd-MMM-yy`, applied with the locale
  and time zone of the request.
- `{{page}}` and `{{pages}}` for page numbering.
- No scripts, and no way to call anything outside the function set.

Images **(proposed)** come from one of three places: the tenant's asset library, inline data in
the request, or an address on the tenant's allow-list, fetched with size and time limits.

## 10. REST API: Proposal

Use a versioned route prefix, `/api/v1`. Authenticate with an API key in a request header.
Return errors in the problem-details format.

Templates:

- `POST /api/v1/templates` creates a template.
- `GET /api/v1/templates` lists templates, with paging and filters.
- `GET /api/v1/templates/{key}` gets a template.
- `PUT /api/v1/templates/{key}/draft` saves the draft. Use an ETag to prevent lost updates.
- `POST /api/v1/templates/{key}/publish` publishes the draft as the next version.
- `GET /api/v1/templates/{key}/versions` lists versions.
- `GET /api/v1/templates/{key}/versions/{number}` gets one version.
- `POST /api/v1/templates/{key}/duplicate` copies a template.
- `DELETE /api/v1/templates/{key}` archives a template.

Assets and fonts:

- `POST /api/v1/assets` uploads an image.
- `POST /api/v1/fonts` uploads a font.

Rendering:

- `POST /api/v1/reports/render` renders a published template inline and returns the file.
- `POST /api/v1/reports/preview` renders a template sent in the request body, for the designer.
- `POST /api/v1/jobs` queues a batch or a large report.
- `GET /api/v1/jobs/{id}` returns job status.
- `GET /api/v1/jobs/{id}/output` downloads the result. Output files expire.
- A webhook can be called when a job completes.

Service:

- `GET /api/v1/health` is the health check.

These are proposed contracts. Final request and response DTOs, status codes, validation rules
and error formats must be documented before implementation.

## 11. Output Requirements

### First release

- PDF generation.
- Excel generation from the same template: typed numbers and dates, merged header cells,
  built from the table structure and not from page coordinates.
- Exact preview: the server-rendered PDF. Printing means printing that PDF.
- Fast preview: the HTML renderer's output, while editing.
- A4 and Letter in both orientations, and custom page sizes.
- Correct margins, pagination, headers, footers and "Page X of Y".
- A font registry per tenant. The same font files serve the designer and the engine.
- Unicode Bengali text and legacy non-Unicode Bengali fonts must both render correctly.
- Batch generation through queued jobs.

### Later

- Word and CSV export.
- Archival (PDF/A) and accessible (PDF/UA) output, if required. See section 17.

### Rendering approach

- **Lead candidate:** HTML with print CSS, printed by headless Chromium through Gotenberg. It
  is MIT-licensed, already used in one host application, and lays out text with a browser
  engine, as the designer canvas does.
- **Challenger:** QuestPDF. It is fast and needs no browser, but it requires a paid licence
  for most clients and its terms restrict use as a standalone PDF API.
- **Ruled out:** RDLC, which has no officially supported path on modern .NET.

Phase 0 confirms the choice. Do not promise pixel-perfect parity between canvas and PDF
without testing.

Phase 0 result: `docs/decisions/0001-pdf-engine.md` recommends the lead candidate. The
decision is proposed, not final: Gotenberg has since passed (`docs/decisions/0015-gotenberg-verified.md`),
and the three real acceptance reports are still to be tested.

## 12. Security and Reliability

- Validate template JSON and render requests against the schema.
- Treat template content and incoming data as untrusted input.
- Do not execute scripts from templates.
- Fetch images only from the tenant's allow-list, with size and time limits. Block all other
  network access from the renderer.
- Apply authentication and authorization to every template, asset and rendering endpoint.
- Enforce request size, page count, render time and concurrency limits. Set the numbers from
  Phase 0 measurements.
- Make renders cancellable, and cancel any render that exceeds its budget with a clear error.
- Never store or log request data. Log template key, sizes, timings and a correlation ID.
- Expire generated output files.
- Avoid exposing internal server paths or sensitive exception details.
- Add structured logging, correlation IDs and a render log per tenant.
- Ensure one tenant's templates, data and output cannot leak to another.
- Document all external rendering dependencies and their licences.

## 13. Suggested Repository Structure

``` text
universal-reporting/
├── apps/
│   └── designer-web/               # Next.js designer
├── services/
│   └── report-api/                 # ASP.NET Core API
├── src/
│   ├── ReportEngine/               # Binding, expressions, layout, pagination
│   ├── ReportRenderers.Pdf/        # HTML and print CSS, Chromium client
│   ├── ReportRenderers.Excel/      # Excel output
│   ├── ReportTemplate/             # Template models, validation, upgrades
│   └── ReportContracts/            # Shared API contracts
├── schema/
│   └── template.schema.json        # Single source of truth
├── sdks/
│   └── dotnet-client/              # Later: REST client, .NET Standard 2.0
├── docs/
│   ├── architecture.md
│   ├── template-schema.md
│   ├── api-contract.md
│   ├── integration-guide.md
│   └── decisions/                  # One short record per decision
├── samples/
│   ├── dotnet-host/
│   ├── sample-templates/
│   └── acceptance-reports/         # The three acceptance reports and their data
└── README.md
```

Adjust the structure if implementation evidence suggests a better separation. Keep the
designer, API contracts, template model, layout engine and renderers independently testable.

## 14. Development Phases

### Phase 0: Technical validation

- Rebuild the three acceptance reports (section 15) on the lead candidate and the challenger.
- Test long tables across pages with repeated headers.
- Test headers, footers, "Page X of Y", images and custom page sizes.
- Test Unicode Bengali and a legacy Bengali font.
- Test that the same label wraps at the same word in the browser and in the PDF.
- Test Excel output with typed cells and merged headers.
- Measure render time, memory and container footprint.
- Confirm licence terms in writing where they are unclear.
- Record the selected approach and its trade-offs.

**Gate:** PDF engine chosen.

### Phase 1: Foundation

- Create the repository and solution structure.
- Write the template JSON Schema and the versioning and upgrade strategy.
- Write the API contract.
- Build template storage with tenants, drafts and published versions.
- Add validation and automated tests.

**Gate:** one end-to-end slice works. A text element is designed, saved, published and
rendered to PDF by a sample host through the API.

### Phase 2: Designer

- Build the toolbox, canvas, properties panel, layers list and data panel.
- Implement text, field, image, line, table, header and footer elements.
- Implement selection, drag, resize, alignment, snapping and page setup.
- Save drafts and publish versions through the API.

### Phase 3: Rendering

- Implement data binding, the function set and value formats.
- Implement groups, subtotals, grand totals and data-driven columns.
- Implement PDF rendering and pagination.
- Implement Excel rendering.
- Add preview, download and queued jobs.
- Test long, empty and single-row datasets.

### Phase 4: Integration

- Publish API documentation and integration examples.
- Create a sample ASP.NET Core host application.
- Document how a non-.NET backend calls the REST API.
- Add the .NET client package if useful.

**Gate:** the definition of done in section 16 is met.

### Phase 5: Advanced reporting

- Charts, barcodes, QR codes and sub-reports.
- Rich text and conditional formatting.
- Word and CSV export.
- Embedded designer and viewer.
- Template import and export, and a version history view.

## 15. Quality Requirements

Three acceptance reports stand in for the real workload. Use real examples from existing host
applications as the source for each:

1. **A single-record document:** a letter or admit card with a letterhead, a photo and a
   signature at fixed positions.
2. **A grouped report:** a sales report with groups, subtotals and a grand total, in A4
   landscape with "Page X of Y".
3. **A matrix report:** day-wise attendance with one column per day, in PDF and Excel.

Also required:

- Unit tests for template validation, data binding, expressions and pagination rules.
- Integration tests for template, rendering and job endpoints.
- Visual regression samples for the three acceptance reports.
- Tests for empty, single-row and large datasets.
- Tests for tables that continue across page boundaries.
- Tests for long text, missing fields, image failures and unsupported fonts.
- Tests for Excel output: cell types, merged headers and totals.
- Tests for tenant isolation.
- Sample templates and sample data.
- Documentation for local development and production deployment.

## 16. Definition of Done for the First Release

The first release is complete when a user can:

1. Sign in and open the web-based designer.
2. Create an A4 report by dragging and arranging supported elements.
3. Configure static text, dynamic fields, images and a table with groups and totals.
4. Preview the report with sample data.
5. Save the design as a draft and publish it as a version.
6. Reopen and edit the template without changing the published version.
7. Send JSON data from a separate host application through the REST API.
8. Receive a multi-page PDF and an Excel file from the same template.
9. Print the PDF.
10. Queue a batch and download its output.
11. Follow a documented integration guide from a separate ASP.NET Core application.

And when all three acceptance reports in section 15 render correctly.

## 17. Open Decisions

Proposed defaults in this revision, awaiting confirmation:

- Layout model, coordinates and units (section 7).
- Template lifecycle and identity (section 8).
- Tenancy and access (section 4.4).
- Image sources and the font registry (sections 9 and 11).
- PDF and Excel both in the first release (section 11).
- Inline renders and queued jobs (section 10).
- The fixed function set (section 9).
- Minimum designer screen width (section 5).

Open questions with no proposed answer yet:

- Is a commercial reporting suite ruled out? None has been evaluated.
- Is archival (PDF/A) or accessible (PDF/UA) output required?
- Will the service run in Linux containers only, or also on Windows servers?
- Which three real reports become the acceptance reports?

## 18. Instructions for Claude Code

Work incrementally and follow the project documentation.

Before implementing:

- Inspect the existing repository and its conventions.
- Propose an implementation plan for the current phase.
- Identify assumptions, risks and dependencies.
- Check package licences and compatibility with .NET 10 and Next.js 16 at their sources, not
  from memory.

While implementing:

- Keep modules focused and loosely coupled.
- Use clean, maintainable TypeScript and C#.
- Prefer stable, actively maintained dependencies.
- Do not add packages without explaining why they are needed.
- Do not hard-code business-specific fields, client names or database schemas.
- Do not implement future-phase features prematurely.
- Add tests with each meaningful feature.
- Update documentation when contracts or architecture change.

At the end of each milestone:

- Run relevant builds and tests.
- Report what was implemented.
- List changed files.
- List known limitations and outstanding decisions.
- Recommend the next small, verifiable task.

**First task:** perform Phase 0. Rebuild the three acceptance reports on headless Chromium
through Gotenberg and on QuestPDF, run the tests listed under Phase 0, and present the
recommendation before committing to the full implementation.

## 19. Changes from the First Draft

| Topic | First draft | This revision |
| --- | --- | --- |
| Outputs | PDF first, Excel later | PDF and Excel in the first release |
| PDF engine | Open, chosen in Phase 0 | Lead candidate and challenger named; Phase 0 confirms |
| Table | "Dynamic rows and columns" | Groups, subtotals, grand totals, data-driven columns |
| Layout | Element positions only | Banded layout with a defined origin and unit |
| Lifecycle | Versions, undefined | Draft plus immutable published versions |
| Identity | Inconsistent | Readable key, unique per tenant |
| Tenancy | Isolation required, not modelled | Tenant on every row, API key per host, sign-in |
| Expressions | Required and deferred at once | Fixed function set in the first release |
| Rendering mode | One synchronous call | Inline renders and queued jobs |
| API | Eight endpoints | Adds publish, versions, duplicate, archive, assets, fonts, jobs |
| Images and fonts | Unspecified | Asset library, allow-list, font registry, Bengali |
| Designer | Three panels | Adds data panel, field tree, layers list, canvas behaviour |
| Embedding | React package | iframe or web component |
| .NET client | Unspecified target | .NET Standard 2.0 |
| Acceptance | Sample salary report | Three real report types |
| Phases | Six phases | Same six, with a slice gate and Excel moved into Phase 3 |
