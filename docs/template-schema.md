# Template schema

A template is one JSON document. `schema/template.schema.json` is the single source of truth:
the API validates every template against it, and the designer's TypeScript types are generated
from it.

**Status:** version 1.0, not frozen. It can still change until the first release. Everything
described here is rendered, except where a line says "not yet".

## Units and coordinates

- Lengths and positions are in **millimetres**.
- Font sizes are in **points**.
- An element's `x` and `y` are measured from the top-left corner of its band's printable area,
  which starts inside the page margins.
- A4 is 210 x 297 mm. With 12 mm side margins the printable width is 186 mm.

## Structure

``` text
template
├── schemaVersion        "1.0"
├── key                  readable identifier, unique per tenant: employee-salary
├── name
├── page                 size, orientation, margins
├── defaultStyle         text style every text element inherits, with the template's font
├── sampleData           example data for the designer and previews
└── bands[]              stacked top to bottom
    ├── id, type         pageHeader | body | pageFooter
    ├── height           in mm; a band must fit on one page
    └── elements[]       text | image | line | rectangle | table
```

### Page

| Property | Values |
| --- | --- |
| `size` | `A4`, `Letter`, `Legal`, `Custom` |
| `width`, `height` | Required when `size` is `Custom` |
| `orientation` | `portrait`, `landscape` |
| `margins` | `top`, `right`, `bottom`, `left` |

### Bands

A page is made of bands. Elements sit at fixed positions inside their band, measured from the
band's top-left corner.

| Band | Where it prints |
| --- | --- |
| `pageHeader` | At the top of the printable area, on every page |
| `body` | Between the header and the footer, one band after another |
| `pageFooter` | At the bottom of the printable area, on every page |

Rules, checked when a template is saved:

- At least one `body` band. At most one `pageHeader` and one `pageFooter`.
- The header is the first band and the footer is the last.
- The header and footer together leave at least 10 mm of the page for the body.
- A `body` band is no taller than the room a page has for it: the printable height less the
  header and the footer. A band is never cut by a page break. It goes on the current page when
  it fits and starts the next page when it does not.
