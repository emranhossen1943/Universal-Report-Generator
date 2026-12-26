import { describe, expect, it } from "vitest";
import { findElement, initialState, isDirty, newElementId, newLibraryImage, newLine, newRectangle, newText, reducer, slugify, starterTemplate, type Action, type EditorState } from "./editorState";
import { boxOf, handlesFor, isPlaced, patchFromBox } from "./gestures";
import type { TextElement } from "./types/template";

const start = () => initialState(starterTemplate("demo", "Demo"), 1);
const run = (state: EditorState, ...actions: Action[]) => actions.reduce(reducer, state);
const text = (state: EditorState, id: string) => findElement(state.template, id)!.element as TextElement;

describe("editing", () => {
  it("adds a text element where it was dropped, snapped, and selects it", () => {
    const state = run(start(), { type: "addElement", bandId: "body", element: { ...newText("{{employee.name}}"), x: 10.26, y: 20.1 } });
    expect(state.selectedId).toBe("text-1");
    expect(text(state, "text-1")).toMatchObject({ x: 10.5, y: 20, width: 60, height: 8, text: "{{employee.name}}" });
    expect(isDirty(state)).toBe(true);
  });

  it("gives every new element an unused id", () => {
    const state = run(start(), { type: "addElement", bandId: "body", element: { ...newText("a"), x: 0, y: 0 } }, { type: "addElement", bandId: "body", element: { ...newText("b"), x: 0, y: 10 } });
    expect(newElementId(state.template)).toBe("text-3");
  });

  it("removes, duplicates and reorders elements", () => {
    let state = run(start(), { type: "addElement", bandId: "body", element: { ...newText("a"), x: 0, y: 0 } }, { type: "addElement", bandId: "body", element: { ...newText("b"), x: 0, y: 10 } });
    state = run(state, { type: "duplicateElement", id: "text-1" });
    expect(state.selectedId).toBe("text-3");
    expect(text(state, "text-3")).toMatchObject({ x: 4, y: 4, text: "a" });

    state = run(state, { type: "moveLayer", id: "text-1", direction: "forward" });
    expect(state.template.bands[0].elements.map((e) => e.id)).toEqual(["text-2", "text-1", "text-3"]);

    state = run(state, { type: "removeElement", id: "text-3" });
    expect(state.selectedId).toBeNull();
    expect(state.template.bands[0].elements).toHaveLength(2);
  });
});

describe("images and lines", () => {
  it("adds each type with its own id series and default size", () => {
    const state = run(
      start(),
      { type: "addElement", bandId: "body", element: { ...newLine(), x: 3.24, y: 26 } },
      { type: "addElement", bandId: "body", element: { ...newLibraryImage("company-logo", 400, 300), x: 0, y: 40 } },
    );
    expect(state.template.bands[0].elements.map((e) => e.id)).toEqual(["line-1", "image-1"]);
    expect(findElement(state.template, "line-1")!.element).toMatchObject({ type: "line", x: 3, length: 60, direction: "horizontal" });
    expect(findElement(state.template, "image-1")!.element).toMatchObject({ type: "image", width: 40, height: 30, source: { kind: "asset", value: "company-logo" } });
  });

  it("duplicates an image or a line as its own type", () => {
    let state = run(start(), { type: "addElement", bandId: "body", element: { ...newLine(), x: 0, y: 10 } });
    state = run(state, { type: "duplicateElement", id: "line-1" });
    expect(findElement(state.template, "line-2")!.element).toMatchObject({ type: "line", x: 4, y: 14, length: 60 });
  });
});

