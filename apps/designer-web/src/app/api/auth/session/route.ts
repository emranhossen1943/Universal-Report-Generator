import type { NextRequest } from "next/server";
import { authConfig } from "@/lib/auth/config";
import { sessionOf } from "@/lib/auth/server";

/** Who is signed in, for the page to show. */
export async function GET(request: NextRequest) {
  const session = await sessionOf(request);
  if (!session) return Response.json({ title: "Not signed in." }, { status: 401 });
  return Response.json({ name: session.name, email: session.email ?? null, canSignOut: authConfig().enabled }, { headers: { "cache-control": "no-store" } });
}
