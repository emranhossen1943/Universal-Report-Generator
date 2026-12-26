import { findValue, resolveTextWith, rowsAt, singleField } from "./fields";
import { formatOf, plainText, type Format } from "./formats";
import { TABLE_DEFAULTS, columnWidths, type TableColumn } from "./tableCss";
import { TOTAL_NAMES, totalOf } from "./totals";
import type { TableElement } from "./types/template";

/**
 * A table with its data bound: columns expanded, rows grouped, totals worked out. The engine builds the same plan
 * in C# (src/ReportEngine/TablePlan.cs). Both are tested against schema/fixtures/table-plan-parity.json, so the
 * canvas shows the table the PDF will print.
 */

export type PlanCell = { text: string; colSpan?: number; rowSpan?: number };
export type PlanColumn = { id: string; width: number; align: string };
export type PlanRow = { kind: "row" | "group" | "subtotal" | "total"; level: number; break: boolean; cells: PlanCell[] };
export type TablePlan = { hasList: boolean; columns: PlanColumn[]; header: PlanCell[][]; rows: PlanRow[] };

export const DEFAULT_SUBTOTAL_LABEL = "Subtotal";

type Pivot = Extract<TableColumn, { kind: "pivot" }>;
/** A printed column: the template column it comes from and, for a generated column, the key of its entries. */
type Slot = { column: TableColumn; key: string | null; firstRow: unknown; format: Format | null; field: string | null };

const isPivot = (column: TableColumn): column is Pivot => column.kind === "pivot";
const cell = (text: string, colSpan = 1, rowSpan = 1): PlanCell => ({ text, ...(colSpan !== 1 ? { colSpan } : {}), ...(rowSpan !== 1 ? { rowSpan } : {}) });

/** The keys of the entries a pivot makes columns from: the names of an object's properties, or 1, 2, 3 for a list. */
function keysOf(entries: unknown): string[] {
  if (Array.isArray(entries)) return entries.map((_, index) => String(index + 1));
  return entries !== null && typeof entries === "object" ? Object.keys(entries) : [];
}

/**
 * The value a path names in a cell. In a generated column, "key" is the entry's key and "value" the entry's value
 * ("value.status" reaches into it); any other path reads the row, as in an ordinary column.
 */
function resolve(slot: Slot, row: unknown, path: string): unknown {
  if (slot.key === null || !isPivot(slot.column)) return findValue(row, path);
  if (path === "key") return slot.key;
  if (path !== "value" && !path.startsWith("value.")) return findValue(row, path);

  const entries = findValue(row, slot.column.over);
  let entry: unknown;
  if (Array.isArray(entries)) entry = /^[0-9]+$/.test(slot.key) ? entries[Number(slot.key) - 1] : undefined;
  else if (entries !== null && typeof entries === "object") entry = Object.prototype.hasOwnProperty.call(entries, slot.key) ? (entries as Record<string, unknown>)[slot.key] : undefined;
  return path === "value" ? entry : findValue(entry, path.slice("value.".length));
}

const slotText = (text: string, slot: Slot, row: unknown, format: Format | null, timeZone: string, rowNumber?: number) =>
  resolveTextWith(text, (path) => resolve(slot, row, path), format, timeZone, rowNumber);

