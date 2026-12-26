import {
  DEFAULT_BAND_HEIGHT,
  PAGE_NUMBER_SIZE,
  PAGE_NUMBER_TEXT,
  bandOfType,
  bodySpace,
  pageNumberIn,
  pageNumberSpot,
  refitBody,
  withBand,
  type RepeatingBand,
} from "./bands";
import { printableArea, snap, tidy } from "./geometry";
import { boxOf, type PlacedElement } from "./gestures";
import { designBottom, designHeight } from "./tableCss";
import type { Band, Element, ImageElement, LineElement, Page, RectangleElement, ReportTemplate, TableElement, TextElement, TextStyle } from "./types/template";

/** Everything the designer needs to remember about the template being edited. */
export type EditorState = {
  template: ReportTemplate;
  selectedId: string | null;
  past: ReportTemplate[];
  future: ReportTemplate[];
  /** Draft revision the server holds. Sent back as If-Match when saving. */
  revision: number;
  publishedVersion: number | null;
  /** The template as last saved, to tell whether there are unsaved changes. */
  savedJson: string;
  /** Groups a run of similar edits (typing in one field) into a single undo step. */
  lastEditKey: string | null;
};

/** An element about to be placed: everything but its id, which the editor assigns. */
export type NewElement = Omit<TextElement, "id"> | Omit<ImageElement, "id"> | Omit<LineElement, "id"> | Omit<RectangleElement, "id"> | Omit<TableElement, "id">;

/** A change to some properties of an element. The reducer applies it as given; callers keep it valid for the element's type. */
export type ElementPatch = Partial<TextElement> | Partial<ImageElement> | Partial<LineElement> | Partial<RectangleElement> | Partial<TableElement>;

export type Action =
  | { type: "loaded"; template: ReportTemplate; revision: number; publishedVersion: number | null }
  | { type: "saved"; revision: number }
  | { type: "published"; version: number }
  | { type: "select"; id: string | null }
  | { type: "addElement"; bandId: string; element: NewElement }
  | { type: "gestureStart" }
  /** bandId moves the element into another band as well, as when it is dragged across a band boundary. */
  | { type: "updateElement"; id: string; patch: ElementPatch; bandId?: string; transient?: boolean; editKey?: string }
  | { type: "updateStyle"; id: string; patch: Partial<TextStyle>; editKey?: string }
  | { type: "removeElement"; id: string }
  | { type: "duplicateElement"; id: string }
  | { type: "moveLayer"; id: string; direction: "forward" | "backward" }
  | { type: "setPage"; patch: Partial<Page>; editKey?: string }
  /** Adds, resizes or (height null) removes the header or footer. base is the template a drag started from. */
  | { type: "setBand"; band: RepeatingBand; height: number | null; base?: ReportTemplate; transient?: boolean; editKey?: string }
  /** Puts a page number in the header or footer, creating the band when the template has none. */
  | { type: "addPageNumber"; band: RepeatingBand; at?: { x: number; y: number } }
  | { type: "setName"; name: string }
  /** The text style every text starts from, unless it sets its own. */
  | { type: "setDefaultStyle"; patch: Partial<TextStyle>; editKey?: string }
  | { type: "setSampleData"; data: Record<string, unknown> }
  | { type: "undo" }
  | { type: "redo" };

const HISTORY_LIMIT = 100;

// ---------------------------------------------------------------------- new elements

/** What a freshly placed element of each type looks like before the user changes it. */
export const newText = (text: string): NewElement => ({ type: "text", x: 0, y: 0, width: 60, height: 8, text });

export const newLine = (): NewElement => ({ type: "line", x: 0, y: 0, length: 60, direction: "horizontal" });

export const newRectangle = (): NewElement => ({ type: "rectangle", x: 0, y: 0, width: 60, height: 30 });

/** A library image, 40 mm wide and as tall as its proportions make it. */
export function newLibraryImage(key: string, pixelWidth: number, pixelHeight: number): NewElement {
  const width = 40;
  const height = pixelWidth > 0 ? Math.max(2, tidy(snap((width * pixelHeight) / pixelWidth))) : 30;
  return { type: "image", x: 0, y: 0, width, height, source: { kind: "asset", value: key } };
}

export function initialState(template: ReportTemplate, revision = 0, publishedVersion: number | null = null): EditorState {
  return { template, selectedId: null, past: [], future: [], revision, publishedVersion, savedJson: JSON.stringify(template), lastEditKey: null };
}

export const isDirty = (state: EditorState) => JSON.stringify(state.template) !== state.savedJson;

export function findElement(template: ReportTemplate, id: string | null): { band: Band; element: Element; index: number } | null {
  if (!id) return null;
  for (const band of template.bands) {
    const index = band.elements.findIndex((element) => element.id === id);
    if (index >= 0) return { band, element: band.elements[index], index };
  }
  return null;
}

