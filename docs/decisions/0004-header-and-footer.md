# 0004: Page header, page footer and page numbers

- **Status:** Done.
- **Date:** 24 December 2026

## What was built

| Part | What it does |
| --- | --- |
| Engine | Prints the `pageHeader` and `pageFooter` bands on every page, keeps room for them, and prints `{{page}}` and `{{pages}}`. |
| Validation | The header is the first band and the footer the last. Together they must leave 10 mm for the body. A body band must fit on one page. A header or footer holds no table and at most one text with page numbers. A font family is a plain name. |
| Designer | Header and footer switches with a height in the page panel. The design page shows the header at the top and the footer at the bottom. A boundary can be dragged to resize its band. An element dragged across a boundary moves into the other band. A **Page number** item in the toolbox. Layers are listed by band. |
| Tests | 25 new .NET tests, three of them printed through Chrome and read back page by page. 16 new designer tests. |

## How it prints

Chromium has no built-in way to repeat arbitrary content on every page, so three techniques
were tried on real pages before any code was written.

| Technique | Result |
| --- | --- |
| Header and footer fixed to the page, with room kept by an empty table head and foot | Works. Both repeat on every page and flowing content never runs under them. **Chosen.** |
| Larger page margins, with the bands placed into the margin by a negative offset | Fails. Chromium moves a box that sits outside the page area onto the neighbouring page. |
| Page numbers from the page's own margin boxes (`counter(page)`, `counter(pages)`) | Works from Chrome 131. A margin box can be stretched over a band and padded so its text sits exactly on the element's rectangle. **Chosen.** |

Two faults showed up while building it, and both are now covered by tests.

**A bold page number printed nothing.** A font used only by a margin box is not loaded in time
for printing. The engine now puts one hidden character in that font into the document, which
loads it.

**Elements after page 1 printed about 32 mm too high.** When a band is cut by a page break,
Chromium places the positioned elements inside it without counting the room kept for the
header and footer. The fix follows what banded report tools already do: **a band must fit on
one page**, and a band is never cut in two. A report that runs over several pages has several
body bands; each one goes on the current page if it fits and starts the next page if it does
not. Tables, which grow with their data, will add their own page breaks in Phase 3.

## As run

A header (company name, a text, a line), a body field and a page number in a footer were
placed in the designer, published, and rendered by the sample host with its own data. A second
template with the same header and footer and three body bands gave a three-page PDF.

| Element | Designed (box) | In the PDF (letters) |
| --- | --- | --- |
| Company name in the header | 19.00, 17.00 mm | 18.91, 16.87 mm |
| Line in the header | starts 43.50, 31.00 mm, 60.00 mm long | starts 43.39, 30.96 mm, 60.06 mm long |
| Employee name in the body | 22.00, 56.50 mm | 21.90, 56.29 mm |
| Page number, right-aligned | ends at 198.00 mm, top 273.00 mm | ends at 198.17 mm, top 272.98 mm |
| Text 100 mm down the second band, on page 2 | top 135.00 mm | top 134.87 mm |
| Text 60 mm down the third band, on page 3 | top 95.00 mm | top 94.65 mm |

Positions are measured from the top-left corner of the sheet. The header, the line and
"Page 1 of 3", "Page 2 of 3", "Page 3 of 3" were on every page at the same place. Differences
stay within 0.4 mm; they come from Chromium placing things on whole pixels.

A body that fills its page exactly, which is how the designer always makes it, was printed
with 16 combinations of margins, with and without a header and footer. None spilled onto a
second page.

## Choices

| Choice | Reason |
| --- | --- |
| A band must fit on one page | Positions inside a band that is cut by a page break cannot be trusted in Chromium. The rule is also the convention in banded report designers, so it will not surprise anyone who has used one. |
| The body always fills the room between header and footer in the designer | The design page then looks like every printed page. Turning a band on, or dragging its boundary, takes the room from the body and gives it back. |
| Elements are kept inside a band that shrinks | An element left outside its band would print over the footer or on another page. Moving it up is one undo step. |
| One text with page numbers per band | A page has a fixed set of margin boxes, and each holds one run of text in one style. One per band keeps the rule simple to explain. |
| A page number dropped on the body goes to the footer | Page numbers print only in a band that repeats. The footer is where most reports have them, and it is created if the template has none. |
| No table in a header or footer | A band that repeats has a fixed height. A table grows. |
| Data printed beside a page number is written as a CSS string | That text sits inside the stylesheet. Quotes, backslashes, line breaks and angle brackets are escaped, so a value cannot end the stylesheet or add rules. |
| A font family is letters, digits, spaces and hyphens | It is written into CSS. A plain name cannot carry any. |

## Known limitations

- A header or footer is the same on every page. There is no different first page, no odd and
  even pages, and no band that prints once at the start or end of the report.
- The text with page numbers has one style throughout, and it is not cut off when it is too
  long for its box.
- A page number can land up to 0.2 mm to the right of where it was designed.
- The designer shows one design page with one body band. A template with several body bands
  can be saved through the API and prints correctly, but the designer does not lay it out yet.
- Page numbers need Chromium 131 or newer. This matters when the Gotenberg image is chosen:
  8.40.0 has version 156 and prints them correctly (see decision 0015).
- The new rule is checked when a report is rendered too. A version published earlier with a
  body taller than its page is now refused with a message that says why. Only a template made
  through the API could be in that state; the designer never produced one.

## Next small step

Rectangles and value formats (dates, numbers, money). A plain letter can be built with what
exists now. The table, which most of the surveyed reports need, is the larger step after that.
