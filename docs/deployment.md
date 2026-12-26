# Deployment guide

What the platform needs to run outside a development machine, and every setting it reads.

**Read this first.** Nothing here has been deployed yet. The settings below are taken from the
code and are exact. The parts that have never been run are marked **not verified**.

## The pieces

``` text
people ──► designer (Next.js)  ──►  reporting API (ASP.NET Core)  ──►  SQL Server
                                          │
applications ─────────────────────────────┤
                                          └──►  Gotenberg (Chromium)   prints HTML to PDF
```

| Piece | What it is | Reached by |
| --- | --- | --- |
| Reporting API | `services/report-api`, .NET 10 | The designer and your applications. Not the public |
| Designer | `apps/designer-web`, Node.js 20.9 or newer | People who design reports, through a browser |
| Database | SQL Server | The API only |
| PDF renderer | A [Gotenberg](https://gotenberg.dev) container, version 8 | The API only |

- The browser never talks to the API. The designer's server calls it and adds the API key, so
  the key never reaches a browser.
- Put both web pieces behind HTTPS. In a production build the designer's session cookie is
  marked secure, so sign-in works over HTTPS only.
- Gotenberg needs no access to anything. The HTML it prints carries its fonts and pictures
  inside it, so run the container with network access blocked, as shown below.

## Reporting API

Settings are read the ASP.NET Core way: `appsettings.json`, then environment variables, where
`:` becomes `__` (`Database__ConnectionString`).

| Setting | Meaning | Default |
| --- | --- | --- |
| `Database:ConnectionString` | SQL Server connection string | Empty: must be set |
| `Database:MigrateOnStartup` | Apply database migrations when the service starts | `false` |
| `Pdf:Renderer` | `Gotenberg`, or `LocalChromium` for a machine with Chrome and no containers | `Gotenberg` |
| `Pdf:GotenbergUrl` | Where Gotenberg listens | `http://127.0.0.1:3000` |
| `Pdf:BrowserChannel` | For `LocalChromium`: `chrome` or `msedge` | `chrome` |
| `Pdf:MaxParallel` | Renders at the same time. Others wait, and the wait counts towards their time | 4 |
| `Pdf:TimeoutSeconds` | Time allowed for one inline render | 5 |
| `Jobs:MaxItems` | Most documents in one job | 500 |
| `Jobs:MaxQueued` | Most jobs waiting at once | 100 |
| `Jobs:ItemTimeoutSeconds` | Time allowed for one document of a job | 60 |
| `Jobs:OutputHours` | How long a job's output can be downloaded | 24 |
| `Jobs:WebhookHosts` | Hosts a job's webhook may call. Empty switches webhooks off | Empty |
| `ApiKeys` | The keys, each with the tenant it belongs to. See below | Empty: nobody can call |
| `Swagger:Enabled` | Serve the Swagger page at `/swagger`. The page needs no key to open; the routes it calls still do | `false` |

### API keys and tenants

``` json
"ApiKeys": [
  { "Key": "a long random value", "TenantId": "acme", "Name": "Designer" },
  { "Key": "another long random value", "TenantId": "acme", "Name": "HR application" }
]
```

- A key belongs to one tenant. Templates, images, fonts and jobs of one tenant are never
  visible through another tenant's key.
- Give the designer and each application a key of its own, so one can be changed without the
  others.
- Generate keys with a cryptographic random source, 32 bytes or more. Supply them through
  your secret store as environment variables (`ApiKeys__0__Key`, `ApiKeys__0__TenantId`, …),
  not in a file in the repository.
- A key carries no role. Any key of a tenant can do everything for that tenant.
- `GET /api/v1/health` needs no key. It answers with the renderer that is configured.

### Database

- Run the migrations as a deploy step: `dotnet ef database update --project services/report-api`.
  `MigrateOnStartup` is a convenience for development.
- The database holds templates and their published versions, images, fonts, and the status
  and output of jobs. Outputs are removed when they expire. Back it up: published versions are
  the record of what every report looked like.
- **The data applications send is never stored.** A job's data is held in memory until its
  documents are made.

### One instance

Run **one** instance of the API. Waiting jobs are held in the memory of the process that
accepted them, and one worker makes them in turn. A second instance would work for inline
renders and would not see the first one's jobs. If the process restarts, jobs that were
waiting or running end as `failed` with a message that says to send them again.

### Logs

One line for each request: method, path, status, time, tenant, request size and correlation
id. Request data is not logged. Send `X-Correlation-Id` from an application to find its
request; the service answers with the same id.

## PDF renderer

Docker and Podman run the same image. It was tested in Podman; there, write `podman` for `docker`:

``` text
docker run -d --restart unless-stopped --name gotenberg -p 127.0.0.1:3000:3000 docker.io/gotenberg/gotenberg:8 \
  gotenberg --api-timeout=90s --chromium-auto-start=true --chromium-disable-javascript=true \
  --chromium-deny-private-ips=true --chromium-deny-public-ips=true \
  --libreoffice-disable-routes=true --api-disable-download-from=true
```

Do not leave the options out. Without them the container runs scripts and opens network
addresses for the documents it prints.

| Option | Why |
| --- | --- |
| `--api-timeout=90s` | The default stops a render after 30 seconds. Keep it above `Jobs:ItemTimeoutSeconds` |
| `--chromium-auto-start=true` | Starts Chromium with the container, not with the first report |
| `--chromium-disable-javascript=true` | Reports have no scripts, so none may run |
| `--chromium-deny-private-ips=true`, `--chromium-deny-public-ips=true` | A document can reach no address, inside or outside your network |
| `--libreoffice-disable-routes=true`, `--api-disable-download-from=true` | Switches off features the platform does not use |

`127.0.0.1:3000` makes the container reachable from its own machine only. If the API runs
elsewhere, publish the port on a private network and set `Pdf:GotenbergUrl`. On Windows, write
`127.0.0.1` and not `localhost`, which can add 2 seconds to each new connection.

Run on a development machine with Gotenberg 8.40.0 in Podman, it printed the three
[acceptance reports](../samples/acceptance-reports/README.md) the same as local Chrome:
[decision 0015](decisions/0015-gotenberg-verified.md) has the figures. **Not verified** on a
server. Two things to know when you set the limits:

- It took about twice as long as local Chrome. The 5 seconds of `Pdf:TimeoutSeconds` were
  enough for about 50 pages, and for 8 two-page reports at once but not 12.
- A table of 5,000 rows took 28 seconds as a job. One of 10,800 rows did not finish in the 60
  seconds of `Jobs:ItemTimeoutSeconds`.

Another version of the image needs a Chromium of version 131 or newer, for page numbers.

`LocalChromium` is a supported fallback for a host without containers. It needs Google Chrome
or Microsoft Edge installed, keeps one browser open, and blocks all network access from the
pages it prints.

## Designer

``` text
cd apps/designer-web
npm ci
npm run build
npm run start                     # listens on port 3100
```

Settings are environment variables, read on the server only.

| Variable | Meaning |
| --- | --- |
| `REPORT_API_URL` | Where the reporting API listens |
| `REPORT_API_KEY` | The designer's API key. It decides which tenant the designer works on |
| `AUTH_SECRET` | Signs the session cookie. At least 32 random characters. Changing it signs everyone out |
| `AUTH_URL` | The address people reach the designer at, such as `https://designer.example.com`. Needed behind a reverse proxy |
| `AUTH_OIDC_ISSUER`, `AUTH_OIDC_CLIENT_ID`, `AUTH_OIDC_CLIENT_SECRET` | Sign-in through your identity provider |
| `AUTH_OIDC_SCOPES` | Scopes to ask for. Default `openid profile email` |
| `AUTH_ALLOWED_EMAILS`, `AUTH_ALLOWED_DOMAINS` | Optional, comma-separated: only these people or domains may sign in |
| `AUTH_LOCAL_USER`, `AUTH_LOCAL_PASSWORD` | One local account, for development and small trusted teams |
| `AUTH_MODE` | `off` switches sign-in off. Only for a machine nobody else can reach |

### Sign-in

- **OpenID Connect** is the way for production. Register the designer with your identity
  provider as a confidential web application with the redirect address
  `<AUTH_URL>/api/auth/oidc/callback`. The flow is authorization code with PKCE.
  **Not verified** against a real provider; it is unit-tested against a stand-in.
- Without `AUTH_ALLOWED_EMAILS` or `AUTH_ALLOWED_DOMAINS`, everyone your identity provider
  lets in can use the designer. Set one of them unless the provider already restricts the
  application to the right people.
- A session lasts 8 hours. There are no roles: everyone who signs in can change every
  template of the designer's tenant.
- One designer serves one tenant, the one its API key belongs to. Run one designer for each
  tenant.

## Before going live

- [ ] HTTPS in front of the designer and the API.
- [ ] API keys and `AUTH_SECRET` generated randomly and kept in a secret store.
- [ ] The development keys in `appsettings.Development.json` are not used anywhere.
- [ ] Gotenberg started with the options above, and the three acceptance reports printed on the server.
- [ ] Sign-in run once against your identity provider, with the allow-list set.
- [ ] Database migrations applied as a deploy step, and backups in place.
- [ ] `Jobs:WebhookHosts` lists only hosts you run, or is left empty.
- [ ] The API is not reachable from the public internet, only from the designer and your applications.
- [ ] Limits (`Pdf:*`, `Jobs:*`) set from a load test with your own reports.
