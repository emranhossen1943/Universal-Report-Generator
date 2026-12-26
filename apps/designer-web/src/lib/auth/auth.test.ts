import { SignJWT, exportJWK, generateKeyPair } from "jose";
import { describe, expect, it } from "vitest";
import { authConfig, configProblem, emailAllowed, safeNext } from "./config";
import { finishSignIn, startSignIn, type Pending } from "./oidc";
import { SESSION_SECONDS, createSessionToken, readSessionToken, seal, unseal } from "./session";

const secret = new TextEncoder().encode("a-test-secret-that-is-long-enough-0123456789");
const other = new TextEncoder().encode("another-secret-that-is-long-enough-987654321");

describe("how sign-in is configured", () => {
  it("is on unless switched off, and needs a secret and a way in", () => {
    expect(configProblem(authConfig({}))).toMatch(/AUTH_SECRET/);
    expect(configProblem(authConfig({ AUTH_SECRET: "short" }))).toMatch(/AUTH_SECRET/);
    expect(configProblem(authConfig({ AUTH_SECRET: "x".repeat(32) }))).toMatch(/No way to sign in/);
    expect(configProblem(authConfig({ AUTH_SECRET: "x".repeat(32), AUTH_LOCAL_USER: "a", AUTH_LOCAL_PASSWORD: "b" }))).toBeNull();
    expect(configProblem(authConfig({ AUTH_MODE: "off" }))).toBeNull();
    expect(authConfig({ AUTH_MODE: " OFF " }).enabled).toBe(false);
  });

  it("reads the identity provider only when all three of its settings are there", () => {
    expect(authConfig({ AUTH_OIDC_ISSUER: "https://id.test/", AUTH_OIDC_CLIENT_ID: "c" }).oidc).toBeNull();
    expect(authConfig({ AUTH_OIDC_ISSUER: "https://id.test/", AUTH_OIDC_CLIENT_ID: "c", AUTH_OIDC_CLIENT_SECRET: "s" }).oidc).toEqual({
      issuer: "https://id.test",
      clientId: "c",
      clientSecret: "s",
      scopes: "openid profile email",
    });
  });

  it("lets in everyone the provider lets in, unless a list of people or domains is set", () => {
    expect(emailAllowed(authConfig({}), undefined)).toBe(true);
    const listed = authConfig({ AUTH_ALLOWED_EMAILS: "Asha@Example.com", AUTH_ALLOWED_DOMAINS: "reports.test" });
    expect(emailAllowed(listed, "asha@example.com")).toBe(true);
    expect(emailAllowed(listed, "bilal@reports.test")).toBe(true);
    expect(emailAllowed(listed, "bilal@example.com")).toBe(false);
    expect(emailAllowed(listed, "someone@evil.test@reports.test.evil.example")).toBe(false);
    expect(emailAllowed(listed, undefined)).toBe(false);
  });

  it("sends people only to a page of the designer after signing in", () => {
    expect(safeNext("/templates/payslip?x=1")).toBe("/templates/payslip?x=1");
    for (const next of [null, "", "https://evil.example/", "//evil.example", "/\\evil.example", "templates", "/api/reporting/templates"]) expect(safeNext(next)).toBe("/");
  });
});

describe("the session", () => {
  it("is read back from its own token", async () => {
    const token = await createSessionToken({ sub: "u1", name: "Asha", email: "asha@example.com" }, secret);
    expect(await readSessionToken(token, secret)).toEqual({ sub: "u1", name: "Asha", email: "asha@example.com" });
  });

  it("is refused when it is missing, altered, signed with another key, or past its time", async () => {
    const token = await createSessionToken({ sub: "u1", name: "Asha" }, secret);
    expect(await readSessionToken(undefined, secret)).toBeNull();
    expect(await readSessionToken(token, null)).toBeNull();
    expect(await readSessionToken(token, other)).toBeNull();
    expect(await readSessionToken(token.slice(0, -4) + "AAAA", secret)).toBeNull();
    const [head, body, signature] = token.split(".");
    const forged = [head, Buffer.from(JSON.stringify({ ...JSON.parse(Buffer.from(body, "base64url").toString()), name: "Admin" })).toString("base64url"), signature].join(".");
    expect(await readSessionToken(forged, secret)).toBeNull();
    const old = await createSessionToken({ sub: "u1", name: "Asha" }, secret, Date.now() - (SESSION_SECONDS + 60) * 1000);
    expect(await readSessionToken(old, secret)).toBeNull();
  });

  it("refuses a token that claims no signature", async () => {
    const unsigned = [Buffer.from('{"alg":"none"}').toString("base64url"), Buffer.from('{"sub":"u1","name":"Admin"}').toString("base64url"), ""].join(".");
    expect(await readSessionToken(unsigned, secret)).toBeNull();
  });

  it("seals a small value for a short time", async () => {
    const sealed = await seal({ state: "s", next: "/" }, secret, 60);
    expect(await unseal<{ state: string; next: string }>(sealed, secret, ["state", "next"])).toMatchObject({ state: "s", next: "/" });
    expect(await unseal(sealed, other, ["state"])).toBeNull();
    expect(await unseal(sealed, secret, ["state", "missing"])).toBeNull();
  });
});

