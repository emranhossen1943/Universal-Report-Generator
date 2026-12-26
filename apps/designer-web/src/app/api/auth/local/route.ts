import { NextResponse, type NextRequest } from "next/server";
import { authConfig, safeNext } from "@/lib/auth/config";
import { clientAddress, mayAttempt, noteFailure, publicOrigin, sameSecret } from "@/lib/auth/server";
import { SESSION_COOKIE, createSessionToken, sessionCookieOptions } from "@/lib/auth/session";

/** Sign-in with the one local account. Meant for development and small trusted teams; production uses OpenID Connect. */
export async function POST(request: NextRequest) {
  const config = authConfig();
  const form = await request.formData();
  const next = safeNext(String(form.get("next") ?? ""));
  const back = (error: string) => {
    const url = new URL("/sign-in", publicOrigin(request));
    url.searchParams.set("error", error);
    if (next !== "/") url.searchParams.set("next", next);
    return NextResponse.redirect(url, 303);
  };

  if (!config.enabled || !config.local || !config.secret) return back("unavailable");
  const address = clientAddress(request);
  if (!mayAttempt(address)) return back("wait");

  const user = String(form.get("user") ?? "");
  const password = String(form.get("password") ?? "");
  // Both are compared in full, whichever is wrong, so the answer takes the same time either way.
  const ok = [sameSecret(user, config.local.user), sameSecret(password, config.local.password)].every(Boolean);
  if (!ok) {
    noteFailure(address);
    return back("wrong");
  }

  const response = NextResponse.redirect(new URL(next, publicOrigin(request)), 303);
  response.cookies.set(SESSION_COOKIE, await createSessionToken({ sub: `local:${config.local.user}`, name: config.local.user }, config.secret), sessionCookieOptions());
  return response;
}
