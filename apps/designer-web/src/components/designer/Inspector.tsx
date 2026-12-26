"use client";

import { useState, type Dispatch, type RefObject } from "react";
import type { AssetInfo, FontInfo } from "@/lib/api";
import { BAND_NAMES, DEFAULT_BAND_HEIGHT, MIN_BAND_HEIGHT, bandOfType, hasPageNumbers, maxBandHeight, type RepeatingBand } from "@/lib/bands";
import { DEFAULT_STROKE, FALLBACK_STYLE, resolveStyle } from "@/lib/elementCss";
import { findElement, type Action, type EditorState } from "@/lib/editorState";
import { fieldPaths, fieldTree, findValue, listPaths, rowsAt, singleField, type FieldNode } from "@/lib/fields";
import { FORMAT_PRESETS, exampleOf, formatSuits, formatValue, parseFormat, plainText } from "@/lib/formats";
import { pageSize, snap, tidy } from "@/lib/geometry";
import { TABLE_DEFAULTS, columnWidths, headerHeight, newColumn, rowHeight, tableFor, tableTextStyles, type TableColumn } from "@/lib/tableCss";
import { TOTAL_NAMES, type TotalKind } from "@/lib/totals";
import type { ImageElement, LineElement, Page, RectangleElement, TableElement, TextElement, TextStyle } from "@/lib/types/template";
import styles from "./designer.module.css";
import { SectionHead } from "./LeftRail";

type Props = {
  state: EditorState;
  dispatch: Dispatch<Action>;
  assets: AssetInfo[] | null;
  /** Every face the tenant can use: built in and uploaded. */
  fonts: FontInfo[];
  /** Uploads one face of a font. Resolves to what went wrong, or null. */
  onUploadFont: (family: string, weight: 400 | 700, italic: boolean, file: File) => Promise<string | null>;
  textInput: RefObject<HTMLTextAreaElement | null>;
};

/** The family names in a list of faces, built-in first, each once. */
const familiesOf = (fonts: FontInfo[]) => [...new Set(fonts.map((font) => font.family))];

/** Properties of the selected element, or the page setup when nothing is selected. */
export function Inspector({ state, dispatch, assets, fonts, onUploadFont, textInput }: Props) {
  const element = findElement(state.template, state.selectedId)?.element;
  return (
    <aside className={styles.inspector} aria-label="Properties">
      {element?.type === "text" ? (
        <TextProperties state={state} element={element} dispatch={dispatch} fonts={fonts} textInput={textInput} />
      ) : element?.type === "image" ? (
        <ImageProperties state={state} element={element} dispatch={dispatch} assets={assets} />
      ) : element?.type === "line" ? (
        <LineProperties element={element} dispatch={dispatch} />
      ) : element?.type === "rectangle" ? (
        <RectangleProperties element={element} dispatch={dispatch} />
      ) : element?.type === "table" ? (
        <TableProperties state={state} element={element} dispatch={dispatch} />
      ) : (
        <PageProperties state={state} dispatch={dispatch} fonts={fonts} onUploadFont={onUploadFont} />
      )}
    </aside>
  );
}

/** The name of what is selected, with what can be done to it as a whole. */
function ElementHead({ title, id, dispatch }: { title: string; id: string; dispatch: Dispatch<Action> }) {
  return (
    <SectionHead title={title}>
      <button className="btn btn-quiet" title="Ctrl+D" onClick={() => dispatch({ type: "duplicateElement", id })}>
        Duplicate
      </button>
      <button className="btn btn-quiet" title="Delete" onClick={() => dispatch({ type: "removeElement", id })}>
        Delete
      </button>
    </SectionHead>
  );
}

// ---------------------------------------------------------------------- image

function ImageProperties({ state, element, dispatch, assets }: Pick<Props, "state" | "dispatch" | "assets"> & { element: ImageElement }) {
  const id = element.id;
  const set = (patch: Partial<ImageElement>, field: string) => dispatch({ type: "updateElement", id, patch, editKey: `${id}:${field}` });
  const fromLibrary = element.source.kind === "asset";
  const asset = fromLibrary ? assets?.find((candidate) => candidate.key === element.source.value) : undefined;
  const fields = leafPaths(fieldTree(state.template.sampleData));
  const inLibrary = !fromLibrary || assets === null || asset !== undefined;

  return (
    <>
      <section className={styles.section}>
        <ElementHead title="Image" id={id} dispatch={dispatch} />
        <div className={styles.toggles} role="group" aria-label="Where the image comes from">
          <Toggle pressed={fromLibrary} onChange={() => !fromLibrary && assets?.[0] && set({ source: { kind: "asset", value: assets[0].key } }, "source")}>
            From the library
          </Toggle>
          <Toggle pressed={!fromLibrary} onChange={() => fromLibrary && fields[0] && set({ source: { kind: "field", value: fields[0] } }, "source")}>
            From the data
          </Toggle>
        </div>

        {fromLibrary ? (
          <label className={styles.field}>
            <span className={styles.fieldLabel}>Library image</span>
            <select className="input" value={element.source.value} onChange={(event) => set({ source: { kind: "asset", value: event.target.value } }, "source")}>
              {!inLibrary && <option value={element.source.value}>{element.source.value} (not in the library)</option>}
              {(assets ?? []).map((candidate) => (
                <option key={candidate.key} value={candidate.key}>
                  {candidate.key}
                </option>
              ))}
            </select>
          </label>
        ) : (
          <label className={styles.field}>
            <span className={styles.fieldLabel}>Data field</span>
            <select className="input" value={element.source.value} onChange={(event) => set({ source: { kind: "field", value: event.target.value } }, "source")}>
              {!fields.includes(element.source.value) && <option value={element.source.value}>{element.source.value}</option>}
              {fields.map((path) => (
                <option key={path} value={path}>
                  {path}
                </option>
              ))}
            </select>
          </label>
        )}
        {!inLibrary && (
          <p className={styles.fieldProblem} role="alert">
            Not in the library, so its place prints empty.
          </p>
        )}
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Position and size</h2>
        <div className={styles.grid2}>
          <NumberField label="X" unit="mm" value={element.x} onCommit={(x) => set({ x }, "x")} />
          <NumberField label="Y" unit="mm" value={element.y} onCommit={(y) => set({ y }, "y")} />
          <NumberField label="Width" unit="mm" min={2} value={element.width} onCommit={(width) => set({ width }, "width")} />
          <NumberField label="Height" unit="mm" min={2} value={element.height} onCommit={(height) => set({ height }, "height")} />
        </div>
        {asset && (
          <button className="btn" onClick={() => set({ height: Math.max(2, tidy(snap((element.width * asset.height) / asset.width))) }, "proportions")}>
            Match proportions
          </button>
        )}
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Fit</h2>
        <select
          className="input"
          aria-label="Fit"
          value={element.fit ?? "contain"}
          onChange={(event) => set({ fit: event.target.value as ImageElement["fit"] }, "fit")}
        >
          <option value="contain">Whole picture</option>
          <option value="cover">Fill and crop</option>
          <option value="stretch">Stretch</option>
        </select>
      </section>
    </>
  );
}

