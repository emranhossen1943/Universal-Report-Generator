# Universal Reporting Platform --- Project Brief

## 1. Project Overview

Build a reusable, web-based **Universal Reporting Platform** that allows
developers and business users to visually design reports using a
drag-and-drop editor, save report layouts as portable JSON templates,
and generate print-ready outputs from different applications.

The platform must be reusable across multiple projects. A host
application should be able to integrate the reporting capability without
rebuilding its own report designer or PDF-generation logic.

The initial implementation will use **Next.js + TypeScript** for the
designer UI and **ASP.NET Core / .NET 10** for the rendering API and
report engine. The system should expose a documented REST API so that
applications built with other backend technologies can also use it.

## 2. Main Goals

-   Create reports visually with drag-and-drop components.
-   Save, version, load, duplicate, and manage report templates.
-   Bind report elements to dynamic data supplied by a host application.
-   Render consistent, multi-page reports.
-   Preview reports before exporting or printing.
-   Provide a reusable integration model for different frontend and
    backend projects.
-   Keep the report engine independent of any particular business domain
    or host application's database schema.

## 3. Non-Goals for the First Release

Do not attempt to build every advanced reporting feature in the first
milestone.

Initial scope does not require: - A full business intelligence /
dashboard platform. - Direct database connections from the rendering
engine to every host application's database. - A complex visual query
builder. - Real-time collaborative editing. - A cloud multi-tenant SaaS
billing system. - Every possible export format.

These may be considered in later phases.

## 4. Target Architecture

Use a modular architecture with clear boundaries.

### 4.1 Designer Application

**Technology:** Next.js, React, TypeScript.

Responsibilities: - Provide the visual report designer. - Provide a
page/canvas workspace with page boundaries. - Support drag, drop, move,
resize, align, and element selection. - Show a component toolbox and
properties panel. - Configure page size, orientation, margins, and
units. - Configure data fields and element bindings. - Save and load
report templates through the API. - Preview a report using sample data
or supplied data.

### 4.2 Report API and Rendering Engine

**Technology:** ASP.NET Core Web API on .NET 10.

Responsibilities: - Manage report templates and template versions. -
Validate incoming template JSON. - Accept data supplied by a host
application. - Resolve data bindings and report expressions safely. -
Render pages and apply pagination. - Generate PDF output. - Provide
print-friendly output. - Return clear validation and rendering errors. -
Expose versioned REST endpoints.

### 4.3 Template Storage

Store templates as versioned JSON documents. SQL Server can be used for
template metadata and storage in the initial implementation.

Keep template content independent from the database implementation where
practical. Do not hard-code a host application's table names or database
connection details into a template.

### 4.4 Integration Options

Support two integration paths:

1.  **REST API (required):** Any backend can call the reporting service
    over HTTP and send JSON data.
2.  **.NET NuGet client (later milestone):** A lightweight client
    package can simplify calling the REST API from .NET applications. It
    should not duplicate the rendering engine.

A frontend npm package may later provide reusable React components such
as a report viewer, preview panel, or designer embed wrapper. The first
release can use the standalone designer application and documented API.

## 5. Core User Experience

The designer should use a familiar three-panel layout:

-   **Left panel --- Toolbox:** available report elements.
-   **Center --- Design canvas:** page-based visual editing workspace.
-   **Right panel --- Properties:** settings for the selected element.

A top toolbar should provide actions such as: - New, open, save,
duplicate. - Undo and redo. - Zoom in/out and fit page. - Preview. -
Export PDF. - Page setup.

The UI should be clean, professional, consistent, and suitable for
business software. Avoid an overly decorative or AI-generated-looking
interface. Prioritize usability, alignment, typography, spacing, and
responsive behavior.

## 6. Initial Report Elements

Implement the following elements in a sensible order:

### MVP elements

-   Text / static label.
-   Dynamic text field.
-   Image / logo.
-   Line and basic shapes.
-   Table with dynamic rows and columns.
-   Page header and page footer.
-   Page number and total page count.

### Later elements

