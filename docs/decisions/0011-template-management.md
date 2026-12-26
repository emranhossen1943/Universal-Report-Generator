# 0011: Template management and starting points

- **Status:** Done.
- **Date:** 24 December 2026

## What was built

| Part | What it does |
| --- | --- |
| Duplicate | A copy of a template's draft under a new key and name. |
| Archive and restore | An archived template is hidden, cannot be changed and does not render. Restoring brings it back with its published versions. |
| Home screen | Search by name or key, a switch between templates in use and archived ones, and who is signed in. |
| Start from | A new template starts from a blank page or from one of the three acceptance reports, which the service carries. |
| Export | From the designer: a PDF file, an Excel file, or the request an application sends ("Use from an application"). |
| Custom page size | Width and height in mm, beside A4, Letter and Legal. |

## As run

In the browser, a template was created from "Sales by region". It opened in the designer as a
landscape page with its header, grouped table and footer, ready to change. The three starters
were also installed and published through the API by the sample host.

## Decisions

| Decision | Why |
| --- | --- |
| Archive, never delete | A published version may be in use by an application, and it is the record of what a report looked like. Archiving is undone with one click. |
| An archived template answers `410 Gone` | An application must be told plainly, not served a report someone has withdrawn. Its key stays taken, so a new template cannot silently take its place. |
| A copy starts unpublished | The copy has not been reviewed by anyone. Publishing it is a deliberate step. |
| Starters are the acceptance reports | One set of files is tested on every build, shipped as examples, and offered in the designer. A starter cannot rot unnoticed. |
| A starter is copied, not linked | It becomes the tenant's own template under its own key. Later changes to the starters never touch it. |

## Known limitations

- No version history screen and no way to go back to an older version from the designer. The
  API lists versions and returns each one.
- No import or export of a template as a file in the designer. The sample host's `--install`
  does it from the command line.
- No folders or tags.
