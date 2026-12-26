import { createLocalJWKSet, jwtVerify, type JSONWebKeySet } from "jose";
import type { AuthConfig } from "./config";
import type { Session } from "./session";

/**
 * Sign-in through an OpenID Connect provider: the authorization code flow with PKCE.
 * The designer never sees a password. It sends the person to the provider, and gets back a signed statement
 * of who they are, which it checks against the provider's published keys.
 */

type Provider = { authorization_endpoint: string; token_endpoint: string; jwks_uri: string; issuer: string };

/** What is remembered between sending someone to the provider and their return, in a short-lived signed cookie. */
export type Pending = { state: string; nonce: string; verifier: string; next: string };

export const PENDING_COOKIE = "ur_signin";
export const PENDING_SECONDS = 10 * 60;

const base64url = (bytes: Uint8Array) => Buffer.from(bytes).toString("base64url");
export const randomToken = () => base64url(crypto.getRandomValues(new Uint8Array(32)));

async function sha256(text: string): Promise<string> {
  return base64url(new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text))));
}

export async function discover(issuer: string, fetcher: typeof fetch = fetch): Promise<Provider> {
  const response = await fetcher(`${issuer}/.well-known/openid-configuration`, { cache: "no-store" });
  if (!response.ok) throw new Error("The identity provider did not answer.");
  const provider = (await response.json()) as Provider;
  if (!provider.authorization_endpoint || !provider.token_endpoint || !provider.jwks_uri) throw new Error("The identity provider's settings are incomplete.");
  return provider;
}

/** The address to send the person to, and what to remember until they come back. */
export async function startSignIn(
  oidc: NonNullable<AuthConfig["oidc"]>,
  redirectUri: string,
  next: string,
  fetcher: typeof fetch = fetch,
): Promise<{ url: string; pending: Pending }> {
  const provider = await discover(oidc.issuer, fetcher);
  const pending: Pending = { state: randomToken(), nonce: randomToken(), verifier: randomToken(), next };
  const url = new URL(provider.authorization_endpoint);
  url.search = new URLSearchParams({
    response_type: "code",
    client_id: oidc.clientId,
    redirect_uri: redirectUri,
    scope: oidc.scopes,
    state: pending.state,
    nonce: pending.nonce,
    code_challenge: await sha256(pending.verifier),
    code_challenge_method: "S256",
  }).toString();
  return { url: url.toString(), pending };
}

/**
 * Finishes the sign-in: swaps the code for the provider's statement, and accepts it only when it was signed by
 * the provider, made for this designer, made for this very attempt, and not expired.
 */
export async function finishSignIn(
  oidc: NonNullable<AuthConfig["oidc"]>,
  redirectUri: string,
  query: { code: string | null; state: string | null },
  pending: Pending | null,
  fetcher: typeof fetch = fetch,
): Promise<Session> {
  if (!pending || !query.code || !query.state || query.state !== pending.state) throw new Error("The sign-in did not come back as it was sent. Start again.");

  const provider = await discover(oidc.issuer, fetcher);
  const tokenResponse = await fetcher(provider.token_endpoint, {
    method: "POST",
    headers: { "Content-Type": "application/x-www-form-urlencoded", Accept: "application/json" },
    body: new URLSearchParams({
      grant_type: "authorization_code",
      code: query.code,
      redirect_uri: redirectUri,
      client_id: oidc.clientId,
      client_secret: oidc.clientSecret,
      code_verifier: pending.verifier,
    }),
    cache: "no-store",
  });
  if (!tokenResponse.ok) throw new Error("The identity provider refused the sign-in.");
  const tokens = (await tokenResponse.json()) as { id_token?: string };
  if (!tokens.id_token) throw new Error("The identity provider sent no identity.");

  const keysResponse = await fetcher(provider.jwks_uri, { cache: "no-store" });
  if (!keysResponse.ok) throw new Error("The identity provider's keys could not be read.");
  const keys = createLocalJWKSet((await keysResponse.json()) as JSONWebKeySet);
  const { payload } = await jwtVerify(tokens.id_token, keys, { issuer: provider.issuer ?? oidc.issuer, audience: oidc.clientId });
  if (payload.nonce !== pending.nonce) throw new Error("The sign-in did not come back as it was sent. Start again.");
  if (typeof payload.sub !== "string") throw new Error("The identity provider sent no identity.");

  const email = typeof payload.email === "string" ? payload.email : undefined;
  const name = typeof payload.name === "string" && payload.name.trim() ? payload.name : (email ?? payload.sub);
  return { sub: payload.sub, name, email };
}