/** Every path in the sample data that holds a single value. */
/** The fields that hold an object or a list: what a run of generated columns can be made from. */
function entryPaths(nodes: FieldNode[]): string[] {
  return nodes.flatMap((node) => (node.kind === "value" ? [] : [node.path, ...(node.kind === "object" ? entryPaths(node.children) : [])]));
}

function leafPaths(nodes: FieldNode[]): string[] {
  return nodes.flatMap((node) => (node.kind === "value" ? [node.path] : leafPaths(node.children)));
}

// ---------------------------------------------------------------------- line

function LineProperties({ element, dispatch }: Pick<Props, "dispatch"> & { element: LineElement }) {
  const id = element.id;
  const set = (patch: Partial<LineElement>, field: string) => dispatch({ type: "updateElement", id, patch, editKey: `${id}:${field}` });
  const stroke = { ...DEFAULT_STROKE, ...element.stroke };
  const setStroke = (patch: Partial<NonNullable<LineElement["stroke"]>>, field: string) => set({ stroke: { ...element.stroke, ...patch } }, `stroke.${field}`);

  return (
    <>
      <section className={styles.section}>
        <ElementHead title="Line" id={id} dispatch={dispatch} />
        <div className={styles.toggles} role="group" aria-label="Direction">
          <Toggle pressed={element.direction === "horizontal"} onChange={() => set({ direction: "horizontal" }, "direction")}>
            Horizontal
          </Toggle>
          <Toggle pressed={element.direction === "vertical"} onChange={() => set({ direction: "vertical" }, "direction")}>
            Vertical
          </Toggle>
        </div>
        <div className={styles.grid2}>
          <NumberField label="X" unit="mm" value={element.x} onCommit={(x) => set({ x }, "x")} />
          <NumberField label="Y" unit="mm" value={element.y} onCommit={(y) => set({ y }, "y")} />
          <NumberField label="Length" unit="mm" min={2} value={element.length} onCommit={(length) => set({ length }, "length")} />
        </div>
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Stroke</h2>
        <div className={styles.grid2}>
          <NumberField label="Thickness" unit="mm" min={0.1} max={20} step={0.1} value={stroke.width} onCommit={(width) => setStroke({ width }, "width")} />
          <label className={styles.field}>
            <span className={styles.fieldLabel}>Style</span>
            <select className="input" value={stroke.style} onChange={(event) => setStroke({ style: event.target.value as "solid" | "dashed" | "dotted" }, "style")}>
              <option value="solid">Solid</option>
              <option value="dashed">Dashed</option>
              <option value="dotted">Dotted</option>
            </select>
          </label>
        </div>
        <div className={styles.field}>
          <span className={styles.fieldLabel} id={`${id}-colour`}>
            Colour
          </span>
          <div className={styles.colorRow}>
            <input type="color" aria-labelledby={`${id}-colour`} value={stroke.color} onChange={(event) => setStroke({ color: event.target.value }, "color")} />
            <ColourText value={stroke.color} onCommit={(color) => setStroke({ color }, "color")} />
          </div>
        </div>
      </section>
    </>
  );
}

// ---------------------------------------------------------------------- rectangle

/** The fill a rectangle takes when its fill is switched on: a light grey that text stays readable on. */
const DEFAULT_FILL = "#e8ecf0";

function RectangleProperties({ element, dispatch }: Pick<Props, "dispatch"> & { element: RectangleElement }) {
  const id = element.id;
  const set = (patch: Partial<RectangleElement>, field: string) => dispatch({ type: "updateElement", id, patch, editKey: `${id}:${field}` });
  const stroke = { ...DEFAULT_STROKE, ...element.stroke };
  const setStroke = (patch: Partial<NonNullable<RectangleElement["stroke"]>>, field: string) => set({ stroke: { ...element.stroke, ...patch } }, `stroke.${field}`);

  return (
    <>
      <section className={styles.section}>
        <ElementHead title="Rectangle" id={id} dispatch={dispatch} />
        <div className={styles.grid2}>
          <NumberField label="X" unit="mm" value={element.x} onCommit={(x) => set({ x }, "x")} />
          <NumberField label="Y" unit="mm" value={element.y} onCommit={(y) => set({ y }, "y")} />
          <NumberField label="Width" unit="mm" min={2} value={element.width} onCommit={(width) => set({ width }, "width")} />
          <NumberField label="Height" unit="mm" min={2} value={element.height} onCommit={(height) => set({ height }, "height")} />
        </div>
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Border</h2>
        <div className={styles.grid2}>
          <NumberField label="Thickness" unit="mm" min={0} max={20} step={0.1} value={stroke.width} onCommit={(width) => setStroke({ width }, "width")} />
          <label className={styles.field}>
            <span className={styles.fieldLabel}>Style</span>
            <select className="input" value={stroke.style} onChange={(event) => setStroke({ style: event.target.value as "solid" | "dashed" | "dotted" }, "style")}>
              <option value="solid">Solid</option>
              <option value="dashed">Dashed</option>
              <option value="dotted">Dotted</option>
            </select>
          </label>
        </div>
        <div className={styles.field}>
          <span className={styles.fieldLabel} id={`${id}-border`}>
            Colour
          </span>
          <div className={styles.colorRow}>
            <input type="color" aria-labelledby={`${id}-border`} value={stroke.color} onChange={(event) => setStroke({ color: event.target.value }, "color")} />
            <ColourText value={stroke.color} onCommit={(color) => setStroke({ color }, "color")} />
          </div>
        </div>
        <NumberField label="Corner radius" unit="mm" min={0} max={100} value={element.radius ?? 0} onCommit={(radius) => set({ radius }, "radius")} />
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Fill</h2>
        <label className={styles.check}>
          <input type="checkbox" checked={Boolean(element.fill)} onChange={(event) => set({ fill: event.target.checked ? DEFAULT_FILL : undefined }, "fill")} />
          Fill colour
        </label>
        {element.fill && (
          <div className={styles.colorRow}>
            <input type="color" aria-label="Fill colour" value={element.fill} onChange={(event) => set({ fill: event.target.value }, "fill")} />
            <ColourText value={element.fill} onCommit={(fill) => set({ fill }, "fill")} />
          </div>
        )}
      </section>
    </>
  );
}

