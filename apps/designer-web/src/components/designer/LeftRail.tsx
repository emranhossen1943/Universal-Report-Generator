"use client";

import { useRef, type Dispatch, type PointerEvent as ReactPointerEvent } from "react";
import { assetUrl, type AssetInfo } from "@/lib/api";
import { BAND_NAMES, PAGE_NUMBER_SIZE, PAGE_NUMBER_TEXT } from "@/lib/bands";
import { findElement, newLibraryImage, newLine, newRectangle, newText, type Action, type EditorState, type NewElement } from "@/lib/editorState";
import { fieldTree, listPaths, rowsAt, type FieldNode } from "@/lib/fields";
import { printableArea } from "@/lib/geometry";
import { tableFor } from "@/lib/tableCss";
import type { Element } from "@/lib/types/template";
import styles from "./designer.module.css";

/** Something being carried from the rail to the page. A page number can only land in the header or the footer. */
export type Carry = { label: string; element: NewElement; pageNumber?: boolean };

const PAGE_NUMBER: Carry = {
  label: "Page number",
  element: { type: "text", x: 0, y: 0, ...PAGE_NUMBER_SIZE, text: PAGE_NUMBER_TEXT, style: { align: "right" } },
  pageNumber: true,
};

type Props = {
  state: EditorState;
  dispatch: Dispatch<Action>;
  /** The tenant's image library, or null while it loads. */
  assets: AssetInfo[] | null;
  assetProblem: string | null;
  uploading: boolean;
  onUpload: (file: File) => void;
  /** Starts carrying an item with the pointer. Releasing it over the page places it. */
  onCarry: (event: ReactPointerEvent<HTMLElement>, item: Carry) => void;
  /** Places an item without dragging, for keyboard users. */
  onPlace: (item: Carry) => void;
  onEditData: () => void;
};

