/**
 * How people sign in to the designer. Read from the environment on the server, never sent to the browser.
 *
 *  - OpenID Connect, for production: AUTH_OIDC_ISSUER, AUTH_OIDC_CLIENT_ID, AUTH_OIDC_CLIENT_SECRET.
 *  - One local account, for development and small trusted teams: AUTH_LOCAL_USER, AUTH_LOCAL_PASSWORD.
 *  - AUTH_MODE=off switches sign-in off. Only for a machine nobody else can reach.
 *
 * AUTH_SECRET signs the session. Without it nobody can sign in.
 */
export type AuthConfig = {
  /** False when AUTH_MODE=off: every request is let through. */
  enabled: boolean;
  /** The key sessions are signed with, or null when it is missing or too short to be safe. */
  secret: Uint8Array | null;
  oidc: { issuer: string; clientId: string; clientSecret: string; scopes: string } | null;
  local: { user: string; password: string } | null;
  /** When set, only these addresses and domains may sign in through OpenID Connect. */
  allowedEmails: string[];
  allowedDomains: string[];
};

const list = (value: string | undefined) =>
  (value ?? "")
    .split(",")
    .map((entry) => entry.trim().toLowerCase())
    .filter(Boolean);

export function authConfig(env: Record<string, string | undefined> = process.env): AuthConfig {
  const secret = env.AUTH_SECRET ?? "";
  const issuer = env.AUTH_OIDC_ISSUER?.trim().replace(/\/+$/, "");
  return {
    enabled: env.AUTH_MODE?.trim().toLowerCase() !== "off",
    secret: secret.length >= 32 ? new TextEncoder().encode(secret) : null,
    oidc:
      issuer && env.AUTH_OIDC_CLIENT_ID && env.AUTH_OIDC_CLIENT_SECRET
        ? { issuer, clientId: env.AUTH_OIDC_CLIENT_ID, clientSecret: env.AUTH_OIDC_CLIENT_SECRET, scopes: env.AUTH_OIDC_SCOPES?.trim() || "openid profile email" }
        : null,
    local: env.AUTH_LOCAL_USER && env.AUTH_LOCAL_PASSWORD ? { user: env.AUTH_LOCAL_USER, password: env.AUTH_LOCAL_PASSWORD } : null,
    allowedEmails: list(env.AUTH_ALLOWED_EMAILS),
    allowedDomains: list(env.AUTH_ALLOWED_DOMAINS),
  };
}

/** Why sign-in cannot work as configured, in words for the person setting the designer up. Null when it can. */
export function configProblem(config: AuthConfig): string | null {
  if (!config.enabled) return null;
  if (!config.secret) return "AUTH_SECRET is missing or shorter than 32 characters. Set it to a long random value.";
  if (!config.oidc && !config.local) return "No way to sign in is configured. Set the AUTH_OIDC_ values for your identity provider, or AUTH_LOCAL_USER and AUTH_LOCAL_PASSWORD.";
  return null;
}

/** Whether a person with this address may use the designer. With no list set, everyone the identity provider lets in may. */
export function emailAllowed(config: AuthConfig, email: string | undefined): boolean {
  if (config.allowedEmails.length === 0 && config.allowedDomains.length === 0) return true;
  const address = (email ?? "").trim().toLowerCase();
  if (!address.includes("@")) return false;
  return config.allowedEmails.includes(address) || config.allowedDomains.includes(address.slice(address.lastIndexOf("@") + 1));
}

/**
 * Where to send someone after signing in: only a path inside the designer. An address that leads elsewhere
 * ("//other.example", "https://...") is replaced by the home page, so a sign-in link cannot be used to send
 * a person to another site.
 */
export function safeNext(next: string | null | undefined): string {
  if (!next || !next.startsWith("/") || next.startsWith("//") || next.includes("\\") || next.startsWith("/api/")) return "/";
  return next;
}
