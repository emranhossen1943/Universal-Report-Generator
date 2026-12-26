import { describe, expect, it } from "vitest";
import { pageSize, printableArea, snap, tidy } from "./geometry";
import type { Page } from "./types/template";

const margins = { top: 15, right: 12, bottom: 15, left: 12 };
const page = (patch: Partial<Page>): Page => ({ size: "A4", orientation: "portrait", margins, ...patch });

describe("page geometry", () => {
  it("knows the named sizes", () => {
    expect(pageSize(page({}))).toEqual({ width: 210, height: 297 });
    expect(pageSize(page({ size: "Letter" }))).toEqual({ width: 215.9, height: 279.4 });
    expect(pageSize(page({ size: "Legal" }))).toEqual({ width: 215.9, height: 355.6 });
  });

  it("turns the page for landscape", () => {
    expect(pageSize(page({ orientation: "landscape" }))).toEqual({ width: 297, height: 210 });
  });

  it("takes a custom size as given and turns it only when it disagrees with the orientation", () => {
    expect(pageSize(page({ size: "Custom", width: 100, height: 150 }))).toEqual({ width: 100, height: 150 });
    expect(pageSize(page({ size: "Custom", width: 150, height: 100 }))).toEqual({ width: 100, height: 150 });
  });

  it("leaves 186 x 267 mm printable on A4 with the default margins", () => {
    expect(printableArea(page({}))).toEqual({ width: 186, height: 267 });
  });
});

describe("snapping", () => {
  it("snaps to half a millimetre without floating-point noise", () => {
    expect(snap(12.26)).toBe(12.5);
    expect(snap(12.24)).toBe(12);
    expect(snap(0.1 + 0.2, 0.1)).toBe(0.3);
    expect(tidy(12.499999999)).toBe(12.5);
  });
});