export function LeftRail({ state, dispatch, assets, assetProblem, uploading, onUpload, onCarry, onPlace, onEditData }: Props) {
  const { sampleData } = state.template;
  const fields = fieldTree(sampleData);
  // A table is made for a list in the data: one column for each value in the list's first row.
  const pageWidth = printableArea(state.template.page).width;
  const tableOf = (path: string): Carry => ({ label: `Table of ${path}`, element: tableFor(path, rowsAt(sampleData, path)[0], pageWidth) });
  const firstList = listPaths(sampleData)[0];
  const { bands } = state.template;
  const elementCount = bands.reduce((count, band) => count + band.elements.length, 0);
  // Layers are stacked within a band, so "forward" and "back" stop at the band's own top and bottom.
  const selected = findElement(state.template, state.selectedId);
  const fileInput = useRef<HTMLInputElement>(null);

  return (
    <aside className={styles.rail} aria-label="Elements and data">
      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Add</h2>
        <div className={styles.palette}>
          <CarryButton className={styles.paletteItem} item={{ label: "Text", element: newText("Text") }} onCarry={onCarry} onPlace={onPlace}>
            <Glyph type="text" />
            Text
          </CarryButton>
          <CarryButton className={styles.paletteItem} item={{ label: "Line", element: newLine() }} onCarry={onCarry} onPlace={onPlace}>
            <Glyph type="line" />
            Line
          </CarryButton>
          <CarryButton className={styles.paletteItem} item={{ label: "Rectangle", element: newRectangle() }} onCarry={onCarry} onPlace={onPlace}>
            <Glyph type="rectangle" />
            Rectangle
          </CarryButton>
          <CarryButton className={styles.paletteItem} item={tableOf(firstList ?? "items")} onCarry={onCarry} onPlace={onPlace}>
            <Glyph type="table" />
            Table
          </CarryButton>
          <CarryButton className={styles.paletteItem} item={PAGE_NUMBER} onCarry={onCarry} onPlace={onPlace}>
            <Glyph type="pageNumber" />
            Page number
          </CarryButton>
        </div>
        <p className={styles.sectionHint}>
          Drag onto the page, or press Enter to place it. A rectangle goes behind what is already there. A page number goes in the header or the footer.
          {firstList ? ` A table starts with the rows of ${firstList}.` : " A table needs a list in the sample data."}
        </p>
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Images</h2>
        {assets === null ? (
          <p className={styles.sectionHint}>Loading images…</p>
        ) : assets.length === 0 ? (
          <p className={styles.sectionHint}>No images yet. Upload a logo, a stamp or a signature to place it on the page.</p>
        ) : (
          assets.map((asset) => (
            <CarryButton
              key={asset.key}
              className={styles.assetRow}
              item={{ label: asset.key, element: newLibraryImage(asset.key, asset.width, asset.height) }}
              onCarry={onCarry}
              onPlace={onPlace}
              title={`${asset.fileName}, ${asset.width} × ${asset.height} px`}
            >
              {/* eslint-disable-next-line @next/next/no-img-element -- a library image served by the reporting API */}
              <img className={styles.thumb} src={assetUrl(asset.key)} alt="" draggable={false} />
              <span className={styles.layerText}>{asset.key}</span>
            </CarryButton>
          ))
        )}
        <input
          ref={fileInput}
          type="file"
          accept="image/png,image/jpeg"
          className={styles.fileInput}
          aria-label="Image file to upload"
          tabIndex={-1}
          onChange={(event) => {
            const file = event.target.files?.[0];
            if (file) onUpload(file);
            event.target.value = ""; // so the same file can be chosen again after a failure
          }}
        />
        <button className="btn" style={{ marginTop: 10 }} disabled={uploading} onClick={() => fileInput.current?.click()}>
          {uploading ? "Uploading…" : "Upload image"}
        </button>
        {assetProblem ? (
          <p className={styles.railProblem} role="alert">
            {assetProblem}
          </p>
        ) : (
          <p className={styles.sectionHint}>PNG or JPEG, up to 2 MB. An uploaded image is never replaced, so published reports keep printing the same.</p>
        )}
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Data fields</h2>
        {fields.length === 0 ? (
          <p className={styles.sectionHint}>No sample data yet. Add some to drag fields onto the page.</p>
        ) : (
          <FieldList nodes={fields} tableOf={tableOf} onCarry={onCarry} onPlace={onPlace} />
        )}
        <button className="btn" style={{ marginTop: 10 }} onClick={onEditData}>
          Edit sample data
        </button>
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Layers</h2>
        {elementCount === 0 && <p className={styles.sectionHint}>Elements you add are listed here, front-most first.</p>}
        {bands.map((band) => (
          <div key={band.id}>
            {/* With a header or footer, the list says which band each element is in. */}
            {bands.length > 1 && (
              <div className={styles.fieldGroup}>
                {BAND_NAMES[band.type]}
                {band.elements.length === 0 && <span className={styles.layerEmpty}> (empty)</span>}
              </div>
            )}
            {[...band.elements].reverse().map((element) => {
              const label = layerLabel(element);
              return (
                <button
                  key={element.id}
                  className={styles.layerRow}
                  aria-current={element.id === state.selectedId}
                  onClick={() => dispatch({ type: "select", id: element.id })}
                >
                  <Glyph type={element.type} />
                  <span className={`${styles.layerText} ${label.quiet ? styles.layerEmpty : ""}`}>{label.text}</span>
                </button>
              );
            })}
          </div>
        ))}
        {selected && (
          <div className={styles.layerActions}>
            <button
              className="btn"
              disabled={selected.index === selected.band.elements.length - 1}
              onClick={() => dispatch({ type: "moveLayer", id: selected.element.id, direction: "forward" })}
            >
              Bring forward
            </button>
            <button
              className="btn"
              disabled={selected.index === 0}
              onClick={() => dispatch({ type: "moveLayer", id: selected.element.id, direction: "backward" })}
            >
              Send back
            </button>
          </div>
        )}
      </section>
    </aside>
  );
}

