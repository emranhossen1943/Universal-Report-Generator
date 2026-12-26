import { NextResponse, type NextRequest } from "next/server";
import { authConfig, safeNext } from "@/lib/auth/config";
import { PENDING_COOKIE, PENDING_SECONDS, startSignIn } from "@/lib/auth/oidc";
import { publicOrigin } from "@/lib/auth/server";
import { seal, sessionCookieOptions } from "@/lib/auth/session";

/** Sends the person to the identity provider, remembering what is needed to trust their return. */
export async function GET(request: NextRequest) {
  const config = authConfig();
  const origin = publicOrigin(request);
  if (!config.enabled || !config.oidc || !config.secret) return NextResponse.redirect(new URL("/sign-in?error=unavailable", origin));
  try {
    const next = safeNext(request.nextUrl.searchParams.get("next"));
    const { url, pending } = await startSignIn(config.oidc, `${origin}/api/auth/oidc/callback`, next);
    const response = NextResponse.redirect(url);
    response.cookies.set(PENDING_COOKIE, await seal(pending, config.secret, PENDING_SECONDS), sessionCookieOptions(PENDING_SECONDS));
    return response;
  } catch {
    return NextResponse.redirect(new URL("/sign-in?error=provider", origin));
  }
}
