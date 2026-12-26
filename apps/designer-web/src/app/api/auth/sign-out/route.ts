import { NextResponse, type NextRequest } from "next/server";
import { publicOrigin } from "@/lib/auth/server";
import { SESSION_COOKIE, sessionCookieOptions } from "@/lib/auth/session";

/** Ends the session on this browser. */
export async function POST(request: NextRequest) {
  const response = NextResponse.redirect(new URL("/sign-in", publicOrigin(request)), 303);
  response.cookies.set(SESSION_COOKIE, "", sessionCookieOptions(0));
  return response;
}