// ---------------------------------------------------------------------- table

function TableProperties({ state, element, dispatch }: Pick<Props, "state" | "dispatch"> & { element: TableElement }) {
  const { template } = state;
  const id = element.id;
  const set = (patch: Partial<TableElement>, field: string) => dispatch({ type: "updateElement", id, patch, editKey: `${id}:${field}` });
  const [openColumn, setOpenColumn] = useState<string | null>(null);

  const lists = listPaths(template.sampleData);
  const rows = rowsAt(template.sampleData, element.data);
  const widths = columnWidths(element);
  const stroke = { ...TABLE_DEFAULTS.stroke, ...element.stroke };
  const text = tableTextStyles(element, template);
  const columns = element.columns as TableColumn[];
  const setColumns = (next: TableColumn[], field: string, width = element.width) => set({ columns: next as TableElement["columns"], width }, field);

  /** A column's width is what prints. Changing one leaves the others as they are, so the table gets wider or narrower. */
  const setColumnWidth = (index: number, width: number) => {
    const next = columns.map((column, at) => ({ ...column, width: at === index ? width : tidy(widths[at]) }));
    setColumns(next, `columns.${columns[index].id}.width`, tidy(next.reduce((sum, column) => sum + column.width, 0)));
  };
  const patchColumn = (index: number, patch: Partial<TableColumn>, field: string) =>
    setColumns(columns.map((column, at) => (at === index ? ({ ...column, ...patch } as TableColumn) : column)), `columns.${columns[index].id}.${field}`);
  // ---- groups
  const groups = (element.groups ?? []) as NonNullable<TableElement["groups"]>[number][];
  const rowFields = leafPaths(fieldTree(rows[0]));
  const setGroups = (next: typeof groups, field: string) => set({ groups: (next.length > 0 ? next : undefined) as TableElement["groups"] }, field);
  const patchGroup = (index: number, patch: Partial<(typeof groups)[number]>, field: string) =>
    setGroups(
      groups.map((group, at) => (at === index ? { ...group, ...patch } : group)),
      `groups.${index}.${field}`,
    );
  // ---- generated columns: the fields of a row that hold an object or a list
  const entryFields = entryPaths(fieldTree(rows[0]));
  const setKind = (index: number, kind: "value" | "pivot") => {
    const column = columns[index];
    if (column.kind === kind) return;
    const kept = { id: column.id, width: column.width, align: column.align, format: column.format };
    const next: TableColumn =
      kind === "pivot"
        ? { ...kept, kind: "pivot", over: entryFields[0] ?? "entries", header: "{{key}}", value: "{{value}}" }
        : { ...kept, kind: "value", header: "Column", value: "" };
    setColumns(columns.map((other, at) => (at === index ? next : other)), `columns.${column.id}.kind`);
  };

  /** Giving a column a total switches the total row on, so the total shows at once. Taking the last total away switches it off. */
  const setTotal = (index: number, total: TotalKind | undefined) => {
    const next = columns.map((column, at) => (at === index ? ({ ...column, total } as TableColumn) : column));
    const any = next.some((column) => column.total);
    set({ columns: next as TableElement["columns"], grandTotal: any ? true : undefined }, `columns.${columns[index].id}.total`);
  };
  const moveColumn = (index: number, by: 1 | -1) => {
    const next = [...columns];
    [next[index], next[index + by]] = [next[index + by], next[index]];
    setColumns(next, "columns.order");
  };

  return (
    <>
      <section className={styles.section}>
        <ElementHead title="Table" id={id} dispatch={dispatch} />
        <label className={styles.field}>
          <span className={styles.fieldLabel}>Rows from</span>
          <select className="input" value={element.data} onChange={(event) => set({ data: event.target.value }, "data")}>
            {!lists.includes(element.data) && <option value={element.data}>{element.data} (not in the sample data)</option>}
            {lists.map((path) => (
              <option key={path} value={path}>
                {path}
              </option>
            ))}
          </select>
        </label>
        <div className={styles.grid2}>
          <NumberField label="X" unit="mm" value={element.x} onCommit={(x) => set({ x }, "x")} />
          <NumberField label="Y" unit="mm" value={element.y} onCommit={(y) => set({ y }, "y")} />
          <NumberField label="Width" unit="mm" min={10} value={element.width} onCommit={(width) => set({ width }, "width")} />
        </div>
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Columns</h2>
        {columns.map((column, index) => (
          <div key={column.id}>
            <button
              type="button"
              className={styles.columnRow}
              aria-expanded={openColumn === column.id}
              onClick={() => setOpenColumn(openColumn === column.id ? null : column.id)}
            >
              <span className={styles.columnNumber}>{index + 1}</span>
              <span className={`${styles.layerText} ${column.header.trim() ? "" : styles.layerEmpty}`}>{column.header.trim() || "No heading"}</span>
              <span className={styles.columnWidth}>{trim(widths[index])} mm</span>
            </button>
            {openColumn === column.id && (
              <div className={styles.columnEditor}>
                <label className={styles.field}>
                  <span className={styles.fieldLabel}>Type</span>
                  <select className="input" value={column.kind} onChange={(event) => setKind(index, event.target.value as "value" | "pivot")}>
                    <option value="value">Single column</option>
                    <option value="pivot">Column per entry</option>
                  </select>
                </label>
                {column.kind === "pivot" && (
                  <>
                    <label className={styles.field}>
                      <span className={styles.fieldLabel}>Entries from</span>
                      <select className="input" value={column.over} onChange={(event) => patchColumn(index, { over: event.target.value } as Partial<TableColumn>, "over")}>
                        {!entryFields.includes(column.over) && <option value={column.over}>{column.over} (not in the first row)</option>}
                        {entryFields.map((path) => (
                          <option key={path} value={path}>
                            {path}
                          </option>
                        ))}
                      </select>
                    </label>
                    <label className={styles.field}>
                      <span className={styles.fieldLabel}>Title above columns</span>
                      <input
                        className="input"
                        value={column.title ?? ""}
                        maxLength={500}
                        placeholder="None"
                        onChange={(event) => patchColumn(index, { title: event.target.value === "" ? undefined : event.target.value } as Partial<TableColumn>, "title")}
                      />
                    </label>
                  </>
                )}
                <label className={styles.field}>
                  <span className={styles.fieldLabel}>Heading</span>
                  <input className="input" value={column.header} maxLength={500} onChange={(event) => patchColumn(index, { header: event.target.value }, "header")} />
                </label>
                <label className={styles.field}>
                  <span className={styles.fieldLabel}>Value</span>
                  <input
                    className="input"
                    value={column.value}
                    maxLength={2000}
                    spellCheck={false}
                    list={`${id}-row-fields`}
                    placeholder="{{field}}"
                    onChange={(event) => patchColumn(index, { value: event.target.value }, "value")}
                  />
                </label>
                <div className={styles.grid2}>
                  <NumberField label="Width" unit="mm" min={2} max={2000} value={tidy(snap(widths[index]))} onCommit={(width) => setColumnWidth(index, width)} />
                  <label className={styles.field}>
                    <span className={styles.fieldLabel}>Align</span>
                    <select className="input" value={column.align ?? "left"} onChange={(event) => patchColumn(index, { align: event.target.value as TableColumn["align"] }, "align")}>
                      <option value="left">Left</option>
                      <option value="center">Centre</option>
                      <option value="right">Right</option>
                    </select>
                  </label>
                </div>
                <FormatField text={column.value} format={column.format} sampleData={rows[0]} onChange={(format) => patchColumn(index, { format }, "format")} />
                <label className={styles.field} style={{ marginTop: 10 }}>
                  <span className={styles.fieldLabel}>Total</span>
                  <select
                    className="input"
                    value={column.total ?? ""}
                    disabled={singleField(column.value) === null}
                    title={singleField(column.value) === null ? "Needs a value with one field" : undefined}
                    onChange={(event) => setTotal(index, (event.target.value || undefined) as TotalKind | undefined)}
                  >
                    <option value="">None</option>
                    {(Object.keys(TOTAL_NAMES) as TotalKind[]).map((kind) => (
                      <option key={kind} value={kind}>
                        {TOTAL_NAMES[kind]}
                      </option>
                    ))}
                  </select>
                </label>
                <div className={styles.layerActions} style={{ margin: "8px 0" }}>
                  <button className="btn" disabled={index === 0} onClick={() => moveColumn(index, -1)}>
                    Move left
                  </button>
                  <button className="btn" disabled={index === columns.length - 1} onClick={() => moveColumn(index, 1)}>
                    Move right
                  </button>
                  <button
                    className="btn"
                    disabled={columns.length === 1}
                    onClick={() =>
                      setColumns(
                        columns.filter((_, at) => at !== index),
                        "columns.remove",
                      )
                    }
                  >
                    Remove
                  </button>
                </div>
              </div>
            )}
          </div>
        ))}
        <datalist id={`${id}-row-fields`}>
          <option value="{{#}}" label="Row number" />
          {leafPaths(fieldTree(rows[0])).map((path) => (
            <option key={path} value={`{{${path}}}`} />
          ))}
        </datalist>
        <div className={styles.layerActions}>
          <button
            className="btn"
            onClick={() => {
              const added = newColumn(element);
              setColumns([...columns, added], "columns.add");
              setOpenColumn(added.id);
            }}
          >
            Add column
          </button>
          <button
            className="btn"
            disabled={rows.length === 0}
            title="Replaces the columns with one for each field of the list's first entry"
            onClick={() => {
              const fresh = tableFor(element.data, rows[0], element.width);
              setOpenColumn(null);
              setColumns(fresh.columns as TableColumn[], "columns.fromData");
            }}
          >
            Columns from data
          </button>
        </div>
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Groups</h2>
        {groups.map((group, index) => (
          <div key={index} className={styles.columnEditor} style={{ paddingBottom: 8 }}>
            <label className={styles.field}>
              <span className={styles.fieldLabel}>{index === 0 ? "Group by" : "Then by"}</span>
              <select className="input" value={group.field} onChange={(event) => patchGroup(index, { field: event.target.value }, "field")}>
                {!rowFields.includes(group.field) && <option value={group.field}>{group.field} (not in the first row)</option>}
                {rowFields.map((path) => (
                  <option key={path} value={path}>
                    {path}
                  </option>
                ))}
              </select>
            </label>
            <label className={styles.check}>
              <input type="checkbox" checked={group.header !== ""} onChange={(event) => patchGroup(index, { header: event.target.checked ? undefined : "" }, "header")} />
              Heading
            </label>
            {group.header !== "" && (
              <label className={styles.field}>
                <span className={styles.fieldLabel}>Heading text</span>
                <input
                  className="input"
                  value={group.header ?? ""}
                  maxLength={500}
                  spellCheck={false}
                  placeholder={`{{${group.field}}}`}
                  onChange={(event) => patchGroup(index, { header: event.target.value === "" ? undefined : event.target.value }, "header")}
                />
              </label>
            )}
            <label className={styles.check}>
              <input type="checkbox" checked={group.subtotal === true} onChange={(event) => patchGroup(index, { subtotal: event.target.checked ? true : undefined }, "subtotal")} />
              Subtotal
            </label>
            {group.subtotal === true && (
              <label className={styles.field}>
                <span className={styles.fieldLabel}>Subtotal label</span>
                <input
                  className="input"
                  value={group.subtotalLabel ?? ""}
                  maxLength={200}
                  spellCheck={false}
                  placeholder="Subtotal"
                  onChange={(event) => patchGroup(index, { subtotalLabel: event.target.value === "" ? undefined : event.target.value }, "subtotalLabel")}
                />
              </label>
            )}
            <label className={styles.check}>
              <input
                type="checkbox"
                checked={group.pageBreakAfter === true}
                onChange={(event) => patchGroup(index, { pageBreakAfter: event.target.checked ? true : undefined }, "pageBreakAfter")}
              />
              Page break after
            </label>
            <button
              className="btn"
              onClick={() =>
                setGroups(
                  groups.filter((_, at) => at !== index),
                  "groups.remove",
                )
              }
            >
              Remove
            </button>
          </div>
        ))}
        <div className={styles.layerActions}>
          <button
            className="btn"
            disabled={groups.length >= 5 || rowFields.length === 0}
            onClick={() => setGroups([...groups, { field: rowFields.find((path) => !groups.some((group) => group.field === path)) ?? rowFields[0] }], "groups.add")}
          >
            Add group
          </button>
        </div>
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Total row</h2>
        <label className={styles.check}>
          <input type="checkbox" checked={element.grandTotal === true} onChange={(event) => set({ grandTotal: event.target.checked ? true : undefined }, "grandTotal")} />
          Show total row
        </label>
        {element.grandTotal === true && (
          <label className={styles.field}>
            <span className={styles.fieldLabel}>Label</span>
            <input
              className="input"
              value={element.totalLabel ?? ""}
              maxLength={200}
              placeholder={TABLE_DEFAULTS.totalLabel}
              onChange={(event) => set({ totalLabel: event.target.value === "" ? undefined : event.target.value }, "totalLabel")}
            />
          </label>
        )}
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Lines and header</h2>
        <label className={styles.field}>
          <span className={styles.fieldLabel}>Lines</span>
          <select className="input" value={element.lines ?? TABLE_DEFAULTS.lines} onChange={(event) => set({ lines: event.target.value as TableElement["lines"] }, "lines")}>
            <option value="rows">Rows</option>
            <option value="grid">Grid</option>
            <option value="none">None</option>
          </select>
        </label>
        <div className={styles.grid2}>
          <NumberField
            label="Line thickness"
            unit="mm"
            min={0.1}
            max={5}
            step={0.1}
            value={stroke.width}
            onCommit={(width) => set({ stroke: { ...element.stroke, width } }, "stroke.width")}
          />
          <div className={styles.field}>
            <span className={styles.fieldLabel} id={`${id}-line`}>
              Line colour
            </span>
            <div className={styles.colorRow}>
              <input
                type="color"
                aria-labelledby={`${id}-line`}
                value={stroke.color}
                onChange={(event) => set({ stroke: { ...element.stroke, color: event.target.value } }, "stroke.color")}
              />
              <ColourText value={stroke.color} onCommit={(color) => set({ stroke: { ...element.stroke, color } }, "stroke.color")} />
            </div>
          </div>
          <NumberField label="Header height" unit="mm" min={2} max={200} value={headerHeight(element)} onCommit={(value) => set({ headerHeight: value }, "headerHeight")} />
          <NumberField label="Row height" unit="mm" min={2} max={200} value={rowHeight(element)} onCommit={(value) => set({ rowHeight: value }, "rowHeight")} />
          <NumberField
            label="Cell padding"
            unit="mm"
            min={0}
            max={20}
            step={0.1}
            value={element.cellPadding ?? TABLE_DEFAULTS.cellPadding}
            onCommit={(cellPadding) => set({ cellPadding }, "cellPadding")}
          />
          <NumberField
            label="Header text"
            unit="pt"
            min={4}
            max={200}
            step={1}
            value={text.header.fontSize}
            onCommit={(fontSize) => set({ headerStyle: { ...element.headerStyle, fontSize } }, "headerStyle.fontSize")}
          />
          <NumberField
            label="Row text"
            unit="pt"
            min={4}
            max={200}
            step={1}
            value={text.body.fontSize}
            onCommit={(fontSize) => set({ bodyStyle: { ...element.bodyStyle, fontSize } }, "bodyStyle.fontSize")}
          />
        </div>
        <label className={styles.check}>
          <input
            type="checkbox"
            checked={text.header.fontWeight === "bold"}
            onChange={(event) => set({ headerStyle: { ...element.headerStyle, fontWeight: event.target.checked ? "bold" : "normal" } }, "headerStyle.fontWeight")}
          />
          Bold header
        </label>
        <label className={styles.check}>
          <input type="checkbox" checked={Boolean(element.headerFill)} onChange={(event) => set({ headerFill: event.target.checked ? DEFAULT_FILL : undefined }, "headerFill")} />
          Header fill
        </label>
        {element.headerFill && (
          <div className={styles.colorRow} style={{ marginBottom: 10 }}>
            <input type="color" aria-label="Header fill colour" value={element.headerFill} onChange={(event) => set({ headerFill: event.target.value }, "headerFill")} />
            <ColourText value={element.headerFill} onCommit={(headerFill) => set({ headerFill }, "headerFill")} />
          </div>
        )}
        <label className={styles.check}>
          <input type="checkbox" checked={element.repeatHeader !== false} onChange={(event) => set({ repeatHeader: event.target.checked }, "repeatHeader")} />
          Repeat header on every page
        </label>
      </section>
    </>
  );
}

