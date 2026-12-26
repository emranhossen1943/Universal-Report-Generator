"use client";

import { useCallback, useEffect, useRef, useState, type CSSProperties, type Dispatch, type PointerEvent as ReactPointerEvent } from "react";
import { assetUrl } from "@/lib/api";
import { BAND_NAMES, MIN_BAND_HEIGHT, bandLayout, maxBandHeight, type BandSlot, type RepeatingBand } from "@/lib/bands";
import { declarationsToStyle, elementClasses, elementDeclarations } from "@/lib/elementCss";
import { findElement, type Action, type EditorState } from "@/lib/editorState";
import { resolvePath, resolveText } from "@/lib/fields";
import { PX_PER_MM, clamp, pageSize, printableArea, snap, tidy } from "@/lib/geometry";
import { applyGesture, boxOf, handlesFor, isPlaced, patchFromBox, type Box, type Handle, type PlacedElement } from "@/lib/gestures";
import { bodyFont, designBottom, designHeight, headerFont, headerHeight, rowHeight, tableClasses, tableDeclarations } from "@/lib/tableCss";
import { buildTablePlan, designTablePlan, headerAligns, rowClass } from "@/lib/tablePlan";
import type { Band, Element, ImageElement, LineElement, ReportTemplate, TableElement } from "@/lib/types/template";
import styles from "./designer.module.css";

/** Desk visible around the page, in pixels. Wide enough for the band names beside the page. */
export const PAGE_PAD = 56;

type Gesture = {
  element: PlacedElement;
  handle: Handle;
  startX: number;
  startY: number;
  origin: Box;
  /** Top of the band the gesture started in, in mm from the top of the printable area. */
  originTop: number;
  /** The band the element is in now. A move can carry it into another band. */
  bandId: string;
  active: boolean;
};

/** A header or footer being resized by dragging its boundary. */
type BandGesture = { type: RepeatingBand; startY: number; originHeight: number; base: ReportTemplate; active: boolean };

type Props = {
  state: EditorState;
  dispatch: Dispatch<Action>;
  zoom: number;
  showSample: boolean;
  /** The band a palette item is being dragged over, if any. */
  dropBandId: string | null;
  /** Pointer position in mm from the printable origin, or null when it leaves the stage. */
  onPointer: (position: { x: number; y: number } | null) => void;
  onViewport: (size: { width: number; height: number }) => void;
  onEditText: () => void;
};