/** The table as it prints with this data. */
export function buildTablePlan(table: TableElement, data: unknown, timeZone = "UTC"): TablePlan {
  const hasList = Array.isArray(findValue(data, table.data));
  const rows = rowsAt(data, table.data);

  // ---- columns: a pivot becomes one column for every key found on any row, in the order the keys first appear
  const slots: Slot[] = [];
  for (const column of table.columns as TableColumn[]) {
    const format = formatOf(column.format);
    const field = singleField(column.value);
    if (!isPivot(column)) {
      slots.push({ column, key: null, firstRow: undefined, format, field });
      continue;
    }
    const seen = new Map<string, unknown>();
    for (const row of rows) for (const key of keysOf(findValue(row, column.over))) if (!seen.has(key)) seen.set(key, row);
    for (const [key, firstRow] of seen) slots.push({ column, key, firstRow, format, field });
  }

  const defined = slots.reduce((sum, slot) => sum + slot.column.width, 0);
  const columns: PlanColumn[] = slots.map((slot) => ({
    id: slot.key === null ? slot.column.id : `${slot.column.id}:${slot.key}`,
    width: defined > 0 ? (slot.column.width * table.width) / defined : 0,
    align: slot.column.align ?? "left",
  }));

  // ---- header: one row, or two when a run of generated columns has a title over it
  const hasTitle = (column: TableColumn): column is Pivot & { title: string } => isPivot(column) && Boolean(column.title);
  const titled = slots.some((slot) => slot.key !== null && hasTitle(slot.column));
  const top: PlanCell[] = [];
  const second: PlanCell[] = [];
  slots.forEach((slot, index) => {
    if (slot.key === null) {
      top.push(cell(resolveTextWith(slot.column.header, (path) => findValue(data, path), null, timeZone), 1, titled ? 2 : 1));
      return;
    }
    const heading = slotText(slot.column.header, slot, slot.firstRow, null, timeZone);
    if (hasTitle(slot.column)) {
      if (index === 0 || slots[index - 1].column !== slot.column) {
        const title = resolveTextWith(slot.column.title, (path) => findValue(data, path), null, timeZone);
        top.push(cell(title, slots.filter((other) => other.column === slot.column).length));
      }
      second.push(cell(heading));
    } else top.push(cell(heading, 1, titled ? 2 : 1));
  });

  // ---- body
  const body: PlanRow[] = [];
  const groups = table.groups ?? [];
  const labelAt = slots.findIndex((slot) => !slot.column.total);
  let breakNext = false;
  let rowNumber = 0; // rows are numbered as they print, through every group, from 1

  // The label covers its column and those after it, up to the first column that has a total: "Total" in a ledger.
  const untilTotal = labelAt < 0 ? -1 : slots.findIndex((slot, index) => index >= labelAt && Boolean(slot.column.total));
  const labelSpan = labelAt < 0 ? 0 : (untilTotal < 0 ? slots.length : untilTotal) - labelAt;

  const totals = (over: unknown[], label: string): PlanCell[] => {
    const cells: PlanCell[] = [];
    for (let index = 0; index < slots.length; index++) {
      const slot = slots[index];
      if (index === labelAt) {
        cells.push(cell(label, labelSpan));
        index += labelSpan - 1;
      } else if (!slot.column.total || slot.field === null) {
        cells.push(cell(""));
      } else {
        const field = slot.field;
        cells.push(
          cell(
            totalOf(
              slot.column.total,
              over.map((row) => resolve(slot, row, field)),
              slot.format,
            ),
          ),
        );
      }
    }
    return cells;
  };

  const emit = (over: unknown[], level: number) => {
    if (level === groups.length) {
      for (const row of over) {
        const number = ++rowNumber;
        body.push({ kind: "row", level: 0, break: breakNext, cells: slots.map((slot) => cell(slotText(slot.column.value, slot, row, slot.format, timeZone, number))) });
        breakNext = false;
      }
      return;
    }
    const group = groups[level];
    // Rows with the same value are gathered into one group, in the order the values first appear.
    const buckets = new Map<string, unknown[]>();
    for (const row of over) {
      const key = plainText(findValue(row, group.field));
      const bucket = buckets.get(key);
      if (bucket) bucket.push(row);
      else buckets.set(key, [row]);
    }
    const entries = [...buckets];
    entries.forEach(([key, bucket], index) => {
      const fromFirst = (text: string) => resolveTextWith(text, (path) => findValue(bucket[0], path), null, timeZone);
      if (group.header !== "") {
        body.push({ kind: "group", level: level + 1, break: breakNext, cells: [cell(group.header === undefined ? key : fromFirst(group.header), slots.length)] });
        breakNext = false;
      }
      emit(bucket, level + 1);
      if (group.subtotal === true) body.push({ kind: "subtotal", level: level + 1, break: false, cells: totals(bucket, fromFirst(group.subtotalLabel ?? DEFAULT_SUBTOTAL_LABEL)) });
      if (group.pageBreakAfter === true && index < entries.length - 1) breakNext = true;
    });
  };

  if (slots.length > 0) emit(rows, 0);
  if (table.grandTotal === true && slots.length > 0) {
    const label = resolveTextWith(table.totalLabel ?? TABLE_DEFAULTS.totalLabel, (path) => findValue(data, path), null, timeZone);
    body.push({ kind: "total", level: 0, break: false, cells: totals(rows, label) });
  }
  return { hasList, columns, header: titled ? [top, second] : [top], rows: body };
}

