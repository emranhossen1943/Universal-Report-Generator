# 0003: Image and line elements, and the asset library

- **Status:** Done.
- **Date:** 24 December 2026

## What was built

| Part | What it does |
| --- | --- |
| Engine | Renders `image` and `line` elements. Images are embedded in the document, so it still needs no other file. |
| Asset library | `PUT /assets/{key}`, `GET /assets`, `GET /assets/{key}`. Images are stored per tenant in SQL Server. |
| Validation | A library image must be named by a key and a data image by a field path. |
| Designer | A **Line** in the toolbox, an image library with upload, drag from the library onto the page, and property panels for both. Lines resize from their two ends. |
| Shared fixture | Six new cases in `schema/fixtures/style-parity.json`, run by both test suites. |

## As run

A logo was uploaded in the designer, dragged onto the page, and a line set to the full
printable width. The template was published as version 2 and rendered by the sample host.

| Element | Designed | In the PDF |
| --- | --- | --- |
| Logo position | 132.50, 1.50 mm | 132.46, 1.67 mm |
| Logo size | 40.00 x 30.00 mm | 39.95 x 29.90 mm |
| Line start | 0.00, 31.50 mm | -0.09, 31.57 mm |
| Line length | 186.00 mm | 186.00 mm |
| Line thickness | 0.30 mm | 0.26 mm |

Positions agree to within 0.2 mm. Version 1, rendered again by pinning its number, still
came out without the logo and the line: publishing version 2 did not change it.

**Thickness is rounded by the engine.** Chromium draws borders in whole CSS pixels once they
reach one pixel, and 0.3 mm is 1.13 px, so it prints as 1 px (0.26 mm). Thickness therefore
moves in steps of about 0.26 mm. A hairline below one pixel is drawn as asked.

## Choices

| Choice | Reason |
| --- | --- |
| An image is never replaced or deleted | A published template version may use it and must keep printing the same. A new logo is a new key. |
| PNG and JPEG only | Both are passive pixel formats. SVG can carry scripts and links, so it waits until it can be sanitised. |
| The file's content decides its type | The file name and the `Content-Type` header are ignored. A script labelled as a PNG is refused. |
| An image that cannot be shown leaves its place empty | One bad picture should not fail a whole report. Saving shows a warning; rendering counts them in `X-Render-Warnings`. |
| Images from data must be sent inline | The service fetches nothing from an address. This removes the request-forgery risk the brief names. Fetching from an allow-list stays a later option. |
| Upload is `PUT` to a key, with the raw bytes | Simple for any host language, and the key is in the address where a write-once rule is natural. |
| Images are stored in SQL Server | The brief allows it for the first implementation. They sit behind the same tenant filter as templates. |
| A line is drawn as one border of a box with no area | Plain CSS, the same on the canvas and in print, with no extra markup. |
| A wide invisible strip makes a thin line easy to grab | It exists only in the designer and does not change the line itself. |

## Known limitations

- An image element cannot be cropped or rotated.
- Resizing an image does not lock its proportions. "Show the whole picture" keeps it undistorted
  inside the box, and a button resets the box to the picture's proportions.
- The library has no folders, search or delete.
- Line thickness prints in steps of about 0.26 mm, as described above.
- Images are held in the database. A file or object store will be needed before the library grows large.

## Next small step

Page header and footer bands with page numbers. They are the last piece needed before a
letter or an admit card, the first acceptance report, can be rebuilt in the designer.