-   Barcode and QR code.
-   Charts.
-   Group header and group footer.
-   Sub-report.
-   Rich text.
-   Conditional visibility and formatting.
-   Calculated fields and aggregate values.

Each element should have a well-defined JSON schema and a properties
panel appropriate to its type.

## 7. Template Format

Use a documented, versioned JSON schema. A template should contain:

-   Schema version.
-   Template identifier and name.
-   Page configuration (paper size, orientation, margins, measurement
    unit).
-   Data-source / field definitions.
-   Report elements and their positions.
-   Element styles and formatting.
-   Header and footer definitions.
-   Optional grouping and pagination settings.

Example (illustrative only):

``` json
{
  "schemaVersion": "1.0",
  "name": "Employee Salary Report",
  "page": {
    "size": "A4",
    "orientation": "Portrait",
    "unit": "mm",
    "margins": {
      "top": 15,
      "right": 12,
      "bottom": 15,
      "left": 12
    }
  },
  "elements": [
    {
      "id": "report-title",
      "type": "text",
      "x": 10,
      "y": 10,
      "width": 190,
      "height": 12,
      "text": "Employee Salary Report",
      "style": {
        "fontSize": 18,
        "fontWeight": "bold"
      }
    },
    {
      "id": "employee-name",
      "type": "field",
      "field": "employeeName",
      "x": 10,
      "y": 30,
      "width": 100,
      "height": 8
    }
  ]
}
```

The final schema must be formally validated and documented. Avoid using
arbitrary executable JavaScript inside templates.

## 8. Data Binding Contract

The host application is responsible for retrieving data and sending it
to the report service as JSON.

Example payload:

``` json
{
  "templateId": "employee-salary",
  "data": {
    "employeeName": "Example Employee",
    "department": "Engineering",
    "salary": 50000
  },
  "format": "pdf"
}
```

For tabular reports, support arrays of records. Define a clear and safe
binding syntax for fields, such as `employee.name` and `items[].amount`.

The engine must not require direct access to the host application's
database. This keeps it database-agnostic and easier to integrate.

## 9. REST API --- Initial Proposal

Use a versioned route prefix, for example `/api/v1`.

Suggested endpoints:

-   `POST /api/v1/templates` --- create a template.
-   `GET /api/v1/templates` --- list templates.
-   `GET /api/v1/templates/{id}` --- get a template.
-   `PUT /api/v1/templates/{id}` --- update a template.
-   `POST /api/v1/templates/{id}/versions` --- create a new version.
-   `POST /api/v1/reports/render` --- render a report.
-   `POST /api/v1/reports/preview` --- preview a report using supplied
    data.
-   `GET /api/v1/health` --- health check.

These are proposed contracts. Final request/response DTOs, status codes,
validation rules, and error formats must be documented before
implementation.

## 10. Output Requirements

### MVP

-   PDF generation.
-   Print-friendly preview / browser printing.
-   Correct page size, margins, pagination, headers, and footers.
-   Support for common fonts and images.
-   Consistent rendering between preview and exported PDF as far as
    technically practical.

### Later

-   Excel export.
-   Word export.
-   Additional output formats if justified.

Do not promise pixel-perfect browser/PDF parity without testing. Select
the PDF rendering approach after a small technical proof of concept,
considering pagination, CSS support, fonts, licensing, deployment, and
performance.

## 11. Security and Reliability

-   Validate template JSON and render requests.
-   Treat template content and incoming data as untrusted input.
-   Do not execute arbitrary scripts from templates.
-   Prevent unsafe file and URL access when loading images or assets.
-   Apply authentication and authorization to template management and
    rendering endpoints.
-   Enforce request size, render time, and resource limits.
-   Avoid exposing internal server paths or sensitive exception details.
-   Add structured logging and correlation IDs.
-   Ensure one customer's or application's templates and data cannot
    leak to another.
-   Document any external rendering dependencies and their licenses.

## 12. Suggested Repository Structure

Start with a modular monorepo:

