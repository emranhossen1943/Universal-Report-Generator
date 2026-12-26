import { FALLBACK_STYLE, defined, formatNumber, type ResolvedTextStyle } from "./elementCss";
import { fieldTree, type FieldNode } from "./fields";
import type { ReportTemplate, TableElement, TextStyle, ValueColumn } from "./types/template";

/**
 * How a table becomes CSS on the canvas. The engine has the same mapping in C# (src/ReportEngine/TableCss.cs).
 * Both are tested against schema/fixtures/table-parity.json, so a table on the canvas and in the PDF cannot drift apart.
 */

/** What a table is drawn with when it sets nothing. Mirrors the defaults in TableCss.cs and TableElement. */
export const TABLE_DEFAULTS = {
  headerHeight: 8,
  rowHeight: 7,
  lines: "rows",
  stroke: { width: 0.2, color: "#555555", style: "solid" },
  totalLabel: "Total",
  cellPadding: 1.5,
} as const;

export type TableColumn = TableElement["columns"][number];

export function tableClasses(table: TableElement): string {
  return `ur-table ur-lines-${table.lines ?? TABLE_DEFAULTS.lines}` + (table.repeatHeader === false ? " ur-once" : "");
}

/** The table's own style, without its position: the engine lets it flow, the canvas places it. */
export function tableDeclarations(table: TableElement): string {
  const stroke = { ...TABLE_DEFAULTS.stroke, ...defined(table.stroke) };
  return `width:${formatNumber(table.width)}mm;--ur-line:${formatNumber(stroke.width)}mm ${stroke.style} ${stroke.color};--ur-head-fill:${table.headerFill ?? "transparent"};--ur-pad:${formatNumber(table.cellPadding ?? TABLE_DEFAULTS.cellPadding)}mm`;
}

/** Column widths in mm, scaled so that together they are exactly as wide as the table. */
export function columnWidths(table: TableElement): number[] {
  const total = table.columns.reduce((sum, column) => sum + column.width, 0);
  return table.columns.map((column) => (total > 0 ? (column.width * table.width) / total : 0));
}

export const headerHeight = (table: TableElement) => table.headerHeight ?? TABLE_DEFAULTS.headerHeight;
export const rowHeight = (table: TableElement) => table.rowHeight ?? TABLE_DEFAULTS.rowHeight;

/**
 * The table's height on the design page: its header rows, one row of data, a heading and a subtotal row for each
 * group that has one, and the total row when it has one. Mirrors TableElement.DesignBottom.
 */
export function designHeight(table: TableElement): number {
  const pivotTitle = table.columns.some((column) => column.kind === "pivot" && Boolean(column.title));
  const groups = table.groups ?? [];
  const rows = 1 + groups.filter((group) => group.header !== "").length + groups.filter((group) => group.subtotal === true).length + (table.grandTotal === true ? 1 : 0);
  return headerHeight(table) * (pivotTitle ? 2 : 1) + rowHeight(table) * rows;
}

/**
 * Where the table ends on the design page. Elements that start at or below this line are below the table
 * and move down as it grows. Mirrors TableElement.DesignBottom.
 */
export const designBottom = (table: TableElement) => table.y + designHeight(table);

/** The header row is bold unless the table's header style says otherwise. */
export function headerFont(table: TableElement, template: Pick<ReportTemplate, "defaultStyle">): string {
  return font({ ...FALLBACK_STYLE, ...defined(template.defaultStyle), fontWeight: "bold", ...defined(table.headerStyle) });
}

export function bodyFont(table: TableElement, template: Pick<ReportTemplate, "defaultStyle">): string {
  return font({ ...FALLBACK_STYLE, ...defined(template.defaultStyle), ...defined(table.bodyStyle) });
}

export const cellDeclarations = (column: TableColumn) => `text-align:${column.align ?? "left"}`;

