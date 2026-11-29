# API-to-use-case traceability (Lab 5)

Routes are in `src/EquiBorrow.Api/Program.cs`. Services are in `src/EquiBorrow.Application/Services/`.
Desktop HTTP versions are in `src/EquiBorrow.UI/Api/ApiServices.cs`. Evidence files are produced by `scripts/Run-Tests.ps1`
into `docs/evidence/` (they exist only after you run it; a missing file means the test was not run).

| Use case | Rules | API | Tests | Implementation (API route -> service) | Desktop client | Evidence |
|---|---|---|---|---|---|---|
| UC-01 View Equipment Catalog | BR-05-07,10,18-19 | API-01 | T01,T07 | `MapGet("/equipment")` -> `ViewEquipmentCatalogService` | `ViewEquipmentCatalogService` | docs/evidence/T01.md |
| UC-02 Find Available Equipment | BR-10,18-19 | API-01 (`available=true`) | T01,T07 | `MapGet("/equipment")` -> `FindAvailableEquipmentService` | `FindAvailableEquipmentService` | docs/evidence/T01.md |
| UC-03 Borrow Equipment | BR-08-11,14-16,18-19 | API-10, 13 | T04,T07 | `MapPost("/borrowings")` -> `BorrowEquipmentService`; `GetBorrowingService` | `BorrowEquipmentService` | docs/evidence/T04.md, T05.md |
| UC-04 View Active Borrowings | BR-14,18-19 | API-14 (`status=Active`) | T01,T06,T07 | `MapGet("/borrowings")` -> `SearchBorrowingsService` | `ViewActiveBorrowingsService` | docs/evidence/T01.md, T06.md |
| UC-05 Return Equipment | BR-10,13-16,18-19 | API-12, 13 | T04,T07 | `MapPost("/borrowings/{id}/return")` -> `ReturnEquipmentService` | `ReturnEquipmentService` | docs/evidence/T04.md |
| UC-06 Check Out Multiple Items | BR-08-12,14-16,18-19 | API-11 | T05,T07 | `MapPost("/checkout-requests")` -> `CheckOutMultipleEquipmentService`; transaction in `EfUnitOfWork.CommitAsync` | `CheckOutMultipleEquipmentService` | docs/evidence/T05.md |
| UC-07 View Student History | BR-14,18-19 | API-02, 03, 15 | T01,T06,T07 | `MapGet("/students/{id}/borrowings")` -> `ViewStudentBorrowingHistoryService`; `GetStudentService`; `ListStudentsService.SearchAsync` | `ViewStudentBorrowingHistoryService` | docs/evidence/T01.md, T06.md |
| UC-08 View Equipment History | BR-14,18-19 | API-01, 07, 16 | T01,T06,T07 | `MapGet("/equipment/{id}/borrowings")` -> `ViewEquipmentBorrowingHistoryService`; `GetEquipmentService` | `ViewEquipmentBorrowingHistoryService` | docs/evidence/T01.md, T06.md |
| UC-09 Search, Filter, Sort | BR-17-19 | API-14 | T06,T07 | `MapGet("/borrowings")` -> `SearchBorrowingsService` (ILIKE search, `ThenBy(Id)` tie-break in `EfBorrowingRepository.QueryDetailsAsync`) | `SearchBorrowingsService` | docs/evidence/T06.md |
| UC-12 Register Student | BR-01-02,16,18-19 | API-04 | T02,T07 | `MapPost("/students")` -> `RegisterStudentService` | `RegisterStudentService` | docs/evidence/T02.md |
| UC-13 Update Student | BR-01-03,14,16,18-19 | API-02, 03, 05 | T02,T07 | `MapPut("/students/{id}")` -> `UpdateStudentService` | `UpdateStudentService` | docs/evidence/T02.md |
| UC-14 Change Eligibility | BR-04,08,13-14,18-19 | API-02, 03, 06 | T02,T07 | `MapPatch("/students/{id}/eligibility")` -> `ChangeStudentEligibilityService` | `ChangeStudentEligibilityService` | docs/evidence/T02.md |
| UC-15 Register Equipment | BR-05-06,10,16,18-19 | API-08 | T03,T07 | `MapPost("/equipment")` -> `RegisterEquipmentService` | `RegisterEquipmentService` | docs/evidence/T03.md |
| UC-16 Update Equipment | BR-05-07,10,14,16,18-19 | API-01, 07, 09 | T03,T07 | `MapPut("/equipment/{id}")` -> `UpdateEquipmentService` | `UpdateEquipmentService` | docs/evidence/T03.md |

Cross-cutting: unique and active-item constraints are in `src/EquiBorrow.Infrastructure/Persistence/Configurations`; safe error
bodies in `ResultMapping.cs` and the exception handler in `Program.cs`; unreachable-vs-500 handling in `ApiClient.cs`/`ApiResults`.
