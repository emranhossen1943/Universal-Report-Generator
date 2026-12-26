import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { findElement, initialState, reducer, starterTemplate, type Action, type EditorState } from "./editorState";
import { declarationsToStyle, formatNumber } from "./elementCss";
import { findValue, listPaths, resolveText, rowsAt, singleField } from "./fields";
import { formatOf } from "./formats";
import { newText } from "./editorState";
import { totalOf } from "./totals";
import { boxOf, handlesFor, patchFromBox } from "./gestures";
import {
  bodyFont,
  cellDeclarations,
  columnWidths,
  designBottom,
  headerFont,
  headerHeight,
  headingFor,
  newColumn,
  rowHeight,
  tableClasses,
  tableDeclarations,
  tableFor,
} from "./tableCss";
import type { TableElement, TextStyle } from "./types/template";

type TableCase = {
  name: string;
  defaultStyle: TextStyle | null;
  element: TableElement;
  classes: string;
  style: string;
  columnWidths: string[];
  headerHeight: number;
  rowHeight: number;
  designBottom: number;
  headerFont: string;
  bodyFont: string;
  cells: string[];
};

// The engine runs the same cases against its C# mapping (TableTests.cs).
const fixture = JSON.parse(readFileSync(new URL("../../../../schema/fixtures/table-parity.json", import.meta.url), "utf8")) as { cases: TableCase[] };

describe("a table becomes the CSS the shared fixture expects", () => {
  it.each(fixture.cases)("$name", (testCase) => {
    const template = { defaultStyle: testCase.defaultStyle ?? undefined };
    const table = testCase.element;
    expect(tableClasses(table)).toBe(testCase.classes);
    expect(tableDeclarations(table)).toBe(testCase.style);
    expect(columnWidths(table).map(formatNumber)).toEqual(testCase.columnWidths);
    expect(headerHeight(table)).toBe(testCase.headerHeight);
    expect(rowHeight(table)).toBe(testCase.rowHeight);
    expect(designBottom(table)).toBe(testCase.designBottom);
    expect(headerFont(table, template)).toBe(testCase.headerFont);
    expect(bodyFont(table, template)).toBe(testCase.bodyFont);
    expect(table.columns.map(cellDeclarations)).toEqual(testCase.cells);
  });

  it("keeps the table's own CSS variables when the style is handed to React", () => {
    expect(declarationsToStyle("width:186mm;--ur-line:0.2mm solid #555555;--ur-head-fill:transparent;--ur-pad:1.5mm")).toEqual({
      width: "186mm",
      "--ur-line": "0.2mm solid #555555",
      "--ur-head-fill": "transparent",
      "--ur-pad": "1.5mm",
    });
  });
});

describe("a table made from a list in the data", () => {
  const data = {
    company: { name: "Example", branches: [{ city: "Dhaka" }] },
    items: [
      { description: "Basic salary", amount: 40000, unitPrice: 12.5, code: "0012", paid: true, account: { number: "1-22" }, lines: [{ a: 1 }] },
      { description: "House rent", amount: 8000 },
    ],
  };

  it("finds the lists a table can take its rows from", () => {
    expect(listPaths(data)).toEqual(["company.branches", "items"]);
    expect(rowsAt(data, "items")).toHaveLength(2);
    expect(rowsAt(data, "company.name")).toEqual([]);
    expect(rowsAt(data, "nothing.here")).toEqual([]);
  });

  it("has a column for each value of the first row, as wide as the page, with numbers set to the right", () => {
    const table = tableFor("items", data.items[0], 186);
    expect(table).toMatchObject({ type: "table", x: 0, y: 0, data: "items", width: 186 });
    expect(table.columns).toEqual([
      { id: "description", kind: "value", header: "Description", value: "{{description}}", width: 31 },
      { id: "amount", kind: "value", header: "Amount", value: "{{amount}}", width: 31, align: "right" },
      { id: "unitPrice", kind: "value", header: "Unit price", value: "{{unitPrice}}", width: 31, align: "right" },
      { id: "code", kind: "value", header: "Code", value: "{{code}}", width: 31 }, // a number sent as text is not set to the right
      { id: "paid", kind: "value", header: "Paid", value: "{{paid}}", width: 31 },
      { id: "account-number", kind: "value", header: "Number", value: "{{account.number}}", width: 31 },
    ]);
  });

  it("starts with one empty column when the list has no rows to learn from", () => {
    const table = tableFor("items", undefined, 186);
    expect(table.columns).toEqual([{ id: "column-1", kind: "value", header: "Column", value: "", width: 186 }]);
  });

  it("turns field names into headings", () => {
    expect(headingFor("unitPrice")).toBe("Unit price");
    expect(headingFor("employee_id")).toBe("Employee id");
    expect(headingFor("amount")).toBe("Amount");
  });

  it("adds a column with an id no other column has", () => {
    const table = { id: "t", ...tableFor("items", { a: 1, b: 2 }, 100) } as TableElement;
    expect(newColumn(table)).toEqual({ id: "column-3", kind: "value", header: "Column", value: "", width: 50 });
  });

  it("shows each row's own values in the column's format", () => {
    expect(resolveText("{{amount}}", data.items[1], undefined, "#,##0.00")).toBe("8,000.00");
    expect(resolveText("{{description}} {{company.name}}|", data.items[1])).toBe("House rent |"); // a cell reads its row only
  });
});

