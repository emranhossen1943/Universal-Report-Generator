"use client";

import Link from "next/link";
import { useCallback, useEffect, useLayoutEffect, useReducer, useRef, useState, type PointerEvent as ReactPointerEvent } from "react";
import {
  ApiProblem,
  getTemplate,
  listAssets,
  listFonts,
  previewFile,
  previewPdf,
  publish,
  restoreTemplate,
  saveDraft,
  uploadAsset,
  uploadFont,
  type AssetInfo,
  type FontInfo,
  type Issue,
} from "@/lib/api";
import { BAND_NAMES, bandOfType, pageNumberIn, type RepeatingBand } from "@/lib/bands";
import { findElement, initialState, isDirty, reducer, slugify, starterTemplate, type NewElement } from "@/lib/editorState";
import { PX_PER_MM, SNAP_MM, clamp, pageSize, printableArea, snap } from "@/lib/geometry";
import { boxOf, isPlaced, patchFromBox, type PlacedElement } from "@/lib/gestures";
import { designBottom } from "@/lib/tableCss";
import type { ReportTemplate } from "@/lib/types/template";
import { Canvas, PAGE_PAD } from "./Canvas";
import { Inspector } from "./Inspector";
import { LeftRail, layerLabel, type Carry } from "./LeftRail";
import { DataDrawer, IntegrateDialog, PreviewDialog } from "./Panels";
import styles from "./designer.module.css";

const ZOOM_STEPS = [0.25, 0.33, 0.5, 0.67, 0.75, 1, 1.25, 1.5, 2, 3];
const STYLESHEET = "/api/reporting/designer/stylesheet?fontBase=/api/reporting/fonts";

type Carrying = { item: Carry; x: number; y: number; bandId: string | null };

