# Laboratory Activity 5 - REST API and desktop client

The Lab 4 system now has an ASP.NET Core REST API in front of the existing application and PostgreSQL layers.
The Avalonia desktop application no longer talks to the database: it is an HTTP client of the API.

```
Avalonia View -> ViewModel -> HTTP service (src/EquiBorrow.UI/Api)
        --- HTTP + JSON, /api/v1 ---
Minimal API (src/EquiBorrow.Api) -> Application Service -> Unit of work / repositories -> EF Core (Npgsql) -> PostgreSQL
```

## Prerequisites
.NET 10 SDK, PostgreSQL (local), Windows PowerShell, `curl.exe` (ships with Windows 10+), `psql.exe` (for test evidence).

## Configuration (no secrets in the repository)
| What | Where |
|---|---|
| PostgreSQL connection string (API only) | environment variable `ConnectionStrings__EquiBorrow`, or git-ignored `src/EquiBorrow.Api/appsettings.Local.json`. `appsettings.json` holds a placeholder only. |
| API address for the desktop | `src/EquiBorrow.UI/appsettings.json` -> `Api:BaseUrl` (default `http://localhost:5080`), or environment variable `EQUIBORROW_API_URL`. |
| API listen address | `src/EquiBorrow.Api/appsettings.json` -> `Urls` (default `http://localhost:5080`). |
| Test clock (tests only) | `Clock__FixedDate=2026-11-10` makes the server use that local date. Unset in normal use. |
| Fault injection (tests only) | `Fault__Mode=AfterWriteBeforeCommit`. Refused unless the database name contains `test`. |

## Migrations and initial data
Migrations are the Lab 4 migrations in `src/EquiBorrow.Infrastructure/Persistence/Migrations` (unchanged; Lab 5 needed no schema change).
At startup the API runs the Lab 4 `DatabaseInitializer`: it applies pending migrations and inserts the sample data only into an
EMPTY database (never overwrites). If the database is down the API still starts and answers database routes with a safe 500.
Manual migration: `dotnet ef database update --project src/EquiBorrow.Infrastructure --startup-project src/EquiBorrow.Api`.

## Start the API and the desktop separately
```
dotnet run --project src/EquiBorrow.Api          # terminal 1, http://localhost:5080
dotnet run --project src/EquiBorrow.UI           # terminal 2 (start the API first)
```
Stop the API before building (Windows locks the DLLs it uses).
Machine-readable contract: `GET http://localhost:5080/openapi/v1.json`; a saved copy is `docs/openapi.json`.

## Disposable test database, seed and reset
```
psql -U postgres -h localhost -c "CREATE DATABASE equiborrow_test;"
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
. .\scripts\Use-TestDb.ps1                                   # this terminal now targets equiborrow_test, clock 2026-11-10
dotnet run --project src/EquiBorrow.Api -- --reset-test-data # (re)loads S1-S4 / E1-E7 from the Lab 5 reference
```
The reset and the fault hook refuse to run on any database whose name does not contain `test`.

## Running the acceptance tests
```powershell
. .\scripts\Use-TestDb.ps1
.\scripts\Run-Tests.ps1          # legacy HTTP evidence runner, then the xUnit integration suite
```

The xUnit suite is in `tests/EquiBorrow.Tests` and can also be run with `dotnet test EquiBorrow.slnx` after loading `Use-TestDb.ps1`. Its fixture requires a connection string whose database name contains `test`, connects only to PostgreSQL's `postgres` maintenance database to create a uniquely named `equiborrow_test_<guid>` database, applies migrations and seeds it, then drops only that generated database. It never uses the configured test database's application tables. The configured PostgreSQL user needs `CREATEDB`; if creation fails, test setup stops before touching application data.

T07 and the desktop side of T08 are manual: see `docs/test-execution-record.md`.

