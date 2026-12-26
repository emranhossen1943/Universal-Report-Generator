# Acceptance reports

Three reports that stand in for the kinds of report the platform has to produce. The names, people and figures in
them are made up.

| Template | What it proves |
|---|---|
| `admit-card` | A single-record document: letterhead, logo, photo and signature at fixed positions, one page. |
| `sales-by-region` | A grouped report: a heading and a subtotal for each group, a grand total, row numbers, landscape pages with a repeated header and "Page X of Y". |
| `attendance-sheet` | A matrix report: one column for each day, made from the data, printed as a PDF and exported as a spreadsheet. |

Each `*.template.json` is a whole template with sample data. The same files are:

- built into the reporting service as the designer's **Start from** choices when a template is created;
- rendered by the test suite (`tests/UniversalReporting.Tests/AcceptanceReportTests.cs`) in real Chrome and as a spreadsheet.

## Run them from the sample host

With the reporting service running and `REPORT_API_KEY` set to the sample host's key:

```powershell
# Put the three templates into the service and publish them
dotnet run --project samples/dotnet-host -- --install samples/acceptance-reports/admit-card.template.json
dotnet run --project samples/dotnet-host -- --install samples/acceptance-reports/sales-by-region.template.json
dotnet run --project samples/dotnet-host -- --install samples/acceptance-reports/attendance-sheet.template.json

# A grouped report over several pages
dotnet run --project samples/dotnet-host -- sales-by-region sales.pdf samples/acceptance-reports/sales-by-region.data.json

# The same matrix as a PDF and as a spreadsheet
dotnet run --project samples/dotnet-host -- attendance-sheet attendance.pdf samples/acceptance-reports/attendance-sheet.data.json
dotnet run --project samples/dotnet-host -- attendance-sheet attendance.xlsx samples/acceptance-reports/attendance-sheet.data.json --format xlsx

# Five admit cards in one job, downloaded as a zip
dotnet run --project samples/dotnet-host -- admit-card admit-cards.zip samples/acceptance-reports/admit-card.batch.json --job
```
