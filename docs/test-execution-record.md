# Consolidated test execution record (T01-T08)

Rules for this file: record what actually happened. Mark a test **Not run** with the reason instead of calling it a pass.
Automated results come from `scripts\Run-Tests.ps1` (`docs/evidence/summary.md` and `T0x.md`). Paste the real outcome below.

| Test / date / environment | Expected | Observed | Pass / fail | Issue / diagnosis | Correction | Retest | Evidence |
|---|---|---|---|---|---|---|---|
| T01 | see docs/evidence/T01.md | | | | | | docs/evidence/T01.md |
| T02 | see docs/evidence/T02.md | | | | | | docs/evidence/T02.md |
| T03 | see docs/evidence/T03.md | | | | | | docs/evidence/T03.md |
| T04 | see docs/evidence/T04.md | | | | | | docs/evidence/T04.md |
| T05 | see docs/evidence/T05.md | | | | | | docs/evidence/T05.md |
| T06 | see docs/evidence/T06.md | | | | | | docs/evidence/T06.md |
| T07 (API alone + desktop) | | | | | | | manual, below |
| T08 (API side automated, desktop manual) | | | | | | | docs/evidence/T08.md + manual |

Unknown commit outcome (connection lost exactly during COMMIT): **Not run** - cannot be forced safely; code path documented in docs/LAB5.md.

## T07 manual checklist (desktop is an HTTP client)
Prerequisites: API running on the test database (`. .\scripts\Use-TestDb.ps1`, `dotnet run --project src/EquiBorrow.Api -- --reset-test-data`, then start the API from the same terminal).
1. With the desktop CLOSED run `curl.exe -i http://localhost:5080/api/v1/equipment` - API answers on its own. Result: ____
2. Start the desktop (`dotnet run --project src/EquiBorrow.UI`). Register a student, edit it; register equipment, edit it; issue an item, return it; open both histories; run the multi-item checkout; use search/filter/sort. Result for each: ____
3. While the desktop stays open, change data with curl (for example POST a student), then refresh the desktop list: it must show the new record. Result: ____
4. Run `scripts\Apply-Lab5-Client.ps1` boundary check output (no EF Core / Npgsql / DbContext / connection string in the UI project) and `Get-Content src\EquiBorrow.UI\EquiBorrow.UI.csproj` (no Infrastructure reference). Result: ____
5. Evidence to attach: curl output, 2-3 screenshots, `psql` readback (`Show-Snapshot`), the boundary check output.

## T08 manual checklist (desktop messages)
1. Stop the API; in the desktop click Refresh. Expected message says it **cannot reach** the API. Observed: ____
2. Start the API with an invalid connection string (see T08 step 2 in the runner's evidence) and click Refresh. Expected message says the **server reported an error (HTTP 500)** with no credentials or stack trace. Observed: ____
3. Restore the configuration, restart the API, click Refresh: data returns. Observed: ____

## Failures, diagnosis, correction, retest
| Date | Test | What failed | Diagnosis | Fix (file/commit) | Retest result |
|---|---|---|---|---|---|
| | | | | | |
