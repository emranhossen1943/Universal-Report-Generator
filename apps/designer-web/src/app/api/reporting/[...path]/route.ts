import type { NextRequest } from "next/server";
import { sessionOf } from "@/lib/auth/server";

/**
 * Forwards the designer's calls to the reporting API and adds the API key on the server,
 * so the key never reaches the browser. Only the routes the designer needs are forwarded,
 * and only for someone who is signed in.
 */

const API_URL = process.env.REPORT_API_URL ?? "http://localhost:5080";
const API_KEY = process.env.REPORT_API_KEY ?? "";

const ALLOWED = [/^templates(\/|$)/, /^assets(\/|$)/, /^reports\/preview$/, /^designer\/stylesheet$/, /^designer\/starters(\/[a-z0-9-]+)?$/, /^fonts(\/|$)/, /^schema\/template\.json$/, /^health$/];
const REQUEST_HEADERS = ["content-type", "if-match", "accept", "x-correlation-id"];
const RESPONSE_HEADERS = ["content-type", "etag", "location", "content-disposition", "x-correlation-id", "cache-control"];

function problem(status: number, title: string, detail: string): Response {
  return Response.json({ title, status, detail }, { status, headers: { "content-type": "application/problem+json" } });
}

async function forward(request: NextRequest, context: RouteContext<"/api/reporting/[...path]">): Promise<Response> {
  // The proxy in front of the app has already checked. This is the check that counts.
  if (!(await sessionOf(request))) return problem(401, "Sign in to continue.", "Your session has ended. Sign in again.");

  const { path } = await context.params;
  const route = path.join("/");
  if (!ALLOWED.some((pattern) => pattern.test(route))) return problem(404, "Not found.", "The designer does not use this route.");

  const target = new URL(`/api/v1/${path.map(encodeURIComponent).join("/")}${request.nextUrl.search}`, API_URL);
  const headers = new Headers({ "X-Api-Key": API_KEY });
  for (const name of REQUEST_HEADERS) {
    const value = request.headers.get(name);
    if (value) headers.set(name, value);
  }

  let upstream: Response;
  try {
    const hasBody = request.method !== "GET" && request.method !== "HEAD";
    upstream = await fetch(target, {
      method: request.method,
      headers,
      body: hasBody ? await request.arrayBuffer() : undefined,
      cache: "no-store",
    });
  } catch {
    return problem(502, "The reporting service cannot be reached.", `Nothing answered at ${API_URL}. Start the API, then try again.`);
  }

  const out = new Headers();
  for (const name of RESPONSE_HEADERS) {
    const value = upstream.headers.get(name);
    if (value) out.set(name, value);
  }
  return new Response(upstream.body, { status: upstream.status, headers: out });
}

export const GET = forward;
export const POST = forward;
export const PUT = forward;
export const DELETE = forward;
