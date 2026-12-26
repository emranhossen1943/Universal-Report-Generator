import { describe, expect, it } from "vitest";
import { fieldTree, resolvePath, resolveText } from "./fields";

const data = {
  department: "Engineering",
  employee: { name: "Example Employee", active: true },
  items: [{ amount: 50000 }, { amount: 1234.5 }],
  empty: null,
  "not-a-name": 1,
};

describe("fieldTree", () => {
  it("lists the fields that can be written as placeholders", () => {
    const tree = fieldTree(data);
    expect(tree.map((node) => `${node.kind}:${node.path}`)).toEqual(["value:department", "object:employee", "list:items", "value:empty"]);
    expect(tree[1].children.map((node) => node.path)).toEqual(["employee.name", "employee.active"]);
    expect(tree[2].children.map((node) => node.path)).toEqual(["items[0].amount"]);
    expect(tree[0].sample).toBe("Engineering");
  });
});

describe("resolvePath", () => {
  it("reads values the way the engine does", () => {
    expect(resolvePath(data, "department")).toBe("Engineering");
    expect(resolvePath(data, "employee.name")).toBe("Example Employee");
    expect(resolvePath(data, "employee.active")).toBe("true");
    expect(resolvePath(data, "items[1].amount")).toBe("1234.5");
  });

  it("gives empty text when there is nothing printable", () => {
    for (const path of ["missing", "employee.missing", "items[9].amount", "department.name", "empty", "employee"]) {
      expect(resolvePath(data, path)).toBe("");
    }
  });
});

describe("resolveText", () => {
  it("replaces field placeholders and leaves everything else alone", () => {
    expect(resolveText("Dept: {{department}} / {{ employee.name }}", data)).toBe("Dept: Engineering / Example Employee");
    expect(resolveText("Page {{page}} of {{pages}}", data)).toBe("Page  of ");
    expect(resolveText("{{sum(amount)}} {single}", data)).toBe("{{sum(amount)}} {single}");
  });
});