// ---------------------------------------------------------------------- text

function TextProperties({ state, element, dispatch, fonts, textInput }: Pick<Props, "state" | "dispatch" | "fonts" | "textInput"> & { element: TextElement }) {
  const style = resolveStyle(element, state.template);
  const id = element.id;
  const inRepeatingBand = findElement(state.template, id)?.band.type !== "body";
  const set = (patch: Partial<TextElement>, field: string) => dispatch({ type: "updateElement", id, patch, editKey: `${id}:${field}` });
  const setStyle = (patch: Partial<TextStyle>, field: string) => dispatch({ type: "updateStyle", id, patch, editKey: `${id}:style.${field}` });

  return (
    <>
      <section className={styles.section}>
        <ElementHead title="Text" id={id} dispatch={dispatch} />
        <label className={styles.field}>
          <span className={styles.fieldLabel}>Content</span>
          <textarea
            ref={textInput}
            className="input"
            rows={3}
            value={element.text}
            onChange={(event) => set({ text: event.target.value }, "text")}
          />
        </label>
        {!inRepeatingBand && hasPageNumbers(element.text) && (
          <p className={styles.fieldProblem} role="alert">
            Page numbers print only in the header or footer.
          </p>
        )}
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Format</h2>
        <FormatField text={element.text} format={element.format} sampleData={state.template.sampleData} onChange={(format) => set({ format }, "format")} />
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Position and size</h2>
        <div className={styles.grid2}>
          <NumberField label="X" unit="mm" value={element.x} onCommit={(x) => set({ x }, "x")} />
          <NumberField label="Y" unit="mm" value={element.y} onCommit={(y) => set({ y }, "y")} />
          <NumberField label="Width" unit="mm" min={2} value={element.width} onCommit={(width) => set({ width }, "width")} />
          <NumberField label="Height" unit="mm" min={2} value={element.height} onCommit={(height) => set({ height }, "height")} />
        </div>
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Type</h2>
        <label className={styles.field}>
          <span className={styles.fieldLabel}>Font</span>
          <select className="input" value={element.style?.fontFamily ?? ""} onChange={(event) => setStyle({ fontFamily: event.target.value || undefined }, "fontFamily")}>
            <option value="">Template font ({state.template.defaultStyle?.fontFamily ?? FALLBACK_STYLE.fontFamily})</option>
            {[...new Set([...familiesOf(fonts), ...(element.style?.fontFamily ? [element.style.fontFamily] : [])])].map((family) => (
              <option key={family} value={family}>
                {family}
              </option>
            ))}
          </select>
        </label>
        <div className={styles.grid2}>
          <NumberField label="Size" unit="pt" min={4} max={200} step={1} value={style.fontSize} onCommit={(fontSize) => setStyle({ fontSize }, "fontSize")} />
          <NumberField label="Line height" unit="×" min={0.8} max={3} step={0.05} value={style.lineHeight} onCommit={(lineHeight) => setStyle({ lineHeight }, "lineHeight")} />
        </div>
        <div className={styles.toggles} role="group" aria-label="Emphasis">
          <Toggle pressed={style.fontWeight === "bold"} onChange={(on) => setStyle({ fontWeight: on ? "bold" : "normal" }, "fontWeight")}>
            <b>Bold</b>
          </Toggle>
          <Toggle pressed={style.italic} onChange={(italic) => setStyle({ italic }, "italic")}>
            <i>Italic</i>
          </Toggle>
          <Toggle pressed={style.underline} onChange={(underline) => setStyle({ underline }, "underline")}>
            <u>Underline</u>
          </Toggle>
        </div>
        <label className={styles.field}>
          <span className={styles.fieldLabel}>Align</span>
          <select className="input" value={style.align} onChange={(event) => setStyle({ align: event.target.value as TextStyle["align"] }, "align")}>
            <option value="left">Left</option>
            <option value="center">Centre</option>
            <option value="right">Right</option>
            <option value="justify">Justified</option>
          </select>
        </label>
        <label className={styles.field}>
          <span className={styles.fieldLabel}>Vertical align</span>
          <select
            className="input"
            value={style.verticalAlign}
            onChange={(event) => setStyle({ verticalAlign: event.target.value as TextStyle["verticalAlign"] }, "verticalAlign")}
          >
            <option value="top">Top</option>
            <option value="middle">Middle</option>
            <option value="bottom">Bottom</option>
          </select>
        </label>
        <div className={styles.field}>
          <span className={styles.fieldLabel} id={`${id}-colour`}>
            Colour
          </span>
          <div className={styles.colorRow}>
            <input type="color" aria-labelledby={`${id}-colour`} value={style.color} onChange={(event) => setStyle({ color: event.target.value }, "color")} />
            <ColourText value={style.color} onCommit={(color) => setStyle({ color }, "color")} />
          </div>
        </div>
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Overflow</h2>
        <select
          className="input"
          aria-label="Overflow"
          value={element.overflow ?? "clip"}
          onChange={(event) => set({ overflow: event.target.value as TextElement["overflow"] }, "overflow")}
        >
          <option value="clip">Clip</option>
          <option value="grow">Grow</option>
        </select>
      </section>
    </>
  );
}

