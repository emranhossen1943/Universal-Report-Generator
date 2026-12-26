# API contract

Version 1 of the reporting service's REST API. Routes marked **Slice** are implemented in the
Phase 1 end-to-end slice. Routes marked **Planned** are agreed in shape and built in later
phases. The service also publishes this contract as OpenAPI at `/openapi/v1.json`.

On a development machine, `http://localhost:5080/swagger` shows the same contract as a page where
every route can be tried. Press **Authorize** and enter an API key first. The page is served only
where `Swagger:Enabled` is `true`.

## Conventions

| Topic | Rule |
| --- | --- |
| Base path | `/api/v1` |
| Format | JSON, UTF-8. Property names are camelCase. |
| Authentication | `X-Api-Key` header. Each key belongs to one tenant. `/health` needs no key. |
| Tenancy | Every template, version and job belongs to the caller's tenant. Another tenant's data answers `404`, never `403`, so its existence is not revealed. |
| Correlation | `X-Correlation-Id` is echoed back, or generated when absent. It appears in every log line for the request. |
| Concurrency | A draft has an integer `revision`, returned as the `ETag` header. Saving a draft requires `If-Match`. |
| Times | ISO 8601 in UTC. |

### Errors

Errors use problem details (`application/problem+json`, RFC 9457):

``` json
{
  "type": "https://universal-reporting/errors/validation",
  "title": "The template is not valid.",
  "status": 422,
  "detail": "2 problems were found.",
  "correlationId": "c1f0…",
  "errors": [
    { "path": "bands[0].elements[1].width", "message": "Must be greater than 0." },
    { "path": "bands[0].elements[2].text", "message": "Placeholder '{{sum(amount)}}' is not supported yet. Use a field path such as {{employee.name}}." }
  ]
}
```

| Status | Meaning |
| --- | --- |
| `400` | The request body is not valid JSON. |
| `401` | The API key is missing or unknown. |
| `404` | The template or version does not exist for this tenant. |
| `409` | Conflict: the key already exists, there is nothing to publish, or the template has no published version. |
| `412` | `If-Match` does not match the draft's current revision. Someone else saved first. |
| `413` | The request is larger than the limit. |
| `422` | The template or request failed validation, or uses a feature not supported yet. |
| `428` | `If-Match` is required and was not sent. |
| `502` | The PDF renderer failed. |
| `504` | The render exceeded its time budget and was cancelled. |

Internal paths, stack traces and exception details are never returned.

### Warnings

A valid template can still carry warnings, such as an element that extends beyond its band.
Responses that return a template include them:

``` json
"warnings": [ { "path": "bands[0].elements[0]", "message": "Extends 4 mm beyond the printable width." } ]
```

## Resources

### Template summary

``` json
{
  "key": "employee-salary",
  "name": "Employee Salary Report",
  "description": null,
  "draftRevision": 7,
  "publishedVersion": 3,
  "createdAt": "2026-12-24T08:00:00Z",
  "updatedAt": "2026-12-24T09:30:00Z"
}
```

`publishedVersion` is `null` until the template is first published.

### Template detail

A summary plus the draft document and its warnings:

``` json
{
  "key": "employee-salary",
  "name": "Employee Salary Report",
  "draftRevision": 7,
  "publishedVersion": 3,
  "createdAt": "…", "updatedAt": "…",
  "draft": { "schemaVersion": "1.0", "key": "employee-salary", "…": "…" },
  "warnings": []
}
```

The document format is described in `docs/template-schema.md`.

## Templates

| Method and route | Status | Purpose |
| --- | --- | --- |
| `POST /templates` | Slice | Create a template. The body is the template document. |
| `GET /templates` | Slice | List templates. |
| `GET /templates/{key}` | Slice | Get the template with its draft. |
| `PUT /templates/{key}/draft` | Slice | Save the draft. |
| `POST /templates/{key}/publish` | Slice | Publish the draft as the next version. |
| `GET /templates/{key}/versions` | Slice | List published versions. |
| `GET /templates/{key}/versions/{version}` | Slice | Get one published version. |
| `POST /templates/{key}/duplicate` | Built | Copy a template under a new key. |
| `DELETE /templates/{key}` | Built | Archive a template. |
| `POST /templates/{key}/restore` | Built | Bring an archived template back. |