- A band with a [table](#table) is the exception: it grows with the table's rows and runs
  over pages. A band holds at most one table.
- A header or footer keeps its height on every page. What does not fit inside it is cut off,
  and it cannot hold a table.

#### Page numbers

`{{page}}` prints the number of the page and `{{pages}}` the number of pages, in a text element
of a header or footer: `Page {{page}} of {{pages}}`. The text can also hold fixed words and
data fields.

- A header or footer holds at most one text with page numbers.
- That text has one style throughout.
- In a body band the two placeholders print nothing, and saving gives a warning.

### Elements

| Type | Purpose | Rendered since |
| --- | --- | --- |
| `text` | Static text with `{{field.path}}` placeholders | Phase 1 slice |
| `image` | Logo, photo or signature from the asset library or from data | Phase 1 |
| `line` | Horizontal or vertical rule | Phase 1 |
| `rectangle` | Box with a border and a fill | Phase 1 |
| `table` | Rows from a list in the data, over as many pages as they need | Phase 1: rows, header, page breaks, totals. Phase 2: groups, subtotals, columns made from the data, row numbers |

A feature that is in the schema and not rendered yet is accepted in a saved template and
answered at render time with a clear "not supported yet" error. Nothing is skipped silently.
Today that is one thing: `overflow: shrink` on a text.

### Text

``` json
{
  "id": "greeting",
  "type": "text",
  "x": 0, "y": 10, "width": 120, "height": 8,
  "text": "Dear {{employee.name}},",
  "overflow": "clip",
  "style": { "fontSize": 11, "fontWeight": "bold" }
}
```

`format` says how values from the data are shown. See [Formats](#formats).

`overflow` says what happens when the text does not fit:

| Value | Behaviour | Rendered since |
| --- | --- | --- |
| `clip` (default) | The element keeps its size and hides what does not fit | Phase 1 slice |
| `grow` | The element grows downwards | Phase 1 slice, without pushing content below it yet |
| `shrink` | The font shrinks until the text fits | Not yet |

### Image

``` json
{
  "id": "logo",
  "type": "image",
  "x": 146, "y": 0, "width": 40, "height": 30,
  "source": { "kind": "asset", "value": "company-logo" },
  "fit": "contain"
}
```

`source` says where the picture comes from:

| Kind | `value` | Use it for |
| --- | --- | --- |
| `asset` | The key of an image in the tenant's asset library | Logos, stamps, anything the same on every report |
| `field` | A data path, such as `employee.photo` | Photos and signatures that differ per record |

For `field`, the application sends the picture inline in its data as
`data:image/png;base64,...` or `data:image/jpeg;base64,...`. Addresses are not fetched.

`fit` says what happens when the picture and its box differ in shape: `contain` (default)
shows the whole picture, `cover` fills the box and trims the edges, `stretch` distorts it to
the box.

Only PNG and JPEG are accepted, up to 2 MB, judged by content and never by file name. An
image that cannot be shown leaves its place empty and adds a warning; it never fails the
report.

### Line

``` json
{
  "id": "rule",
  "type": "line",
  "x": 0, "y": 31.5, "length": 186, "direction": "horizontal",
  "stroke": { "width": 0.3, "color": "#111111", "style": "solid" }
}
```

A line starts at `x`, `y` and runs right (`horizontal`) or down (`vertical`). Its thickness
grows down or right from that point. `stroke` is optional: the default is 0.3 mm, solid,
near-black. `style` is `solid`, `dashed` or `dotted`.

### Rectangle

``` json
{
  "id": "panel",
  "type": "rectangle",
  "x": 0, "y": 40, "width": 186, "height": 30,
  "stroke": { "width": 0.3, "color": "#111111", "style": "solid" },
  "fill": "#e8ecf0",
  "radius": 2
}
```

A box with a border and a fill. Everything but the position and size is optional.

- `stroke` is the border. The default is 0.3 mm, solid, near-black. A `width` of 0 leaves the
  border out. The border is drawn inside the box, so the box is exactly `width` by `height`
  whatever the border's thickness.
- `fill` is a colour. Without it, what lies behind the box shows through.
- `radius` rounds the corners, in mm.

Elements print in the order they are listed, so a rectangle listed before a text lies behind
it. The designer puts a new rectangle at the back of its band.

### Fonts

`fontFamily` in a text style names the font. `defaultStyle.fontFamily` is the font of the
whole template; a text, a table's `headerStyle` or its `bodyStyle` can name another.

| Family | Script | Faces |
| --- | --- | --- |
| `Noto Sans` (the default) | Latin, with the accented letters of European languages | Regular and bold |
| `Noto Sans Bengali` | Bengali, and Latin | Regular and bold |
| A family your organisation uploaded | Whatever the font holds | The faces uploaded: regular or bold, upright or italic |

- The designer's canvas and the PDF load the same font files, which is what keeps line breaks
  the same in both.
- A PDF embeds the fonts it uses, and only those.
- Fonts are uploaded in the designer (Page panel, **Upload a font**) or with
  `PUT /fonts/{family}`. A face that has been uploaded is never replaced, so a published
  report keeps printing the same.
- A family the service does not have is printed in another font, and the render carries a warning.
- Bold or italic text in a family that has no such face is drawn by the browser from the
  face it has. The built-in fonts have no italic face; upload one where italics matter.

### Placeholders

`{{path}}` is replaced with the value at that path in the data.

| Form | Meaning |
| --- | --- |
| `{{department}}` | A top-level field |
| `{{employee.name}}` | A nested field |
| `{{items[0].amount}}` | One entry of an array |
| `{{page}}`, `{{pages}}` | Page number and page count, in a header or footer band. See [Page numbers](#page-numbers) |
| `{{#}}` | The number of the row, in a table cell. See [Row numbers](#row-numbers) |

A missing field prints as empty text. Anything else inside the braces is rejected when the
template is saved. A fixed function set (arithmetic, `if`) is not built yet and will use the
same braces.

Templates never contain executable code.

### Formats

A text element's `format` is a pattern that says how the values in that text are shown.

``` json
{ "id": "pay", "type": "text", "x": 0, "y": 50, "width": 80, "height": 8,
  "text": "Net pay: {{amount}}", "format": "BDT #,##0.00" }
```

With `"amount": 73500.5` this prints `Net pay: BDT 73,500.50`. The pattern changes the values,
never the words around them.

**A pattern with `#` or `0` formats numbers. Any other pattern formats dates.** A value the
pattern does not suit prints as it was sent: under a number pattern, a name stays a name.

#### Number patterns

| Pattern | 1234567.5 prints as | Meaning |
| --- | --- | --- |
| `#,##0` | `1,234,568` | Thousands separated, no decimals |
| `#,##0.00` | `1,234,567.50` | Two decimals, always |
| `0.00` | `1234567.50` | No separator |
| `0.##` | `1234567.5` | Up to two decimals, only when needed |
| `#,##,##0.00` | `12,34,567.50` | Lakh and crore grouping: three digits, then twos |
| `BDT #,##0.00` | `BDT 1,234,567.50` | Text before or after the number is printed as written |
| `#,##0.00;(#,##0.00)` | `1,234,567.50` | After `;` comes the form for negative numbers: `(1,234,567.50)` |
| `0.0%` | `123456750.0%` | `%` multiplies by 100: 0.125 prints as `12.5%` |

- `0` is a digit that always prints. `#` is a digit that prints when the number has it.
- The commas say where the separators go. The decimal point is a full stop.
- Halves round away from zero: 2.5 with `0` is `3`, and -2.5 is `-3`.
- A number is worked on as the decimal digits it was sent with, never as a binary fraction, so
  1.005 with `0.00` is `1.01` and a 30-digit amount keeps every digit.
- A number may arrive as a JSON number or as plain text such as `"1234.50"`.
- Put text that contains `#`, `0`, `;` or `%` in single quotes: `#,##0 'x100'`.

#### Date patterns

| Pattern | 2026-12-24T14:30:00 prints as |
| --- | --- |
| `dd/MM/yyyy` | `24/12/2026` |
| `dd-MMM-yy` | `24-Dec-26` |
| `d MMMM yyyy` | `24 December 2026` |
| `dddd, d MMM yyyy` | `Thursday, 24 Dec 2026` |
| `yyyy-MM-dd` | `2026-12-24` |
| `dd/MM/yyyy HH:mm` | `24/12/2026 14:30` |
| `h:mm tt` | `2:30 PM` |

| Code | Meaning | Code | Meaning |
| --- | --- | --- | --- |
| `d`, `dd` | Day: 4, 04 | `H`, `HH` | Hour, 0 to 23 |
| `ddd`, `dddd` | Weekday: Thu, Thursday | `h`, `hh` | Hour, 1 to 12 |
| `M`, `MM` | Month: 3, 03 | `m`, `mm` | Minute |
| `MMM`, `MMMM` | Month: Dec, December | `s`, `ss` | Second |
| `yy`, `yyyy` | Year: 26, 2026 | `tt` | AM or PM |

- A date must arrive as ISO 8601 text: `2026-12-24`, `2026-12-24T14:30:00`, or with `Z` or an
  offset such as `+06:00`. Anything else prints as it was sent.
- A value with `Z` or an offset names a moment. It is shown in the `timeZone` of the render
  request, or in UTC when the request names none. A value without one, and a date with no
  time, is shown as written and never moved.
- Put words in single quotes: `d MMM yyyy 'at' HH:mm`. Letters that are not codes are refused
  when the template is saved, with a message that says what to write instead.
- Month and weekday names are English.

### Table

``` json
{
  "id": "lines",
  "type": "table",
  "x": 0, "y": 40, "width": 186,
  "data": "items",
  "columns": [
    { "id": "description", "kind": "value", "header": "Description", "value": "{{description}}", "width": 126 },
    { "id": "amount", "kind": "value", "header": "Amount ({{currency}})", "value": "{{amount}}",
      "width": 60, "align": "right", "format": "#,##0.00" }
  ],
  "lines": "rows",
  "headerFill": "#e8ecf0"
}
```

A table prints a header row and then one row for every entry of a list in the data. With
`"items": [ { "description": "Basic salary", "amount": 40000 }, … ]` the table above has one
row per item.

| Property | Meaning | Default |
| --- | --- | --- |
| `data` | Path to the list the rows come from: `items`, `department.employees` | Required |
| `columns` | The columns, left to right | Required |
| `repeatHeader` | Print the header row again at the top of every page the table reaches | `true` |
| `grandTotal` | Add a total row after the last row. See [Totals](#totals) | `false` |
| `totalLabel` | Text of the total row | `Total` |
| `groups` | Rows under headings, with subtotals. See [Groups and subtotals](#groups-and-subtotals) | None |
| `headerHeight`, `rowHeight` | Least height of the header row and of a row, in mm. A row grows when its text wraps | 8, 7 |
| `cellPadding` | Space between a cell's edge and its text, left and right, in mm. Lower it for many narrow columns | 1.5 |
| `lines` | `rows`: a line under the header and every row. `grid`: a box around every cell. `none` | `rows` |
| `stroke` | The lines: `width`, `color`, `style` | 0.2 mm, solid, dark grey |
| `headerFill` | Background colour of the header row | None |
| `headerStyle`, `bodyStyle` | Text style of the header row and of the rows | Header bold, otherwise the template's default style |

A column has a `kind`. `value` is one column, described here. `pivot` is a run of columns made
from the data; see [Columns made from the data](#columns-made-from-the-data).

| Property | Meaning |
| --- | --- |
| `header` | Text of the header cell. A placeholder here reads the whole data: `Amount ({{currency}})` |
| `value` | Text of each cell. A placeholder here reads the row: `{{amount}}`, `{{address.city}}`. It reads the row only; a field the row lacks prints nothing |
| `width` | Width in mm. When the widths do not add up to the table's `width`, they are scaled to it |
| `align` | `left` (default), `center`, `right` |
| `format` | A [format pattern](#formats) for the values in the column |
| `total` | What the total row shows for the column: `sum`, `count`, `average`, `min`, `max`. See [Totals](#totals) |

**How a table sits on the page**

- The table has no height of its own. It starts at `y` and is as tall as its rows make it.
- It continues on the following pages. A row is never cut by a page break, and the header row
  is not left alone at the bottom of a page.
- On the design page a table counts as its header and one row, plus one row for each group
  heading, each subtotal and the total row when it has them. Where that ends is its end line.
  An element that starts at or below that line is *below the table*: it moves down as the
  table grows and keeps its distance from the last row. What is below the table stays
  together, and goes to the next page whole when it does not fit.
- An element that starts above the end line stays where it is.
- A band holds one table, and a table sits in a body band.
- When the data has no list at `data`, the table prints no rows and the render carries a
  warning. An empty list prints no rows and gives no warning. The header row prints either
  way, and so does the total row.

#### Totals

``` json
{
  "type": "table", "data": "items", "grandTotal": true, "totalLabel": "Net pay",
  "columns": [
    { "id": "description", "kind": "value", "header": "Description", "value": "{{description}}", "width": 126 },
    { "id": "amount", "kind": "value", "header": "Amount", "value": "{{amount}}", "width": 60,
      "align": "right", "format": "#,##0.00", "total": "sum" }
  ]
}
```

`grandTotal` adds one row after the last row of the table. In it, each column that has a
`total` shows that total. `totalLabel` starts in the first column without one and runs to the
next column that has one, so a label is not squeezed into a narrow first column. The row is
bold, has a line above it, and is never left alone at the top of a page: the last row above
comes with it.

| `total` | Shows |
| --- | --- |
| `sum` | The numbers in the column, added up. 0 when there are none |
| `count` | How many rows have a value in the column. Empty text and missing values are not counted |
| `average` | The sum of the numbers divided by how many there are |
| `min`, `max` | The lowest and the highest number |

- A column with a total must show one field and nothing else: `{{amount}}`. With words around
  the value, or two values, there is nothing to add up, and the template is refused when saved.
- **Totals are exact.** They are worked out in decimal arithmetic on the digits as sent, so
  0.1 + 0.2 is 0.3 and a column of thirty-digit amounts keeps every digit. Nothing is rounded
  until the total is shown.
- A sum, average, minimum or maximum takes the column's `format`. A count is a whole number
  and never takes it. An average with no format is shown with two more decimals than the
  values have; halves round away from zero.
- A number may arrive as a JSON number or as plain text such as `"1234.50"`. Any other value in
  the column, such as `n/a`, is printed in its row and left out of the total.
- A column's `total` prints in the total row when the table has `grandTotal`, and in the
  subtotal rows of a group that has `subtotal`.

#### Row numbers

`{{#}}` in a column's `value` prints the number of the row: 1, 2, 3.

``` json
{ "id": "sl", "kind": "value", "header": "SL", "value": "{{#}}", "width": 12, "align": "right" }
```

- Rows are numbered as they print, from 1, straight through every group.
- It can stand with other text: `{{#}}. {{name}}`.
- Headings, subtotals and the total row have no number. In a text element outside a table it
  prints nothing, and saving gives a warning.

#### Groups and subtotals

``` json
{
  "type": "table", "data": "items", "grandTotal": true, "totalLabel": "Grand total",
  "groups": [
    { "field": "region", "header": "Region: {{region}}", "subtotal": true, "subtotalLabel": "Total for {{region}}" }
  ],
  "columns": [ … ]
}
```

Rows with the same value of `field` are printed together under one heading.

| Property | Meaning | Default |
| --- | --- | --- |
| `field` | The field of the row that decides its group | Required |
| `header` | The heading above each group. Placeholders read the group's first row. An empty text leaves the heading out | The field's value |
| `subtotal` | Add a row after each group with the totals of every column that has a `total` | `false` |
| `subtotalLabel` | Text of the subtotal row. Placeholders read the group's first row | `Subtotal` |
| `pageBreakAfter` | Start a new page after each group | `false` |

- **Your data does not have to be sorted.** Rows are gathered by value. Groups print in the
  order their values first appear, and rows keep their order inside a group.
- Several groups nest: the first is the outer one. Each level has its own heading and subtotal.
- A heading spans the table's width. It is never the last line of a page: the first row of its
  group comes with it.
- Subtotals use the columns' `total` settings and the same exact arithmetic as the total row.
- A subtotal with no column to add up is a warning when the template is saved.

#### Columns made from the data

A `pivot` column stands for a run of columns, one for each entry of an object or a list found
on the rows: one per day of a month, one per product, one per size.

``` json
{ "id": "days", "kind": "pivot", "over": "days", "title": "Day of the month",
  "header": "{{key}}", "value": "{{value}}", "width": 6, "align": "center" }
```

With rows such as `{ "name": "…", "days": { "1": "P", "2": "A", … } }` this makes one column
for each day.

| Property | Meaning |
| --- | --- |
| `over` | Path, from the row, to the object or list the columns come from |
| `title` | A header cell above all the made columns. With it the header has two rows, and the other columns' headers span both |
| `header` | Header of each made column. `{{key}}` is the entry's key: the property name, or 1, 2, 3 for a list |
| `value` | Cell text. `{{value}}` is the entry, `{{value.status}}` reaches into it, `{{key}}` is its key, and any other placeholder reads the row |
| `width` | Width of **each** made column, in mm |
| `align`, `format`, `total` | As on a value column, for every made column |

- The columns are the keys found on any row, in the order they first appear. Within a row,
  keys that are whole numbers come first, in number order, as a browser lists them. A row
  that lacks a key has an empty cell.
- Widths are scaled to the table's `width`, like all column widths. For a month of days in A4
  landscape, lower `cellPadding` and the font size.
- On the design page a pivot shows the columns its sample data makes.

#### As a spreadsheet

A render with `"format": "xlsx"` makes a worksheet from the template's table: the same
columns, groups, subtotals and totals as the PDF.

- Numbers and dates are real spreadsheet values with the column's format, so they can be
  summed and sorted. Text stays text: a code such as `0012` keeps its zeros.
- Header cells are merged where they span, and headings, subtotals and totals are bold.
- The texts of the page header come first, once. Texts of the body band above the table
  become rows above it, and texts below become rows below. Pictures, lines, boxes, page
  numbers and the page footer are left out.
- Totals are written as values, worked out exactly like the PDF's. They are not formulas.
- A template without a table cannot be made into a spreadsheet: the request is refused with `422`.

## Rules the schema cannot express

The API checks these after schema validation and reports them in the same error format:

- Band and element ids are unique within the template.
- Band cardinality, as listed under Bands.
- `width` and `height` are present when the page size is `Custom`.
- Margins leave a printable area.
- Every placeholder is well formed.
- A library image is named by a key, and a data image by a field path.
- A format pattern can be read, on a text element and on a table column.
- A band holds at most one table, a table's `data` names one list, and its column ids are
  unique within the table.
- A column with a `total` shows one field and nothing else.
- A group names one field, and a pivot column names what it runs `over`.

An element that extends beyond its band or the printable width is reported as a **warning**,
not an error. Users of a visual designer create such templates all the time, and the renderer
tolerates them.

## Versioning

`schemaVersion` is `major.minor`.

- **Minor** versions add optional properties, element types or enum values. A template saved
  as 1.0 is valid as 1.1 without change.
- **Major** versions may remove or rename. They need an upgrade step.

### Upgrade strategy

- An **upgrade step** is a pure function from a template at version N to the next version.
  Steps chain: 1.0 to 1.1 to 2.0.
- Upgrades run **on load**. The engine and designer only ever work with the current version.
- **Published versions are immutable.** They are upgraded in memory each time they are read and
  are never rewritten in storage.
- A **draft** is stored at the current version the next time it is saved.
- A template newer than the service understands is rejected with a clear error. The service
  never guesses.
- Every schema version keeps a fixture template in the test suite. Each release must load and
  render all of them.

### Compatibility promise

Once the first release ships, every template that was valid then keeps loading and rendering.
A change that would break that promise needs a major version and an upgrade step.
