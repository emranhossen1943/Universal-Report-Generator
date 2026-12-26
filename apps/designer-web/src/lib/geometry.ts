import type { Page } from "./types/template";

/** CSS pixels per millimetre. The canvas is laid out in real millimetres and scaled, never re-measured. */
export const PX_PER_MM = 96 / 25.4;

/** Positions snap to this step, in millimetres. */
export const SNAP_MM = 0.5;

export const MIN_SIZE_MM = 2;

const NAMED_SIZES: Record<string, [number, number]> = {
  A4: [210, 297],
  Letter: [215.9, 279.4],
  Legal: [215.9, 355.6],
};

/** Page width and height in mm after orientation. Mirrors PageGeometry.For in the engine. */
export function pageSize(page: Page): { width: number; height: number } {
  let [width, height] = NAMED_SIZES[page.size] ?? [page.width ?? 210, page.height ?? 297];
  const landscape = page.orientation === "landscape";
  if (landscape !== width > height) [width, height] = [height, width];
  return { width, height };
}

export function printableArea(page: Page): { width: number; height: number } {
  const { width, height } = pageSize(page);
  return {
    width: width - page.margins.left - page.margins.right,
    height: height - page.margins.top - page.margins.bottom,
  };
}

/** Rounds away floating-point noise so stored values stay short: 12.5, not 12.499999999. */
export function tidy(value: number): number {
  return Math.round(value * 1000) / 1000;
}

export function snap(value: number, step: number = SNAP_MM): number {
  return tidy(Math.round(value / step) * step);
}

export function clamp(value: number, min: number, max: number): number {
  return Math.min(Math.max(value, min), max);
}
