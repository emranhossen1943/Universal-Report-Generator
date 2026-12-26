# Integration guide

How an application gets a report from the reporting service: one document at once as a PDF or
a spreadsheet, or many documents as a job. The full contract is in
[api-contract.md](api-contract.md).

## The model

- A designer user lays out a **template** and **publishes** it. Each publish makes a new,
  immutable version.
- Your application fetches its own data, sends it with the template's **key**, and receives a
  PDF or a spreadsheet.
- The service never connects to your database, and it does not store or log the data you send.

## Before you start

You need two things from whoever runs the service:

1. Its address, for example `https://reports.example.com`.
2. An **API key** for your application. The key ties your application to one tenant. Keep it
   in your secret store, not in source code.

## Render a report

Send `POST /api/v1/reports/render` with the key in the `X-Api-Key` header.

``` text
curl -X POST https://reports.example.com/api/v1/reports/render \
  -H "X-Api-Key: $REPORT_API_KEY" \
  -H "Content-Type: application/json" \
  -o salary.pdf \
  -d '{
        "template": "employee-salary-report",
        "format": "pdf",
        "data": {
          "employee": { "name": "Farhana Karim", "id": "E-2044" },
          "period": "January 2027",
          "amount": 73500
        }
      }'
```

The response is the PDF. The `X-Template-Version` header names the version that was rendered.

### From .NET

`samples/dotnet-host` is a complete example. The essential part:

``` csharp
using var http = new HttpClient { BaseAddress = new Uri(apiUrl) };
http.DefaultRequestHeaders.Add("X-Api-Key", apiKey);

var request = new { template = "employee-salary-report", format = "pdf", data = myData };
using var response = await http.PostAsJsonAsync("/api/v1/reports/render", request);
response.EnsureSuccessStatusCode();
byte[] pdf = await response.Content.ReadAsByteArrayAsync();
```

Any language with an HTTP client works the same way.

### As a spreadsheet

Send `"format": "xlsx"` and the same request returns an Excel file made from the template's
table: the same columns, groups and totals, with numbers and dates as real spreadsheet values.

``` json
{ "template": "attendance-sheet", "format": "xlsx", "data": { "…": "…" } }
```