``` text
universal-reporting/
├── apps/
│   └── designer-web/              # Next.js designer
├── services/
│   └── report-api/                # ASP.NET Core API
├── src/
│   ├── ReportEngine/               # Rendering and pagination
│   ├── ReportTemplate/             # Template models and validation
│   └── ReportContracts/            # Shared API contracts
├── sdks/
│   └── dotnet-client/              # Later: NuGet REST client
├── docs/
│   ├── architecture.md
│   ├── template-schema.md
│   ├── api-contract.md
│   └── integration-guide.md
├── samples/
│   ├── dotnet-host/
│   └── sample-templates/
└── README.md
```

Adjust the structure if implementation evidence suggests a better
separation. Keep the designer, API contracts, template model, and
rendering engine independently testable.

## 13. Development Phases

### Phase 0 --- Technical validation

-   Compare PDF rendering options.
-   Test A4 and Letter page layout.
-   Test long tables spanning multiple pages.
-   Test headers, footers, page numbering, fonts, and images.
-   Confirm licensing and deployment requirements.
-   Record the selected approach and trade-offs.

### Phase 1 --- Foundation

-   Create repository and solution structure.
-   Define template JSON schema and versioning strategy.
-   Create template CRUD API.
-   Add SQL Server persistence for templates.
-   Add validation and automated tests.

### Phase 2 --- Designer MVP

-   Build toolbox, canvas, and properties panel.
-   Implement text, field, image, line, and table elements.
-   Implement selection, drag, resize, alignment, and page setup.
-   Save and load templates through the API.

### Phase 3 --- Rendering MVP

-   Implement data binding.
-   Implement PDF rendering and pagination.
-   Add preview and PDF download.
-   Add header, footer, and page numbering.
-   Test long and empty datasets.

### Phase 4 --- Integration

-   Publish API documentation and integration examples.
-   Create a sample ASP.NET Core host application.
-   Add a lightweight .NET NuGet API client if useful.
-   Document how a non-.NET backend can call the REST API.
-   Add a reusable frontend viewer package only after defining its
    stable public API.

### Phase 5 --- Advanced reporting

-   Grouping and aggregates.
-   Conditional formatting.
-   Barcode / QR code.
-   Charts and sub-reports.
-   Excel export.
-   Template import/export and version history.

## 14. Quality Requirements

-   Unit tests for template validation, data binding, and pagination
    rules.
-   Integration tests for template CRUD and rendering endpoints.
-   Visual regression samples for important report layouts.
-   Test empty, single-row, and large datasets.
-   Test tables that continue across page boundaries.
-   Test long text, missing fields, image failures, and unsupported
    fonts.
-   Include sample templates and sample data.
-   Document local development and production deployment.

## 15. Definition of Done for the MVP

The MVP is complete when a user can:

1.  Open the web-based designer.
2.  Create an A4 report by dragging and arranging supported elements.
3.  Configure static text, dynamic fields, images, and a data table.
4.  Save the design as a JSON template.
5.  Reopen and edit the saved template.
6.  Send JSON data from a separate host application through the REST
    API.
7.  Preview and generate a multi-page PDF.
8.  Print the report.
9.  Follow a documented integration guide to use the service from a
    separate ASP.NET Core application.

## 16. Instructions for Claude Code

Work incrementally and follow the project documentation.

Before implementing: - Inspect the existing repository and its
conventions. - Propose an implementation plan for the current phase. -
Identify assumptions, risks, and dependencies. - Check package licenses
and compatibility with .NET 10 and the selected Next.js version.

While implementing: - Keep modules focused and loosely coupled. - Use
clean, maintainable TypeScript and C#. - Prefer stable, actively
maintained dependencies. - Do not add packages without explaining why
they are needed. - Do not hard-code business-specific fields or database
schemas. - Do not implement future-phase features prematurely. - Add
tests with each meaningful feature. - Update documentation when
contracts or architecture change.

At the end of each milestone: - Run relevant builds and tests. - Report
what was implemented. - List changed files. - List known limitations and
outstanding decisions. - Recommend the next small, verifiable task.

**First task:** perform Phase 0 technical validation. Compare viable PDF
rendering approaches for a .NET 10 service, build a small proof of
concept for multi-page A4 reports with tables, headers, footers, and
page numbers, and present the recommendation before committing to the
full implementation.
