import { describe, expect, it } from "vitest";
import { bandLayout, bandOfType, bodySpace, hasPageNumbers, maxBandHeight, pageNumberIn, withBand } from "./bands";
import { findElement, initialState, isDirty, newText, reducer, starterTemplate, type Action, type EditorState } from "./editorState";
import { resolveText } from "./fields";
import type { TextElement } from "./types/template";

// The starter template is A4 portrait with 15 mm top and bottom margins: 267 mm printable, 186 mm wide.
const blank = () => starterTemplate("demo", "Demo");
const start = () => initialState(blank(), 1);
const run = (state: EditorState, ...actions: Action[]) => actions.reduce(reducer, state);
const types = (state: EditorState) => state.template.bands.map((band) => band.type);
const text = (state: EditorState, id: string) => findElement(state.template, id)!.element as TextElement;

describe("band layout", () => {
  it("gives the whole printable height to the body when there is no header or footer", () => {
    expect(bandLayout(blank())).toMatchObject([{ top: 0, height: 267 }]);
    expect(bodySpace(blank())).toBe(267);
  });

  it("puts the header first and the footer last, and the body gives up the room", () => {
    const template = withBand(withBand(blank(), "pageFooter", 12), "pageHeader", 20);
    expect(template.bands.map((band) => [band.id, band.type, band.height])).toEqual([
      ["header", "pageHeader", 20],
      ["body", "body", 235],
      ["footer", "pageFooter", 12],
    ]);
    // On the design page the footer sits at the bottom of the printable area, as it does on paper.
    expect(bandLayout(template).map((slot) => [slot.top, slot.height])).toEqual([[0, 20], [20, 235], [255, 12]]);
  });

  it("gives the room back to the body when a band is removed", () => {
    const template = withBand(withBand(blank(), "pageHeader", 20), "pageHeader", null);
    expect(template.bands).toHaveLength(1);
    expect(template.bands[0].height).toBe(267);
    expect(withBand(blank(), "pageFooter", null)).toEqual(blank()); // removing what is not there changes nothing
  });

  it("keeps at least 10 mm for the body and 5 mm for a band", () => {
    const withFooter = withBand(blank(), "pageFooter", 57);
    expect(maxBandHeight(withFooter, "pageHeader")).toBe(200); // 267 - 57 - 10
    expect(bandOfType(withBand(withFooter, "pageHeader", 500), "pageHeader")!.height).toBe(200);
    expect(bandOfType(withBand(blank(), "pageHeader", 1), "pageHeader")!.height).toBe(5);
  });

  it("leaves a body alone that was not filling the page", () => {
    const template = { ...blank(), bands: [{ ...blank().bands[0], height: 100 }] as ReturnType<typeof blank>["bands"] };
    expect(bandOfType(withBand(template, "pageHeader", 20), "body")!.height).toBe(100);
  });

  it("pulls elements up so they stay inside a band that became shorter", () => {
    let state = run(start(), { type: "addElement", bandId: "body", element: { ...newText("low"), x: 0, y: 255 } });
    state = run(state, { type: "setBand", band: "pageFooter", height: 12 });
    expect(bandOfType(state.template, "body")!.height).toBe(255);
    expect(text(state, "text-1").y).toBe(247); // 255 - 8 mm of its own height

    state = run(state, { type: "addElement", bandId: "footer", element: { ...newText("note"), x: 0, y: 4 } });
    state = run(state, { type: "setBand", band: "pageFooter", height: 10 });
    expect(text(state, "text-2").y).toBe(2);
  });
});

