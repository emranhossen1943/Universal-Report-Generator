import { describe, expect, it } from "vitest";
import { snap } from "./geometry";
import { applyGesture, boxOf, handlesFor, patchFromBox, type Box, type PlacedElement } from "./gestures";

const bounds = { width: 186, height: 267 };
const box: Box = { x: 10, y: 20, width: 60, height: 8 };

describe("moving", () => {
  it("follows the pointer in snapped steps", () => {
    expect(applyGesture(box, "move", 5.26, -3.1, bounds, snap)).toEqual({ x: 15.5, y: 17, width: 60, height: 8 });
  });

  it("stays inside the band", () => {
    expect(applyGesture(box, "move", -50, -50, bounds, snap)).toMatchObject({ x: 0, y: 0 });
    expect(applyGesture(box, "move", 500, 500, bounds, snap)).toMatchObject({ x: 126, y: 259 });
  });
});

describe("resizing", () => {
  it("moves only the edges the handle owns", () => {
    expect(applyGesture(box, "e", 10, 99, bounds, snap)).toEqual({ x: 10, y: 20, width: 70, height: 8 });
    expect(applyGesture(box, "s", 99, 4, bounds, snap)).toEqual({ x: 10, y: 20, width: 60, height: 12 });
    expect(applyGesture(box, "nw", -4, -6, bounds, snap)).toEqual({ x: 6, y: 14, width: 64, height: 14 });
  });

  it("never goes below the minimum size or outside the band", () => {
    expect(applyGesture(box, "e", -500, 0, bounds, snap)).toMatchObject({ x: 10, width: 2 });
    expect(applyGesture(box, "w", 500, 0, bounds, snap)).toMatchObject({ x: 68, width: 2 });
    expect(applyGesture(box, "se", 500, 500, bounds, snap)).toEqual({ x: 10, y: 20, width: 176, height: 247 });
    expect(applyGesture(box, "nw", -500, -500, bounds, snap)).toEqual({ x: 0, y: 0, width: 70, height: 28 });
  });
});

describe("lines", () => {
  const horizontal: PlacedElement = { id: "l", type: "line", x: 10, y: 26, length: 60, direction: "horizontal" };
  const vertical: PlacedElement = { id: "v", type: "line", x: 93, y: 10, length: 40, direction: "vertical" };

  it("occupy a box with no thickness along their direction", () => {
    expect(boxOf(horizontal)).toEqual({ x: 10, y: 26, width: 60, height: 0 });
    expect(boxOf(vertical)).toEqual({ x: 93, y: 10, width: 0, height: 40 });
  });

  it("are resized from their two ends only", () => {
    expect(handlesFor(horizontal)).toEqual(["w", "e"]);
    expect(handlesFor(vertical)).toEqual(["n", "s"]);
  });

  it("turn a resized box back into a start point and a length", () => {
    const longer = applyGesture(boxOf(horizontal), "e", 20, 7, bounds, snap);
    expect(patchFromBox(horizontal, longer)).toEqual({ x: 10, y: 26, length: 80 });

    const fromTop = applyGesture(boxOf(vertical), "n", 5, -4, bounds, snap);
    expect(patchFromBox(vertical, fromTop)).toEqual({ x: 93, y: 6, length: 44 });
  });

  it("can be moved to the very edge of the band", () => {
    expect(applyGesture(boxOf(horizontal), "move", 500, 500, bounds, snap)).toMatchObject({ x: 126, y: 267 });
  });
});