describe("sign-in through an identity provider", async () => {
  const oidc = { issuer: "https://id.test", clientId: "designer", clientSecret: "shh", scopes: "openid profile email" };
  const redirect = "https://designer.test/api/auth/oidc/callback";
  const { publicKey, privateKey } = await generateKeyPair("RS256");
  const jwk = { ...(await exportJWK(publicKey)), kid: "k1", alg: "RS256", use: "sig" };
  const stranger = await generateKeyPair("RS256");

  /** A stand-in for the provider: its settings, its keys, and a token endpoint that hands out the given identity. */
  function provider(idToken: string, seen: { body?: URLSearchParams } = {}): typeof fetch {
    return (async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);
      if (url === "https://id.test/.well-known/openid-configuration") {
        return Response.json({ issuer: "https://id.test", authorization_endpoint: "https://id.test/authorize", token_endpoint: "https://id.test/token", jwks_uri: "https://id.test/keys" });
      }
      if (url === "https://id.test/keys") return Response.json({ keys: [jwk] });
      if (url === "https://id.test/token") {
        seen.body = new URLSearchParams(String(init?.body));
        return Response.json({ id_token: idToken });
      }
      return new Response("not found", { status: 404 });
    }) as typeof fetch;
  }

  const identity = (claims: Record<string, unknown>, key = privateKey, expires = "5m") =>
    new SignJWT(claims).setProtectedHeader({ alg: "RS256", kid: "k1" }).setIssuer("https://id.test").setAudience("designer").setSubject("user-1").setIssuedAt().setExpirationTime(expires).sign(key);

  const pending: Pending = { state: "state-1", nonce: "nonce-1", verifier: "verifier-1", next: "/templates/payslip" };

  it("sends the person to the provider with a state, a nonce and a code challenge, and no secret", async () => {
    const { url, pending: made } = await startSignIn(oidc, redirect, "/templates/payslip", provider(""));
    const query = new URL(url).searchParams;
    expect(url.startsWith("https://id.test/authorize?")).toBe(true);
    expect(Object.fromEntries(query)).toMatchObject({ response_type: "code", client_id: "designer", redirect_uri: redirect, scope: "openid profile email", code_challenge_method: "S256" });
    expect(query.get("state")).toBe(made.state);
    expect(query.get("nonce")).toBe(made.nonce);
    expect(query.get("code_challenge")).not.toBe(made.verifier); // the challenge is a hash; the verifier stays here
    expect(url).not.toContain("shh");
    expect(made.next).toBe("/templates/payslip");
  });

  it("accepts an identity the provider signed for this designer and this attempt", async () => {
    const seen: { body?: URLSearchParams } = {};
    const session = await finishSignIn(oidc, redirect, { code: "code-1", state: "state-1" }, pending, provider(await identity({ nonce: "nonce-1", name: "Asha Rahman", email: "asha@example.com" }), seen));
    expect(session).toEqual({ sub: "user-1", name: "Asha Rahman", email: "asha@example.com" });
    expect(Object.fromEntries(seen.body!)).toMatchObject({ grant_type: "authorization_code", code: "code-1", code_verifier: "verifier-1", client_id: "designer", redirect_uri: redirect });
  });

  it("refuses a return that does not match what was sent", async () => {
    const good = provider(await identity({ nonce: "nonce-1" }));
    await expect(finishSignIn(oidc, redirect, { code: "c", state: "another-state" }, pending, good)).rejects.toThrow(/did not come back/);
    await expect(finishSignIn(oidc, redirect, { code: "c", state: "state-1" }, null, good)).rejects.toThrow(/did not come back/);
    await expect(finishSignIn(oidc, redirect, { code: null, state: "state-1" }, pending, good)).rejects.toThrow(/did not come back/);
    await expect(finishSignIn(oidc, redirect, { code: "c", state: "state-1" }, pending, provider(await identity({ nonce: "someone-elses" })))).rejects.toThrow(/did not come back/);
  });

  it("refuses an identity signed by someone else, made for another application, or expired", async () => {
    const attempt = (token: string) => finishSignIn(oidc, redirect, { code: "c", state: "state-1" }, pending, provider(token));
    await expect(attempt(await identity({ nonce: "nonce-1" }, stranger.privateKey))).rejects.toThrow();
    const elsewhere = await new SignJWT({ nonce: "nonce-1" }).setProtectedHeader({ alg: "RS256", kid: "k1" }).setIssuer("https://id.test").setAudience("another-app").setSubject("user-1").setExpirationTime("5m").sign(privateKey);
    await expect(attempt(elsewhere)).rejects.toThrow();
    const wrongIssuer = await new SignJWT({ nonce: "nonce-1" }).setProtectedHeader({ alg: "RS256", kid: "k1" }).setIssuer("https://evil.test").setAudience("designer").setSubject("user-1").setExpirationTime("5m").sign(privateKey);
    await expect(attempt(wrongIssuer)).rejects.toThrow();
    await expect(attempt(await identity({ nonce: "nonce-1" }, privateKey, "-1m"))).rejects.toThrow();
  });
});
