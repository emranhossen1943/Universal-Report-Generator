# 0012: Sign-in for the designer

- **Status:** Done for a local account. OpenID Connect is built and not verified against a real provider.
- **Date:** 24 December 2026

## What was built

| Part | What it does |
| --- | --- |
| Gate | `src/proxy.ts` sends anyone without a session to the sign-in page. The route that forwards to the reporting API checks the session again and answers `401` without one. |
| Session | A signed cookie (HS256), 8 hours, `httpOnly`, `sameSite=lax`, and `secure` in a production build. |
| OpenID Connect | Authorization code flow with PKCE, state and nonce, through the organisation's identity provider. An optional list of people or domains who may come in. |
| Local account | One name and password from the environment, for development and small trusted teams. Attempts are limited. |
| Sign-in page | Shows the ways that are configured, and says plainly what is missing when none is. |
| Sign out | From the home screen. |

## As run

A script signed in over HTTP with the local account and checked each of these:

- A page without a session redirects to the sign-in page, and the API route answers `401`.
- A wrong name or password is refused.
- After sign-in, `next` returns to the page that was asked for. A `next` that points to
  another site is ignored.
- The cookie is `httpOnly`. A forged cookie with `alg: none` is refused.
- Sign out ends the session.

In the browser, sign-in with the local account opened the template that had been asked for.

## Decisions

| Decision | Why |
| --- | --- |
| The designer signs people in, not the reporting API | The API is for applications and keeps one simple rule: a key belongs to a tenant. People belong to the organisation's own identity provider. |
| The API key never reaches the browser | The designer's server adds it. A person who signs out, or is removed at the identity provider, has nothing left that works. |
| A session in a signed cookie, no session store | Nothing more to deploy. The price is that a session cannot be withdrawn before its 8 hours end, except by changing `AUTH_SECRET`, which signs everyone out. |
| A small library for tokens only (`jose`, MIT), and the flow written here | The flow is short, and the designer needs none of a full authentication framework's other parts. Every step has a unit test against a stand-in provider. |
| No silent default | Without `AUTH_SECRET`, or with no way to sign in configured, nobody gets in and the page says what to set. `AUTH_MODE=off` must be written out. |

## Known limitations

- **OpenID Connect has never been run against a real identity provider.** Run it once before
  relying on it; see the deployment guide.
- No roles. Everyone who signs in can change and publish every template of the tenant.
- No record of who changed or published a template.
- One designer serves one tenant, the one its API key belongs to.
- The limit on sign-in attempts is kept in memory, in one process.
