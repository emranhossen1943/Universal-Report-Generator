/* Generated from schema/template.schema.json by `npm run generate:types`. Do not edit by hand. */

/**
 * Readable identifier, unique per tenant, that host applications call the template by.
 */
export type Key = string;
export type Color = string;
/**
 * Identifier of a band or element, unique within the template.
 */
export type Id = string;
export type Element = TextElement | ImageElement | LineElement | RectangleElement | TableElement;
export type Mm = number;
export type Size = number;

/**
 * A report template. Lengths and positions are in millimetres, measured from the top-left corner of the band's printable area. Font sizes are in points.
 */
export interface ReportTemplate {
  /**
   * Version of this schema the template was saved with.
   */
  schemaVersion: "1.0";
  key: Key;
  name: string;
  description?: string;
  page: Page;
  defaultStyle?: TextStyle;
  /**
   * Example data for the designer and for previews. Never used by a render request that supplies its own data.
   */
  sampleData?: {
    [k: string]: unknown;
  };
  /**
   * Bands stack from top to bottom. At most one page header and one page footer, and at least one body band.
   *
   * @minItems 1
   * @maxItems 50
   */
  bands: [Band, ...Band[]];
}
export interface Page {
  size: "A4" | "Letter" | "Legal" | "Custom";
  /**
   * Page width in mm. Required when size is Custom.
   */
  width?: number;
  /**
   * Page height in mm. Required when size is Custom.
   */
  height?: number;
  orientation: "portrait" | "landscape";
  margins: {
    top: number;
    right: number;
    bottom: number;
    left: number;
  };
}
/**
 * Text style used by every text element unless the element overrides it.
 */
export interface TextStyle {
  /**
   * A family from the font registry: letters, digits, spaces and hyphens.
   */
  fontFamily?: string;
  /**
   * Points.
   */
  fontSize?: number;
  fontWeight?: "normal" | "bold";
  italic?: boolean;
  underline?: boolean;
  color?: Color;
  align?: "left" | "center" | "right" | "justify";
  verticalAlign?: "top" | "middle" | "bottom";
  /**
   * Multiple of the font size.
   */
  lineHeight?: number;
}
export interface Band {
  id: Id;
  type: "pageHeader" | "body" | "pageFooter";
  /**
   * Height in mm. A page header or footer keeps this height on every page. A body band grows with its content.
   */
  height: number;
  /**
   * @maxItems 500
   */
  elements: Element[];
}
/**
 * Static text with optional {{field.path}} placeholders. In a page header or footer band, {{page}} and {{pages}} give the page number and page count.
 */
export interface TextElement {
  id: Id;
  type: "text";
  x: Mm;
  y: Mm;
  width: Size;
  height: Size;
  text: string;
  /**
   * What happens when the text does not fit: clip it, shrink the font, or let the element grow downwards. Default clip.
   */
  overflow?: "clip" | "shrink" | "grow";
  /**
   * How values from the data are shown. A pattern with # or 0 formats numbers: #,##0.00, BDT #,##,##0.00, 0.0%. Any other pattern formats dates: dd/MM/yyyy, d MMMM yyyy, HH:mm. A value the pattern does not suit prints as sent.
   */
  format?: string;
  style?: TextStyle1;
}
export interface TextStyle1 {
  /**
   * A family from the font registry: letters, digits, spaces and hyphens.
   */
  fontFamily?: string;
  /**
   * Points.
   */
  fontSize?: number;
  fontWeight?: "normal" | "bold";
  italic?: boolean;
  underline?: boolean;
  color?: Color;
  align?: "left" | "center" | "right" | "justify";
  verticalAlign?: "top" | "middle" | "bottom";
  /**
   * Multiple of the font size.
   */
  lineHeight?: number;
}
export interface ImageElement {
  id: Id;
  type: "image";
  x: Mm;
  y: Mm;
  width: Size;
  height: Size;
  /**
   * asset: the key of an image in the tenant's asset library. field: a data path holding an inline PNG or JPEG image, as data:image/png;base64,... Addresses are not fetched.
   */
  source: {
    kind: "asset" | "field";
    value: string;
  };
  fit?: "contain" | "cover" | "stretch";
}
export interface LineElement {
  id: Id;
  type: "line";
  x: Mm;
  y: Mm;
  length: Size;
  direction: "horizontal" | "vertical";
  stroke?: Stroke;
}
export interface Stroke {
  /**
   * Millimetres.
   */
  width?: number;
  color?: Color;
  style?: "solid" | "dashed" | "dotted";
}
/**
 * A box with a border and a fill. The border is drawn inside the box. Without a fill the box is see-through.
 */
export interface RectangleElement {
  id: Id;
  type: "rectangle";
  x: Mm;
  y: Mm;
  width: Size;
  height: Size;
  stroke?: Stroke;
  fill?: Color;
  /**
   * Corner radius in mm.
   */
  radius?: number;
}
/**
 * Rows come from a list in the data, one row per entry. The table grows downwards and continues on following pages, and what lies below it in the band moves down with it. A band holds one table.
 */
