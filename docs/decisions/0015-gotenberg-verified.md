# 0015: Gotenberg run and compared with local Chrome

- **Date:** 26 December 2026
- **Closes:** the open test leg of [0001](0001-pdf-engine.md)
- **Tested:** Gotenberg 8.40.0 (Chromium 156) in Podman 5.8.3 on a Windows 11 development machine, against Chrome 160
  on the same machine

## Result

**The container prints the same documents.** Gotenberg stays the production default.

| Report | Pages | Text | Largest shift of any word |
| --- | --- | --- | --- |
| Admit card, three pictures | 1 and 1 | Identical | 0.012 mm |
| Sales by region, 90 invoices | 5 and 5 | Identical | 0.011 mm |
| Attendance sheet, 40 people | 2 and 2 | Identical | 0.012 mm |
| Sales by region in Noto Sans Bengali | 1 and 1 | Identical | 0.011 mm |

- Page sizes, embedded fonts and page numbers are the same.
- The Phase 0 comparison was run again with Gotenberg: 120 of 120 Latin text blocks break where the browser breaks
  them, 24 of 24 Bengali blocks have the same number of lines, and the 180-page table has its header and its page
  number right on every page.
- A job of five admit cards came back as five one-page PDFs.
- 130 renders in a row had no failure, across the restart Chromium does after every 100.
- A render the API gives up on is stopped in the container too.

## What the test changed

| Found | Done |
| --- | --- |
| Started with no options, Gotenberg runs scripts and opens network addresses, its own included. The local renderer does neither. | The [deployment guide](../deployment.md#pdf-renderer) starts it with both switched off. Checked with a page that tried each. |
| It stops any request after 30 seconds, and one document of a job may take 60. | The guide sets `--api-timeout=90s`. |
| `Pdf:MaxParallel` was ignored by the Gotenberg renderer. | Renders now wait in the API. One that runs out of time while waiting is never sent. |
| The HTTP client gave up after 100 seconds, whatever limit a job had. | The client has no limit of its own. Each render carries one. |
| On Windows, `localhost` cost about 2 seconds for each new connection, because it tries IPv6 first. | The default address is `http://127.0.0.1:3000`. |

## Speed

The container took about twice as long as local Chrome on this machine. Part of that is Podman's virtual machine, so
measure again on the server.

| Case | Local Chrome | Gotenberg |
| --- | --- | --- |
| Admit card | 0.3 s | 0.6 s |
| Attendance sheet, 2 pages | 0.6 s | 1.0 s |
| 990 rows, 50 pages | 1.5 s | 2.9 s |
| 1,980 rows, 100 pages | 3.7 s | 6.4 s |
| 4,950 rows, 248 pages, as a job | 14 s | 28 s |
| 10,800 rows, 563 pages, as a job | 54 s | Not finished in 60 s |

The 990 and 1,980 row figures time the container alone; the others go through the API.

With the inline limit of 5 seconds, 24 attendance sheets sent 8 at a time all succeeded. Sent 12 at a time, 13 to 16
of the 24 were refused with `504`. Local Chrome made all 24.

## Known limitations

- Not run on a Linux server, or under Docker. The image is the same one.
- Text in fonts a tenant uploaded was not printed through the container. The fonts travel inside the HTML the same way
  the built-in ones do.
- The test suite checks the Gotenberg client against a stand-in. It does not start a container.
- The image takes 1.68 GB on disk. LibreOffice is part of it and is not used.
