import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { resolveText, fieldPaths } from "./fields";
import { FORMAT_PRESETS, exampleOf, formatOf, formatValue, parseFormat } from "./formats";

type FormatCase = { name: string; pattern: string; value: unknown; timeZone?: string; expected: string };

// The engine runs the same cases against its C# formatter (FormatAndRectangleTests.cs).
const fixture = JSON.parse(readFileSync(new URL("../../../../schema/fixtures/format-parity.json", import.meta.url), "utf8")) as {
  cases: FormatCase[];
  invalid: string[];
};

describe("a value is shown as the shared fixture expects", () => {
  it.each(fixture.cases)("$name", ({ pattern, value, timeZone, expected }) => {
    const parsed = parseFormat(pattern);
    expect(parsed.ok, parsed.ok ? "" : parsed.problem).toBe(true);
    expect(formatValue(formatOf(pattern), value, timeZone)).toBe(expected);
  });
});

describe("a pattern that cannot be read is refused with a sentence", () => {
  it.each(fixture.invalid.map((pattern) => ({ pattern })))("'$pattern'", ({ pattern }) => {
    const parsed = parseFormat(pattern);
    expect(parsed.ok).toBe(false);
    if (!parsed.ok) expect(parsed.problem).toMatch(/\.$/);
  });

  it("says what to write instead, in the engine's own words", () => {
    const problem = (pattern: string) => {
      const parsed = parseFormat(pattern);
      return parsed.ok ? null : parsed.problem;
    };
    expect(problem("yyy")).toBe("'yyy' is not a date code. Use yy or yyyy.");
    expect(problem("dd/MM/YYYY")).toBe("'YYYY' is not a date code. Use d, M, y, H, h, m, s and tt, and put other words in single quotes.");
    expect(problem("0#")).toBe("Before the decimal point, put # first and 0 after it: #,##0.");
    expect(problem("#,##0.00;(neg)")).toBe("The form for negative numbers needs # or 0 as well, as in #,##0.00;(#,##0.00).");
    expect(problem("'open")).toBe("A single quote is opened but never closed. Put fixed words between two single quotes.");
  });
});

describe("formats on the canvas", () => {
  const data = { employee: { name: "R. Karim" }, amount: 73500.5, joined: "2019-03-04" };

  it("formats the values a pattern suits and prints the others as sent", () => {
    expect(resolveText("Net pay: {{amount}}", data, undefined, "BDT #,##0.00")).toBe("Net pay: BDT 73,500.50");
    expect(resolveText("{{employee.name}} earned {{amount}} since {{joined}}", data, undefined, "#,##0")).toBe("R. Karim earned 73,501 since 2019-03-04");
    expect(resolveText("Joined {{joined}}", data, undefined, "d MMMM yyyy")).toBe("Joined 4 March 2019");
    expect(resolveText("[{{bonus}}]", data, undefined, "#,##0.00")).toBe("[]");
  });

  it("ignores a pattern that cannot be read, as the engine does", () => {
    expect(resolveText("{{amount}}", data, undefined, "yyy")).toBe("73500.5");
  });

  it("lists the fields a text prints", () => {
    expect(fieldPaths("{{employee.name}} earned {{ amount }} on page {{page}} of {{pages}} {{sum(x)}}")).toEqual(["employee.name", "amount"]);
  });
});

describe("the patterns the designer offers", () => {
  it("can all be read", () => {
    for (const preset of FORMAT_PRESETS) expect(parseFormat(preset.pattern).ok, preset.pattern).toBe(true);
  });

  it("are shown by an example the formatter itself makes", () => {
    expect(exampleOf("#,##0.00")).toBe("1,234,567.50");
    expect(exampleOf("BDT #,##,##0.00")).toBe("BDT 12,34,567.50");
    expect(exampleOf("0.0%")).toBe("12.5%");
    expect(exampleOf("#,##0.00;(#,##0.00)")).toBe("1,234,567.50 and (1,234,567.50)");
    expect(exampleOf("d MMM yyyy, h:mm tt")).toBe("24 Dec 2026, 2:30 PM");
    expect(exampleOf("dddd, d MMMM yyyy")).toBe("Thursday, 24 December 2026");
  });
});
