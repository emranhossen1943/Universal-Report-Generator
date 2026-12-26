# 0013: Fonts and Bengali

- **Status:** Done. Bengali has not been checked by a native reader.
- **Date:** 24 December 2026

## What was built

| Part | What it does |
| --- | --- |
| Built-in fonts | Noto Sans, and now Noto Sans Bengali, each regular and bold (SIL Open Font Licence). |
| Uploaded fonts | A tenant uploads its own faces: TrueType, OpenType, WOFF or WOFF2, up to 5 MB, regular or bold, upright or italic. |
| Engine | A document embeds the families it uses and no others. A family the service does not have gives a render warning. |
| Designer | The template's font and "Upload a font" in the Page panel, and a Font choice on each text. The canvas loads the same files as the PDF. |

## As run

A template was created in the browser, its font set to Noto Sans Bengali and its title typed
in Bengali. The canvas drew the title with the Bengali face. The draft was then rendered:
the PDF embedded only Noto Sans Bengali, regular and bold, the title's conjunct letters were
joined, and the Latin text around it printed as before.

Uploading is covered by tests through the API: a face is stored, listed, served to the
canvas, and embedded in a PDF printed by Chrome. The upload form in the designer was not
used with a real font in the end-to-end run, so that no test font is left in the library for
good.

## Decisions

| Decision | Why |
| --- | --- |
| Unicode fonts only | Existing reports that use a legacy Bengali font with its own encoding need their text sent as Unicode. Text in a legacy encoding cannot be searched, copied or read by a screen reader. |
| A font is never replaced or deleted | The same rule as for images: a published version must keep printing the same. A new cut of a font goes in under a new family name. |
| A document carries its fonts inside it | The renderer needs no network and no installed fonts, so the canvas, local Chrome and a container print the same glyphs. |
| Only the families a document uses are embedded | Bengali faces are large. A Latin-only report should not carry them. |
| An uploaded family cannot take a built-in name | Otherwise an upload could change how every existing template prints. |
| The file's content decides its type | The name and the content type sent with an upload are not trusted. |
| No proprietary fonts in the repository | Only fonts whose licence allows redistribution are built in. An organisation uploads the fonts it has the right to embed. |

## Known limitations

- **No native reader has checked the Bengali output.** The shaping is Chromium's, which is
  what browsers use every day, and it should still be read by someone who knows the script.
- The built-in fonts have no italic face. Italic text is slanted by the browser.
- Two weights: regular and bold.
- Month names, weekday names and digits in formats are English.
- An uploaded font cannot be removed.