describe("header and footer in the editor", () => {
  it("adds a band as one undo step", () => {
    let state = run(start(), { type: "setBand", band: "pageHeader", height: 20 });
    expect(types(state)).toEqual(["pageHeader", "body"]);
    expect(isDirty(state)).toBe(true);
    state = run(state, { type: "undo" });
    expect(types(state)).toEqual(["body"]);
    expect(state.template.bands[0].height).toBe(267);
  });

  it("removes a band with its elements, drops the selection, and undo brings them back", () => {
    let state = run(start(), { type: "setBand", band: "pageHeader", height: 20 }, { type: "addElement", bandId: "header", element: { ...newText("Title"), x: 0, y: 2 } });
    expect(state.selectedId).toBe("text-1");
    state = run(state, { type: "setBand", band: "pageHeader", height: null });
    expect(types(state)).toEqual(["body"]);
    expect(state.selectedId).toBeNull();
    state = run(state, { type: "undo" });
    expect(text(state, "text-1").text).toBe("Title");
  });

  it("resizes from where a drag began, so dragging back restores what was pushed", () => {
    let state = run(start(), { type: "setBand", band: "pageFooter", height: 12 }, { type: "addElement", bandId: "body", element: { ...newText("low"), x: 0, y: 240 } });
    const base = state.template;
    state = run(state, { type: "gestureStart" }, { type: "setBand", band: "pageFooter", height: 40, base, transient: true });
    expect(text(state, "text-1").y).toBe(219); // pushed up: 267 - 40 - 8
    state = run(state, { type: "setBand", band: "pageFooter", height: 14, base, transient: true });
    expect(text(state, "text-1").y).toBe(240); // back where it was
    expect(run(state, { type: "undo" }).template).toEqual(base);
  });

  it("keeps the body filling the page between the bands when the margins change", () => {
    const state = run(start(), { type: "setBand", band: "pageHeader", height: 20 }, { type: "setPage", patch: { margins: { top: 10, right: 12, bottom: 10, left: 12 } } });
    expect(bandOfType(state.template, "body")!.height).toBe(257); // 277 - 20
  });

  it("moves an element into another band when it is dragged across the boundary", () => {
    let state = run(start(), { type: "setBand", band: "pageHeader", height: 20 }, { type: "addElement", bandId: "body", element: { ...newText("Title"), x: 5, y: 0 } });
    state = run(state, { type: "updateElement", id: "text-1", bandId: "header", patch: { y: 6 }, transient: true });
    expect(findElement(state.template, "text-1")!.band.id).toBe("header");
    expect(text(state, "text-1")).toMatchObject({ x: 5, y: 6 });
    expect(bandOfType(state.template, "body")!.elements).toHaveLength(0);
  });
});

describe("page numbers", () => {
  it("recognises the page placeholders", () => {
    expect(hasPageNumbers("Page {{page}} of {{ pages }}")).toBe(true);
    expect(hasPageNumbers("{{employee.pages}} {{pageCount}}")).toBe(false);
  });

  it("creates the footer and puts the page number at its right edge, as one undo step", () => {
    let state = run(start(), { type: "addPageNumber", band: "pageFooter" });
    expect(types(state)).toEqual(["body", "pageFooter"]);
    expect(state.selectedId).toBe("text-1");
    // 186 mm wide, 60 mm text: x 126. 12 mm band, 6 mm text: y 3.
    expect(text(state, "text-1")).toMatchObject({ x: 126, y: 3, width: 60, height: 6, text: "Page {{page}} of {{pages}}", style: { align: "right" } });
    state = run(state, { type: "undo" });
    expect(types(state)).toEqual(["body"]);
  });

  it("places it where it was dropped, kept inside the band", () => {
    const state = run(start(), { type: "setBand", band: "pageHeader", height: 20 }, { type: "addPageNumber", band: "pageHeader", at: { x: 170.2, y: 30 } });
    expect(findElement(state.template, "text-1")!.band.type).toBe("pageHeader");
    expect(text(state, "text-1")).toMatchObject({ x: 126, y: 14 });
  });

  it("selects the page number a band already has instead of adding a second", () => {
    let state = run(start(), { type: "addPageNumber", band: "pageFooter" }, { type: "select", id: null });
    const before = state.template;
    state = run(state, { type: "addPageNumber", band: "pageFooter" });
    expect(state.template).toBe(before);
    expect(state.selectedId).toBe("text-1");
    expect(pageNumberIn(bandOfType(state.template, "pageFooter"))!.id).toBe("text-1");
  });

  it("shows page 1 of 1 in the sample view of a header or footer, and nothing in the body", () => {
    expect(resolveText("Page {{page}} of {{pages}}", {}, { page: 1, pages: 1 })).toBe("Page 1 of 1");
    expect(resolveText("Page {{page}} of {{pages}}", {})).toBe("Page  of ");
  });
});
