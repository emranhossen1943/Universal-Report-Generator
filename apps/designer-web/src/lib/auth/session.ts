import { SignJWT, jwtVerify } from "jose";

/** Who is signed in. Kept in a signed cookie; nothing about it is stored on the server. */
export type Session = { sub: string; name: string; email?: string };

export const SESSION_COOKIE = "ur_session";
/** A working day. After it the person signs in again. */
export const SESSION_SECONDS = 8 * 60 * 60;

export async function createSessionToken(session: Session, secret: Uint8Array, now = Date.now()): Promise<string> {
  return new SignJWT({ name: session.name, email: session.email })
    .setProtectedHeader({ alg: "HS256" })
    .setSubject(session.sub)
    .setIssuedAt(Math.floor(now / 1000))
    .setExpirationTime(Math.floor(now / 1000) + SESSION_SECONDS)
    .sign(secret);
}

/** The session a cookie holds, or null when it is missing, altered, signed with another key or past its time. */
export async function readSessionToken(token: string | undefined, secret: Uint8Array | null): Promise<Session | null> {
  if (!token || !secret) return null;
  try {
    const { payload } = await jwtVerify(token, secret, { algorithms: ["HS256"] });
    if (typeof payload.sub !== "string" || typeof payload.name !== "string") return null;
    return { sub: payload.sub, name: payload.name, email: typeof payload.email === "string" ? payload.email : undefined };
  } catch {
    return null;
  }
}

/** How the session cookie is set: not readable by scripts, sent only to this site, and only over HTTPS outside development. */
export function sessionCookieOptions(maxAge = SESSION_SECONDS) {
  return { httpOnly: true, sameSite: "lax" as const, secure: process.env.NODE_ENV === "production", path: "/", maxAge };
}

/** Signs a small value for a short time, so it can travel in a cookie and be trusted on its return. */
export async function seal(value: Record<string, string>, secret: Uint8Array, seconds: number): Promise<string> {
  return new SignJWT(value).setProtectedHeader({ alg: "HS256" }).setExpirationTime(Math.floor(Date.now() / 1000) + seconds).sign(secret);
}

export async function unseal<T extends Record<string, string>>(token: string | undefined, secret: Uint8Array | null, fields: (keyof T)[]): Promise<T | null> {
  if (!token || !secret) return null;
  try {
    const { payload } = await jwtVerify(token, secret, { algorithms: ["HS256"] });
    return fields.every((field) => typeof payload[field as string] === "string") ? (payload as unknown as T) : null;
  } catch {
    return null;
  }
}