const FORMAT_GROUPS = ["Number", "Money", "Date", "Date and time"] as const;

/**
 * How the values in a text are shown: a list of common forms, the pattern behind the chosen one, and what it does
 * to this element's own sample value. Only a pattern that can be read is kept; a half-typed one stays in the box.
 */
function FormatField({ text, format, sampleData, onChange }: { text: string; format?: string; sampleData: unknown; onChange: (format: string | undefined) => void }) {
  const current = format ?? "";
  // What is being typed, tied to the pattern it was typed against, so undo or the list replaces it.
  const [draft, setDraft] = useState<{ text: string; against: string } | null>(null);
  const shown = draft && draft.against === current ? draft.text : current;
  const parsed = shown.trim() === "" ? null : parseFormat(shown);
  const isPreset = FORMAT_PRESETS.some((preset) => preset.pattern === current);

  const path = fieldPaths(text)[0];
  const value = path === undefined ? undefined : findValue(sampleData, path);

  return (
    <>
      <label className={styles.field}>
        <span className={styles.fieldLabel}>Preset</span>
        <select
          className="input"
          value={current}
          onChange={(event) => {
            setDraft(null);
            onChange(event.target.value || undefined);
          }}
        >
          <option value="">As sent</option>
          {current && !isPreset && <option value={current}>Custom</option>}
          {FORMAT_GROUPS.map((group) => (
            <optgroup key={group} label={group}>
              {FORMAT_PRESETS.filter((preset) => preset.group === group).map((preset) => (
                <option key={preset.pattern} value={preset.pattern}>
                  {exampleOf(preset.pattern)}
                </option>
              ))}
            </optgroup>
          ))}
        </select>
      </label>
      <label className={styles.field}>
        <span className={styles.fieldLabel}>Pattern</span>
        <input
          className="input numeric"
          value={shown}
          maxLength={100}
          spellCheck={false}
          placeholder="#,##0.00"
          aria-invalid={parsed !== null && !parsed.ok}
          onChange={(event) => {
            const text = event.target.value;
            const accepted = text.trim() === "" || parseFormat(text).ok;
            setDraft({ text, against: accepted ? (text.trim() === "" ? "" : text) : current });
            if (accepted) onChange(text.trim() === "" ? undefined : text);
          }}
          onBlur={() => setDraft(null)}
        />
      </label>
      {parsed && !parsed.ok ? (
        <p className={styles.fieldProblem} role="alert">
          {parsed.problem}
        </p>
      ) : (
        parsed?.ok &&
        path !== undefined && (
          <p className={styles.formatExample}>
            {plainText(value) || "Empty"} prints as <strong>{formatSuits(parsed.format, value) ? formatValue(parsed.format, value) : "sent"}</strong>
          </p>
        )
      )}
    </>
  );
}

