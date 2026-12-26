import { NextResponse, type NextRequest } from "next/server";
import { authConfig, emailAllowed, safeNext } from "@/lib/auth/config";
import { PENDING_COOKIE, finishSignIn, type Pending } from "@/lib/auth/oidc";
import { publicOrigin } from "@/lib/auth/server";
import { SESSION_COOKIE, createSessionToken, sessionCookieOptions, unseal } from "@/lib/auth/session";

/** The person comes back from the identity provider. Their identity is checked, and a session begins. */
export async function GET(request: NextRequest) {
  const config = authConfig();
  const origin = publicOrigin(request);
  const fail = (error: string) => {
    const response = NextResponse.redirect(new URL(`/sign-in?error=${error}`, origin));
    response.cookies.set(PENDING_COOKIE, "", sessionCookieOptions(0));
    return response;
  };
  if (!config.enabled || !config.oidc || !config.secret) return fail("unavailable");

  const pending = await unseal<Pending>(request.cookies.get(PENDING_COOKIE)?.value, config.secret, ["state", "nonce", "verifier", "next"]);
  let session;
  try {
    const query = { code: request.nextUrl.searchParams.get("code"), state: request.nextUrl.searchParams.get("state") };
    session = await finishSignIn(config.oidc, `${origin}/api/auth/oidc/callback`, query, pending);
  } catch {
    return fail("provider");
  }
  if (!emailAllowed(config, session.email)) return fail("notallowed");

  const response = NextResponse.redirect(new URL(safeNext(pending?.next), origin));
  response.cookies.set(SESSION_COOKIE, await createSessionToken(session, config.secret), sessionCookieOptions());
  response.cookies.set(PENDING_COOKIE, "", sessionCookieOptions(0));
  return response;
}
