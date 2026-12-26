import { createHash, timingSafeEqual } from "node:crypto";
import type { NextRequest } from "next/server";
import { authConfig } from "./config";
import { SESSION_COOKIE, readSessionToken, type Session } from "./session";

/** The person signed in on this request, or null. With sign-in switched off, everyone is the same local person. */
export async function sessionOf(request: NextRequest): Promise<Session | null> {
  const config = authConfig();
  if (!config.enabled) return { sub: "local", name: "Local use" };
  return readSessionToken(request.cookies.get(SESSION_COOKIE)?.value, config.secret);
}

/** The address this designer is reached at, for links that leave it and come back. AUTH_URL when set, else the request's own. */
export function publicOrigin(request: NextRequest): string {
  return (process.env.AUTH_URL?.trim().replace(/\/+$/, "") || request.nextUrl.origin);
}

/** Compares two secrets without giving away, by how long it takes, how much of a guess was right. */
export function sameSecret(a: string, b: string): boolean {
  const digest = (value: string) => createHash("sha256").update(value, "utf8").digest();
  return timingSafeEqual(digest(a), digest(b));
}

// A few wrong passwords are a typing mistake; many are a guesser. Counted per address, in memory.
const attempts = new Map<string, { count: number; until: number }>();
const WINDOW_MS = 5 * 60 * 1000;
const MAX_ATTEMPTS = 10;

/** False when this address has failed too often lately and must wait. */
export function mayAttempt(address: string, now = Date.now()): boolean {
  const entry = attempts.get(address);
  return !entry || entry.until < now || entry.count < MAX_ATTEMPTS;
}

export function noteFailure(address: string, now = Date.now()): void {
  const entry = attempts.get(address);
  if (!entry || entry.until < now) attempts.set(address, { count: 1, until: now + WINDOW_MS });
  else entry.count++;
  if (attempts.size > 10_000) for (const [key, value] of attempts) if (value.until < now) attempts.delete(key);
}

export const clientAddress = (request: NextRequest) => request.headers.get("x-forwarded-for")?.split(",")[0]?.trim() || "direct";