describe("undo and redo", () => {
  it("steps back and forward through changes", () => {
    let state = run(start(), { type: "addElement", bandId: "body", element: { ...newText("a"), x: 0, y: 0 } }, { type: "updateElement", id: "text-1", patch: { x: 30 } });
    state = run(state, { type: "undo" });
    expect(text(state, "text-1").x).toBe(0);
    state = run(state, { type: "undo" });
    expect(state.template.bands[0].elements).toHaveLength(0);
    state = run(state, { type: "redo" }, { type: "redo" });
    expect(text(state, "text-1").x).toBe(30);
  });

  it("treats a whole drag as one step", () => {
    let state = run(start(), { type: "addElement", bandId: "body", element: { ...newText("a"), x: 0, y: 0 } });
    state = run(
      state,
      { type: "gestureStart" },
      { type: "updateElement", id: "text-1", patch: { x: 5 }, transient: true },
      { type: "updateElement", id: "text-1", patch: { x: 10 }, transient: true },
      { type: "updateElement", id: "text-1", patch: { x: 15 }, transient: true },
    );
    expect(text(state, "text-1").x).toBe(15);
    expect(text(run(state, { type: "undo" }), "text-1").x).toBe(0);
  });

  it("treats a run of typing in one field as one step", () => {
    let state = run(start(), { type: "addElement", bandId: "body", element: { ...newText(""), x: 0, y: 0 } });
    for (const value of ["H", "He", "Hel", "Hello"]) {
      state = run(state, { type: "updateElement", id: "text-1", patch: { text: value }, editKey: "text-1:text" });
    }
    expect(text(run(state, { type: "undo" }), "text-1").text).toBe("");
  });
});

describe("saving", () => {
  it("is clean after a save and dirty after the next change", () => {
    let state = run(start(), { type: "setName", name: "Renamed" });
    expect(isDirty(state)).toBe(true);
    state = run(state, { type: "saved", revision: 2 });
    expect(isDirty(state)).toBe(false);
    expect(state.revision).toBe(2);
  });
});

describe("page setup", () => {
  it("keeps the body band as tall as the printable area", () => {
    const state = run(start(), { type: "setPage", patch: { orientation: "landscape" } });
    expect(state.template.bands[0].height).toBe(180);
  });
});

describe("slugify", () => {
  it("makes a key the schema accepts", () => {
    expect(slugify("  Employee Salary — Report (2026)! ")).toBe("employee-salary-report-2026");
  });
});

describe("rectangles", () => {
  it("goes behind what is already in the band, and is selected", () => {
    const state = run(
      start(),
      { type: "addElement", bandId: "body", element: { ...newText("Heading"), x: 0, y: 0 } },
      { type: "addElement", bandId: "body", element: { ...newRectangle(), x: 10.2, y: 5 } },
    );
    expect(state.template.bands[0].elements.map((element) => element.id)).toEqual(["rectangle-1", "text-1"]);
    expect(state.selectedId).toBe("rectangle-1");
    expect(findElement(state.template, "rectangle-1")!.element).toMatchObject({ type: "rectangle", x: 10, y: 5, width: 60, height: 30 });
  });

  it("is moved and resized like any box, from all eight handles", () => {
    const state = run(start(), { type: "addElement", bandId: "body", element: newRectangle() });
    const rectangle = findElement(state.template, "rectangle-1")!.element;
    expect(isPlaced(rectangle)).toBe(true);
    if (!isPlaced(rectangle)) return;
    expect(boxOf(rectangle)).toEqual({ x: 0, y: 0, width: 60, height: 30 });
    expect(handlesFor(rectangle)).toHaveLength(8);
    expect(patchFromBox(rectangle, { x: 5, y: 6, width: 70, height: 40 })).toEqual({ x: 5, y: 6, width: 70, height: 40 });
  });

  it("drops its fill when the fill is switched off, so the saved template has none", () => {
    let state = run(start(), { type: "addElement", bandId: "body", element: newRectangle() }, { type: "updateElement", id: "rectangle-1", patch: { fill: "#e8ecf0" } });
    expect(JSON.parse(JSON.stringify(state.template)).bands[0].elements[0].fill).toBe("#e8ecf0");
    state = run(state, { type: "updateElement", id: "rectangle-1", patch: { fill: undefined } });
    expect("fill" in JSON.parse(JSON.stringify(state.template)).bands[0].elements[0]).toBe(false);
  });

  it("keeps a format on a text and removes it again", () => {
    let state = run(start(), { type: "addElement", bandId: "body", element: newText("{{amount}}") }, { type: "updateElement", id: "text-1", patch: { format: "#,##0.00" } });
    expect(findElement(state.template, "text-1")!.element).toMatchObject({ format: "#,##0.00" });
    state = run(state, { type: "updateElement", id: "text-1", patch: { format: undefined } });
    expect("format" in JSON.parse(JSON.stringify(state.template)).bands[0].elements[0]).toBe(false);
  });
});
