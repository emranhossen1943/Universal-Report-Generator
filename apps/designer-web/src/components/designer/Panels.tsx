"use client";

import { useEffect, useRef, useState } from "react";
import styles from "./designer.module.css";

/** The sample data as editable JSON. Valid edits apply at once; invalid text is kept but not applied. */
export function DataDrawer({
  data,
  onChange,
  onClose,
}: {
  data: Record<string, unknown> | undefined;
  onChange: (data: Record<string, unknown>) => void;
  onClose: () => void;
}) {
  const current = JSON.stringify(data ?? {});
  // What is being typed only counts while the data it was typed against still stands.
  // Undo, redo or a reload replaces it with the data as it now is.
  const [draft, setDraft] = useState<{ text: string; against: string } | null>(null);
  const text = draft && draft.against === current ? draft.text : JSON.stringify(data ?? {}, null, 2);
  const error = problemWith(text);

  function edit(value: string) {
    const parsed = parse(value);
    setDraft({ text: value, against: parsed ? JSON.stringify(parsed) : current });
    if (parsed) onChange(parsed);
  }

  return (
    <section className={styles.drawer} aria-label="Sample data">
      <div className={styles.drawerHead}>
        <span className={styles.drawerTitle}>Sample data</span>
        {error ? (
          <span className={styles.drawerError} role="alert">
            {error}
          </span>
        ) : (
          <span className={styles.drawerNote}>Used on the page and in previews. A host application sends its own data when it renders.</span>
        )}
        <button className="btn" onClick={onClose}>
          Close
        </button>
      </div>
      <textarea
        className={styles.drawerText}
        aria-label="Sample data as JSON"
        spellCheck={false}
        value={text}
        onChange={(event) => edit(event.target.value)}
      />
    </section>
  );
}

function parse(text: string): Record<string, unknown> | null {
  try {
    const value: unknown = JSON.parse(text);
    return value !== null && typeof value === "object" && !Array.isArray(value) ? (value as Record<string, unknown>) : null;
  } catch {
    return null;
  }
}

function problemWith(text: string): string | null {
  try {
    const value: unknown = JSON.parse(text);
    return value !== null && typeof value === "object" && !Array.isArray(value) ? null : "Sample data must be a JSON object, in curly braces.";
  } catch (problem) {
    return `Not valid JSON yet: ${(problem as Error).message}`;
  }
}

/** Shows the PDF the server rendered. What is shown here is exactly what a host application will receive. */
export function PreviewDialog({ url, loading, onClose }: { url: string | null; loading: boolean; onClose: () => void }) {
  const dialog = useRef<HTMLDialogElement>(null);
  const open = loading || url !== null;

  useEffect(() => {
    const node = dialog.current;
    if (!node) return;
    if (open && !node.open) node.showModal();
    if (!open && node.open) node.close();
  }, [open]);

  return (
    <dialog className={styles.dialog} ref={dialog} onClose={onClose} aria-label="PDF preview">
      <div className={styles.dialogInner}>
        <div className={styles.dialogHead}>
          <span className={styles.dialogTitle}>PDF preview</span>
          <span className={styles.spacer} />
          {url && (
            <a className="btn" href={url} target="_blank" rel="noreferrer">
              Open in a new tab
            </a>
          )}
          <button className="btn" onClick={onClose}>
            Close
          </button>
        </div>
        <div className={styles.dialogBody}>{url ? <iframe src={url} title="PDF preview" /> : <p>Rendering the PDF…</p>}</div>
      </div>
    </dialog>
  );
}

type Sample = { name: string; note: string; code: string };

