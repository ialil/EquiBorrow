# Implementation baseline record (Lab 5)

| Field | Entry |
|---|---|
| Lab 4 submitted commit or snapshot | Commit `0354e4d` ("documentation of use case, updated"), the head of branch `final-final-branch` when Lab 5 started. Tag `lab4-submitted` points to it ONLY if you created it with `git tag lab4-submitted 0354e4d`. **Confirm this is the commit you actually submitted; if not, replace it here.** |
| Baseline limitations | List honestly anything incomplete in Lab 4 (none known to the author of this template). |
| Lab 5 revision and tag | Commit hash: `<fill in after your final commit: git rev-parse --short HEAD>`; tag `lab5-submitted`. |
| Before / after boundary | Before: Avalonia ViewModels called Application services directly and the desktop process composed EF Core/Npgsql (`EquiBorrow.UI/Program.cs`, project reference to Infrastructure, SQL inspector). After: `EquiBorrow.Api` hosts the services, EF Core and PostgreSQL; `EquiBorrow.UI` only sends HTTP requests (`src/EquiBorrow.UI/Api`). |
| Migration / refactoring | Added `ResultKind` to `OperationResult` and read services (`GetStudentService`, `GetEquipmentService`, `GetBorrowingService`, `ListStudentsService.SearchAsync`). No schema migration was needed: Lab 4 migrations are unchanged, so relationships and history are intact. Desktop services were re-implemented over HTTP under the same names. |
| Reproduction | `docs/LAB5.md` (setup, API base URL, test data reset), `scripts/Use-TestDb.ps1`, `scripts/Run-Tests.ps1`; evidence in `docs/evidence/`. |
