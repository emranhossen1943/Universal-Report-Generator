import { clamp, printableArea, snap, tidy } from "./geometry";
import { boxOf, isPlaced } from "./gestures";
import type { Band, Element, ReportTemplate, TextElement } from "./types/template";

/** The two bands that repeat on every page. */
export type RepeatingBand = "pageHeader" | "pageFooter";

export const MIN_BAND_HEIGHT = 5;

/** The least height a page keeps for its body. Mirrors TemplateValidator.MinBodyHeight in the engine. */
export const MIN_BODY_HEIGHT = 10;

export const DEFAULT_BAND_HEIGHT: Record<RepeatingBand, number> = { pageHeader: 20, pageFooter: 12 };

export const BAND_NAMES: Record<Band["type"], string> = { pageHeader: "Header", body: "Body", pageFooter: "Footer" };

export const bandOfType = (template: ReportTemplate, type: Band["type"]): Band | null =>
  template.bands.find((band) => band.type === type) ?? null;

const repeatingHeight = (template: ReportTemplate, type: RepeatingBand) => bandOfType(template, type)?.height ?? 0;

/** The height each page has for the body, between the header and the footer. */
export function bodySpace(template: ReportTemplate): number {
  return tidy(printableArea(template.page).height - repeatingHeight(template, "pageHeader") - repeatingHeight(template, "pageFooter"));
}

/** The tallest a header or footer can be while the body keeps its minimum. */
export function maxBandHeight(template: ReportTemplate, type: RepeatingBand): number {
  const other = repeatingHeight(template, type === "pageHeader" ? "pageFooter" : "pageHeader");
  return Math.max(MIN_BAND_HEIGHT, tidy(printableArea(template.page).height - other - MIN_BODY_HEIGHT));
}

export type BandSlot = { band: Band; top: number; height: number };

/**
 * Where each band sits on the design page, in mm from the top of the printable area:
 * the header at the top, the footer at the bottom, and the body between them, as on every printed page.
 */
export function bandLayout(template: ReportTemplate): BandSlot[] {
  const printable = printableArea(template.page).height;
  let next = repeatingHeight(template, "pageHeader");
  return template.bands.map((band) => {
    if (band.type === "pageHeader") return { band, top: 0, height: band.height };
    if (band.type === "pageFooter") return { band, top: tidy(printable - band.height), height: band.height };
    const slot = { band, top: tidy(next), height: band.height };
    next += band.height;
    return slot;
  });
}

/** Moves elements up or left so none of them sticks out of a band that has become smaller. */
function keepInside(band: Band, width: number): Band {
  let changed = false;
  const elements = band.elements.map((element) => {
    if (!isPlaced(element)) return element;
    const box = boxOf(element);
    const x = clamp(element.x, 0, Math.max(0, tidy(width - box.width)));
    const y = clamp(element.y, 0, Math.max(0, tidy(band.height - box.height)));
    if (x === element.x && y === element.y) return element;
    changed = true;
    return { ...element, x, y } as Element;
  });
  return changed ? { ...band, elements } : band;
}

/** Body bands that filled the space between header and footer keep filling it when that space changes. */
export function refitBody(template: ReportTemplate, spaceBefore: number): ReportTemplate {
  const space = bodySpace(template);
  if (space <= 0) return template;
  const width = printableArea(template.page).width;
  return {
    ...template,
    bands: template.bands.map((band) =>
      band.type === "body" && Math.abs(band.height - spaceBefore) < 0.01 ? keepInside({ ...band, height: space }, width) : band,
    ) as ReportTemplate["bands"],
  };
}

function freeId(template: ReportTemplate, wanted: string): string {
  const used = new Set(template.bands.flatMap((band) => [band.id, ...band.elements.map((element) => element.id)]));
  if (!used.has(wanted)) return wanted;
  for (let n = 2; ; n++) if (!used.has(`${wanted}-${n}`)) return `${wanted}-${n}`;
}

/**
 * The template with a header or footer of the given height. A height of null removes the band and what is in it.
 * The header is always the first band and the footer the last. The body gives up or takes back the room.
 */
export function withBand(template: ReportTemplate, type: RepeatingBand, height: number | null): ReportTemplate {
  const existing = bandOfType(template, type);
  if (height === null && !existing) return template;
  const spaceBefore = bodySpace(template);
  const width = printableArea(template.page).width;

  let bands: Band[];
  if (height === null) {
    bands = template.bands.filter((band) => band !== existing);
  } else {
    const fitted = clamp(tidy(height), MIN_BAND_HEIGHT, maxBandHeight(template, type));
    if (existing && existing.height === fitted) return template;
    if (existing) {
      bands = template.bands.map((band) => (band === existing ? keepInside({ ...band, height: fitted }, width) : band));
    } else {
      const band: Band = { id: freeId(template, type === "pageHeader" ? "header" : "footer"), type, height: fitted, elements: [] };
      bands = type === "pageHeader" ? [band, ...template.bands] : [...template.bands, band];
    }
  }
  return refitBody({ ...template, bands: bands as ReportTemplate["bands"] }, spaceBefore);
}

// ---------------------------------------------------------------------- page numbers

const PAGE_TOKEN = /\{\{\s*pages?\s*\}\}/;

/** True when the text prints the page number or the page count. */
export const hasPageNumbers = (text: string) => PAGE_TOKEN.test(text);

/** The text that already prints page numbers in a band. A header or footer can hold one. */
export function pageNumberIn(band: Band | null): TextElement | null {
  return (band?.elements.find((element) => element.type === "text" && hasPageNumbers(element.text)) as TextElement | undefined) ?? null;
}

export const PAGE_NUMBER_TEXT = "Page {{page}} of {{pages}}";
export const PAGE_NUMBER_SIZE = { width: 60, height: 6 };

/**
 * Where a new page number goes in a band of the given height when it was not dropped at a spot:
 * against the right edge, in the middle of the band.
 */
export function pageNumberSpot(template: ReportTemplate, bandHeight: number): { x: number; y: number } {
  const width = printableArea(template.page).width;
  return {
    x: Math.max(0, snap(width - PAGE_NUMBER_SIZE.width)),
    y: Math.max(0, snap((bandHeight - PAGE_NUMBER_SIZE.height) / 2)),
  };
}