/**
 * The table as the design page shows it with field names: its header, a heading for each group, one row holding
 * each column's own text, and the subtotal and total rows naming what they add up. A run of generated columns
 * stands as one column. It has exactly as many rows as the table's design height counts.
 */
export function designTablePlan(table: TableElement): TablePlan {
  const defs = table.columns as TableColumn[];
  const widths = columnWidths(table);
  const columns: PlanColumn[] = defs.map((column, index) => ({ id: column.id, width: widths[index], align: column.align ?? "left" }));
  const titled = headerRows(table) === 2;
  const top = defs.map((column) => (isPivot(column) && column.title ? cell(column.title) : cell(column.header, 1, titled ? 2 : 1)));
  const second = defs.filter((column) => isPivot(column) && column.title).map((column) => cell(column.header));

  const labelAt = defs.findIndex((column) => !column.total);
  const untilTotal = labelAt < 0 ? -1 : defs.findIndex((column, index) => index >= labelAt && Boolean(column.total));
  const labelSpan = labelAt < 0 ? 0 : (untilTotal < 0 ? defs.length : untilTotal) - labelAt;
  const totals = (label: string) => {
    const cells: PlanCell[] = [];
    for (let index = 0; index < defs.length; index++) {
      if (index === labelAt) {
        cells.push(cell(label, labelSpan));
        index += labelSpan - 1;
      } else cells.push(cell(defs[index].total ? TOTAL_NAMES[defs[index].total!] : ""));
    }
    return cells;
  };
  const groups = table.groups ?? [];
  const rows: PlanRow[] = [];
  groups.forEach((group, level) => {
    if (group.header !== "") rows.push({ kind: "group", level: level + 1, break: false, cells: [cell(group.header ?? `{{${group.field}}}`, defs.length)] });
  });
  rows.push({ kind: "row", level: 0, break: false, cells: defs.map((column) => cell(column.value)) });
  [...groups].reverse().forEach((group, index) => {
    if (group.subtotal === true) rows.push({ kind: "subtotal", level: groups.length - index, break: false, cells: totals(group.subtotalLabel ?? DEFAULT_SUBTOTAL_LABEL) });
  });
  if (table.grandTotal === true) rows.push({ kind: "total", level: 0, break: false, cells: totals(table.totalLabel ?? TABLE_DEFAULTS.totalLabel) });
  return { hasList: true, columns, header: titled ? [top, second] : [top], rows };
}

/** How many header rows the table has: two when a run of generated columns has a title over it. Mirrors TableElement.HeaderRows. */
export function headerRows(table: TableElement): number {
  return (table.columns as TableColumn[]).some((column) => isPivot(column) && Boolean(column.title)) ? 2 : 1;
}

/** How many rows the design page shows below the header. Mirrors TableElement.DesignRows. */
export function designRows(table: TableElement): number {
  const groups = table.groups ?? [];
  return 1 + groups.filter((group) => group.header !== "").length + groups.filter((group) => group.subtotal === true).length + (table.grandTotal === true ? 1 : 0);
}

/**
 * The alignment of each cell in a header row. A cell that spans several columns is a title over them and is
 * centred; any other takes its column's alignment. In the second row, cells stand under the titles of the first.
 */
export function headerAligns(plan: TablePlan, rowIndex: number): string[] {
  const row = plan.header[rowIndex];
  let positions: number[] | null = null;
  if (rowIndex > 0) {
    positions = [];
    let column = 0;
    for (const first of plan.header[0]) {
      const span = first.colSpan ?? 1;
      if ((first.rowSpan ?? 1) === 1) for (let i = 0; i < span; i++) positions.push(column + i);
      column += span;
    }
  }
  let column = 0;
  return row.map((headerCell, index) => {
    const at = positions ? positions[index] : column;
    column += headerCell.colSpan ?? 1;
    return (headerCell.colSpan ?? 1) > 1 ? "center" : (plan.columns[at]?.align ?? "left");
  });
}

/** The class of a body row, as the engine writes it. */
export function rowClass(row: PlanRow): string {
  const kind = row.kind === "group" ? `ur-group ur-level-${row.level}` : row.kind === "subtotal" ? `ur-total ur-subtotal ur-level-${row.level}` : row.kind === "total" ? "ur-total" : "";
  return (kind + (row.break ? " ur-break" : "")).trim();
}
