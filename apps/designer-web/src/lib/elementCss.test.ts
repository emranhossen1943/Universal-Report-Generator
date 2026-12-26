import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { declarationsToStyle, elementClasses, elementDeclarations, formatNumber } from "./elementCss";
import type { Element, TextStyle } from "./types/template";

type ParityCase = { name: string; defaultStyle: TextStyle | null; element: Element; classes: string; style: string };

// The engine runs the same cases against its C# mapping (EngineTests.cs).
const fixture = JSON.parse(readFileSync(new URL("../../../../schema/fixtures/style-parity.json", import.meta.url), "utf8")) as { cases: ParityCase[] };

describe("an element becomes the CSS the shared fixture expects", () => {
  it.each(fixture.cases)("$name", ({ defaultStyle, element, classes, style }) => {
    const template = { defaultStyle: defaultStyle ?? undefined };
    expect(elementClasses(element, template)).toBe(classes);
    expect(elementDeclarations(element, template)).toBe(style);
  });
});

describe("formatNumber", () => {
  it("keeps at most three decimals and rounds halves away from zero", () => {
    expect(formatNumber(10)).toBe("10");
    expect(formatNumber(12.5)).toBe("12.5");
    expect(formatNumber(3.3333)).toBe("3.333");
    expect(formatNumber(2.0625)).toBe("2.063");
    expect(formatNumber(-1.0625)).toBe("-1.063");
    expect(formatNumber(-0.0001)).toBe("0");
  });
});

describe("declarationsToStyle", () => {
  it("turns declarations into a React style object without changing values", () => {
    expect(declarationsToStyle("left:10mm;min-height:6mm;font-family:'Noto Sans';line-height:1.3")).toEqual({
      left: "10mm",
      minHeight: "6mm",
      fontFamily: "'Noto Sans'",
      lineHeight: "1.3",
    });
  });
});
