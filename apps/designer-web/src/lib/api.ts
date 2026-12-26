import type { ReportTemplate } from "./types/template";

/** Client for the reporting API, called through this app's own /api/reporting proxy. Shapes follow docs/api-contract.md. */

const BASE = "/api/reporting";

export type Issue = { path: string; message: string };

export type TemplateSummary = {
  key: string;
  name: string;
  description: string | null;
  draftRevision: number;
  publishedVersion: number | null;
  createdAt: string;
  updatedAt: string;
  /** Set for an archived template: it is hidden and cannot be rendered until it is restored. */
  archivedAt?: string | null;
};

export type TemplateDetail = TemplateSummary & { draft: ReportTemplate; warnings: Issue[] };

export type TemplateList = { items: TemplateSummary[]; total: number; page: number; pageSize: number };

/** A problem response from the API, ready to show to the user. */
export class ApiProblem extends Error {
  constructor(
    readonly status: number,
    readonly title: string,
    readonly detail: string | null,
    readonly errors: Issue[],
  ) {
    super(title);
  }
}

async function toProblem(response: Response): Promise<ApiProblem> {
  try {
    const body = await response.json();
    return new ApiProblem(response.status, body.title ?? "The request failed.", body.detail ?? null, body.errors ?? []);
  } catch {
    return new ApiProblem(response.status, "The request failed.", `The service answered ${response.status}.`, []);
  }
}

async function call(path: string, init?: RequestInit): Promise<Response> {
  let response: Response;
  try {
    response = await fetch(`${BASE}${path}`, { cache: "no-store", ...init });
  } catch {
    throw new ApiProblem(0, "The designer could not reach its server.", "Check your connection and try again.", []);
  }
  if (response.status === 401 && typeof window !== "undefined") {
    // The session has ended. Come back here after signing in again.
    // A full page load, not a client-side move: the request has to pass the sign-in gate again.
    const signIn = new URL("/sign-in", window.location.origin);
    signIn.searchParams.set("next", window.location.pathname + window.location.search);
    window.location.href = signIn.toString();
    throw new ApiProblem(401, "Sign in to continue.", "Your session has ended.", []);
  }
  if (!response.ok) throw await toProblem(response);
  return response;
}

/** Who is signed in, or null. */
export async function currentUser(): Promise<{ name: string; email: string | null; canSignOut: boolean } | null> {
  try {
    const response = await fetch("/api/auth/session", { cache: "no-store" });
    return response.ok ? await response.json() : null;
  } catch {
    return null;
  }
}

const json = (body: unknown): RequestInit => ({ body: JSON.stringify(body), headers: { "Content-Type": "application/json" } });

export async function listTemplates(archived = false): Promise<TemplateList> {
  return (await call(`/templates?pageSize=200${archived ? "&archived=true" : ""}`)).json();
}

/** Makes a new template from another's draft. The copy starts unpublished. */
export async function duplicateTemplate(key: string, copyKey: string, name: string): Promise<TemplateDetail> {
  return (await call(`/templates/${encodeURIComponent(key)}/duplicate`, { method: "POST", ...json({ key: copyKey, name }) })).json();
}

/** Archives a template: it leaves the list and can no longer be rendered. Nothing is deleted. */
export async function archiveTemplate(key: string): Promise<void> {
  await call(`/templates/${encodeURIComponent(key)}`, { method: "DELETE" });
}

export async function restoreTemplate(key: string): Promise<TemplateDetail> {
  return (await call(`/templates/${encodeURIComponent(key)}/restore`, { method: "POST" })).json();
}

export async function getTemplate(key: string): Promise<TemplateDetail> {
  return (await call(`/templates/${encodeURIComponent(key)}`)).json();
}

export async function createTemplate(template: ReportTemplate): Promise<TemplateDetail> {
  return (await call("/templates", { method: "POST", ...json(template) })).json();
}

export async function saveDraft(template: ReportTemplate, revision: number): Promise<TemplateDetail> {
  const init = json(template);
  return (
    await call(`/templates/${encodeURIComponent(template.key)}/draft`, {
      method: "PUT",
      body: init.body,
      headers: { ...init.headers, "If-Match": `"${revision}"` },
    })
  ).json();
}

export async function publish(key: string): Promise<{ key: string; version: number; publishedAt: string }> {
  return (await call(`/templates/${encodeURIComponent(key)}/publish`, { method: "POST" })).json();
}

/** Renders the template as it stands in the designer, saved or not, and returns the PDF. */
export async function previewPdf(template: ReportTemplate): Promise<Blob> {
  return previewFile(template, "pdf");
}

/** The same, as a PDF or as a spreadsheet, with the template's sample data. What a host application would receive. */
export async function previewFile(template: ReportTemplate, format: "pdf" | "xlsx"): Promise<Blob> {
  return (await call("/reports/preview", { method: "POST", ...json({ template, format }) })).blob();
}

// ---------------------------------------------------------------------- asset library

export type AssetInfo = {
  key: string;
  fileName: string;
  contentType: string;
  /** Pixels. */
  width: number;
  height: number;
  sizeBytes: number;
  createdAt: string;
};

export async function listAssets(): Promise<AssetInfo[]> {
  return ((await (await call("/assets")).json()) as { items: AssetInfo[] }).items;
}

/** Uploads an image under a new key. An existing key is refused: images are never replaced. */
export async function uploadAsset(key: string, file: Blob, fileName: string): Promise<AssetInfo> {
  return (
    await call(`/assets/${encodeURIComponent(key)}?name=${encodeURIComponent(fileName)}`, {
      method: "PUT",
      body: file,
      headers: { "Content-Type": file.type || "application/octet-stream" },
    })
  ).json();
}

// ------------------------------------------------------------------- starters

export type StarterInfo = { key: string; name: string; description: string | null };

/** The templates a new one can start from. */
export async function listStarters(): Promise<StarterInfo[]> {
  return ((await (await call("/designer/starters")).json()) as { items: StarterInfo[] }).items;
}

/** One starter, whole: a template with its sample data. The caller gives it a key and a name of its own. */
export async function getStarter(key: string): Promise<ReportTemplate> {
  return (await call(`/designer/starters/${encodeURIComponent(key)}`)).json();
}

// ---------------------------------------------------------------------- fonts

export type FontInfo = { family: string; weight: number; style: string; file: string; source: "built-in" | "uploaded" };

/** Every face the tenant can use: the built-in fonts and the ones it has uploaded. */
export async function listFonts(): Promise<FontInfo[]> {
  return ((await (await call("/fonts")).json()) as { items: FontInfo[] }).items;
}

/** Uploads one face of a font. A face that exists is refused: fonts are never replaced. */
export async function uploadFont(family: string, weight: 400 | 700, italic: boolean, file: Blob, fileName: string): Promise<FontInfo> {
  const query = `weight=${weight}&italic=${italic}&name=${encodeURIComponent(fileName)}`;
  return (await call(`/fonts/${encodeURIComponent(family)}?${query}`, { method: "PUT", body: file, headers: { "Content-Type": "application/octet-stream" } })).json();
}

/** Where the designer loads a library image from. The PDF embeds the same bytes. */
export const assetUrl = (key: string) => `${BASE}/assets/${encodeURIComponent(key)}`;