export function Designer({ templateKey }: { templateKey: string }) {
  const [state, dispatch] = useReducer(reducer, null, () => initialState(starterTemplate(templateKey, "")));
  const [loading, setLoading] = useState<"loading" | "ready" | "missing" | "failed">("loading");
  const [zoom, setZoom] = useState(1);
  const [showSample, setShowSample] = useState(false);
  const [drawerOpen, setDrawerOpen] = useState(false);
  const [busy, setBusy] = useState<null | "save" | "publish" | "preview" | "export">(null);
  const [integrating, setIntegrating] = useState(false);
  const [archived, setArchived] = useState(false);
  const exportMenu = useRef<HTMLDetailsElement>(null);
  const [problem, setProblem] = useState<ApiProblem | null>(null);
  const [warnings, setWarnings] = useState<Issue[]>([]);
  const [message, setMessage] = useState("");
  const [previewUrl, setPreviewUrl] = useState<string | null>(null);
  const [carrying, setCarrying] = useState<Carrying | null>(null);
  const [assets, setAssets] = useState<AssetInfo[] | null>(null);
  const [fonts, setFonts] = useState<FontInfo[]>([]);
  // Goes up when a font is uploaded, so the stylesheet that loads the fonts is fetched again.
  const [fontVersion, setFontVersion] = useState(0);
  const [assetProblem, setAssetProblem] = useState<string | null>(null);
  const [uploading, setUploading] = useState(false);

  const readout = useRef<HTMLSpanElement>(null);
  const textInput = useRef<HTMLTextAreaElement>(null);
  const viewport = useRef({ width: 0, height: 0 });
  const fitted = useRef(false);
  // Event handlers that outlive a render (window listeners, async saves) read the newest state from here.
  const latest = useRef({ state, zoom });
  useLayoutEffect(() => {
    latest.current = { state, zoom };
  });

  const dirty = isDirty(state);
  const { template } = state;

  // ------------------------------------------------------------------ load

  useEffect(() => {
    let cancelled = false;
    getTemplate(templateKey)
      .then((detail) => {
        if (cancelled) return;
        dispatch({ type: "loaded", template: detail.draft, revision: detail.draftRevision, publishedVersion: detail.publishedVersion });
        setWarnings(detail.warnings);
        setArchived(Boolean(detail.archivedAt));
        setLoading("ready");
      })
      .catch((error: unknown) => {
        if (cancelled) return;
        setProblem(asProblem(error));
        setLoading(error instanceof ApiProblem && error.status === 404 ? "missing" : "failed");
      });
    listFonts()
      .then((list) => !cancelled && setFonts(list))
      .catch(() => undefined); // the font list is a convenience; the page still works with the fonts already in the template
    listAssets()
      .then((list) => !cancelled && setAssets(list))
      .catch(() => {
        if (cancelled) return;
        setAssets([]);
        setAssetProblem("The image library could not be loaded.");
      });
    return () => {
      cancelled = true;
    };
  }, [templateKey]);

  /** Uploads a picture under a key made from its file name. A key that is taken gets a number added. */
  async function upload(file: File) {
    setAssetProblem(null);
    setUploading(true);
    try {
      const base = slugify(file.name.replace(/\.[^.]+$/, "")) || "image";
      const taken = new Set((assets ?? []).map((asset) => asset.key));
      let key = base;
      for (let n = 2; taken.has(key); n++) key = `${base}-${n}`;
      const created = await uploadAsset(key, file, file.name);
      setAssets((current) => [created, ...(current ?? [])]);
    } catch (error) {
      const failure = asProblem(error);
      setAssetProblem([failure.title, ...failure.errors.map((issue) => issue.message)].join(" "));
    } finally {
      setUploading(false);
    }
  }

  /** Uploads one face of a font, then loads the fonts again so the page and the lists show it. Returns what went wrong, if anything. */
  async function addFont(family: string, weight: 400 | 700, italic: boolean, file: File): Promise<string | null> {
    try {
      await uploadFont(family, weight, italic, file, file.name);
      setFonts(await listFonts());
      setFontVersion((version) => version + 1);
      setMessage(`${family} uploaded`);
      return null;
    } catch (error) {
      const failure = asProblem(error);
      return [failure.title, ...failure.errors.map((issue) => issue.message)].join(" ");
    }
  }

  // ------------------------------------------------------------------ zoom

  const fit = useCallback(() => {
    const page = pageSize(latest.current.state.template.page);
    const available = viewport.current.width - 2 * PAGE_PAD;
    if (available <= 0) return;
    setZoom(clamp(Math.floor((available / (page.width * PX_PER_MM)) * 20) / 20, 0.25, 1.5));
  }, []);

  const onViewport = useCallback(
    (size: { width: number; height: number }) => {
      viewport.current = size;
      if (!fitted.current && size.width > 0) {
        fitted.current = true;
        fit();
      }
    },
    [fit],
  );

  const stepZoom = (direction: 1 | -1) =>
    setZoom((current) => {
      const next = direction > 0 ? ZOOM_STEPS.find((step) => step > current + 0.001) : [...ZOOM_STEPS].reverse().find((step) => step < current - 0.001);
      return next ?? current;
    });

  const onPointer = useCallback((position: { x: number; y: number } | null) => {
    if (readout.current) readout.current.textContent = position ? `X ${position.x.toFixed(1)}  Y ${position.y.toFixed(1)} mm` : "";
  }, []);

  // ------------------------------------------------------------------ save, publish, preview

  const save = useCallback(async (): Promise<boolean> => {
    const current = latest.current.state;
    setBusy("save");
    setProblem(null);
    try {
      const detail = await saveDraft(current.template, current.revision);
      dispatch({ type: "saved", revision: detail.draftRevision });
      setWarnings(detail.warnings);
      setMessage("Draft saved");
      return true;
    } catch (error) {
      setProblem(asProblem(error));
      return false;
    } finally {
      setBusy(null);
    }
  }, []);

  async function publishNow() {
    if (isDirty(latest.current.state) && !(await save())) return;
    setBusy("publish");
    setProblem(null);
    try {
      const result = await publish(templateKey);
      dispatch({ type: "published", version: result.version });
      setMessage(`Published as version ${result.version}`);
    } catch (error) {
      const failure = asProblem(error);
      if (failure.status === 409) setMessage(failure.title);
      else setProblem(failure);
    } finally {
      setBusy(null);
    }
  }

  async function preview() {
    setBusy("preview");
    setProblem(null);
    try {
      const pdf = await previewPdf(latest.current.state.template);
      setPreviewUrl(URL.createObjectURL(pdf));
    } catch (error) {
      setProblem(asProblem(error));
    } finally {
      setBusy(null);
    }
  }

  /** Downloads the report as a host application would receive it, made from the template as it stands and its sample data. */
  async function exportFile(format: "pdf" | "xlsx") {
    if (exportMenu.current) exportMenu.current.open = false;
    setBusy("export");
    setProblem(null);
    try {
      const file = await previewFile(latest.current.state.template, format);
      const url = URL.createObjectURL(file);
      const link = document.createElement("a");
      link.href = url;
      link.download = `${templateKey}.${format}`;
      link.click();
      URL.revokeObjectURL(url);
      setMessage(format === "pdf" ? "PDF file downloaded" : "Excel file downloaded");
    } catch (error) {
      setProblem(asProblem(error));
    } finally {
      setBusy(null);
    }
  }

  async function restore() {
    setProblem(null);
    try {
      await restoreTemplate(templateKey);
      setArchived(false);
      setMessage("The template is in use again");
    } catch (error) {
      setProblem(asProblem(error));
    }
  }

  function closePreview() {
    if (previewUrl) URL.revokeObjectURL(previewUrl);
    setPreviewUrl(null);
  }

  // ------------------------------------------------------------------ placing new elements

  /**
   * Puts a page number in the header or the footer. A band holds one text with page numbers, so when it already
   * has one, that text is selected instead. Without a spot, it goes to the right edge of the band.
   */
  const placePageNumber = useCallback((band: RepeatingBand, at?: { x: number; y: number }) => {
    const current = latest.current.state.template;
    const name = BAND_NAMES[band].toLowerCase();
    const existed = bandOfType(current, band) !== null;
    setMessage(
      pageNumberIn(bandOfType(current, band))
        ? `The ${name} already prints page numbers. That text is selected.`
        : existed
          ? `Page number added to the ${name}`
          : `${BAND_NAMES[band]} added, with the page number in it`,
    );
    dispatch({ type: "addPageNumber", band, at });
  }, []);

  const place = useCallback((item: Carry, bandId: string, x: number, y: number) => {
    const current = latest.current.state.template;
    const band = current.bands.find((candidate) => candidate.id === bandId);
    if (!band) return;
    if (item.pageNumber) {
      // Page numbers print only in a band that repeats. Dropped on the body, the number goes to the footer.
      if (band.type === "body") placePageNumber("pageFooter");
      else placePageNumber(band.type, { x, y });
      return;
    }
    if (item.element.type === "table") {
      // A band holds one table: what lies below a table moves down as it grows, and two tables cannot both push.
      const existing = band.elements.find((element) => element.type === "table");
      if (existing) {
        setMessage("The body already has a table. That table is selected.");
        dispatch({ type: "select", id: existing.id });
        return;
      }
      setMessage(`${item.label} added. It prints one row for every entry of the list.`);
    }
    const area = printableArea(current.page);
    const size = sizeOf(item.element);
    dispatch({
      type: "addElement",
      bandId,
      element: {
        ...item.element,
        x: clamp(snap(x), 0, Math.max(0, area.width - size.width)),
        y: clamp(snap(y), 0, Math.max(0, band.height - size.height)),
      },
    });
  }, [placePageNumber]);

  /** Places an item below everything already in the body. Used for clicks and the keyboard. */
  const placeBelow = useCallback(
    (item: Carry) => {
      if (item.pageNumber) return placePageNumber("pageFooter");
      const band = latest.current.state.template.bands.find((candidate) => candidate.type === "body");
      if (!band) return;
      const table = band.elements.find((element) => element.type === "table");
      if (table && item.element.type !== "table") {
        // Under a table, "below everything" is below the table's end line, where the new element follows the rows.
        const lowestHere = band.elements.reduce((bottom, element) => Math.max(bottom, element.type === "table" ? designBottom(element) : element.y + boxOf(element).height), 0);
        return place(item, band.id, 0, lowestHere + 4);
      }
      const lowest = band.elements.reduce((bottom, element) => (isPlaced(element) ? Math.max(bottom, element.y + boxOf(element).height) : bottom), 0);
      place(item, band.id, 0, band.elements.length === 0 ? 0 : lowest + 4);
    },
    [place, placePageNumber],
  );

  const carry = useCallback(
    (event: ReactPointerEvent<HTMLElement>, item: Carry) => {
      if (event.button !== 0) return;
      const start = { x: event.clientX, y: event.clientY };
      let moved = false;
      const bandUnder = (x: number, y: number) => (document.elementFromPoint(x, y) as HTMLElement | null)?.closest<HTMLElement>("[data-band-id]") ?? null;

      /** The band that lights up under the pointer: where the item will really land. */
      const landingBand = (carried: Carry, under: string | null) => {
        if (!under || !carried.pageNumber) return under;
        const current = latest.current.state.template;
        const band = current.bands.find((candidate) => candidate.id === under);
        return band?.type === "body" ? (bandOfType(current, "pageFooter")?.id ?? null) : under;
      };

      const onMove = (move: PointerEvent) => {
        if (!moved && Math.hypot(move.clientX - start.x, move.clientY - start.y) < 4) return;
        moved = true;
        setCarrying({ item, x: move.clientX, y: move.clientY, bandId: landingBand(item, bandUnder(move.clientX, move.clientY)?.dataset.bandId ?? null) });
      };
      const onUp = (up: PointerEvent) => {
        window.removeEventListener("pointermove", onMove);
        window.removeEventListener("pointerup", onUp);
        setCarrying(null);
        if (!moved) {
          placeBelow(item); // a click places it too
          return;
        }
        let band = bandUnder(up.clientX, up.clientY);
        // A table dropped on the header or footer goes to the body: a band that repeats cannot grow.
        if (band && item.element.type === "table" && latest.current.state.template.bands.find((b) => b.id === band!.dataset.bandId)?.type !== "body") {
          band = null;
          placeBelow(item);
          setMessage("A table goes in the body, so it was placed there.");
          return;
        }
        if (!band?.dataset.bandId) return; // dropped off the page: nothing happens
        const rect = band.getBoundingClientRect();
        const scale = PX_PER_MM * latest.current.zoom;
        // The new element is centred on the pointer.
        const size = sizeOf(item.element);
        place(item, band.dataset.bandId, (up.clientX - rect.left) / scale - size.width / 2, (up.clientY - rect.top) / scale - size.height / 2);
      };
      window.addEventListener("pointermove", onMove);
      window.addEventListener("pointerup", onUp);
    },
    [place, placeBelow],
  );

  // ------------------------------------------------------------------ keyboard

  useEffect(() => {
    function onKey(event: KeyboardEvent) {
      const mod = event.ctrlKey || event.metaKey;
      if (mod && event.key.toLowerCase() === "s") {
        event.preventDefault();
        void save();
        return;
      }
      const target = event.target as HTMLElement | null;
      if (target && (target.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(target.tagName))) return;

      const current = latest.current.state;
      const selected = findElement(current.template, current.selectedId);
      if (mod && event.key.toLowerCase() === "z") {
        event.preventDefault();
        dispatch({ type: event.shiftKey ? "redo" : "undo" });
      } else if (mod && event.key.toLowerCase() === "y") {
        event.preventDefault();
        dispatch({ type: "redo" });
      } else if (event.key === "Escape") {
        dispatch({ type: "select", id: null });
      } else if (selected && isPlaced(selected.element)) {
        const { band } = selected;
        const element = selected.element;
        if (event.key === "Delete" || event.key === "Backspace") {
          event.preventDefault();
          dispatch({ type: "removeElement", id: element.id });
        } else if (mod && event.key.toLowerCase() === "d") {
          event.preventDefault();
          dispatch({ type: "duplicateElement", id: element.id });
        } else if (event.key.startsWith("Arrow")) {
          event.preventDefault();
          const step = event.shiftKey ? 5 : SNAP_MM;
          const area = printableArea(current.template.page);
          const dx = event.key === "ArrowLeft" ? -step : event.key === "ArrowRight" ? step : 0;
          const dy = event.key === "ArrowUp" ? -step : event.key === "ArrowDown" ? step : 0;
          const box = boxOf(element);
          dispatch({
            type: "updateElement",
            id: element.id,
            patch: patchFromBox(element, {
              ...box,
              x: clamp(snap(box.x + dx), 0, Math.max(0, area.width - box.width)),
              y: clamp(snap(box.y + dy), 0, Math.max(0, band.height - box.height)),
            }),
            editKey: `${element.id}:nudge`,
          });
        }
      }
    }
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [save]);

  useEffect(() => {
    if (!dirty) return;
    const warn = (event: BeforeUnloadEvent) => event.preventDefault();
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [dirty]);

  // ------------------------------------------------------------------ whole-screen states

  if (loading === "loading") {
    return (
      <main className={styles.centered}>
        <p>Opening the template…</p>
      </main>
    );
  }
  if (loading !== "ready") {
    return (
      <main className={styles.centered}>
        <h1>{loading === "missing" ? `There is no template with the key “${templateKey}”.` : (problem?.title ?? "The template could not be opened.")}</h1>
        {loading === "failed" && problem?.detail && <p>{problem.detail}</p>}
        <p>
          <Link className="btn" href="/">
            Back to templates
          </Link>
        </p>
      </main>
    );
  }

  const page = pageSize(template.page);
  const area = printableArea(template.page);

  return (
    <div className={styles.shell}>
      <link rel="stylesheet" href={`${STYLESHEET}&v=${fontVersion}`} precedence="default" />

      <header className={styles.topbar}>
        <Link className={styles.back} href="/">
          Templates
        </Link>
        <span className={styles.divider} />
        <h1 className={styles.title}>{template.name || "Untitled template"}</h1>
        <span className={styles.key}>{template.key}</span>
        <span className={styles.spacer} />

        <span className={styles.saveState} aria-live="polite">
          <span className={`${styles.dot} ${dirty ? styles.dotUnsaved : ""}`} />
          {dirty ? "Unsaved changes" : "All changes saved"}
        </span>

        <button className="btn btn-icon" aria-label="Undo" title="Undo (Ctrl+Z)" disabled={state.past.length === 0} onClick={() => dispatch({ type: "undo" })}>
          <UndoIcon />
        </button>
        <button className="btn btn-icon" aria-label="Redo" title="Redo (Ctrl+Y)" disabled={state.future.length === 0} onClick={() => dispatch({ type: "redo" })}>
          <UndoIcon flipped />
        </button>
        <span className={styles.divider} />

        <div className={styles.segmented} role="group" aria-label="What the page shows">
          <button aria-pressed={!showSample} onClick={() => setShowSample(false)}>
            Field names
          </button>
          <button aria-pressed={showSample} onClick={() => setShowSample(true)}>
            Sample data
          </button>
        </div>
        <span className={styles.divider} />

        <button className="btn btn-icon" aria-label="Zoom out" onClick={() => stepZoom(-1)}>
          −
        </button>
        <span className={styles.zoom}>{Math.round(zoom * 100)}%</span>
        <button className="btn btn-icon" aria-label="Zoom in" onClick={() => stepZoom(1)}>
          +
        </button>
        <button className="btn" onClick={fit}>
          Fit
        </button>
        <span className={styles.divider} />

        <button className="btn" disabled={busy !== null} onClick={preview}>
          {busy === "preview" ? "Rendering…" : "Preview PDF"}
        </button>
        <details className={styles.menu} ref={exportMenu}>
          <summary className="btn" aria-disabled={busy !== null}>
            {busy === "export" ? "Exporting…" : "Export"}
          </summary>
          <div className={styles.menuList}>
            <button disabled={busy !== null} onClick={() => void exportFile("pdf")}>
              PDF file
            </button>
            <button disabled={busy !== null} onClick={() => void exportFile("xlsx")}>
              Excel file
            </button>
            <hr />
            <button
              onClick={() => {
                if (exportMenu.current) exportMenu.current.open = false;
                setIntegrating(true);
              }}
            >
              Use from an application
            </button>
          </div>
        </details>
        <button className="btn" disabled={busy !== null || !dirty} onClick={() => void save()}>
          {busy === "save" ? "Saving…" : "Save draft"}
        </button>
        <button className="btn btn-primary" disabled={busy !== null} onClick={publishNow}>
          {busy === "publish" ? "Publishing…" : "Publish"}
        </button>
      </header>

      <div>
        {archived && (
          <div className={`${styles.notice} ${styles.noticeWarning}`}>
            <div className={styles.noticeBody}>
              <strong>This template is archived.</strong> It cannot be saved, published or rendered until it is restored.
            </div>
            <button className="btn" onClick={() => void restore()}>
              Restore
            </button>
          </div>
        )}
        {problem && (
          <div className={`${styles.notice} ${styles.noticeError}`} role="alert">
            <div className={styles.noticeBody}>
              <strong>{problem.title}</strong> {problem.detail}
              {problem.errors.length > 0 && (
                <ul>
                  {problem.errors.map((issue, index) => (
                    <li key={index}>
                      <code>{describe(template, issue.path)}</code>: {issue.message}
                    </li>
                  ))}
                </ul>
              )}
            </div>
            <button className="btn" onClick={() => setProblem(null)}>
              Dismiss
            </button>
          </div>
        )}
        {!problem && warnings.length > 0 && !dirty && (
          <div className={`${styles.notice} ${styles.noticeWarning}`}>
            <div className={styles.noticeBody}>
              <strong>{warnings.length === 1 ? "1 thing to check" : `${warnings.length} things to check`}</strong>
              <ul>
                {warnings.map((issue, index) => (
                  <li key={index}>
                    <code>{describe(template, issue.path)}</code>: {issue.message}
                  </li>
                ))}
              </ul>
            </div>
            <button className="btn" onClick={() => setWarnings([])}>
              Dismiss
            </button>
          </div>
        )}
      </div>

      <div className={styles.work}>
        <LeftRail
          state={state}
          dispatch={dispatch}
          assets={assets}
          assetProblem={assetProblem}
          uploading={uploading}
          onUpload={upload}
          onCarry={carry}
          onPlace={placeBelow}
          onEditData={() => setDrawerOpen(true)}
        />
        <Canvas
          state={state}
          dispatch={dispatch}
          zoom={zoom}
          showSample={showSample}
          dropBandId={carrying?.bandId ?? null}
          onPointer={onPointer}
          onViewport={onViewport}
          onEditText={() => {
            textInput.current?.focus();
            textInput.current?.select();
          }}
        />
        <Inspector state={state} dispatch={dispatch} assets={assets} fonts={fonts} onUploadFont={addFont} textInput={textInput} />
      </div>

      {drawerOpen ? (
        <DataDrawer data={template.sampleData} onChange={(data) => dispatch({ type: "setSampleData", data })} onClose={() => setDrawerOpen(false)} />
      ) : (
        <div />
      )}

      <footer className={styles.status}>
        <span aria-live="polite">{message}</span>
        <span className={styles.spacer} />
        <span ref={readout} />
        <span>
          {template.page.size} {template.page.orientation}, {trim(page.width)} × {trim(page.height)} mm, printable {trim(area.width)} × {trim(area.height)} mm
        </span>
        <span>Draft revision {state.revision}</span>
        <span>{state.publishedVersion ? `Version ${state.publishedVersion} is published` : "Not published yet"}</span>
        <button className={styles.statusButton} onClick={() => setDrawerOpen((open) => !open)}>
          {drawerOpen ? "Hide sample data" : "Sample data"}
        </button>
      </footer>

      {carrying && (
        <div className={styles.ghost} style={{ left: carrying.x, top: carrying.y }}>
          {carrying.item.label}
        </div>
      )}
      <PreviewDialog url={previewUrl} loading={busy === "preview"} onClose={closePreview} />
      <IntegrateDialog
        open={integrating}
        templateKey={templateKey}
        sampleData={template.sampleData}
        publishedVersion={state.publishedVersion}
        onClose={() => setIntegrating(false)}
      />
    </div>
  );
}

const trim = (value: number) => String(Math.round(value * 10) / 10);

/** Width and height an element about to be placed will take up. */
function sizeOf(element: NewElement): { width: number; height: number } {
  return boxOf({ ...element, id: "new" } as PlacedElement);
}

function asProblem(error: unknown): ApiProblem {
  return error instanceof ApiProblem ? error : new ApiProblem(0, "Something went wrong in the designer.", "Try again. If it keeps happening, reload the page.", []);
}

/** Turns a path from the API, such as bands[0].elements[2].text, into words a designer user recognises. */
function describe(template: ReportTemplate, path: string): string {
  if (path === "bands") return "Header and footer";
  const whole = /^(?:template\.)?bands\[(\d+)\](?:\.(.+))?$/.exec(path);
  const band = whole && !whole[2]?.startsWith("elements[") ? template.bands[Number(whole[1])] : undefined;
  if (band) return whole?.[2] ? `${BAND_NAMES[band.type]}, ${whole[2]}` : BAND_NAMES[band.type];
  const match = /^(?:template\.)?bands\[(\d+)\]\.elements\[(\d+)\](?:\.(.+))?$/.exec(path);
  const element = match ? template.bands[Number(match[1])]?.elements[Number(match[2])] : undefined;
  if (!element) return path || "Template";
  const name = `“${layerLabel(element).text.trim().slice(0, 28)}”`;
  return match?.[3] ? `${name}, ${match[3]}` : name;
}

function UndoIcon({ flipped = false }: { flipped?: boolean }) {
  return (
    <svg width="14" height="14" viewBox="0 0 14 14" fill="none" aria-hidden="true" style={flipped ? { transform: "scaleX(-1)" } : undefined}>
      <path d="M5 2.5 2 5.5l3 3" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
      <path d="M2.5 5.5H8a3.5 3.5 0 0 1 0 7H5.5" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" />
    </svg>
  );
}