/** How an element is named in the layer list and in messages. */
export function layerLabel(element: Element): { text: string; quiet: boolean } {
  switch (element.type) {
    case "text":
      return element.text.trim() ? { text: element.text, quiet: false } : { text: "Empty text", quiet: true };
    case "image":
      return { text: element.source.kind === "asset" ? element.source.value : `Image from ${element.source.value}`, quiet: false };
    case "line":
      return { text: element.direction === "vertical" ? "Vertical line" : "Horizontal line", quiet: false };
    case "rectangle":
      return { text: element.fill ? "Filled rectangle" : "Rectangle", quiet: false };
    case "table":
      return { text: `Table of ${element.data}`, quiet: false };
    default:
      return { text: "Element", quiet: true };
  }
}

function Glyph({ type }: { type: Element["type"] | "pageNumber" }) {
  return (
    <svg className={styles.glyph} width="18" height="18" viewBox="0 0 18 18" fill="none" aria-hidden="true">
      <rect x="0.75" y="0.75" width="16.5" height="16.5" rx="2" stroke="currentColor" strokeWidth="1.2" />
      {type === "text" && <path d="M5.5 5.5h7M9 5.5v7.5" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" />}
      {type === "line" && <path d="M4 9h10" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" />}
      {type === "rectangle" && <rect x="4.5" y="5.5" width="9" height="7" stroke="currentColor" strokeWidth="1.3" />}
      {type === "table" && <path d="M4 6.2h10M4 9h10M4 11.8h10M7.4 4v10" stroke="currentColor" strokeWidth="1.2" strokeLinecap="round" />}
      {type === "pageNumber" && <path d="M7.4 4.8 6.2 13.2M11.8 4.8l-1.2 8.4M4.8 7.4h8.6M4.6 10.6h8.6" stroke="currentColor" strokeWidth="1.3" strokeLinecap="round" />}
      {type === "image" && (
        <>
          <circle cx="6.3" cy="6.5" r="1.3" fill="currentColor" />
          <path d="m3.5 13.5 3.6-3.8 2.4 2.3 2-1.9 3 3.4" stroke="currentColor" strokeWidth="1.2" strokeLinejoin="round" />
        </>
      )}
    </svg>
  );
}

function FieldList({ nodes, tableOf, onCarry, onPlace }: { nodes: FieldNode[]; tableOf: (path: string) => Carry } & Pick<Props, "onCarry" | "onPlace">) {
  return (
    <>
      {nodes.map((node) =>
        node.kind === "value" ? (
          <CarryButton
            key={node.path}
            className={styles.fieldRow}
            item={{ label: node.path, element: newText(`{{${node.path}}}`) }}
            onCarry={onCarry}
            onPlace={onPlace}
            title={`{{${node.path}}}`}
          >
            <span className={styles.fieldName}>{node.label}</span>
            <span className={styles.fieldSample}>{node.sample}</span>
          </CarryButton>
        ) : (
          <div key={node.path}>
            {node.kind === "list" ? (
              // A list is carried to the page as a whole: it becomes a table with a column for each of its fields.
              <CarryButton className={`${styles.fieldRow} ${styles.listRow}`} item={tableOf(node.path)} onCarry={onCarry} onPlace={onPlace} title={`Drag onto the page for a table of ${node.path}`}>
                <span className={styles.fieldName}>{node.label}</span>
                <span className={styles.fieldSample}>list, drag for a table</span>
              </CarryButton>
            ) : (
              <div className={styles.fieldGroup}>{node.label}</div>
            )}
            <div className={styles.fieldChildren}>
              <FieldList nodes={node.children} tableOf={tableOf} onCarry={onCarry} onPlace={onPlace} />
            </div>
          </div>
        ),
      )}
    </>
  );
}

function CarryButton({
  item,
  onCarry,
  onPlace,
  className,
  title,
  children,
}: { item: Carry; className: string; title?: string; children: React.ReactNode } & Pick<Props, "onCarry" | "onPlace">) {
  return (
    <button
      type="button"
      className={className}
      title={title}
      onPointerDown={(event) => onCarry(event, item)}
      onKeyDown={(event) => {
        if (event.key === "Enter" || event.key === " ") {
          event.preventDefault();
          onPlace(item);
        }
      }}
    >
      {children}
    </button>
  );
}