// ---------------------------------------------------------------------- page

/** The template's font, and a way to add the organisation's own. */
function FontSettings({ state, dispatch, fonts, onUploadFont }: Pick<Props, "state" | "dispatch" | "fonts" | "onUploadFont">) {
  const standard = state.template.defaultStyle?.fontFamily ?? FALLBACK_STYLE.fontFamily;
  const families = [...new Set([...familiesOf(fonts), standard])];
  const [adding, setAdding] = useState(false);
  const [family, setFamily] = useState("");
  const [bold, setBold] = useState(false);
  const [italic, setItalic] = useState(false);
  const [file, setFile] = useState<File | null>(null);
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);

  async function upload() {
    if (!file || !family.trim()) return;
    setBusy(true);
    setProblem(null);
    const failure = await onUploadFont(family.trim(), bold ? 700 : 400, italic, file);
    setBusy(false);
    if (failure) setProblem(failure);
    else {
      setAdding(false);
      setFile(null);
    }
  }

  return (
    <section className={styles.section}>
      <h2 className={styles.sectionTitle}>Font</h2>
      <div className={styles.field}>
        <select
          className="input"
          aria-label="Template font"
          value={standard}
          onChange={(event) => dispatch({ type: "setDefaultStyle", patch: { fontFamily: event.target.value === FALLBACK_STYLE.fontFamily ? undefined : event.target.value }, editKey: "defaultStyle.fontFamily" })}
        >
          {families.map((name) => (
            <option key={name} value={name}>
              {name}
            </option>
          ))}
        </select>
      </div>
      {!adding ? (
        <button className="btn" onClick={() => setAdding(true)}>
          Upload a font
        </button>
      ) : (
        <div className={styles.columnEditor}>
          <label className={styles.field}>
            <span className={styles.fieldLabel}>Family name</span>
            <input className="input" value={family} maxLength={100} placeholder="Corporate Sans" onChange={(event) => setFamily(event.target.value)} />
          </label>
          <label className={styles.field}>
            <span className={styles.fieldLabel}>Font file</span>
            <input className={styles.fileChooser} type="file" accept=".ttf,.otf,.woff,.woff2" aria-label="Font file to upload" title="TTF, OTF, WOFF or WOFF2, up to 5 MB" onChange={(event) => setFile(event.target.files?.[0] ?? null)} />
          </label>
          <label className={styles.check}>
            <input type="checkbox" checked={bold} onChange={(event) => setBold(event.target.checked)} />
            Bold
          </label>
          <label className={styles.check}>
            <input type="checkbox" checked={italic} onChange={(event) => setItalic(event.target.checked)} />
            Italic
          </label>
          {problem && (
            <p className={styles.fieldProblem} style={{ marginTop: 0 }} role="alert">
              {problem}
            </p>
          )}
          <div className={styles.layerActions}>
            <button className="btn" disabled={busy || !file || !family.trim()} onClick={() => void upload()}>
              {busy ? "Uploading…" : "Upload"}
            </button>
            <button className="btn" onClick={() => setAdding(false)}>
              Cancel
            </button>
          </div>
        </div>
      )}
    </section>
  );
}