A template that has no table cannot be made into a spreadsheet; the request is refused with
`422`. What a spreadsheet holds is described in
[the schema guide](template-schema.md#as-a-spreadsheet).

## Many documents: jobs

To make a payslip for every employee, or one very long report, send a **job** instead of
holding a connection open. A job takes a list of documents, each with its own data.

``` text
curl -X POST https://reports.example.com/api/v1/jobs \
  -H "X-Api-Key: $REPORT_API_KEY" \
  -H "Content-Type: application/json" \
  -d '{
        "template": "payslip",
        "items": [
          { "name": "payslip-E-2044", "data": { "employee": { "name": "Farhana Karim" } } },
          { "name": "payslip-E-2045", "data": { "employee": { "name": "Imran Hossain" } } }
        ]
      }'
```

1. The answer is `202 Accepted` with the job's `id` and a `status` of `queued`.
2. Ask `GET /api/v1/jobs/{id}` until `status` is `succeeded`, `partial` or `failed`. `done`
   and `failed` count the documents as they are made.
3. Download `GET /api/v1/jobs/{id}/output`: the document itself when you asked for one, a zip
   when you asked for several. Each file has the `name` you gave it.

- `partial` means some documents failed. The zip holds the rest, and `failures` in the status
  names each one that failed and why. Send those again; you need not send the whole job.
- The output can be downloaded for a limited time, 24 hours by default. Fetch it and store it
  yourself if you need it longer.
- Your data is held in memory until the documents are made and is never written to disk. If
  the service restarts during a job, the job ends as `failed` and says so; send it again.
- Instead of asking, give the job a `webhook` address and the service will `POST` the job's
  status there when it finishes. The operator of the service must have allowed your host
  first.

`samples/dotnet-host` runs a job with `--job`; see
[samples/acceptance-reports](../samples/acceptance-reports/README.md).

## The data you send

`data` is a JSON object. A template refers to it with placeholders:

| In the template | Reads from your data |
| --- | --- |
| `{{period}}` | `data.period` |
| `{{employee.name}}` | `data.employee.name` |
| `{{items[0].amount}}` | the first entry of `data.items` |

A field the template asks for and your data lacks prints as empty text. It is not an error, so
check your payload when a value is missing from the page.

### Numbers and dates

Send raw values and let the template format them. The person who designs the report chooses
how an amount or a date looks; your application does not need to know.

| Send | As | Example |
| --- | --- | --- |
| A number | A JSON number, or plain text | `73500.5` or `"73500.50"` |
| A date | ISO 8601 text | `"2027-01-31"` |
| A date and time | ISO 8601 text with `Z` or an offset | `"2027-01-31T19:30:00Z"` |

A date and time with `Z` or an offset names a moment. Say which time zone your reader is in
with `timeZone` in the request, and the report shows it there:

``` json
{ "template": "payslip", "timeZone": "Asia/Dhaka", "data": { "issuedOn": "2027-01-31T19:30:00Z" } }
```

With the pattern `ddd, d MMM yyyy` this prints `Mon, 1 Feb 2027`, because it is already past
midnight in Dhaka. Without `timeZone` the report uses UTC. A date with no time is never moved.

A value the template has no format for, or one the format does not suit, prints exactly as sent.

### Lists and tables

A table in a template prints one row for every entry of a list in your data. Send the list as
a JSON array of objects:

``` json
"data": {
  "currency": "BDT",
  "items": [
    { "description": "Basic salary", "amount": 40000 },
    { "description": "House rent", "amount": 8000 }
  ]
}
```

- Send every row. The report runs over as many pages as the rows need, with the column
  headings at the top of each page.
- A cell reads its own row. A field that a row lacks prints nothing in that row.
- An empty list prints the headings and no rows. A list that is missing altogether does the
  same, and is counted in the `X-Render-Warnings` response header.
- Do not send totals. When the template has a total row, the service adds the column up
  itself, exactly, from the numbers you send. Send amounts as JSON numbers or as plain text
  such as `"1250.75"`; a value like `"n/a"` is printed in its row and left out of the total.
- Do not sort or group the rows for a grouped report, and do not number them. The template
  gathers rows into its groups, adds the subtotals and numbers the rows.
- For a report with one column per day or per product, send those values as an object or a
  list on each row, such as `"days": { "1": "P", "2": "A" }`. The template makes the columns.
- One render has a time limit of a few seconds. Send a report of several thousand rows as a
  [job](#many-documents-jobs), which has a longer limit.

## Pictures

A template can hold two kinds of image.

- **Library images** such as a logo are uploaded once in the designer. Your application does
  nothing for these.
- **Images from your data** such as a photo or a signature are sent inline with the request,
  as a data URI:

``` json
"data": {
  "employee": {
    "name": "Farhana Karim",
    "photo": "data:image/jpeg;base64,/9j/4AAQSkZJRg..."
  }
}
```

PNG and JPEG are accepted, up to 2 MB each. The service does not fetch pictures from an
address, so send the bytes.

A picture that is missing or not acceptable leaves its place empty. The report still renders,
and the `X-Render-Warnings` response header counts the places left empty. Check that header
in your tests.

## Pin a version, or follow the latest

- Without `version`, the latest published version is used. Edits a designer has not published
  never reach you.
- With `"version": 3`, that exact version is used until you change the number. Pin when a
  layout change must go out together with a change in your application.

## Handle errors

Errors are JSON problem details with a `title`, a `detail`, and for validation problems a list
of `errors`.

| Status | What to do |
| --- | --- |
| `401` | Check the API key. |
| `404` | Check the template key, or the pinned version. |
| `409` | The template has never been published. Publish it in the designer. |
| `410` | The template has been archived, or a job's output has expired. Restore the template in the designer, or send the job again. |
| `422` | The request is malformed, or the template uses a feature that is not rendered yet. The `errors` list says which. |
| `503` | Too many jobs are waiting. Send the job again in a little while. |
| `502` | The PDF renderer failed. Retry later. |
| `504` | The render took longer than its time budget. Send it as a job. |

Send an `X-Correlation-Id` header to trace a request. The service echoes it and writes it in
its logs.

## Limits

- A render request or a job request can be at most 10 MB.
- One render may run for 5 seconds. One document of a job may run for 60 seconds.
- A job can ask for at most 500 documents.

Both are configuration values and may differ on your installation.
