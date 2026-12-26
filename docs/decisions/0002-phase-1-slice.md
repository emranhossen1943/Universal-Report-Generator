# 0002: Phase 1 end-to-end slice

- **Status:** Done. The Phase 1 gate in the brief is met for one element type.
- **Date:** 24 December 2026
- **Gate:** "A text element is designed, saved, published and rendered to PDF by a sample host through the API."

## What was built

| Part | Where | What it does |
| --- | --- | --- |
| Template schema 1.0 | `schema/template.schema.json` | Page, bands, and five element types. Embedded in the API and turned into TypeScript types. |
| Validation | `src/ReportTemplate` | Schema check, then the rules a schema cannot express. Errors name the place and the reason. |
| Engine | `src/ReportEngine` | Template and data to HTML with print CSS. Fonts are embedded in the document. |
| PDF renderers | `src/ReportRenderers.Pdf` | Local Chromium through Playwright, and a Gotenberg client. |
| API | `services/report-api` | Templates, drafts, publishing, versions, render, preview, designer support. Tenancy by API key. SQL Server storage. |
| Designer | `apps/designer-web` | Template list, page canvas with rulers, drag and drop, move, resize, properties, undo, sample data, save, publish, preview. |
| Sample host | `samples/dotnet-host` | Sends data and a template key, saves the PDF. |

## The gate, as run

1. A template was created in the designer.
2. **Text** and the field `employee.name` were dragged onto the page, then moved, resized, edited and set bold.
3. The draft was saved (revision 2) and published (version 1) from the designer.
4. The sample host rendered version 1 with different data and received a one-page A4 PDF with Noto Sans embedded.

### Does the canvas match the PDF?

The same template, measured in the browser and in the PDF:

| Measure | Canvas | PDF |
| --- | --- | --- |
| Width of "Salary slip for December 2026", bold 10 pt | 51.76 mm | 51.76 mm |
| Width of "Example Employee", 10 pt | 31.27 mm | 31.27 mm |
| Left edge of the first element | 18.50 mm | 18.40 mm |
| Left edge of the second element | 15.00 mm | 14.90 mm |

Text is measured identically. Positions differ by 0.1 mm because Chromium rounds the page
margins to whole CSS pixels: 12 mm is 45.35 px and prints as 45 px. This is a property of the
engine, not of the template, and it is the same for every element on a page.

## Choices made along the way

| Choice | Reason |
| --- | --- |
| NJsonSchema for validation, and a schema limited to draft-07 keywords it supports | JsonSchema.Net now requires a monthly maintenance fee from revenue-generating users. NJsonSchema is MIT. Every schema rule the service relies on has a test. |
| Rules a schema cannot express live in code | Unique ids, band cardinality, custom page dimensions, placeholder syntax. They report in the same format as schema errors. |
| Out-of-bounds elements are warnings, not errors | Phase 0 showed that a designer must tolerate imperfect templates. |
| Unsupported features are refused by name at render time | A template may hold a table or a footer band today. Rendering one answers `422` and says which element; nothing is skipped silently. |
| One CSS mapping, tested from both sides | The engine (C#) and the canvas (TypeScript) each turn an element into CSS. `schema/fixtures/style-parity.json` is run by both test suites. |
| The designer loads its element CSS and fonts from the API | The canvas uses the engine's own stylesheet and the same font files. |
| The page is laid out in real millimetres and scaled with a CSS transform | Line breaks are computed once at 100% and cannot change with zoom. |
| Drag, move and resize use pointer events, with no drag library | Enough for one element type and fully under test. A library for snapping guides and multi-select is a Phase 2 decision. |
| The designer calls the API through its own server | The API key stays on the server. Only the routes the designer needs are forwarded. |
| Noto Sans as the built-in document font | Open licence, and the same family covers Bengali when that script is added. |
| SQL Server with EF Core migrations; SQLite in memory for tests | The brief names SQL Server. The model avoids provider-specific features. |
| JavaScript is disabled in the renderer, and network access is blocked | Templates and data are untrusted. |

## Licences checked

| Package | Licence | Checked at |
| --- | --- | --- |
| Next.js 16.5.3, React 19.3.1 | MIT | npm registry |
| json-schema-to-typescript, Vitest, Vite | MIT | npm registry |
| IBM Plex Sans (designer interface), Noto Sans (documents) | SIL Open Font License 1.1 | npm registry, licence file |
| NJsonSchema 11.6.2 | MIT | NuGet |
| JsonSchema.Net | Rejected: maintenance fee for revenue-generating use | Project README |
| EF Core 10, ASP.NET Core 10 | MIT | Not re-checked; from memory |
| Microsoft.Playwright 1.66.1 | Apache-2.0 | Not re-checked; from memory |

## Known limitations

- **One element type is rendered.** Image, line, rectangle and table, header and footer bands,
  page numbers, shrink-to-fit and value formats are in the schema and not in the engine.
- **"Grow" does not push other content down yet.**
- **No sign-in.** Anyone who can open the designer can edit templates. Trusted networks only.
- **API keys sit in configuration.** They are compared by hash, but production needs a secret store.
- **Gotenberg was not run.** The Gotenberg renderer is written and untested, because Docker
  would not start. Development uses the locally installed Chrome.
- **The first render after start takes about 4.5 seconds**, while the browser starts. Later
  renders do not.
- **The designer has no automated browser test.** It was driven by hand through a browser for
  this record. Its logic is unit-tested.
- **Not in the designer yet:** editing text directly on the page, multi-select, copy and paste,
  alignment guides, more than one band, deleting or duplicating a template.
- **Latin text only.** Bengali needs its fonts added to the registry and a Phase 0 style check
  on the chosen engine.

## Next small step

Add the image and line elements end to end: schema already done, then engine, fixture,
canvas and inspector. They exercise the asset library decision without the complexity of
tables.