function PageProperties({ state, dispatch, fonts, onUploadFont }: Pick<Props, "state" | "dispatch" | "fonts" | "onUploadFont">) {
  const { template } = state;
  const page = template.page;
  const setPage = (patch: Partial<Page>, field: string) => dispatch({ type: "setPage", patch, editKey: `page:${field}` });
  const setMargin = (side: keyof Page["margins"], value: number) => setPage({ margins: { ...page.margins, [side]: value } }, `margin.${side}`);

  return (
    <>
      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Template</h2>
        <label className={styles.field}>
          <span className={styles.fieldLabel}>Name</span>
          <input className="input" value={template.name} maxLength={200} onChange={(event) => dispatch({ type: "setName", name: event.target.value })} />
        </label>
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Page</h2>
        <label className={styles.field}>
          <span className={styles.fieldLabel}>Paper</span>
          <select
            className="input"
            value={page.size}
            onChange={(event) => {
              const size = event.target.value as Page["size"];
              // A custom size starts from the size the page has now; a named size has no width and height of its own.
              const current = pageSize(page);
              const portrait = { width: Math.min(current.width, current.height), height: Math.max(current.width, current.height) };
              setPage(size === "Custom" ? { size, ...portrait } : { size, width: undefined, height: undefined }, "size");
            }}
          >
            <option value="A4">A4, 210 × 297 mm</option>
            <option value="Letter">Letter, 215.9 × 279.4 mm</option>
            <option value="Legal">Legal, 215.9 × 355.6 mm</option>
            <option value="Custom">Custom</option>
          </select>
        </label>
        {page.size === "Custom" && (
          <div className={styles.grid2}>
            <NumberField label="Width" unit="mm" min={20} max={2000} value={page.width ?? 210} onCommit={(width) => setPage({ width }, "width")} />
            <NumberField label="Height" unit="mm" min={20} max={2000} value={page.height ?? 297} onCommit={(height) => setPage({ height }, "height")} />
          </div>
        )}
        <div className={styles.toggles} role="group" aria-label="Orientation">
          <Toggle pressed={page.orientation === "portrait"} onChange={() => setPage({ orientation: "portrait" }, "orientation")}>
            Portrait
          </Toggle>
          <Toggle pressed={page.orientation === "landscape"} onChange={() => setPage({ orientation: "landscape" }, "orientation")}>
            Landscape
          </Toggle>
        </div>
      </section>

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Margins</h2>
        <div className={styles.grid2}>
          <NumberField label="Top" unit="mm" min={0} max={100} value={page.margins.top} onCommit={(value) => setMargin("top", value)} />
          <NumberField label="Bottom" unit="mm" min={0} max={100} value={page.margins.bottom} onCommit={(value) => setMargin("bottom", value)} />
          <NumberField label="Left" unit="mm" min={0} max={100} value={page.margins.left} onCommit={(value) => setMargin("left", value)} />
          <NumberField label="Right" unit="mm" min={0} max={100} value={page.margins.right} onCommit={(value) => setMargin("right", value)} />
        </div>
      </section>

      <FontSettings state={state} dispatch={dispatch} fonts={fonts} onUploadFont={onUploadFont} />

      <section className={styles.section}>
        <h2 className={styles.sectionTitle}>Header and footer</h2>
        <BandSetting state={state} dispatch={dispatch} type="pageHeader" />
        <BandSetting state={state} dispatch={dispatch} type="pageFooter" />
      </section>
    </>
  );
}

