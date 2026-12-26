# 0010: Queued jobs

- **Status:** Done.
- **Date:** 24 December 2026

## What was built

| Part | What it does |
| --- | --- |
| `POST /jobs` | Takes a template and a list of documents, each with its data and a file name. Answers at once with a job id. |
| Worker | One background worker makes the documents in turn, with a longer time limit than an inline render. |
| `GET /jobs/{id}` | Status with counts, and the reason for each document that failed. |
| `GET /jobs/{id}/output` | The document, or a zip of them. It expires, 24 hours after the job by default. |
| Webhook | Optional. The job's status is sent to the address when the job finishes. |
| Sample host | `--job` sends a list, waits, and downloads the output. |

## As run

The sample host sent five admit cards as one job. It finished in 2.6 seconds as `succeeded`,
and the zip held five one-page PDFs with the names given, each with its logo, photo and
signature.

## Decisions

| Decision | Why |
| --- | --- |
| The data of a job stays in memory | The brief says request data is never stored. The price is that a restart loses waiting jobs; they end as `failed` with a message to send them again. |
| Outputs are stored in the database, with an expiry | One thing to deploy and back up. A sweep removes outputs past their time. |
| One worker, one instance | Renders already run in parallel inside Chromium's limit. A single line is simple to reason about and enough until load says otherwise. |
| A job that loses some documents is `partial`, not `failed` | 499 good payslips should not be thrown away for one bad record. The failures are listed by position and name. |
| The template version is fixed when the job is accepted | A publish in the middle of a run must not give half the batch a new layout. |
| Webhooks go only to hosts the operator has listed, over HTTPS, without following redirects | Otherwise a job could make the service call an address inside its own network. |
| File names are cleaned and made unique | Names come from the host's data. They must not carry a path or collide inside the zip. |

## Known limitations

- Jobs do not survive a restart, and there is one worker in one process.
- A webhook is called once. There is no retry and no signature on the call.
- There is no way to cancel a job, and no list of a tenant's jobs.
- The designer has no screen for jobs. They are for applications.
