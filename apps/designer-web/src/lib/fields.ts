/** Helpers for the sample data: the field tree shown in the designer, and placeholder resolution on the canvas. */

import { formatOf, formatValue, plainText, type Format } from "./formats";

export type FieldNode = {
  /** Path as written in a placeholder: employee.name, items[0].amount. */
  path: string;
  label: string;
  kind: "value" | "object" | "list";
  /** A short preview of the value, for leaves. */
  sample?: string;
  children: FieldNode[];
};

const IDENTIFIER = /^[A-Za-z_][A-Za-z0-9_]*$/;

/** Builds the tree of fields a user can drag onto the page. Lists show the fields of their first row. */
export function fieldTree(data: unknown, parentPath = ""): FieldNode[] {
  if (data === null || typeof data !== "object" || Array.isArray(data)) return [];
  const nodes: FieldNode[] = [];
  for (const [name, value] of Object.entries(data as Record<string, unknown>)) {
    if (!IDENTIFIER.test(name)) continue; // a name that cannot be written in a placeholder is not offered
    const path = parentPath ? `${parentPath}.${name}` : name;
    if (Array.isArray(value)) {
      nodes.push({ path, label: name, kind: "list", children: fieldTree(value[0], `${path}[0]`) });
    } else if (value !== null && typeof value === "object") {
      nodes.push({ path, label: name, kind: "object", children: fieldTree(value, path) });
    } else {
      nodes.push({ path, label: name, kind: "value", sample: value === null ? "" : String(value), children: [] });
    }
  }
  return nodes;
}

const SEGMENT = /^([A-Za-z_][A-Za-z0-9_]*)(?:\[([0-9]+)\])?$/;

/** The value at a path, or undefined when the data has nothing there. Mirrors DataBinder.Find in the engine. */
export function findValue(data: unknown, path: string): unknown {
  let current: unknown = data;
  for (const segment of path.split(".")) {
    const match = SEGMENT.exec(segment);
    if (!match || current === null || typeof current !== "object" || Array.isArray(current)) return undefined;
    current = (current as Record<string, unknown>)[match[1]];
    if (current === undefined) return undefined;
    if (match[2] !== undefined) {
      if (!Array.isArray(current)) return undefined;
      current = current[Number(match[2])];
      if (current === undefined) return undefined;
    }
  }
  return current;
}

/** The value at a path as text. Mirrors DataBinder.Resolve in the engine. */
export const resolvePath = (data: unknown, path: string): string => plainText(findValue(data, path));

const TOKEN = /\{\{(.*?)\}\}/g;
const PATH = /^[A-Za-z_][A-Za-z0-9_]*(\[[0-9]+\])?(\.[A-Za-z_][A-Za-z0-9_]*(\[[0-9]+\])?)*$/;

/**
 * The text with field placeholders replaced by sample values, for the canvas's sample-data view.
 * Page numbers print only in a header or footer; pass the numbers to show there, and leave them out for the body.
 * The format pattern applies to each value it suits, as in the engine.
 */
export function resolveText(text: string, data: unknown, pages?: { page: number; pages: number }, pattern?: string | null): string {
  const format = formatOf(pattern);
  return text.replace(TOKEN, (token, inner: string) => {
    const path = inner.trim();
    if (path === "page" || path === "pages") return pages ? String(pages[path]) : "";
    if (path === "#") return ""; // only a table's rows have a number
    return PATH.test(path) ? formatValue(format, findValue(data, path)) : token;
  });
}

/**
 * The same for a table's cells, with the caller deciding what each path names: a generated column uses it for
 * "key" and "value". Page numbers print nothing here. Mirrors ReportHtml.Text with a resolver.
 */
export function resolveTextWith(text: string, resolve: (path: string) => unknown, format: Format | null, timeZone = "UTC", rowNumber?: number): string {
  return text.replace(TOKEN, (token, inner: string) => {
    const path = inner.trim();
    if (path === "page" || path === "pages") return "";
    if (path === "#") return rowNumber === undefined ? "" : String(rowNumber); // {{#}}: the number of the row
    return PATH.test(path) ? formatValue(format, resolve(path), timeZone) : token;
  });
}

/** The lists in the data that a table can take its rows from: items, department.employees. Lists inside lists are left out. */
export function listPaths(data: unknown, parentPath = ""): string[] {
  if (data === null || typeof data !== "object" || Array.isArray(data)) return [];
  const paths: string[] = [];
  for (const [name, value] of Object.entries(data as Record<string, unknown>)) {
    if (!IDENTIFIER.test(name)) continue;
    const path = parentPath ? `${parentPath}.${name}` : name;
    if (Array.isArray(value)) paths.push(path);
    else paths.push(...listPaths(value, path));
  }
  return paths;
}

/** The rows of a list in the data, or none when there is no list at the path. */
export function rowsAt(data: unknown, path: string): unknown[] {
  const value = findValue(data, path);
  return Array.isArray(value) ? value : [];
}

/**
 * The path of the one field a text shows, when it shows one field and nothing else: "amount" for "{{amount}}".
 * A total is worked out from such a column. Mirrors Placeholders.SingleField in the engine.
 */
export function singleField(text: string): string | null {
  const match = /^\{\{(.*?)\}\}$/.exec(text.trim());
  const path = match?.[1].trim();
  return path !== undefined && path !== "page" && path !== "pages" && PATH.test(path) ? path : null;
}

/** The data paths a text prints, in order: employee.name for {{employee.name}}. */
export function fieldPaths(text: string): string[] {
  return [...text.matchAll(TOKEN)].map((match) => match[1].trim()).filter((path) => path !== "page" && path !== "pages" && PATH.test(path));
}