const trim = (value: number) => String(Math.round(value * 10) / 10);

/** Turns the header or the footer on and off, and sets its height. */
function BandSetting({ state, dispatch, type }: Pick<Props, "state" | "dispatch"> & { type: RepeatingBand }) {
  const band = bandOfType(state.template, type);
  const name = BAND_NAMES[type];
  const held = band?.elements.length ?? 0;
  return (
    <div className={styles.bandSetting}>
      <label className={styles.check} title={held > 0 ? `Turning it off deletes ${held === 1 ? "the element" : `the ${held} elements`} in it` : undefined}>
        <input
          type="checkbox"
          checked={band !== null}
          onChange={(event) => dispatch({ type: "setBand", band: type, height: event.target.checked ? DEFAULT_BAND_HEIGHT[type] : null })}
        />
        {name}
      </label>
      {band && (
        <>
          <NumberField
            label={`${name} height`}
            unit="mm"
            min={MIN_BAND_HEIGHT}
            max={maxBandHeight(state.template, type)}
            value={band.height}
            onCommit={(height) => dispatch({ type: "setBand", band: type, height, editKey: `band:${type}` })}
          />
        </>
      )}
    </div>
  );
}

// ---------------------------------------------------------------------- small controls

function NumberField({
  label,
  unit,
  value,
  onCommit,
  min = -2000,
  max = 2000,
  step = 0.5,
}: {
  label: string;
  unit: string;
  value: number;
  onCommit: (value: number) => void;
  min?: number;
  max?: number;
  step?: number;
}) {
  // The draft holds what is being typed, so "12." or an empty box is not thrown away mid-edit.
  // It only counts while the value it was typed against still stands; undo or a drag on the page replaces it.
  const [draft, setDraft] = useState<{ text: string; against: number } | null>(null);
  const shown = draft && draft.against === value ? draft.text : String(value);
  const parsed = Number(shown);
  const valid = shown.trim() !== "" && Number.isFinite(parsed) && parsed >= min && parsed <= max;

  return (
    <label className={styles.field}>
      <span className={styles.fieldLabel}>{label}</span>
      <span className={styles.withUnit}>
        <input
          className="input numeric"
          type="number"
          inputMode="decimal"
          step={step}
          min={min}
          max={max}
          value={shown}
          aria-invalid={!valid}
          onChange={(event) => {
            const text = event.target.value;
            const next = Number(text);
            const accepted = text.trim() !== "" && Number.isFinite(next) && next >= min && next <= max;
            setDraft({ text, against: accepted ? next : value });
            if (accepted && next !== value) onCommit(next);
          }}
          onBlur={() => setDraft(null)}
        />
        <span className={styles.unit}>{unit}</span>
      </span>
    </label>
  );
}

function ColourText({ value, onCommit }: { value: string; onCommit: (value: string) => void }) {
  const [draft, setDraft] = useState<{ text: string; against: string } | null>(null);
  const shown = draft && draft.against === value ? draft.text : value;
  return (
    <input
      className="input numeric"
      aria-label="Colour as a hex code"
      value={shown}
      maxLength={7}
      aria-invalid={!/^#[0-9a-fA-F]{6}$/.test(shown)}
      onChange={(event) => {
        const text = event.target.value;
        const accepted = /^#[0-9a-fA-F]{6}$/.test(text);
        setDraft({ text, against: accepted ? text.toLowerCase() : value });
        if (accepted) onCommit(text.toLowerCase());
      }}
      onBlur={() => setDraft(null)}
    />
  );
}

function Toggle({ pressed, onChange, children }: { pressed: boolean; onChange: (pressed: boolean) => void; children: React.ReactNode }) {
  return (
    <button type="button" className={styles.toggle} aria-pressed={pressed} onClick={() => onChange(!pressed)}>
      {children}
    </button>
  );
}