/** The font of a row group. Alignment is not here: each column has its own. */
function font(style: ResolvedTextStyle): string {
  return (
    `font-family:'${style.fontFamily}';font-size:${formatNumber(style.fontSize)}pt;` +
    `font-weight:${style.fontWeight === "bold" ? 700 : 400};font-style:${style.italic ? "italic" : "normal"};` +
    `text-decoration:${style.underline ? "underline" : "none"};color:${style.color};` +
    `line-height:${formatNumber(style.lineHeight)}`
  );
}

/** The header and body text styles as the inspector shows them. */
export function tableTextStyles(table: TableElement, template: Pick<ReportTemplate, "defaultStyle">): { header: ResolvedTextStyle; body: ResolvedTextStyle } {
  const base = { ...FALLBACK_STYLE, ...defined(template.defaultStyle) };
  return { header: { ...base, fontWeight: "bold", ...defined(table.headerStyle as TextStyle) }, body: { ...base, ...defined(table.bodyStyle as TextStyle) } };
}

// ---------------------------------------------------------------------- making a table from a list in the data

/** "unitPrice" and "unit_price" become "Unit price". */
export function headingFor(name: string): string {
  const words = name
    .replace(/([a-z0-9])([A-Z])/g, "$1 $2")
    .replace(/[_.-]+/g, " ")
    .trim()
    .toLowerCase();
  return words.charAt(0).toUpperCase() + words.slice(1);
}

/** The most columns a new table starts with. More can be added; this keeps a wide record readable. */
export const MAX_NEW_COLUMNS = 8;

/**
 * A table for a list in the data: one column for each value in the list's first row, as wide as the page allows.
 * Numbers are set to the right, as figures are in a ledger.
 */
export function tableFor(dataPath: string, firstRow: unknown, width: number): Omit<TableElement, "id"> {
  const leaves: FieldNode[] = [];
  const collect = (nodes: FieldNode[]) => {
    for (const node of nodes) {
      if (node.kind === "value") leaves.push(node);
      else if (node.kind === "object") collect(node.children);
    }
  };
  collect(fieldTree(firstRow));

  const used = new Set<string>();
  const columns: ValueColumn[] = leaves.slice(0, MAX_NEW_COLUMNS).map((leaf) => {
    let id = leaf.path.replace(/[^A-Za-z0-9_]+/g, "-").replace(/^[^A-Za-z]+/, "") || "column";
    for (let n = 2; used.has(id); n++) id = `${id.replace(/-\d+$/, "")}-${n}`;
    used.add(id);
    const numeric = leaf.sample !== undefined && leaf.sample !== "" && /^[+-]?[0-9]+(\.[0-9]+)?$/.test(leaf.sample) && typeof valueAt(firstRow, leaf.path) === "number";
    return { id, kind: "value", header: headingFor(leaf.label), value: `{{${leaf.path}}}`, width: 1, ...(numeric ? { align: "right" as const } : {}) };
  });
  if (columns.length === 0) columns.push({ id: "column-1", kind: "value", header: "Column", value: "", width: 1 });

  const each = Math.round((width / columns.length) * 2) / 2; // half-millimetre steps, like everything else on the page
  for (const column of columns) column.width = each;
  return { type: "table", x: 0, y: 0, width: each * columns.length, data: dataPath, columns: columns as TableElement["columns"] };
}

function valueAt(row: unknown, path: string): unknown {
  let current: unknown = row;
  for (const name of path.split(".")) {
    if (current === null || typeof current !== "object") return undefined;
    current = (current as Record<string, unknown>)[name];
  }
  return current;
}

/** A column to add to a table, with an id no other column has. */
export function newColumn(table: TableElement): ValueColumn {
  const used = new Set(table.columns.map((column) => column.id));
  let n = table.columns.length + 1;
  while (used.has(`column-${n}`)) n++;
  const average = table.columns.reduce((sum, column) => sum + column.width, 0) / table.columns.length;
  return { id: `column-${n}`, kind: "value", header: "Column", value: "", width: Math.round(average * 2) / 2 || 20 };
}