export function Canvas({ state, dispatch, zoom, showSample, dropBandId, onPointer, onViewport, onEditText }: Props) {
  const { template } = state;
  const page = pageSize(template.page);
  const area = printableArea(template.page);
  const margins = template.page.margins;
  const scale = PX_PER_MM * zoom;
  const pageWidth = page.width * scale;
  const pageHeight = page.height * scale;

  const scroller = useRef<HTMLDivElement>(null);
  const sheet = useRef<HTMLDivElement>(null);
  const printable = useRef<HTMLDivElement>(null);
  const topRuler = useRef<HTMLDivElement>(null);
  const leftRuler = useRef<HTMLDivElement>(null);
  const topMarker = useRef<HTMLDivElement>(null);
  const leftMarker = useRef<HTMLDivElement>(null);
  const gesture = useRef<Gesture | null>(null);
  const bandGesture = useRef<BandGesture | null>(null);
  const [viewport, setViewport] = useState({ width: 0, height: 0 });

  useEffect(() => {
    const node = scroller.current;
    if (!node) return;
    const observer = new ResizeObserver(() => {
      const size = { width: node.clientWidth, height: node.clientHeight };
      setViewport(size);
      onViewport(size);
    });
    observer.observe(node);
    return () => observer.disconnect();
  }, [onViewport]);

  // The page sits in the middle of the desk when there is room, and at a fixed inset when there is not.
  const offsetX = Math.max(PAGE_PAD, Math.round((viewport.width - pageWidth) / 2));
  const offsetY = PAGE_PAD;
  const innerWidth = Math.max(viewport.width, pageWidth + 2 * PAGE_PAD);
  const innerHeight = Math.max(viewport.height, pageHeight + 2 * PAGE_PAD);

  // Header at the top, footer at the bottom, body between: the design page looks like every printed page.
  const layout = bandLayout(template);
  const slotOf = (bandId: string) => layout.find((slot) => slot.band.id === bandId);
  const repeating = layout.filter((slot) => slot.band.type !== "body");
  const templateIsEmpty = template.bands.every((band) => band.elements.length === 0);

  // A table is as tall as its rows make it, which only the browser knows. Each table reports its height here,
  // and what lies below a table on the design page is moved down by what the table grew, as it will be in the PDF.
  const [tableHeights, setTableHeights] = useState<Record<string, number>>({});
  const reportTableHeight = useCallback((id: string, height: number) => {
    setTableHeights((current) => (Math.abs((current[id] ?? -1) - height) < 0.01 ? current : { ...current, [id]: height }));
  }, []);
  const tableIn = (band: Band) => band.elements.find((element): element is TableElement => element.type === "table");
  /** How far an element is moved down on the canvas because the table above it has grown. */
  const pushOf = (band: Band, element: Element) => {
    const table = tableIn(band);
    if (!table || element.type === "table" || element.y < designBottom(table)) return 0;
    return (tableHeights[table.id] ?? designHeight(table)) - designHeight(table);
  };

  const selected = findElement(template, state.selectedId);
  const selectedElement = selected && isPlaced(selected.element) ? selected.element : null;
  const selectedBox = selectedElement
    ? selectedElement.type === "table"
      ? { ...boxOf(selectedElement), height: tableHeights[selectedElement.id] ?? designHeight(selectedElement) }
      : boxOf(selectedElement)
    : null;
  const selection =
    selected && selectedBox ? { ...selectedBox, y: (slotOf(selected.band.id)?.top ?? 0) + selectedBox.y + pushOf(selected.band, selected.element) } : null;

  // ------------------------------------------------------------------ move and resize

  function begin(event: ReactPointerEvent<HTMLElement>, element: PlacedElement, slot: BandSlot, handle: Handle) {
    if (event.button !== 0) return;
    event.stopPropagation();
    dispatch({ type: "select", id: element.id });
    // The sheet takes the pointer, not the element: an element that changes band is drawn afresh and would let go of it.
    sheet.current?.setPointerCapture(event.pointerId);
    gesture.current = {
      element,
      handle,
      startX: event.clientX,
      startY: event.clientY,
      origin: boxOf(element),
      originTop: slot.top,
      bandId: slot.band.id,
      active: false,
    };
  }

  function move(event: ReactPointerEvent<HTMLElement>) {
    const current = gesture.current;
    if (!current) return;
    if (event.buttons === 0) return end(); // the button came up somewhere this sheet did not see
    const dxPx = event.clientX - current.startX;
    const dyPx = event.clientY - current.startY;
    if (!current.active) {
      if (Math.abs(dxPx) < 3 && Math.abs(dyPx) < 3) return; // a click, not a drag
      current.active = true;
      dispatch({ type: "gestureStart" });
    }
    const dx = dxPx / scale;
    const dy = dyPx / scale;
    // Hold Alt to place freely, without snapping to the half-millimetre grid.
    const round = event.altKey ? tidy : snap;

    let slot = slotOf(current.bandId);
    if (!slot) return end();
    let origin = current.origin;
    if (current.handle === "move") {
      // Dragged across a boundary, the element goes into the band its middle is over, if it fits there.
      const middle = current.originTop + current.origin.y + dy + current.origin.height / 2;
      const over = layout.find((candidate) => middle >= candidate.top && middle < candidate.top + candidate.height);
      // A table stays in the body: a header or footer cannot grow.
      const allowed = current.element.type !== "table" || over?.band.type === "body";
      if (over && allowed && over.height >= current.origin.height) slot = over;
      current.bandId = slot.band.id;
      origin = { ...current.origin, y: current.originTop + current.origin.y - slot.top };
    }
    const box = applyGesture(origin, current.handle, dx, dy, { width: area.width, height: slot.height }, round);
    dispatch({ type: "updateElement", id: current.element.id, bandId: slot.band.id, patch: patchFromBox(current.element, box), transient: true });
  }

  function end() {
    gesture.current = null;
  }

  // ------------------------------------------------------------------ resizing the header and the footer

  function beginBand(event: ReactPointerEvent<HTMLElement>, slot: BandSlot) {
    if (event.button !== 0 || slot.band.type === "body") return;
    event.stopPropagation();
    event.currentTarget.setPointerCapture(event.pointerId);
    bandGesture.current = { type: slot.band.type, startY: event.clientY, originHeight: slot.height, base: template, active: false };
  }

  function moveBand(event: ReactPointerEvent<HTMLElement>) {
    const current = bandGesture.current;
    if (!current) return;
    const dy = (event.clientY - current.startY) / scale;
    if (!current.active) {
      if (Math.abs(event.clientY - current.startY) < 3) return;
      current.active = true;
      dispatch({ type: "gestureStart" });
    }
    // The header grows downwards, the footer upwards.
    const wanted = current.originHeight + (current.type === "pageHeader" ? dy : -dy);
    const height = clamp(event.altKey ? tidy(wanted) : snap(wanted), MIN_BAND_HEIGHT, maxBandHeight(current.base, current.type));
    dispatch({ type: "setBand", band: current.type, height, base: current.base, transient: true });
  }

  function endBand() {
    bandGesture.current = null;
  }

  // ------------------------------------------------------------------ pointer readout and ruler markers

  function track(event: ReactPointerEvent<HTMLDivElement>) {
    const origin = printable.current?.getBoundingClientRect();
    if (!origin) return;
    onPointer({ x: (event.clientX - origin.left) / scale, y: (event.clientY - origin.top) / scale });
    const top = topRuler.current?.getBoundingClientRect();
    const left = leftRuler.current?.getBoundingClientRect();
    if (top && topMarker.current) {
      topMarker.current.style.display = "block";
      topMarker.current.style.left = `${event.clientX - top.left}px`;
    }
    if (left && leftMarker.current) {
      leftMarker.current.style.display = "block";
      leftMarker.current.style.top = `${event.clientY - left.top}px`;
    }
  }

  function untrack() {
    onPointer(null);
    if (topMarker.current) topMarker.current.style.display = "none";
    if (leftMarker.current) leftMarker.current.style.display = "none";
  }

  const [scroll, setScroll] = useState({ left: 0, top: 0 });

  return (
    <div className={styles.stageFrame}>
      <div className={styles.rulerCorner} />
      <div className={styles.rulerTop} ref={topRuler} aria-hidden="true">
        <Ruler
          axis="x"
          length={innerWidth}
          origin={offsetX + margins.left * scale}
          scale={scale}
          from={-margins.left}
          to={page.width - margins.left}
          printable={area.width}
          extent={selection ? [selection.x, selection.x + selection.width] : null}
          shift={-scroll.left}
        />
        <div className={styles.rulerPointer} ref={topMarker} style={{ display: "none" }} />
      </div>
      <div className={styles.rulerLeft} ref={leftRuler} aria-hidden="true">
        <Ruler
          axis="y"
          length={innerHeight}
          origin={offsetY + margins.top * scale}
          scale={scale}
          from={-margins.top}
          to={page.height - margins.top}
          printable={area.height}
          extent={selection ? [selection.y, selection.y + selection.height] : null}
          shift={-scroll.top}
        />
        <div className={styles.rulerPointer} ref={leftMarker} style={{ display: "none" }} />
      </div>

      <div
        className={styles.scroller}
        ref={scroller}
        onScroll={(event) => setScroll({ left: event.currentTarget.scrollLeft, top: event.currentTarget.scrollTop })}
        onPointerMove={track}
        onPointerLeave={untrack}
        onPointerDown={() => dispatch({ type: "select", id: null })}
      >
        <div className={styles.stageInner} style={{ width: innerWidth, height: innerHeight }}>
          <div className={styles.pageSlot} style={{ left: offsetX, top: offsetY, width: pageWidth, height: pageHeight }}>
            {/* The names of the repeating bands stand on the desk beside the page, level with the band. */}
            {repeating.map((slot) => (
              <div key={slot.band.id} className={styles.bandName} style={{ top: (margins.top + slot.top) * scale, height: slot.height * scale }}>
                {BAND_NAMES[slot.band.type]}
              </div>
            ))}

            <div
              className={styles.page}
              ref={sheet}
              style={{ width: `${page.width}mm`, height: `${page.height}mm`, transform: `scale(${zoom})`, "--zoom": zoom } as CSSProperties}
              onPointerMove={move}
              onPointerUp={end}
              onPointerCancel={end}
            >
              <div
                className={styles.printable}
                ref={printable}
                style={{ left: `${margins.left}mm`, top: `${margins.top}mm`, width: `${area.width}mm`, height: `${area.height}mm` }}
              >
                {layout.map((slot) => {
                  const { band } = slot;
                  const repeats = band.type !== "body";
                  return (
                    <div
                      key={band.id}
                      data-band-id={band.id}
                      className={`ur-band ${styles.band} ${repeats ? styles.bandRepeats : ""} ${dropBandId === band.id ? styles.bandDropTarget : ""}`}
                      style={repeats ? { top: `${slot.top}mm`, height: `${slot.height}mm` } : { top: `${slot.top}mm`, minHeight: `${slot.height}mm` }}
                    >
                      {band.elements.length === 0 &&
                        (repeats ? (
                          <div className={styles.bandHint}>{BAND_NAMES[band.type]}, printed on every page</div>
                        ) : (
                          templateIsEmpty && <div className={styles.emptyHint}>Drag Text or a data field onto the page</div>
                        ))}

                      {band.elements.map((element) => {
                        if (!isPlaced(element)) return null;
                        const onPointerDown = (event: ReactPointerEvent<HTMLElement>) => begin(event, element, slot, "move");
                        if (element.type === "table") {
                          return (
                            <TableBox
                              key={element.id}
                              table={element}
                              template={template}
                              showSample={showSample}
                              className={styles.element}
                              onPointerDown={onPointerDown}
                              onHeight={reportTableHeight}
                            />
                          );
                        }
                        const push = pushOf(band, element);
                        // Classes and inline style come from the mapping the engine also uses, so the canvas matches the PDF.
                        const shared = {
                          "data-element-id": element.id,
                          className: `${elementClasses(element, template)} ${styles.element}`,
                          style: { ...declarationsToStyle(elementDeclarations(element, template)), ...(push ? { transform: `translateY(${push}mm)` } : {}) },
                          onPointerDown,
                        };
                        if (element.type === "text") {
                          return (
                            <div key={element.id} {...shared} onDoubleClick={onEditText}>
                              {/* The design page stands for page 1 of 1. Page numbers print only in the header and footer. */}
                              {showSample
                                ? resolveText(element.text, template.sampleData, repeats ? { page: 1, pages: 1 } : undefined, element.format)
                                : element.text}
                            </div>
                          );
                        }
                        if (element.type === "image") return <ImageBox key={element.id} element={element} template={template} shared={shared} />;
                        if (element.type === "rectangle") return <div key={element.id} {...shared} />;
                        return (
                          <div key={element.id}>
                            <div {...shared} />
                            {/* A line is too thin to grab, so a wider invisible strip around it takes the pointer. */}
                            <div
                              className={styles.lineHit}
                              style={{ ...lineHitArea(element), ...(push ? { transform: `translateY(${push}mm)` } : {}) }}
                              onPointerDown={shared.onPointerDown}
                            />
                          </div>
                        );
                      })}
                    </div>
                  );
                })}

                {/* Where the header ends and the footer begins. Dragging a boundary resizes its band. */}
                {repeating.map((slot) => (
                  <div
                    key={slot.band.id}
                    className={styles.bandEdge}
                    style={{
                      top: `${slot.band.type === "pageHeader" ? slot.height : slot.top}mm`,
                      left: `${-margins.left}mm`,
                      width: `${page.width}mm`,
                    }}
                    title={`Drag to make the ${BAND_NAMES[slot.band.type].toLowerCase()} taller or shorter`}
                    onPointerDown={(event) => beginBand(event, slot)}
                    onPointerMove={moveBand}
                    onPointerUp={endBand}
                    onPointerCancel={endBand}
                  />
                ))}

                {selected && selectedElement && selection && (
                  <div
                    className={styles.selection}
                    style={{ left: `${selection.x}mm`, top: `${selection.y}mm`, width: `${selection.width}mm`, height: `${selection.height}mm` }}
                  >
                    {handlesFor(selectedElement).map((handle) => (
                      <div
                        key={handle}
                        data-handle={handle}
                        className={styles.handle}
                        style={handlePosition(handle)}
                        onPointerDown={(event) => {
                          const slot = slotOf(selected.band.id);
                          if (slot) begin(event, selectedElement, slot, handle);
                        }}
                      />
                    ))}
                  </div>
                )}
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}

/** The most rows a table shows on the canvas. The PDF prints them all. */
const CANVAS_ROWS = 60;

/**
 * A table on the page, built like the engine builds it: the same plan, the same classes, the same column widths
 * and row heights. With field names showing, it has its header, a heading for each group, and one row holding each
 * column's text. With sample data showing, it is the table the PDF will print. It tells the canvas how tall it turned out.
 */
function TableBox({
  table,
  template,
  showSample,
  className,
  onPointerDown,
  onHeight,
}: {
  table: TableElement;
  template: ReportTemplate;
  showSample: boolean;
  className: string;
  onPointerDown: (event: ReactPointerEvent<HTMLElement>) => void;
  onHeight: (id: string, height: number) => void;
}) {
  const node = useRef<HTMLTableElement>(null);
  const id = table.id;
  useEffect(() => {
    const element = node.current;
    if (!element) return;
    // Layout sizes are in CSS pixels before the page is scaled, so the zoom does not come into it.
    const observer = new ResizeObserver(([entry]) => onHeight(id, (entry.borderBoxSize?.[0]?.blockSize ?? entry.contentRect.height) / PX_PER_MM));
    observer.observe(element);
    return () => observer.disconnect();
  }, [id, onHeight]);

  // With sample data the plan is the real one. When the sample has nothing to make columns from, the design plan stands in.
  const bound = showSample ? buildTablePlan(table, template.sampleData) : null;
  const plan = bound && bound.columns.length > 0 ? bound : designTablePlan(table);
  return (
    <table
      ref={node}
      data-element-id={id}
      className={`${tableClasses(table)} ${className}`}
      style={{ position: "absolute", left: `${table.x}mm`, top: `${table.y}mm`, ...declarationsToStyle(tableDeclarations(table)) }}
      onPointerDown={onPointerDown}
    >
      <colgroup>
        {plan.columns.map((column) => (
          <col key={column.id} style={{ width: `${column.width}mm` }} />
        ))}
      </colgroup>
      <thead style={declarationsToStyle(headerFont(table, template))}>
        {plan.header.map((row, rowIndex) => {
          const aligns = headerAligns(plan, rowIndex);
          return (
            <tr key={rowIndex} style={{ height: `${headerHeight(table)}mm` }}>
              {row.map((cell, index) => (
                <th key={index} colSpan={cell.colSpan} rowSpan={cell.rowSpan} style={{ textAlign: aligns[index] as CSSProperties["textAlign"] }}>
                  {cell.text}
                </th>
              ))}
            </tr>
          );
        })}
      </thead>
      <tbody style={declarationsToStyle(bodyFont(table, template))}>
        {plan.rows.slice(0, CANVAS_ROWS).map((row, rowIndex) => {
          let column = 0;
          return (
            <tr key={rowIndex} className={rowClass(row) || undefined} style={{ height: `${rowHeight(table)}mm` }}>
              {row.cells.map((cell, index) => {
                // A cell over several columns is a heading or a label, and starts at the left.
                const align = (cell.colSpan ?? 1) > 1 ? "left" : (plan.columns[column]?.align ?? "left");
                column += cell.colSpan ?? 1;
                return (
                  <td key={index} colSpan={cell.colSpan} style={{ textAlign: align as CSSProperties["textAlign"] }}>
                    {cell.text}
                  </td>
                );
              })}
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

type SharedProps = {
  "data-element-id": string;
  className: string;
  style: CSSProperties;
  onPointerDown: (event: ReactPointerEvent<HTMLElement>) => void;
};

/**
 * An image on the page. A library image loads from the API; an image from the data shows the sample value when it is
 * an inline picture. When there is nothing to show, a labelled frame stands in so the element can still be seen and moved.
 */
function ImageBox({ element, template, shared }: { element: ImageElement; template: ReportTemplate; shared: SharedProps }) {
  const fromLibrary = element.source.kind === "asset";
  const sample = fromLibrary ? "" : resolvePath(template.sampleData, element.source.value);
  const src = fromLibrary ? assetUrl(element.source.value) : /^data:image\/(png|jpeg);base64,/.test(sample) ? sample : null;
  // Remembers which address failed, so choosing another image tries again.
  const [failed, setFailed] = useState<string | null>(null);

  if (src && failed !== src) {
    // eslint-disable-next-line @next/next/no-img-element -- must be a plain img, exactly as the engine emits it
    return <img {...shared} src={src} alt="" draggable={false} onError={() => setFailed(src)} />;
  }
  return (
    <div {...shared} className={`${shared.className} ${styles.imagePlaceholder}`}>
      {fromLibrary ? `Not in the library: ${element.source.value}` : `Image from ${element.source.value}`}
    </div>
  );
}

/** A strip 3 mm wide centred on the line. */
function lineHitArea(line: LineElement): CSSProperties {
  return line.direction === "vertical"
    ? { left: `${line.x - 1.5}mm`, top: `${line.y}mm`, width: "3mm", height: `${line.length}mm` }
    : { left: `${line.x}mm`, top: `${line.y - 1.5}mm`, width: `${line.length}mm`, height: "3mm" };
}

function handlePosition(handle: Exclude<Handle, "move">): CSSProperties {
  return {
    left: handle.includes("w") ? "0%" : handle.includes("e") ? "100%" : "50%",
    top: handle.includes("n") ? "0%" : handle.includes("s") ? "100%" : "50%",
    cursor: `${handle}-resize`,
  };
}

// ---------------------------------------------------------------------- ruler

const RULER_SIZE = 22;

type RulerProps = {
  axis: "x" | "y";
  /** Length of the ruler in pixels. */
  length: number;
  /** Pixel position of zero: the edge of the printable area, where element coordinates start. */
  origin: number;
  /** Pixels per millimetre at the current zoom. */
  scale: number;
  from: number;
  to: number;
  printable: number;
  /** Start and end of the selected element in mm, drawn on the ruler. */
  extent: [number, number] | null;
  /** Scroll offset, so the ruler follows the page. */
  shift: number;
};

/**
 * A millimetre ruler whose zero is the printable origin, so its numbers match the X and Y fields in the inspector.
 * The margins are shaded, and the selected element's extent is marked.
 */
function Ruler({ axis, length, origin, scale, from, to, printable, extent, shift }: RulerProps) {
  const horizontal = axis === "x";
  const minorStep = scale >= 3 ? 1 : 5;
  const labelStep = scale * 10 >= 34 ? 10 : scale * 20 >= 34 ? 20 : 50;
  const at = (mm: number) => Math.round(origin + mm * scale) + 0.5;

  const ticks = [];
  for (let mm = Math.ceil(from / minorStep) * minorStep; mm <= to; mm += minorStep) {
    const size = mm % 10 === 0 ? 10 : mm % 5 === 0 ? 6 : 3;
    const p = at(mm);
    ticks.push(
      horizontal ? (
        <line key={mm} className={styles.rulerTick} x1={p} x2={p} y1={RULER_SIZE - size} y2={RULER_SIZE} />
      ) : (
        <line key={mm} className={styles.rulerTick} y1={p} y2={p} x1={RULER_SIZE - size} x2={RULER_SIZE} />
      ),
    );
  }

  const labels = [];
  for (let mm = 0; mm <= to; mm += labelStep) {
    const p = at(mm);
    labels.push(
      horizontal ? (
        <text key={mm} className={styles.rulerLabel} x={p + 3} y={10}>
          {mm}
        </text>
      ) : (
        <text key={mm} className={styles.rulerLabel} x={10} y={p - 3} transform={`rotate(-90 10 ${p - 3})`} textAnchor="end">
          {mm}
        </text>
      ),
    );
  }

  const band = (start: number, end: number, className: string, key: string) =>
    horizontal ? (
      <rect key={key} className={className} x={at(start)} width={Math.max(0, (end - start) * scale)} y={0} height={RULER_SIZE} />
    ) : (
      <rect key={key} className={className} y={at(start)} height={Math.max(0, (end - start) * scale)} x={0} width={RULER_SIZE} />
    );

  const edge = (mm: number, key: string) => {
    const p = at(mm);
    return horizontal ? (
      <line key={key} className={styles.rulerEdge} x1={p} x2={p} y1={0} y2={RULER_SIZE} />
    ) : (
      <line key={key} className={styles.rulerEdge} y1={p} y2={p} x1={0} x2={RULER_SIZE} />
    );
  };

  return (
    <svg
      width={horizontal ? length : RULER_SIZE}
      height={horizontal ? RULER_SIZE : length}
      style={{ transform: horizontal ? `translateX(${shift}px)` : `translateY(${shift}px)` }}
    >
      {band(from, 0, styles.rulerMargin, "before")}
      {band(printable, to, styles.rulerMargin, "after")}
      {extent && band(extent[0], extent[1], styles.rulerExtent, "extent")}
      {ticks}
      {labels}
      {extent && edge(extent[0], "start")}
      {extent && edge(extent[1], "end")}
    </svg>
  );
}