/** A new template with one change applied to the element with the given id. */
function mapElement(template: ReportTemplate, id: string, change: (element: Element) => Element): ReportTemplate {
  return {
    ...template,
    bands: template.bands.map((band) => ({
      ...band,
      elements: band.elements.map((element) => (element.id === id ? change(element) : element)),
    })) as ReportTemplate["bands"],
  };
}

function mapBand(template: ReportTemplate, bandId: string, change: (band: Band) => Band): ReportTemplate {
  return { ...template, bands: template.bands.map((band) => (band.id === bandId ? change(band) : band)) as ReportTemplate["bands"] };
}

export function newElementId(template: ReportTemplate, base = "text"): string {
  const used = new Set(template.bands.flatMap((band) => [band.id, ...band.elements.map((element) => element.id)]));
  for (let n = 1; ; n++) if (!used.has(`${base}-${n}`)) return `${base}-${n}`;
}

/** Records the current template as an undo step, then moves to the next one. */
function commit(state: EditorState, template: ReportTemplate, editKey: string | null = null): EditorState {
  if (template === state.template) return state;
  const coalesce = editKey !== null && editKey === state.lastEditKey;
  return {
    ...state,
    template,
    past: coalesce ? state.past : [...state.past, state.template].slice(-HISTORY_LIMIT),
    future: [],
    lastEditKey: editKey,
  };
}

/**
 * When a table becomes taller or shorter on the design page (a total row is switched on, a row height changes),
 * what lies below it moves by the same amount, so it keeps its distance from the table. Moving the table itself
 * moves nothing else.
 */
function followTable(before: ReportTemplate, after: ReportTemplate, id: string): ReportTemplate {
  const was = findElement(before, id);
  const now = findElement(after, id);
  if (!was || !now || was.element.type !== "table" || now.element.type !== "table" || was.band.id !== now.band.id) return after;
  if (was.element.y !== now.element.y) return after;
  const grown = tidy(designHeight(now.element) - designHeight(was.element));
  if (grown === 0) return after;
  const line = designBottom(was.element);
  return mapBand(after, now.band.id, (band) => ({
    ...band,
    elements: band.elements.map((element) => {
      if (element.id === id || element.y < line) return element;
      const lowest = Math.max(0, tidy(band.height - boxOf(element).height));
      return { ...element, y: Math.min(Math.max(0, tidy(element.y + grown)), Math.max(lowest, element.y)) } as Element;
    }),
  }));
}

/** The template with an element taken out of its band and put on top of another. */
function moveToBand(template: ReportTemplate, id: string, bandId: string): ReportTemplate {
  const found = findElement(template, id);
  if (!found || found.band.id === bandId || !template.bands.some((band) => band.id === bandId)) return template;
  return {
    ...template,
    bands: template.bands.map((band) =>
      band.id === found.band.id
        ? { ...band, elements: band.elements.filter((element) => element.id !== id) }
        : band.id === bandId
          ? { ...band, elements: [...band.elements, found.element] }
          : band,
    ) as ReportTemplate["bands"],
  };
}

