import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { formatNumber } from "./elementCss";
import { designHeight } from "./tableCss";
import { buildTablePlan, designRows, designTablePlan, headerAligns, headerRows, rowClass, type TablePlan } from "./tablePlan";
import type { TableElement } from "./types/template";

type PlanCase = { name: string; table: TableElement; data: unknown; expected: unknown };

// The engine builds the same plans in C# (TablePlanTests.cs).
const fixture = JSON.parse(readFileSync(new URL("../../../../schema/fixtures/table-plan-parity.json", import.meta.url), "utf8")) as { cases: PlanCase[] };

/** A plan in the fixture's own shape: widths as the engine writes them. */
const shape = (plan: TablePlan) => ({
  hasList: plan.hasList,
  columns: plan.columns.map((column) => ({ ...column, width: formatNumber(column.width) })),
  header: plan.header,
  rows: plan.rows,
});

describe("a table is planned as the shared fixture expects", () => {
  it.each(fixture.cases)("$name", ({ table, data, expected }) => {
    expect(shape(buildTablePlan(table, data))).toEqual(expected);
  });
});

describe("the table on the design page", () => {
  const table: TableElement = {
    id: "sales",
    type: "table",
    x: 0,
    y: 40,
    width: 186,
    data: "items",
    grandTotal: true,
    groups: [
      { field: "region", header: "Region: {{region}}", subtotal: true, subtotalLabel: "{{region}} total" },
      { field: "city" },
      { field: "rep", header: "" },
    ],
    columns: [
      { id: "rep", kind: "value", header: "Rep", value: "{{rep}}", width: 86 },
      { id: "months", kind: "pivot", over: "months", title: "Sales in {{year}}", header: "{{key}}", value: "{{value}}", width: 60, align: "right", total: "sum" },
      { id: "sales", kind: "value", header: "All", value: "{{sales}}", width: 40, align: "right", total: "sum" },
    ],
  };

  it("shows the header, a heading per group, one row of each column's own text, and the rows that add up", () => {
    const plan = designTablePlan(table);
    expect(plan.columns.map((column) => [column.id, column.width, column.align])).toEqual([["rep", 86, "left"], ["months", 60, "right"], ["sales", 40, "right"]]);
    expect(plan.header).toEqual([[{ text: "Rep", rowSpan: 2 }, { text: "Sales in {{year}}" }, { text: "All", rowSpan: 2 }], [{ text: "{{key}}" }]]);
    expect(plan.rows.map((row) => [row.kind, row.level, row.cells.map((cell) => cell.text).join(" | ")])).toEqual([
      ["group", 1, "Region: {{region}}"],
      ["group", 2, "{{city}}"], // no heading text: the group's value
      ["row", 0, "{{rep}} | {{value}} | {{sales}}"],
      ["subtotal", 1, "{{region}} total | Sum | Sum"],
      ["total", 0, "Total | Sum | Sum"],
    ]);
  });

  it("has exactly as many rows as the design height counts", () => {
    const plan = designTablePlan(table);
    expect(headerRows(table)).toBe(plan.header.length);
    expect(designRows(table)).toBe(plan.rows.length);
    expect(designHeight(table)).toBe(2 * 8 + 5 * 7); // two header rows, five rows below
  });

  it("centres a title over its columns and aligns the headers under it with their columns", () => {
    const plan = buildTablePlan(table, { year: 2026, items: [{ region: "N", city: "X", rep: "A", sales: 3, months: { Jan: 1, Feb: 2 } }] });
    expect(headerAligns(plan, 0)).toEqual(["left", "center", "right"]);
    expect(headerAligns(plan, 1)).toEqual(["right", "right"]);
    expect(plan.rows.map(rowClass)).toEqual(["ur-group ur-level-1", "ur-group ur-level-2", "", "ur-total ur-subtotal ur-level-1", "ur-total"]);
  });
});
