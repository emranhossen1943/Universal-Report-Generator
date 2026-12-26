# Report designer

The drag-and-drop designer for the Universal Reporting Platform. Next.js 16, React 19, TypeScript.

``` text
cp .env.example .env.local   # set REPORT_API_KEY
npm install
npm run dev                  # http://localhost:3100
```

The reporting API must be running. See the README at the repository root.

| Script | Does |
| --- | --- |
| `npm run dev` | Starts the designer on port 3100. |
| `npm test` | Runs the unit tests. |
| `npm run typecheck`, `npm run lint` | Static checks. |
| `npm run build` | Production build. |
| `npm run generate:types` | Regenerates `src/lib/types/template.ts` from `schema/template.schema.json`. Run it whenever the schema changes. |

## How it fits together

- `src/lib/` holds the logic, all of it unit-tested: editor state with undo, geometry and
  snapping, move and resize, the element-to-CSS mapping, and the API client.
- `src/components/designer/` holds the interface: canvas and rulers, the left rail, the
  inspector, the sample-data drawer and the preview dialog.
- `src/app/api/reporting/` forwards the designer's calls to the API and adds the API key on
  the server, so the key never reaches the browser.

The canvas lays elements out with the stylesheet and fonts the API serves, and with the mapping
in `src/lib/elementCss.ts`. That mapping must stay identical to `src/ReportEngine/ElementCss.cs`.
Both are tested against `schema/fixtures/style-parity.json`.
