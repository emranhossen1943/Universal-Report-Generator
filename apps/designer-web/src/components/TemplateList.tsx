"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { Fragment, useEffect, useState, type FormEvent } from "react";
import {
  ApiProblem,
  archiveTemplate,
  createTemplate,
  currentUser,
  duplicateTemplate,
  getStarter,
  listStarters,
  listTemplates,
  restoreTemplate,
  type StarterInfo,
  type TemplateSummary,
} from "@/lib/api";
import { slugify, starterTemplate } from "@/lib/editorState";
import styles from "./templates.module.css";

const asMessage = (error: unknown, fallback: string) => {
  const failure = error instanceof ApiProblem ? error : null;
  return failure ? [failure.title, ...failure.errors.map((issue) => (issue.path ? `${issue.path}: ${issue.message}` : issue.message))].join(" ") : fallback;
};

/** The home screen: every template of this tenant, and a way to start a new one. */
export function TemplateList() {
  const router = useRouter();
  const [templates, setTemplates] = useState<TemplateSummary[] | null>(null);
  const [loadProblem, setLoadProblem] = useState<ApiProblem | null>(null);
  const [name, setName] = useState("");
  const [key, setKey] = useState<string | null>(null); // null until the user edits the key by hand
  const [creating, setCreating] = useState(false);
  const [starters, setStarters] = useState<StarterInfo[]>([]);
  const [startFrom, setStartFrom] = useState(""); // "" is a blank page
  const [createProblem, setCreateProblem] = useState<string | null>(null);
  const [search, setSearch] = useState("");
  const [archived, setArchived] = useState(false);
  /** The template a copy is being named for, with the copy's name and key. */
  const [copying, setCopying] = useState<{ of: string; name: string; key: string | null } | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [rowProblem, setRowProblem] = useState<string | null>(null);
  const [notice, setNotice] = useState("");

  const [attempt, setAttempt] = useState(0);
  const [user, setUser] = useState<{ name: string; canSignOut: boolean } | null>(null);

  useEffect(() => {
    let cancelled = false;
    void currentUser().then((who) => !cancelled && setUser(who));
    listStarters()
      .then((list) => !cancelled && setStarters(list))
      .catch(() => undefined); // without the list a new template starts from a blank page
    return () => {
      cancelled = true;
    };
  }, []);

  useEffect(() => {
    let cancelled = false;
    listTemplates(archived)
      .then((list) => !cancelled && setTemplates(list.items))
      .catch((error: unknown) => !cancelled && setLoadProblem(error instanceof ApiProblem ? error : new ApiProblem(0, "The templates could not be loaded.", null, [])));
    return () => {
      cancelled = true;
    };
  }, [attempt, archived]);

  const reload = () => {
    setLoadProblem(null);
    setAttempt((count) => count + 1);
  };

  const show = (which: boolean) => {
    if (which === archived) return;
    setTemplates(null);
    setCopying(null);
    setRowProblem(null);
    setArchived(which);
  };

  const effectiveKey = key ?? slugify(name);

  async function create(event: FormEvent) {
    event.preventDefault();
    setCreating(true);
    setCreateProblem(null);
    try {
      const template = startFrom ? { ...(await getStarter(startFrom)), key: effectiveKey, name: name.trim() } : starterTemplate(effectiveKey, name.trim());
      const created = await createTemplate(template);
      router.push(`/templates/${created.key}`);
    } catch (error) {
      setCreateProblem(asMessage(error, "The template could not be created."));
      setCreating(false);
    }
  }

  /** Runs an action on one template, then loads the list again. */
  async function act(templateKey: string, action: () => Promise<unknown>, done: string, fallback: string) {
    setBusy(templateKey);
    setRowProblem(null);
    try {
      await action();
      setNotice(done);
      setCopying(null);
      reload();
    } catch (error) {
      setRowProblem(asMessage(error, fallback));
    } finally {
      setBusy(null);
    }
  }

  const term = search.trim().toLowerCase();
  const visible = (templates ?? []).filter((template) => !term || template.name.toLowerCase().includes(term) || template.key.includes(term));
  const copyKey = copying ? (copying.key ?? slugify(copying.name)) : "";

  return (
    <main className={styles.page}>
      <div className={styles.head}>
        <div>
          <h1 className={styles.heading}>Report templates</h1>
          <p className={styles.lede}>Design a report once. Any application can then fill it with its own data.</p>
        </div>
        <span className={styles.spacer} />
        {user?.canSignOut && (
          <form className={styles.who} method="post" action="/api/auth/sign-out">
            <span className={styles.muted}>Signed in as {user.name}</span>
            <button className="btn">Sign out</button>
          </form>
        )}
      </div>

      <form className={styles.create} onSubmit={create}>
        <label>
          <span className={styles.label}>Name of the new template</span>
          <input className="input" value={name} maxLength={200} placeholder="Employee salary report" onChange={(event) => setName(event.target.value)} required />
        </label>
        <label>
          <span className={styles.label}>Key that applications call it by</span>
          <input
            className="input"
            value={effectiveKey}
            maxLength={100}
            pattern="[a-z0-9]+(-[a-z0-9]+)*"
            title="Lowercase letters, digits and single hyphens"
            placeholder="employee-salary-report"
            onChange={(event) => setKey(event.target.value)}
            required
          />
        </label>
        <label>
          <span className={styles.label}>Start from</span>
          <select className="input" value={startFrom} onChange={(event) => setStartFrom(event.target.value)}>
            <option value="">A blank page</option>
            {starters.map((starter) => (
              <option key={starter.key} value={starter.key}>
                {starter.name}
              </option>
            ))}
          </select>
        </label>
        <button className="btn btn-primary" disabled={creating || !name.trim() || !effectiveKey}>
          {creating ? "Creating…" : "Create template"}
        </button>
        {startFrom && <p className={styles.startHint}>{starters.find((starter) => starter.key === startFrom)?.description} You can change everything in it.</p>}
        {createProblem && (
          <p className={styles.problem} role="alert">
            {createProblem}
          </p>
        )}
      </form>

      <div className={styles.tools}>
        <input className="input" type="search" value={search} placeholder="Find a template by name or key" aria-label="Find a template" onChange={(event) => setSearch(event.target.value)} />
        <div className={styles.switch} role="group" aria-label="Which templates to list">
          <button aria-pressed={!archived} onClick={() => show(false)}>
            In use
          </button>
          <button aria-pressed={archived} onClick={() => show(true)}>
            Archived
          </button>
        </div>
        <span className={styles.muted} aria-live="polite">
          {notice}
        </span>
      </div>
      {rowProblem && (
        <p className={styles.problem} role="alert">
          {rowProblem}
        </p>
      )}

      {loadProblem ? (
        <div className={styles.empty} role="alert">
          <strong>{loadProblem.title}</strong>
          {loadProblem.detail}
          <p style={{ marginTop: 12 }}>
            <button className="btn" onClick={reload}>
              Try again
            </button>
          </p>
        </div>
      ) : templates === null ? (
        <p className={styles.muted}>Loading templates…</p>
      ) : templates.length === 0 ? (
        <div className={styles.empty}>
          <strong>{archived ? "Nothing is archived" : "No templates yet"}</strong>
          {archived ? "A template you archive is kept here, with all its versions, until you restore it." : "Name your first template above to start designing."}
        </div>
      ) : visible.length === 0 ? (
        <div className={styles.empty}>
          <strong>No template matches “{search.trim()}”</strong>
          Try part of its name or its key.
        </div>
      ) : (
        <table className={styles.table}>
          <thead>
            <tr>
              <th>Name</th>
              <th>Key</th>
              <th>Published</th>
              <th>{archived ? "Archived" : "Last saved"}</th>
              <th aria-label="Actions" />
            </tr>
          </thead>
          <tbody>
            {visible.map((template) => (
              <Fragment key={template.key}>
                <tr>
                  <td>
                    <Link className={styles.name} href={`/templates/${template.key}`}>
                      {template.name}
                    </Link>
                  </td>
                  <td className={styles.muted}>{template.key}</td>
                  <td className={styles.muted}>{template.publishedVersion ? `Version ${template.publishedVersion}` : "Not yet"}</td>
                  <td className={styles.muted}>{new Date(archived && template.archivedAt ? template.archivedAt : template.updatedAt).toLocaleString()}</td>
                  <td className={styles.actions}>
                    {archived ? (
                      <button
                        className="btn"
                        disabled={busy !== null}
                        onClick={() => act(template.key, () => restoreTemplate(template.key), `${template.name} is in use again`, "The template could not be restored.")}
                      >
                        Restore
                      </button>
                    ) : (
                      <>
                        <button className="btn" disabled={busy !== null} onClick={() => setCopying({ of: template.key, name: `${template.name} (copy)`, key: null })}>
                          Duplicate
                        </button>
                        <button
                          className="btn"
                          disabled={busy !== null}
                          title="Hides the template and stops it rendering. It can be restored."
                          onClick={() => act(template.key, () => archiveTemplate(template.key), `${template.name} was archived. It is under Archived.`, "The template could not be archived.")}
                        >
                          Archive
                        </button>
                      </>
                    )}
                  </td>
                </tr>
                {copying?.of === template.key && (
                  <tr>
                    <td colSpan={5}>
                      <form
                        className={styles.copy}
                        onSubmit={(event) => {
                          event.preventDefault();
                          void act(template.key, () => duplicateTemplate(template.key, copyKey, copying.name.trim()), `Copy made: ${copying.name.trim()}`, "The copy could not be made.");
                        }}
                      >
                        <label>
                          <span className={styles.label}>Name of the copy</span>
                          <input className="input" value={copying.name} maxLength={200} autoFocus onChange={(event) => setCopying({ ...copying, name: event.target.value })} required />
                        </label>
                        <label>
                          <span className={styles.label}>Its key</span>
                          <input
                            className="input"
                            value={copyKey}
                            maxLength={100}
                            pattern="[a-z0-9]+(-[a-z0-9]+)*"
                            title="Lowercase letters, digits and single hyphens"
                            onChange={(event) => setCopying({ ...copying, key: event.target.value })}
                            required
                          />
                        </label>
                        <button className="btn btn-primary" disabled={busy !== null || !copying.name.trim() || !copyKey}>
                          {busy === template.key ? "Copying…" : "Make the copy"}
                        </button>
                        <button type="button" className="btn" onClick={() => setCopying(null)}>
                          Cancel
                        </button>
                      </form>
                    </td>
                  </tr>
                )}
              </Fragment>
            ))}
          </tbody>
        </table>
      )}
    </main>
  );
}