/** Ready-to-copy requests for this template, in the languages a host application is most likely written in. */
function samplesFor(templateKey: string, sampleData: unknown): Sample[] {
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";
  const data = JSON.stringify(sampleData ?? {}, null, 2);
  const indented = (spaces: number) => data.replace(/\n/g, "\n" + " ".repeat(spaces));
  const body = `{\n  "template": "${templateKey}",\n  "format": "pdf",\n  "timeZone": "${zone}",\n  "data": ${indented(2)}\n}`;
  return [
    {
      name: "curl",
      note: "From a terminal. The file that comes back is the PDF.",
      code: `curl -X POST <report-service-url>/api/v1/reports/render \\\n  -H "X-Api-Key: $REPORT_API_KEY" \\\n  -H "Content-Type: application/json" \\\n  -o ${templateKey}.pdf \\\n  -d @- <<'JSON'\n${body}\nJSON`,
    },
    {
      name: "C#",
      note: "Any .NET version with HttpClient. Replace myData with what your application read from its own database.",
      code: `using var http = new HttpClient { BaseAddress = new Uri("<report-service-url>") };\nhttp.DefaultRequestHeaders.Add("X-Api-Key", apiKey);\n\nvar request = new { template = "${templateKey}", format = "pdf", timeZone = "${zone}", data = myData };\nusing var response = await http.PostAsJsonAsync("/api/v1/reports/render", request);\nresponse.EnsureSuccessStatusCode();\nawait File.WriteAllBytesAsync("${templateKey}.pdf", await response.Content.ReadAsByteArrayAsync());`,
    },
    {
      name: "JavaScript",
      note: "On a server (Node.js 18 or newer). Do not call the service from a browser: the API key must stay secret.",
      code: `const response = await fetch("<report-service-url>/api/v1/reports/render", {\n  method: "POST",\n  headers: { "X-Api-Key": process.env.REPORT_API_KEY, "Content-Type": "application/json" },\n  body: JSON.stringify({ template: "${templateKey}", format: "pdf", timeZone: "${zone}", data: myData }),\n});\nif (!response.ok) throw new Error((await response.json()).title);\nconst pdf = Buffer.from(await response.arrayBuffer());`,
    },
    {
      name: "Many at once",
      note: "One request, one document for each item. Ask for the job until it has finished, then download the archive.",
      code: `POST <report-service-url>/api/v1/jobs\n{\n  "template": "${templateKey}",\n  "format": "pdf",\n  "items": [\n    { "name": "first-document", "data": { } },\n    { "name": "second-document", "data": { } }\n  ]\n}\n\nGET <report-service-url>/api/v1/jobs/{id}          until "status" is "succeeded"\nGET <report-service-url>/api/v1/jobs/{id}/output   a zip with one file for each item`,
    },
    { name: "The data it expects", note: "The template's sample data. Send your own in the same shape.", code: data },
  ];
}

/** How an application gets this report: the request to send, ready to copy. */
export function IntegrateDialog({
  open,
  templateKey,
  sampleData,
  publishedVersion,
  onClose,
}: {
  open: boolean;
  templateKey: string;
  sampleData: unknown;
  publishedVersion: number | null;
  onClose: () => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [tab, setTab] = useState(0);
  const [copied, setCopied] = useState<number | null>(null);

  useEffect(() => {
    const node = dialog.current;
    if (!node) return;
    if (open && !node.open) node.showModal();
    if (!open && node.open) node.close();
  }, [open]);

  const samples = samplesFor(templateKey, sampleData);
  const sample = samples[tab];
  return (
    <dialog className={`${styles.dialog} ${styles.integrate}`} ref={dialog} onClose={onClose} aria-label="Use this report from an application">
      <div className={styles.dialogInner}>
        <div className={styles.dialogHead}>
          <span className={styles.dialogTitle}>Use this report from an application</span>
          <span className={styles.spacer} />
          <button className="btn" onClick={onClose}>
            Close
          </button>
        </div>
        <div className={styles.integrateBody}>
          <p>
            An application sends its own data with the key <code>{templateKey}</code> and gets the file back. Use <code>&quot;format&quot;: &quot;xlsx&quot;</code> for a spreadsheet.{" "}
            {publishedVersion ? `Applications get version ${publishedVersion}, the latest published.` : "Publish the template first: applications get the latest published version, never the draft."}
          </p>
          <div className={styles.segmented} role="group" aria-label="Examples">
            {samples.map((entry, index) => (
              <button key={entry.name} aria-pressed={tab === index} onClick={() => setTab(index)}>
                {entry.name}
              </button>
            ))}
          </div>
          <p className={styles.integrateNote}>{sample.note}</p>
          <pre className={styles.code} tabIndex={0}>
            {sample.code}
          </pre>
          <div className={styles.layerActions}>
            <button
              className="btn"
              onClick={() => {
                void navigator.clipboard?.writeText(sample.code).then(() => setCopied(tab));
              }}
            >
              {copied === tab ? "Copied" : "Copy"}
            </button>
          </div>
          <p className={styles.integrateNote}>
            Replace &lt;report-service-url&gt; with the address of your reporting service, and keep the API key in your secret store.
          </p>
        </div>
      </div>
    </dialog>
  );
}