describe("a table in the editor", () => {
  const start = () => initialState(starterTemplate("demo", "Demo"), 1);
  const run = (state: EditorState, ...actions: Action[]) => actions.reduce(reducer, state);
  const table = (state: EditorState) => findElement(state.template, "table-1")!.element as TableElement;

  it("is placed with the starter's sample list, and is as tall as its header and one row", () => {
    const sample = starterTemplate("demo", "Demo").sampleData as { items: unknown[] };
    const state = run(start(), { type: "addElement", bandId: "body", element: { ...tableFor("items", sample.items[0], 186), y: 20 } });
    expect(state.selectedId).toBe("table-1");
    expect(table(state).columns.map((column) => column.value)).toEqual(["{{description}}", "{{amount}}"]);
    expect(boxOf(table(state))).toEqual({ x: 0, y: 20, width: 186, height: 15 });
    expect(designBottom(table(state))).toBe(35);
  });

  it("is resized in width only, and keeps its columns in proportion", () => {
    const sample = starterTemplate("demo", "Demo").sampleData as { items: unknown[] };
    let state = run(start(), { type: "addElement", bandId: "body", element: tableFor("items", sample.items[0], 186) });
    expect(handlesFor(table(state))).toEqual(["w", "e"]);
    expect(patchFromBox(table(state), { x: 10, y: 5, width: 100, height: 99 })).toEqual({ x: 10, y: 5, width: 100 });

    state = run(state, { type: "updateElement", id: "table-1", patch: { x: 10, width: 100 } });
    expect(columnWidths(table(state))).toEqual([50, 50]);
  });
});

describe("a total row in the editor", () => {
  const sample = starterTemplate("demo", "Demo").sampleData as { items: Record<string, unknown>[] };
  const start = () => initialState(starterTemplate("demo", "Demo"), 1);
  const run = (state: EditorState, ...actions: Action[]) => actions.reduce(reducer, state);
  const y = (state: EditorState, id: string) => findElement(state.template, id)!.element.y;
  const withTable = () =>
    run(
      start(),
      { type: "addElement", bandId: "body", element: { ...tableFor("items", sample.items[0], 186), y: 20 } }, // ends at 35 mm
      { type: "addElement", bandId: "body", element: { ...newText("Beside"), x: 0, y: 30 } }, // above the end line
      { type: "addElement", bandId: "body", element: { ...newText("Below"), x: 0, y: 50 } },
    );

  it("recognises a column that shows one field and nothing else", () => {
    expect(singleField("{{amount}}")).toBe("amount");
    expect(singleField("  {{ address.city }} ")).toBe("address.city");
    for (const text of ["Net: {{amount}}", "{{amount}} {{code}}", "fixed", "", "{{page}}", "{{sum(amount)}}"]) expect(singleField(text)).toBeNull();
  });

  it("adds up every row of the sample list, exactly, in the column's format", () => {
    const values = sample.items.map((row) => findValue(row, "amount"));
    expect(totalOf("sum", values, formatOf("#,##0.00"))).toBe("50,000.00");
    expect(totalOf("count", values)).toBe("3");
    expect(totalOf("max", values)).toBe("40000");
  });

  it("makes the table one row taller, and moves what is below it down by that row", () => {
    let state = withTable();
    state = run(state, { type: "updateElement", id: "table-1", patch: { grandTotal: true } });
    const table = findElement(state.template, "table-1")!.element as TableElement;
    expect(designBottom(table)).toBe(42);
    expect(y(state, "text-1")).toBe(30); // level with the table: stays
    expect(y(state, "text-2")).toBe(57); // below it: 7 mm lower, the same distance from the table as before

    // One undo step takes the total row away and puts the text back.
    state = run(state, { type: "undo" });
    expect(y(state, "text-2")).toBe(50);
  });

  it("moves what is below back up when the total row is switched off, and follows a change of row height", () => {
    let state = run(withTable(), { type: "updateElement", id: "table-1", patch: { grandTotal: true } });
    state = run(state, { type: "updateElement", id: "table-1", patch: { grandTotal: undefined } });
    expect(y(state, "text-2")).toBe(50);

    state = run(state, { type: "updateElement", id: "table-1", patch: { rowHeight: 10 } }); // 3 mm taller
    expect(y(state, "text-2")).toBe(53);
  });

  it("moves nothing else when the table itself is moved", () => {
    const state = run(withTable(), { type: "updateElement", id: "table-1", patch: { y: 25 } });
    expect(y(state, "text-2")).toBe(50);
  });
});