### `POST /templates`

- Body: a template document.
- `201 Created` with the template detail, a `Location` header and an `ETag`.
- `409` when the key is already used by this tenant. `422` when the document is not valid.

### `GET /templates`

- Query: `search` (matches key and name), `page` (default 1), `pageSize` (default 50, maximum 200),
  `archived` (`true` lists the archived templates instead of the ones in use).
- `200` with `{ "items": [ summary ], "total": 12, "page": 1, "pageSize": 50 }`.

### `GET /templates/{key}`

- `200` with the template detail and an `ETag` holding the draft revision.

### `PUT /templates/{key}/draft`

- Headers: `If-Match: "7"`.
- Body: a template document. Its `key` must equal the key in the route.
- `200` with the template detail at the new revision.
- `412` when the revision has moved on, `428` when `If-Match` is missing, `422` when invalid.

Saving never changes a published version.

### `POST /templates/{key}/publish`

- No body.
- `201 Created` with `{ "key": "employee-salary", "version": 4, "publishedAt": "…" }`.
- `409` when the draft is identical to the latest published version.

A published version is immutable.

### `GET /templates/{key}/versions`

- `200` with `{ "items": [ { "version": 4, "publishedAt": "…" } ] }`, newest first.

### `GET /templates/{key}/versions/{version}`

- `200` with `{ "key": "…", "version": 4, "publishedAt": "…", "template": { … } }`.

### `POST /templates/{key}/duplicate`

``` json
{ "key": "employee-salary-2027", "name": "Employee salary 2027" }
```

- Copies the template's draft under the new key and name. The copy starts as a draft with no
  published version.
- `201 Created` with the copy's template detail.
- `409` when the new key is already used. `422` when the key or name is not valid.

### `DELETE /templates/{key}`

- Archives the template. Nothing is deleted: the draft and every published version are kept.
- `204 No Content`.
- An archived template is left out of the list, cannot be saved or published, and **does not
  render**: those requests are answered with `410 Gone`. Its key stays taken.

### `POST /templates/{key}/restore`

- Brings an archived template back as it was, published versions included.
- `200` with the template detail.

## Rendering

| Method and route | Status | Purpose |
| --- | --- | --- |
| `POST /reports/render` | Built (PDF, Excel) | Render a published template with supplied data. |
| `POST /reports/preview` | Built (PDF, Excel, HTML) | Render a template sent in the request. Used by the designer. |
| `POST /jobs` | Built | Queue a batch or a large report. |
| `GET /jobs/{id}` | Built | Job status. |
| `GET /jobs/{id}/output` | Built | Download the result. Output files expire. |

### `POST /reports/render`

``` json
{
  "template": "employee-salary",
  "version": 3,
  "format": "pdf",
  "locale": "en-GB",
  "timeZone": "Asia/Dhaka",
  "data": { "department": "Engineering" }
}
```

