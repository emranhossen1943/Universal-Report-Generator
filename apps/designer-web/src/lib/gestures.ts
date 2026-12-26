import { MIN_SIZE_MM, clamp, tidy } from "./geometry";
import { designHeight } from "./tableCss";
import type { Element } from "./types/template";

export type Box = { x: number; y: number; width: number; height: number };
export type Handle = "move" | "n" | "s" | "e" | "w" | "ne" | "nw" | "se" | "sw";
export const RESIZE_HANDLES: Exclude<Handle, "move">[] = ["nw", "n", "ne", "e", "se", "s", "sw", "w"];

/**
 * Where an element ends up after the pointer has travelled (dx, dy) millimetres from where the gesture began.
 * Moves keep the element inside its band. Resizes move only the edges the handle owns and never go below the minimum size.
 */
export function applyGesture(
  origin: Box,
  handle: Handle,
  dx: number,
  dy: number,
  bounds: { width: number; height: number },
  round: (value: number) => number,
): Box {
  if (handle === "move") {
    return {
      ...origin,
      x: clamp(round(origin.x + dx), 0, Math.max(0, tidy(bounds.width - origin.width))),
      y: clamp(round(origin.y + dy), 0, Math.max(0, tidy(bounds.height - origin.height))),
    };
  }

  let left = origin.x;
  let top = origin.y;
  let right = origin.x + origin.width;
  let bottom = origin.y + origin.height;
  if (handle.includes("w")) left = clamp(round(left + dx), 0, right - MIN_SIZE_MM);
  if (handle.includes("e")) right = clamp(round(right + dx), left + MIN_SIZE_MM, Math.max(bounds.width, left + MIN_SIZE_MM));
  if (handle.includes("n")) top = clamp(round(top + dy), 0, bottom - MIN_SIZE_MM);
  if (handle.includes("s")) bottom = clamp(round(bottom + dy), top + MIN_SIZE_MM, Math.max(bounds.height, top + MIN_SIZE_MM));
  return { x: tidy(left), y: tidy(top), width: tidy(right - left), height: tidy(bottom - top) };
}

/** The elements the designer can place, move and resize today. */
export type PlacedElement = Element;

/** Every element type can be placed, moved and resized now. Kept so callers read the same as before. */
export const isPlaced = (element: Element): element is PlacedElement => Boolean(element);

/**
 * The rectangle an element occupies on the design page. A line is a box with no thickness along its direction.
 * A table is as tall as its header and one row; with data it grows from there.
 */
export function boxOf(element: PlacedElement): Box {
  if (element.type === "table") return { x: element.x, y: element.y, width: element.width, height: designHeight(element) };
  if (element.type !== "line") return { x: element.x, y: element.y, width: element.width, height: element.height };
  return element.direction === "vertical"
    ? { x: element.x, y: element.y, width: 0, height: element.length }
    : { x: element.x, y: element.y, width: element.length, height: 0 };
}

/** The change to an element that makes it occupy the given rectangle. */
export function patchFromBox(element: PlacedElement, box: Box): Record<string, number> {
  if (element.type === "table") return { x: box.x, y: box.y, width: box.width }; // its height comes from its rows
  if (element.type !== "line") return { x: box.x, y: box.y, width: box.width, height: box.height };
  return { x: box.x, y: box.y, length: element.direction === "vertical" ? box.height : box.width };
}

/** A box can be resized from every side and corner; a line only from its two ends; a table only in width. */
export function handlesFor(element: PlacedElement): Exclude<Handle, "move">[] {
  if (element.type === "table") return ["w", "e"];
  if (element.type !== "line") return RESIZE_HANDLES;
  return element.direction === "vertical" ? ["n", "s"] : ["w", "e"];
}
