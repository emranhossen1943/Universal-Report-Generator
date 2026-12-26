import { NextResponse, type NextRequest } from "next/server";
import { authConfig } from "@/lib/auth/config";
import { SESSION_COOKIE, readSessionToken } from "@/lib/auth/session";

/**
 * Stands in front of every page and route of the designer. Without a valid session, a page request goes to the
 * sign-in page and an API request is refused. The routes that do the work check the session again themselves.
 */
export async function proxy(request: NextRequest) {
  const config = authConfig();
  if (!config.enabled) return NextResponse.next();

  const { pathname, search } = request.nextUrl;
  if (pathname === "/sign-in" || pathname.startsWith("/api/auth/")) return NextResponse.next();
  if (await readSessionToken(request.cookies.get(SESSION_COOKIE)?.value, config.secret)) return NextResponse.next();

  if (pathname.startsWith("/api/")) {
    return NextResponse.json(
      { title: "Sign in to continue.", status: 401, detail: "Your session has ended. Sign in again." },
      { status: 401, headers: { "content-type": "application/problem+json" } },
    );
  }
  const target = request.nextUrl.clone();
  target.pathname = "/sign-in";
  target.search = pathname === "/" ? "" : `?next=${encodeURIComponent(pathname + search)}`;
  return NextResponse.redirect(target);
}

export const config = {
  // Everything except the framework's own static files.
  matcher: ["/((?!_next/static|_next/image|favicon.ico).*)"],
};