- `version` is optional. Without it the latest published version is used.
- `format` is `pdf` or `xlsx`. A spreadsheet is made from the template's table; see
  [As a spreadsheet](template-schema.md#as-a-spreadsheet).
- `timeZone` is the zone that dates with a time are shown in, named the IANA way: `Asia/Dhaka`,
  `Europe/London`, `UTC`. Without it, UTC. A name the service does not know is refused with `422`.
- `locale` is accepted and has no effect yet. Numbers and dates print with English separators
  and names; see [Formats](template-schema.md#formats).
- `200` with the file. Headers: `Content-Type` (`application/pdf`, or
  `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet`), `Content-Disposition`,
  and `X-Template-Version` naming the version that was rendered.
- `X-Render-Warnings` holds the number of things that could not be shown, when there are any: an
  image that is missing, a table whose list is not in the data, or a font the service does not
  have. The report still renders, with those places empty.
- `404` when the template or version does not exist. `409` when nothing has been published.
  `410` when the template is archived.
- `422` when the template uses a feature that is not rendered yet, `timeZone` is not known, or
  `xlsx` is asked of a template that has no table.

The request's data is used for this render only. It is never stored and never logged.

### `POST /reports/preview`

``` json
{
  "template": { "schemaVersion": "1.0", "key": "employee-salary", "…": "…" },
  "data": { "department": "Engineering" },
  "format": "pdf",
  "timeZone": "Asia/Dhaka"
}
```

- `template` is a full template document. It does not need to be saved.
- `data` is optional. Without it the template's `sampleData` is used.
- `timeZone` is optional and works as in a render request. The designer does not send it, so
  its previews show times in UTC.
- `format` is `pdf` (exact), `xlsx`, or `html` (fast, for the designer while editing).
- `200` with the file. `422` when the document is not valid.

## Jobs

A job makes many documents from one template, or one large document, without holding a
connection open. Send it, ask for its status, download the output.

### `POST /jobs`

``` json
{
  "template": "payslip",
  "version": 3,
  "format": "pdf",
  "timeZone": "Asia/Dhaka",
  "items": [
    { "name": "payslip-E-2044", "data": { "employee": { "name": "Farhana Karim" } } },
    { "name": "payslip-E-2045", "data": { "employee": { "name": "Imran Hossain" } } }
  ],
  "webhook": "https://hr.example.com/hooks/reports"
}
```

- `template`, `version`, `format`, `locale` and `timeZone` work as in a render request. The
  version is fixed when the job is accepted, so a publish during the run changes nothing.
- `items` holds one entry for each document: its `data`, and optionally the `name` of its file.
  Names are cleaned to plain file names and made unique. At most 500 items.
- `webhook` is optional. See [Webhooks](#webhooks).
- `202 Accepted` with the job's status and a `Location` header.
- `404`, `409`, `410` and `422` as for a render. `503` when too many jobs are waiting; send it
  again later.

### `GET /jobs/{id}`

``` json
{
  "id": "b45585f9-18e2-49da-847c-f4aaedacc9d4",
  "status": "succeeded",
  "template": "payslip", "version": 3, "format": "pdf",
  "total": 2, "done": 2, "failed": 0,
  "createdAt": "…", "startedAt": "…", "finishedAt": "…", "expiresAt": "…",
  "outputUrl": "/api/v1/jobs/b45585f9-18e2-49da-847c-f4aaedacc9d4/output",
  "outputFileName": "payslip.zip",
  "webhook": "https://hr.example.com/hooks/reports",
  "failures": []
}
```

| `status` | Meaning |
| --- | --- |
| `queued` | Waiting for its turn |
| `running` | Being made. `done` and `failed` count up |
| `succeeded` | Every document was made |
| `partial` | Some documents failed. The output holds the rest, and `failures` names each one that failed with its reason |
| `failed` | No document was made |

`outputUrl` is present while there is an output to download. A job belongs to the tenant that
sent it; another tenant's key gets `404`.

### `GET /jobs/{id}/output`

- `200` with the file: the document itself when the job made one, a zip of them when it made
  several.
- `409` while the job is still queued or running, or when every document failed. `410` once
  the output has expired (24 hours after the job finished, by default).

### Webhooks

When a job has a `webhook`, the service sends the job's status to that address with `POST`
once the job has finished, whatever the outcome.

- The address must be `https` (plain `http` is allowed to the service's own machine, for
  development), and its host must be on the service's list of allowed webhook hosts
  (`Jobs:WebhookHosts`). With an empty list, a job with a webhook is refused with `422`.
- The call is made once, with a 10 second timeout, and redirects are not followed. It is a
  signal: if your endpoint is down, ask for the status instead.

### What a job keeps

The data of a job is held in memory until its documents are made, and is never written to
disk or to the log. The outputs are stored until they expire. If the service restarts, jobs
that were waiting or running are marked `failed` and must be sent again.

## Assets

The asset library holds a tenant's images: logos, stamps, signatures.

| Method and route | Status | Purpose |
| --- | --- | --- |
| `PUT /assets/{key}` | Slice | Upload an image under a new key. |
| `GET /assets` | Slice | List the tenant's images. |
| `GET /assets/{key}` | Slice | Download one image. |

### `PUT /assets/{key}`

- `key` is a lowercase slug, such as `company-logo`. Optional query `name`: the original file
  name, kept for display only.
- Body: the image bytes. PNG or JPEG, at most 2 MB and 10,000 pixels a side. The content
  decides the type; the `Content-Type` header is ignored.
- `201 Created` with the image's details:

``` json
{ "key": "company-logo", "fileName": "logo.png", "contentType": "image/png", "width": 400, "height": 300, "sizeBytes": 9258, "createdAt": "…" }
```

- `409` when the key already exists. **An image is never replaced or deleted**, because a
  published template version may use it and must keep printing the same. Upload the new image
  under a new key and change the template.
- `422` when the body is not an acceptable image.

### `GET /assets`

- `200` with `{ "items": [ … ] }`, newest first.

### `GET /assets/{key}`

- `200` with the image bytes and its real content type.

A template that names a key the library does not hold is still valid. It carries a warning,
and that image's place prints empty.

## Designer support

| Method and route | Status | Purpose |
| --- | --- | --- |
| `GET /designer/stylesheet` | Built | The CSS the engine applies to elements, with the font faces, the tenant's own included. |
| `GET /fonts` | Built | List the fonts: built in and uploaded. |
| `PUT /fonts/{family}` | Built | Upload one face of a font for the tenant. |
| `GET /fonts/{file}`, `GET /fonts/uploaded/{id}` | Built | Download one font file. |
| `GET /designer/starters` | Built | List the templates a new one can start from. |
| `GET /designer/starters/{key}` | Built | One starter: a whole template with sample data. |
| `GET /schema/template.json` | Built | The template JSON Schema. |

### `PUT /fonts/{family}`

- `family` is the name templates will use, such as `Corporate Sans`: letters, digits, spaces
  and hyphens. It cannot be the name of a built-in font.
- Query: `weight` (`400` regular or `700` bold, default 400), `italic` (`true` or `false`),
  `name` (the original file name, for display).
- Body: the font file. TrueType, OpenType, WOFF or WOFF2, at most 5 MB. The content decides
  the type.
- `201 Created` with the face's details.
- `409` when that face of the family has already been uploaded. **A font is never replaced or
  deleted**, for the same reason as an image: published versions must keep printing the same.
- `422` when the body is not a font, or the name or weight is not acceptable.

Upload only fonts your organisation has the right to embed in documents.

### `GET /designer/stylesheet`

- Query: `fontBase`, the address the font files should be loaded from. Default `/api/v1/fonts`.
- `200` with `text/css`.

The designer canvas applies this stylesheet to its elements. The canvas and the PDF therefore
share the same rules and the same font files, which is what keeps line breaks identical.

## Service

| Method and route | Status | Purpose |
| --- | --- | --- |
| `GET /health` | Slice | Liveness, and which PDF renderer is configured. No API key. |

## Limits

Starting values, from the Phase 0 measurements. They are configuration, not constants.

| Limit | Value |
| --- | --- |
| Template document | 2 MB |
| Render request | 10 MB |
| Image, uploaded or inline in data | 2 MB, 10,000 pixels a side |
| Font file | 5 MB |
| Job | 500 documents, 60 seconds for each, 100 jobs waiting, output kept 24 hours |
| Inline render | 50 pages or 5 seconds, then cancelled with `504` |
| Parallel renders | 4 |