export interface TableElement {
  id: Id;
  type: "table";
  x: Mm;
  y: Mm;
  width: Size;
  /**
   * Path to the list the rows come from: items, or department.employees.
   */
  data: string;
  /**
   * @minItems 1
   * @maxItems 100
   */
  columns: [ValueColumn | PivotColumns, ...(ValueColumn | PivotColumns)[]];
  /**
   * Outermost group first.
   *
   * @maxItems 5
   */
  groups?:
    | []
    | [TableGroup]
    | [TableGroup, TableGroup]
    | [TableGroup, TableGroup, TableGroup]
    | [TableGroup, TableGroup, TableGroup, TableGroup]
    | [TableGroup, TableGroup, TableGroup, TableGroup, TableGroup];
  /**
   * Add a final row with the totals of every column that declares one.
   */
  grandTotal?: boolean;
  /**
   * Text of the total row. It starts in the first column that has no total and runs to the next column that has one. Default Total.
   */
  totalLabel?: string;
  /**
   * Repeat the header row on every page. Default true.
   */
  repeatHeader?: boolean;
  /**
   * Least height of the header row in mm. Default 8.
   */
  headerHeight?: number;
  /**
   * Least height of a row in mm. A row grows when its text wraps. Default 7.
   */
  rowHeight?: number;
  /**
   * Space between a cell's edge and its text, left and right, in mm. Default 1.5. Lower it for a table with many narrow columns.
   */
  cellPadding?: number;
  /**
   * none: no lines. rows: a line under the header and under every row (default). grid: a box around every cell.
   */
  lines?: "none" | "rows" | "grid";
  stroke?: Stroke1;
  /**
   * Background colour of the header row.
   */
  headerFill?: string;
  headerStyle?: TextStyle2;
  bodyStyle?: TextStyle3;
}
/**
 * One column, defined at design time.
 */
export interface ValueColumn {
  id: Id;
  kind: "value";
  /**
   * Text of the column's header cell. Placeholders in it read the whole data, not a row.
   */
  header: string;
  /**
   * Text of each cell, with placeholders that read the row: {{name}}, {{address.city}}.
   */
  value: string;
  /**
   * Width in mm. When the widths of the columns do not add up to the table's width, they are scaled to it.
   */
  width: number;
  align?: "left" | "center" | "right";
  /**
   * Format pattern for the values in the column, as on a text element.
   */
  format?: string;
  /**
   * What the total row shows for this column. The column must show one field and nothing else: {{amount}}. sum, average, min and max use the numbers in it; count counts the rows that have a value.
   */
  total?: "sum" | "count" | "average" | "min" | "max";
}
/**
 * A run of columns generated from the data, one per entry of an object or array found on each row: one per day, one per product.
 */
export interface PivotColumns {
  id: Id;
  kind: "pivot";
  /**
   * Path, relative to the row, to the object or list the columns come from. An object gives a column per property; a list gives a column per position.
   */
  over: string;
  /**
   * Text of a header cell that spans all the generated columns, above their own headers. Placeholders in it read the whole data.
   */
  title?: string;
  /**
   * Header text per generated column. {{key}} is the entry's key: the property name, or 1, 2, 3 for a list. {{value}} is the entry in the first row that has it.
   */
  header: string;
  /**
   * Cell text per generated column. {{value}} is the entry's value and {{value.status}} reaches into it; {{key}} is its key; any other placeholder reads the row.
   */
  value: string;
  /**
   * Width of each generated column.
   */
  width: number;
  align?: "left" | "center" | "right";
  format?: string;
  total?: "sum" | "count" | "average" | "min" | "max";
}
export interface TableGroup {
  /**
   * Rows with the same value of this field form one group, wherever they stand in the list. Groups print in the order their values first appear.
   */
  field: string;
  /**
   * Heading printed above each group. Placeholders read the group's first row. Without it the heading is the field's value; an empty text leaves the heading out.
   */
  header?: string;
  /**
   * Add a row after each group with the totals of every column that declares one.
   */
  subtotal?: boolean;
  /**
   * Text of the subtotal row. It starts in the first column that has no total and runs to the next column that has one. Default Subtotal. Placeholders read the group's first row.
   */
  subtotalLabel?: string;
  /**
   * Start a new page after each group.
   */
  pageBreakAfter?: boolean;
}
/**
 * The lines of the table. Default 0.2 mm, solid, dark grey.
 */
export interface Stroke1 {
  /**
   * Millimetres.
   */
  width?: number;
  color?: Color;
  style?: "solid" | "dashed" | "dotted";
}
/**
 * Text style of the header row. Bold unless it says otherwise. The alignment comes from each column.
 */
export interface TextStyle2 {
  /**
   * A family from the font registry: letters, digits, spaces and hyphens.
   */
  fontFamily?: string;
  /**
   * Points.
   */
  fontSize?: number;
  fontWeight?: "normal" | "bold";
  italic?: boolean;
  underline?: boolean;
  color?: Color;
  align?: "left" | "center" | "right" | "justify";
  verticalAlign?: "top" | "middle" | "bottom";
  /**
   * Multiple of the font size.
   */
  lineHeight?: number;
}
/**
 * Text style of the rows. The alignment comes from each column.
 */
export interface TextStyle3 {
  /**
   * A family from the font registry: letters, digits, spaces and hyphens.
   */
  fontFamily?: string;
  /**
   * Points.
   */
  fontSize?: number;
  fontWeight?: "normal" | "bold";
  italic?: boolean;
  underline?: boolean;
  color?: Color;
  align?: "left" | "center" | "right" | "justify";
  verticalAlign?: "top" | "middle" | "bottom";
  /**
   * Multiple of the font size.
   */
  lineHeight?: number;
}
