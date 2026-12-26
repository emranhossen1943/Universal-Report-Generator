import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { formatOf } from "./formats";
import { exactText, parseExact, totalOf, type TotalKind } from "./totals";

type TotalCase = { name: string; total: TotalKind; values: unknown[]; format?: string; expected: string };

// The engine runs the same cases against its C# totals (TotalTests.cs).
const fixture = JSON.parse(readFileSync(new URL("../../../../schema/fixtures/total-parity.json", import.meta.url), "utf8")) as { cases: TotalCase[] };

describe("a total comes to what the shared fixture expects", () => {
  it.each(fixture.cases)("$name", ({ total, values, format, expected }) => {
    expect(totalOf(total, values, formatOf(format))).toBe(expected);
  });
});

describe("exact decimal numbers", () => {
  const text = (value: string) => exactText(parseExact(value)!);

  it("are read and written back as plain decimal text", () => {
    expect(text("12.50")).toBe("12.5");
    expect(text("-0.001")).toBe("-0.001");
    expect(text("1e3")).toBe("1000");
    expect(text("2.5e-3")).toBe("0.0025");
    expect(text("0012")).toBe("12");
    expect(text("-0")).toBe("0");
    expect(text(".5")).toBe("0.5");
  });

  it("are not read from what is not a number", () => {
    for (const value of ["", "abc", "1,234", "1e99999", "."]) expect(parseExact(value)).toBeNull();
  });

  it("leave out a value the row does not have", () => {
    expect(totalOf("count", [undefined, 7])).toBe("1");
    expect(totalOf("sum", [undefined, { a: 1 }, [1], 7])).toBe("7");
  });
});