export function reducer(state: EditorState, action: Action): EditorState {
  switch (action.type) {
    case "loaded":
      return initialState(action.template, action.revision, action.publishedVersion);

    case "saved":
      return { ...state, revision: action.revision, savedJson: JSON.stringify(state.template), lastEditKey: null };

    case "published":
      return { ...state, publishedVersion: action.version };

    case "select":
      return state.selectedId === action.id ? state : { ...state, selectedId: action.id, lastEditKey: null };

    case "addElement": {
      const id = newElementId(state.template, action.element.type);
      const element = { ...action.element, id, x: snap(action.element.x), y: snap(action.element.y) } as PlacedElement;
      // A rectangle frames or shades other things, so a new one goes behind what is already in the band.
      const next = mapBand(state.template, action.bandId, (band) => ({
        ...band,
        elements: element.type === "rectangle" ? [element, ...band.elements] : [...band.elements, element],
      }));
      return { ...commit(state, next), selectedId: id };
    }

    case "gestureStart":
      // A drag or resize is one undo step: remember where it started, then apply moves without history.
      return { ...state, past: [...state.past, state.template].slice(-HISTORY_LIMIT), future: [], lastEditKey: null };

    case "updateElement": {
      const placed = action.bandId ? moveToBand(state.template, action.id, action.bandId) : state.template;
      const changed = mapElement(placed, action.id, (element) => ({ ...element, ...action.patch }) as Element);
      const next = followTable(placed, changed, action.id);
      return action.transient ? { ...state, template: next } : commit(state, next, action.editKey ?? null);
    }

    case "updateStyle": {
      const next = mapElement(state.template, action.id, (element) =>
        element.type === "text" ? { ...element, style: { ...element.style, ...action.patch } } : element,
      );
      return commit(state, next, action.editKey ?? null);
    }

    case "removeElement": {
      const found = findElement(state.template, action.id);
      if (!found) return state;
      const next = mapBand(state.template, found.band.id, (band) => ({ ...band, elements: band.elements.filter((e) => e.id !== action.id) }));
      return { ...commit(state, next), selectedId: state.selectedId === action.id ? null : state.selectedId };
    }

    case "duplicateElement": {
      const found = findElement(state.template, action.id);
      if (!found) return state;
      const id = newElementId(state.template, found.element.type);
      const copy = { ...found.element, id, x: tidy(found.element.x + 4), y: tidy(found.element.y + 4) } as Element;
      const next = mapBand(state.template, found.band.id, (band) => ({ ...band, elements: [...band.elements, copy] }));
      return { ...commit(state, next), selectedId: id };
    }

    case "moveLayer": {
      const found = findElement(state.template, action.id);
      if (!found) return state;
      const target = found.index + (action.direction === "forward" ? 1 : -1);
      if (target < 0 || target >= found.band.elements.length) return state;
      const next = mapBand(state.template, found.band.id, (band) => {
        const elements = [...band.elements];
        [elements[found.index], elements[target]] = [elements[target], elements[found.index]];
        return { ...band, elements };
      });
      return commit(state, next);
    }

    case "setPage": {
      const page = { ...state.template.page, ...action.patch };
      return commit(state, refitBody({ ...state.template, page }, bodySpace(state.template)), action.editKey ?? null);
    }

    case "setBand": {
      const next = withBand(action.base ?? state.template, action.band, action.height);
      const selectedId = findElement(next, state.selectedId) ? state.selectedId : null;
      return action.transient ? { ...state, template: next, selectedId } : { ...commit(state, next, action.editKey ?? null), selectedId };
    }

    case "addPageNumber": {
      const existing = pageNumberIn(bandOfType(state.template, action.band));
      if (existing) return state.selectedId === existing.id ? state : { ...state, selectedId: existing.id, lastEditKey: null };
      const prepared = bandOfType(state.template, action.band) ? state.template : withBand(state.template, action.band, DEFAULT_BAND_HEIGHT[action.band]);
      const band = bandOfType(prepared, action.band);
      if (!band) return state;
      const spot = action.at ?? pageNumberSpot(prepared, band.height);
      const id = newElementId(prepared, "text");
      const element: TextElement = {
        id,
        type: "text",
        x: Math.min(Math.max(0, snap(spot.x)), Math.max(0, tidy(printableArea(prepared.page).width - PAGE_NUMBER_SIZE.width))),
        y: Math.min(Math.max(0, snap(spot.y)), Math.max(0, tidy(band.height - PAGE_NUMBER_SIZE.height))),
        ...PAGE_NUMBER_SIZE,
        text: PAGE_NUMBER_TEXT,
        style: { align: "right" },
      };
      const next = mapBand(prepared, band.id, (target) => ({ ...target, elements: [...target.elements, element] }));
      return { ...commit(state, next), selectedId: id };
    }

    case "setDefaultStyle": {
      const merged = { ...state.template.defaultStyle, ...action.patch };
      const defaultStyle = Object.fromEntries(Object.entries(merged).filter(([, value]) => value !== undefined));
      return commit(state, { ...state.template, defaultStyle: Object.keys(defaultStyle).length > 0 ? defaultStyle : undefined }, action.editKey ?? null);
    }

    case "setName":
      return commit(state, { ...state.template, name: action.name }, "name");

    case "setSampleData":
      return commit(state, { ...state.template, sampleData: action.data }, "sampleData");

    case "undo": {
      const previous = state.past.at(-1);
      if (!previous) return state;
      const selected = findElement(previous, state.selectedId) ? state.selectedId : null;
      return { ...state, template: previous, past: state.past.slice(0, -1), future: [state.template, ...state.future], selectedId: selected, lastEditKey: null };
    }

    case "redo": {
      const [next, ...rest] = state.future;
      if (!next) return state;
      const selected = findElement(next, state.selectedId) ? state.selectedId : null;
      return { ...state, template: next, past: [...state.past, state.template], future: rest, selectedId: selected, lastEditKey: null };
    }
  }
}

/** The document a new template starts from: an empty A4 page and some sample data to bind to. */
export function starterTemplate(key: string, name: string): ReportTemplate {
  const page: Page = { size: "A4", orientation: "portrait", margins: { top: 15, right: 12, bottom: 15, left: 12 } };
  return {
    schemaVersion: "1.0",
    key,
    name,
    page,
    sampleData: {
      company: { name: "Example Company Ltd", address: "12 Sample Avenue, Example City" },
      employee: { name: "Example Employee", id: "E-1001", department: "Engineering" },
      period: "December 2026",
      issuedOn: "2026-12-24",
      amount: 50000,
      items: [
        { description: "Basic salary", amount: 40000 },
        { description: "House rent", amount: 8000 },
        { description: "Medical allowance", amount: 2000 },
      ],
    },
    bands: [{ id: "body", type: "body", height: printableArea(page).height, elements: [] }],
  };
}

export function slugify(name: string): string {
  return name
    .toLowerCase()
    .normalize("NFKD")
    .replace(/[^a-z0-9]+/g, "-")
    .replace(/^-+|-+$/g, "")
    .slice(0, 100);
}