## Endpoint contract (API-01..16)
| API | Route | Success | Error statuses |
|---|---|---|---|
| 01 | GET /api/v1/equipment[?available=true] | 200 | 400, 500 |
| 02 | GET /api/v1/students[?search=] | 200 | 500 |
| 03 | GET /api/v1/students/{id} | 200 | 400, 404 |
| 04 | POST /api/v1/students | 201 + Location | 400, 409 |
| 05 | PUT /api/v1/students/{id} | 200 | 400, 404, 409 |
| 06 | PATCH /api/v1/students/{id}/eligibility | 200 (same value = no-op) | 400, 404 |
| 07 | GET /api/v1/equipment/{id} | 200 | 400, 404 |
| 08 | POST /api/v1/equipment | 201 + Location | 400, 409 |
| 09 | PUT /api/v1/equipment/{id} | 200 | 400 (also unknown/protected fields), 404, 409 |
| 10 | POST /api/v1/borrowings | 201 + Location | 400, 404, 409 |
| 11 | POST /api/v1/checkout-requests | 201 `{borrowings:[...]}` | 400, 404, 409 |
| 12 | POST /api/v1/borrowings/{id}/return | 200 | 404, 409 |
| 13 | GET /api/v1/borrowings/{id} | 200 | 404 |
| 14 | GET /api/v1/borrowings?search&status&sort&direction | 200 | 400 |
| 15 | GET /api/v1/students/{id}/borrowings | 200 | 404 |
| 16 | GET /api/v1/equipment/{id}/borrowings | 200 | 404 |

Errors are `{ "code": "...", "message": "..." }`: `invalid_request` 400, `not_found` 404, `conflict` or `stale` 409,
`server_error` or `outcome_unknown` 500. Unknown routes return 404 and wrong methods 405. 500 bodies never contain
stack traces or credentials. Dates are `YYYY-MM-DD` local calendar dates; the server decides checkout and return dates.

## Architecture and lifetime decisions
- **Layers.** HTTP handlers in `Program.cs` only translate JSON <-> application calls and results <-> status codes (`ResultMapping.cs`).
  All business rules stay in the Application services; SQL and EF Core stay in Infrastructure. The API never exposes entities,
  only DTOs (`Contracts.cs`), and requests never accept ids, availability or status as editable fields.
- **Status mapping.** Services return `OperationResult` with a `ResultKind` (Invalid, NotFound, Conflict). Lab 5 added that
  field so the API can answer 400/404/409 without parsing messages; existing `OperationOutcome` values are unchanged.
- **Context and DI lifetimes.** `AddDbContextFactory` (singleton factory) and a singleton `IUnitOfWorkFactory`: every operation
  creates its own short-lived `DbContext` inside a unit of work, so contexts are never shared by overlapping async requests.
  Application services are transient; `TimeProvider` is a singleton (system clock, or the fixed test clock).
- **Transactions.** `EfUnitOfWork` opens an explicit transaction, saves, then commits. Multi-item checkout revalidates student,
  eligibility, count, items and date inside that transaction and writes every borrowing and availability change together or none.
  PostgreSQL enforces the last line of defence (partial unique index: one active borrowing per item). A lost commit
  acknowledgement is reported as `outcome_unknown` (HTTP 500), never retried automatically.
- **Failure testing.** `FaultInjectionInterceptor` (API project, off by default, test database only) throws just before COMMIT after
  the INSERT/UPDATE commands were sent, so PostgreSQL must roll the transaction back.
- **Desktop.** `src/EquiBorrow.UI/Api` holds `ApiClient` (one `HttpClient`, async) and HTTP versions of the 15 services with the
  same class names and signatures, so the ViewModels only changed a `using`. "No HTTP response" (API stopped, wrong address,
  timeout) and "HTTP 500 received" produce different messages. The desktop references Domain and Application only for shared
  types; it has no reference to Infrastructure, EF Core or Npgsql and no connection string.
  Known limitation: the API contract has no concurrency version, so desktop edits are revalidated by the API at save time
  instead of by an expected-version token; the SQL inspector panel is replaced by an explanatory message.

## Baseline and revision
See `docs/baseline-record.md`. Traceability: `docs/traceability-lab5.md`. Test record: `docs/test-execution-record.md`.
