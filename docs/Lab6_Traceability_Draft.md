# ITSD81 Lab 6 — Traceability and Test Execution Draft

## Implementation Baseline Record
- **Lab 5 baseline commit / tag:** `89345d4` (lab5-api — "Migrate EquiBorrow.UI ViewModels to use ApiClient over HTTP"; prior tag `lab4-submitted` at `0354e4d`)
- **Baseline verification & limitations:** Verified via git log on branch lab5-api; no separate lab5-submitted tag was present in git tag -l.
- **Final Lab 6 revision:** lab6-submitted *(after final commit and tag)*
- **Test project & DB setup:** 	ests/EquiBorrow.Tests/EquiBorrow.Tests.csproj (xUnit + WebApplicationFactory<Program>) against isolated PostgreSQL DB equiborrow_lab6_test, serialized with [Collection("EquiBorrowDb", DisableParallelization = true)], reset via ResetAndSeedAsync() (TRUNCATE ... RESTART IDENTITY CASCADE), fixed clock D = 2026-11-15.
- **Run command:** `dotnet test tests\EquiBorrow.Tests\EquiBorrow.Tests.csproj --verbosity normal`
- **Latest test run:** Total tests: 23, Passed: 23, Failed: 0 (rtifacts\lab6-test-results.txt)

## Requirements Traceability Summary
- **Use-Case & API Tests (	ests/EquiBorrow.Tests/UseCaseAndApiTests.cs):**
  - TC6_U01_Catalog_SeededAndEmpty_ReturnsExpectedItemsAndLeavesDbUnchanged (UC-01, API-01)
  - TC6_U02_AvailableFiltering_IncludesAvailableAndExcludesUnavailable (UC-02, API-01)
  - TC6_U03_SingleBorrowing_CreatesActiveBorrowingAndMarksEquipmentUnavailable (UC-03, API-10, API-13)
  - TC6_U04_ActiveBorrowings_ReturnsOnlyActiveAndExcludesReturnedE3 (UC-04, API-14)
  - TC6_U05_ReturnAndHistory_TransitionsToReturnedAndRejectsSecondReturn (UC-05, API-12, API-13)
  - TC6_U06_AtomicMultiItemCheckout_CreatesBothBorrowingsAndMarksBothUnavailable (UC-06, API-11)
  - TC6_U07_StudentHistory_ReturnsS1HistoryEmptyS4AndNotFoundForMissing (UC-07, API-03, API-15)
  - TC6_U08_EquipmentHistory_ReturnsE1ActiveE3ReturnedE2EmptyAndMissing404 (UC-08, API-07, API-16)
  - TC6_U09_SearchAndOrdering_FiltersCombinesAndOrdersDeterministically (UC-04, UC-09, API-14)
  - TC6_U12_RegisterStudent_CreatesEligibleStudentAndPersistsRow (UC-12, API-03, API-04)
  - TC6_U13_UpdateStudent_SearchesUpdatesAndPreservesBorrowingHistory (UC-13, API-02, API-03, API-05, API-15)
  - TC6_U14_EligibilityTransitions_RestrictsBlocksBorrowReturnsAndPermitsNewBorrow (UC-05, UC-14, API-06, API-10, API-12)
  - TC6_U15_RegisterEquipment_CreatesAvailableItemAndRejectsDuplicateCode (UC-15, API-07, API-08)
  - TC6_U16_UpdateEquipment_UpdatesDetailsAndPreservesAvailabilityAndHistory (UC-08, UC-16, API-07, API-09, API-16)
- **Edge, Constraint, Rollback & Persistence Tests (	ests/EquiBorrow.Tests/EdgeAndTransactionTests.cs):**
  - TC6_E01_NormalizedUniqueness_RejectsCaseOrWhitespaceVariantsInApiAndDb (UC-12, UC-13, UC-15, UC-16, API-04, API-05, API-08, API-09)
  - TC6_E02_LimitBoundaries_EnforcesMaxThreeActiveBorrowingsPerSubcase (UC-03, UC-06, API-10, API-11)
  - TC6_E03_ProtocolErrors_Returns400_404_405_And_409WithUnchangedDb (UC-03, UC-06, UC-09, UC-12, UC-15, API-04, API-08, API-10, API-11, API-14)
  - TC6_E04_PostgreSqlRollback_RollsBackMultiItemCheckoutOnFaultAndLeavesIndependentDbUnchanged (UC-06, API-11)
  - TC6_E05_StaleAndConflictingState_RejectsSecondBorrowAndEnforcesDbConstraint (UC-03, UC-06, API-10, API-11)
  - TC6_E06_OptionalAndProtectedFields_ClearsOptionalAndRejectsBlankRequired (UC-13–UC-16, API-05, API-09)
  - TC6_E07_TransportAndUncertainOutcome_SimulatesTransportFailureWithoutAutoRetry (UC-01, UC-03, UC-06, API-10, API-11)
  - TC6_E08_FreshConnectionsAndContexts_VerifiesPersistenceAcrossDisposedContexts (UC-03, UC-05, UC-12, UC-15, API-03, API-07, API-10, API-12, API-13)

## Manual & Restart Checks To Complete
- **TC6-E08 Restart Check:** Stop and restart EquiBorrow.Api process, GET persisted records, and compare with fresh PostgreSQL readback.
- **MA6-01 (Desktop responsiveness):** Test Avalonia desktop responsiveness under delayed HTTP response, API stop, and API restore; verify no unintended writes.
- **MA6-02 (Independent API and synchronization):** Run API standalone without desktop, verify /openapi/v1.json, mutate via independent client, refresh desktop, and confirm HTTP-only desktop architecture.
