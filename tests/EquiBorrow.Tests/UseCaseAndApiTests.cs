using System.Net;
using System.Net.Http.Json;
using EquiBorrow.Api;
using EquiBorrow.Domain;
using EquiBorrow.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace EquiBorrow.Tests;

[Collection("EquiBorrowDb")]
public sealed class UseCaseAndApiTests
{
    private readonly EquiBorrowTestFixture _fixture;
    private readonly HttpClient _client;

    public UseCaseAndApiTests(EquiBorrowTestFixture fixture)
    {
        _fixture = fixture;
        _client = fixture.Client;
    }

    [Fact]
    public async Task TC6_U01_Catalog_SeededAndEmpty_ReturnsExpectedItemsAndLeavesDbUnchanged()
    {
        await _fixture.ResetAndSeedAsync();

        var seededResponse = await _client.GetAsync("/api/v1/equipment");
        Assert.Equal(HttpStatusCode.OK, seededResponse.StatusCode);

        var items = await seededResponse.Content.ReadFromJsonAsync<List<EquipmentResponse>>();
        Assert.NotNull(items);
        Assert.Equal(7, items.Count);
        Assert.Equal(
            new[] { "EQ-001", "EQ-002", "EQ-003", "EQ-004", "EQ-005", "EQ-006", "EQ-007" },
            items.Select(i => i.EquipmentCode).OrderBy(x => x).ToArray());

        await using (var db = _fixture.CreateFreshDbContext())
        {
            Assert.Equal(7, await db.Equipment.CountAsync());
            Assert.Equal(4, await db.Students.CountAsync());
            Assert.Equal(4, await db.Borrowings.CountAsync());
        }

        // Empty state check via fresh DB truncate, then restore fixture
        await using (var db = _fixture.CreateFreshDbContext())
        {
            await db.Database.ExecuteSqlRawAsync(
                """TRUNCATE TABLE "Borrowings", "Equipment", "Students" RESTART IDENTITY CASCADE;""");
        }

        var emptyResponse = await _client.GetAsync("/api/v1/equipment");
        Assert.Equal(HttpStatusCode.OK, emptyResponse.StatusCode);
        var emptyItems = await emptyResponse.Content.ReadFromJsonAsync<List<EquipmentResponse>>();
        Assert.NotNull(emptyItems);
        Assert.Empty(emptyItems);

        await _fixture.ResetAndSeedAsync();
    }

    [Fact]
    public async Task TC6_U02_AvailableFiltering_IncludesAvailableAndExcludesUnavailable()
    {
        await _fixture.ResetAndSeedAsync();

        var res = await _client.GetAsync("/api/v1/equipment?available=true");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var available = await res.Content.ReadFromJsonAsync<List<EquipmentResponse>>();
        Assert.NotNull(available);
        var codes = available.Select(e => e.EquipmentCode).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "EQ-002", "EQ-003", "EQ-006", "EQ-007" }, codes);
        Assert.DoesNotContain("EQ-001", codes);
        Assert.DoesNotContain("EQ-004", codes);
        Assert.DoesNotContain("EQ-005", codes);

        // When none are available, returns empty array []
        await using (var db = _fixture.CreateFreshDbContext())
        {
            await db.Equipment.ExecuteUpdateAsync(e => e.SetProperty(x => x.IsAvailable, false));
        }

        var noneRes = await _client.GetAsync("/api/v1/equipment?available=true");
        Assert.Equal(HttpStatusCode.OK, noneRes.StatusCode);
        var noneItems = await noneRes.Content.ReadFromJsonAsync<List<EquipmentResponse>>();
        Assert.NotNull(noneItems);
        Assert.Empty(noneItems);

        await _fixture.ResetAndSeedAsync();
    }

    [Fact]
    public async Task TC6_U03_SingleBorrowing_CreatesActiveBorrowingAndMarksEquipmentUnavailable()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();
        var dueDate = EquiBorrowTestFixture.FixedDate.AddDays(2);

        var postRes = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new BorrowRequest(ids.S4DaniId, ids.E2LaptopId, dueDate));
        Assert.Equal(HttpStatusCode.Created, postRes.StatusCode);
        Assert.NotNull(postRes.Headers.Location);

        var created = await postRes.Content.ReadFromJsonAsync<BorrowingResponse>();
        Assert.NotNull(created);
        Assert.Equal(ids.S4DaniId, created.StudentId);
        Assert.Equal(ids.E2LaptopId, created.EquipmentId);
        Assert.Equal(EquiBorrowTestFixture.FixedDate, created.BorrowedDate);
        Assert.Equal(dueDate, created.ExpectedReturnDate);
        Assert.Equal("Active", created.Status);

        var getByLocationRes = await _client.GetAsync(postRes.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, getByLocationRes.StatusCode);

        await using var freshDb = _fixture.CreateFreshDbContext();
        var freshE2 = await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == ids.E2LaptopId);
        Assert.False(freshE2.IsAvailable);

        var activeForS4 = await freshDb.Borrowings.AsNoTracking()
            .Where(b => b.StudentId == ids.S4DaniId && b.EquipmentId == ids.E2LaptopId && b.Status == BorrowingStatus.Active)
            .ToListAsync();
        Assert.Single(activeForS4);
    }

    [Fact]
    public async Task TC6_U04_ActiveBorrowings_ReturnsOnlyActiveAndExcludesReturnedE3()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();

        var res = await _client.GetAsync("/api/v1/borrowings?status=Active");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var active = await res.Content.ReadFromJsonAsync<List<BorrowingResponse>>();
        Assert.NotNull(active);
        Assert.Equal(3, active.Count);
        Assert.DoesNotContain(active, b => b.EquipmentId == ids.E3ProjectorId);

        var eqIds = active.Select(b => b.EquipmentId).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { ids.E1CameraId, ids.E4TabletId, ids.E5MicrophoneId }.OrderBy(x => x).ToArray(), eqIds);
    }

    [Fact]
    public async Task TC6_U05_ReturnAndHistory_TransitionsToReturnedAndRejectsSecondReturn()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();

        var returnRes = await _client.PostAsJsonAsync($"/api/v1/borrowings/{ids.ActiveE1BorrowingId}/return", new { });
        Assert.Equal(HttpStatusCode.OK, returnRes.StatusCode);

        var returnedDto = await returnRes.Content.ReadFromJsonAsync<BorrowingResponse>();
        Assert.NotNull(returnedDto);
        Assert.Equal("Returned", returnedDto.Status);
        Assert.Equal(EquiBorrowTestFixture.FixedDate, returnedDto.ReturnedDate);
        Assert.Equal(ids.S1AdaId, returnedDto.StudentId);
        Assert.Equal(ids.E1CameraId, returnedDto.EquipmentId);

        // Repeat return must return 409 Conflict and leave record/item unchanged
        var repeatRes = await _client.PostAsJsonAsync($"/api/v1/borrowings/{ids.ActiveE1BorrowingId}/return", new { });
        Assert.Equal(HttpStatusCode.Conflict, repeatRes.StatusCode);

        await using var freshDb = _fixture.CreateFreshDbContext();
        var freshBorrowing = await freshDb.Borrowings.AsNoTracking().SingleAsync(b => b.Id == ids.ActiveE1BorrowingId);
        Assert.Equal(BorrowingStatus.Returned, freshBorrowing.Status);
        Assert.Equal(EquiBorrowTestFixture.FixedDate, freshBorrowing.ReturnDate);

        var freshE1 = await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == ids.E1CameraId);
        Assert.True(freshE1.IsAvailable);
    }

    [Fact]
    public async Task TC6_U06_AtomicMultiItemCheckout_CreatesBothBorrowingsAndMarksBothUnavailable()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();
        var dueDate = EquiBorrowTestFixture.FixedDate.AddDays(2);

        var res = await _client.PostAsJsonAsync(
            "/api/v1/checkout-requests",
            new CheckoutRequest(ids.S4DaniId, new List<int> { ids.E2LaptopId, ids.E6TripodId }, dueDate));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);

        var payload = await res.Content.ReadFromJsonAsync<CheckoutResponse>();
        Assert.NotNull(payload);
        Assert.Equal(2, payload.Borrowings.Count);
        Assert.All(payload.Borrowings, b =>
        {
            Assert.Equal(ids.S4DaniId, b.StudentId);
            Assert.Equal("Active", b.Status);
            Assert.Equal(dueDate, b.ExpectedReturnDate);
        });

        await using var freshDb = _fixture.CreateFreshDbContext();
        var e2 = await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == ids.E2LaptopId);
        var e6 = await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == ids.E6TripodId);
        Assert.False(e2.IsAvailable);
        Assert.False(e6.IsAvailable);

        var countForS4 = await freshDb.Borrowings.AsNoTracking()
            .CountAsync(b => b.StudentId == ids.S4DaniId && b.Status == BorrowingStatus.Active);
        Assert.Equal(2, countForS4);
    }

    [Fact]
    public async Task TC6_U07_StudentHistory_ReturnsS1HistoryEmptyS4AndNotFoundForMissing()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();

        var s1Res = await _client.GetAsync($"/api/v1/students/{ids.S1AdaId}/borrowings");
        Assert.Equal(HttpStatusCode.OK, s1Res.StatusCode);
        var s1History = await s1Res.Content.ReadFromJsonAsync<List<BorrowingResponse>>();
        Assert.NotNull(s1History);
        Assert.Equal(2, s1History.Count);
        Assert.Contains(s1History, b => b.EquipmentId == ids.E1CameraId && b.Status == "Active");
        Assert.Contains(s1History, b => b.EquipmentId == ids.E3ProjectorId && b.Status == "Returned");

        var s4Res = await _client.GetAsync($"/api/v1/students/{ids.S4DaniId}/borrowings");
        Assert.Equal(HttpStatusCode.OK, s4Res.StatusCode);
        var s4History = await s4Res.Content.ReadFromJsonAsync<List<BorrowingResponse>>();
        Assert.NotNull(s4History);
        Assert.Empty(s4History);

        var missingRes = await _client.GetAsync("/api/v1/students/999999/borrowings");
        Assert.Equal(HttpStatusCode.NotFound, missingRes.StatusCode);
    }

    [Fact]
    public async Task TC6_U08_EquipmentHistory_ReturnsE1ActiveE3ReturnedE2EmptyAndMissing404()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();

        var e1Res = await _client.GetAsync($"/api/v1/equipment/{ids.E1CameraId}/borrowings");
        Assert.Equal(HttpStatusCode.OK, e1Res.StatusCode);
        var e1Hist = await e1Res.Content.ReadFromJsonAsync<List<BorrowingResponse>>();
        Assert.NotNull(e1Hist);
        Assert.Single(e1Hist);
        Assert.Equal(ids.S1AdaId, e1Hist[0].StudentId);
        Assert.Equal("Active", e1Hist[0].Status);

        var e3Res = await _client.GetAsync($"/api/v1/equipment/{ids.E3ProjectorId}/borrowings");
        Assert.Equal(HttpStatusCode.OK, e3Res.StatusCode);
        var e3Hist = await e3Res.Content.ReadFromJsonAsync<List<BorrowingResponse>>();
        Assert.NotNull(e3Hist);
        Assert.Single(e3Hist);
        Assert.Equal(ids.S1AdaId, e3Hist[0].StudentId);
        Assert.Equal("Returned", e3Hist[0].Status);

        var e2Res = await _client.GetAsync($"/api/v1/equipment/{ids.E2LaptopId}/borrowings");
        Assert.Equal(HttpStatusCode.OK, e2Res.StatusCode);
        var e2Hist = await e2Res.Content.ReadFromJsonAsync<List<BorrowingResponse>>();
        Assert.NotNull(e2Hist);
        Assert.Empty(e2Hist);

        var missingRes = await _client.GetAsync("/api/v1/equipment/999999/borrowings");
        Assert.Equal(HttpStatusCode.NotFound, missingRes.StatusCode);
    }

    [Fact]
    public async Task TC6_U09_SearchAndOrdering_FiltersCombinesAndOrdersDeterministically()
    {
        await _fixture.ResetAndSeedAsync();

        // Case-insensitive partial search on student name ("ada" -> Ada's borrowings)
        var nameSearchRes = await _client.GetAsync("/api/v1/borrowings?search=ADA");
        Assert.Equal(HttpStatusCode.OK, nameSearchRes.StatusCode);
        var adaResults = await nameSearchRes.Content.ReadFromJsonAsync<List<BorrowingResponse>>();
        Assert.NotNull(adaResults);
        Assert.Equal(2, adaResults.Count);

        // Status filter + sort + direction
        var activeDescRes = await _client.GetAsync("/api/v1/borrowings?status=Active&sort=borrowedDate&direction=desc");
        Assert.Equal(HttpStatusCode.OK, activeDescRes.StatusCode);
        var activeDesc = await activeDescRes.Content.ReadFromJsonAsync<List<BorrowingResponse>>();
        Assert.NotNull(activeDesc);
        Assert.Equal(3, activeDesc.Count);

        // Equal borrowDate tie-break (E4 and E5 both borrowed D-7) is deterministic by Id
        var tied = activeDesc.Where(b => b.BorrowedDate == EquiBorrowTestFixture.FixedDate.AddDays(-7)).ToList();
        Assert.Equal(2, tied.Count);
        Assert.True(tied[0].Id < tied[1].Id);

        // No matches -> []
        var noMatchRes = await _client.GetAsync("/api/v1/borrowings?search=NONEXISTENT_XYZ_999");
        Assert.Equal(HttpStatusCode.OK, noMatchRes.StatusCode);
        var noMatch = await noMatchRes.Content.ReadFromJsonAsync<List<BorrowingResponse>>();
        Assert.NotNull(noMatch);
        Assert.Empty(noMatch);
    }

    [Fact]
    public async Task TC6_U12_RegisterStudent_CreatesEligibleStudentAndPersistsRow()
    {
        await _fixture.ResetAndSeedAsync();

        var createRes = await _client.PostAsJsonAsync(
            "/api/v1/students",
            new StudentRequest("ST-500", "Elena", "elena@test.local"));
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        Assert.NotNull(createRes.Headers.Location);

        var created = await createRes.Content.ReadFromJsonAsync<StudentResponse>();
        Assert.NotNull(created);
        Assert.True(created.Id > 0);
        Assert.Equal("ST-500", created.StudentNumber);
        Assert.Equal("Elena", created.FullName);
        Assert.True(created.IsEligible);

        var getByLocRes = await _client.GetAsync(createRes.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, getByLocRes.StatusCode);

        await using var freshDb = _fixture.CreateFreshDbContext();
        var persisted = await freshDb.Students.AsNoTracking().SingleOrDefaultAsync(s => s.StudentNumber == "ST-500");
        Assert.NotNull(persisted);
        Assert.True(persisted.IsActive);
    }

    [Fact]
    public async Task TC6_U13_UpdateStudent_SearchesUpdatesAndPreservesBorrowingHistory()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();

        var matchSearch = await _client.GetAsync("/api/v1/students?search=ST-100");
        Assert.Equal(HttpStatusCode.OK, matchSearch.StatusCode);
        var matched = await matchSearch.Content.ReadFromJsonAsync<List<StudentResponse>>();
        Assert.NotNull(matched);
        Assert.Contains(matched, s => s.Id == ids.S1AdaId);

        var emptySearch = await _client.GetAsync("/api/v1/students?search=NO_SUCH_STUDENT_9876");
        Assert.Equal(HttpStatusCode.OK, emptySearch.StatusCode);
        var emptyMatched = await emptySearch.Content.ReadFromJsonAsync<List<StudentResponse>>();
        Assert.NotNull(emptyMatched);
        Assert.Empty(emptyMatched);

        var putRes = await _client.PutAsJsonAsync(
            $"/api/v1/students/{ids.S1AdaId}",
            new StudentRequest("ST-100", "Ada Lovelace", "ada.new@test.local"));
        Assert.Equal(HttpStatusCode.OK, putRes.StatusCode);

        var historyRes = await _client.GetAsync($"/api/v1/students/{ids.S1AdaId}/borrowings");
        Assert.Equal(HttpStatusCode.OK, historyRes.StatusCode);
        var history = await historyRes.Content.ReadFromJsonAsync<List<BorrowingResponse>>();
        Assert.NotNull(history);
        Assert.Equal(2, history.Count);

        await using var freshDb = _fixture.CreateFreshDbContext();
        var freshStudent = await freshDb.Students.AsNoTracking().SingleAsync(s => s.Id == ids.S1AdaId);
        Assert.Equal("Ada Lovelace", freshStudent.Name);
        Assert.Equal("ada.new@test.local", freshStudent.Contact);
    }

    [Fact]
    public async Task TC6_U14_EligibilityTransitions_RestrictsBlocksBorrowReturnsAndPermitsNewBorrow()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();
        var dueDate = EquiBorrowTestFixture.FixedDate.AddDays(2);

        // 1. Restrict S1
        var restrictRes = await _client.PatchAsJsonAsync(
            $"/api/v1/students/{ids.S1AdaId}/eligibility",
            new EligibilityRequest(false));
        Assert.Equal(HttpStatusCode.OK, restrictRes.StatusCode);

        // 2. Attempt E2 issue while restricted -> 409 Conflict
        var blockedBorrowRes = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new BorrowRequest(ids.S1AdaId, ids.E2LaptopId, dueDate));
        Assert.Equal(HttpStatusCode.Conflict, blockedBorrowRes.StatusCode);

        // 3. Return E1 -> 200 OK
        var returnRes = await _client.PostAsJsonAsync($"/api/v1/borrowings/{ids.ActiveE1BorrowingId}/return", new { });
        Assert.Equal(HttpStatusCode.OK, returnRes.StatusCode);

        // 4. Permit S1 again -> 200 OK
        var permitRes = await _client.PatchAsJsonAsync(
            $"/api/v1/students/{ids.S1AdaId}/eligibility",
            new EligibilityRequest(true));
        Assert.Equal(HttpStatusCode.OK, permitRes.StatusCode);

        // 5. Issue E2 -> 201 Created
        var allowedBorrowRes = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new BorrowRequest(ids.S1AdaId, ids.E2LaptopId, dueDate));
        Assert.Equal(HttpStatusCode.Created, allowedBorrowRes.StatusCode);
    }

    [Fact]
    public async Task TC6_U15_RegisterEquipment_CreatesAvailableItemAndRejectsDuplicateCode()
    {
        await _fixture.ResetAndSeedAsync();

        var createRes = await _client.PostAsJsonAsync(
            "/api/v1/equipment",
            new EquipmentRequest("EQ-008", "Oscilloscope", "Digital 100MHz"));
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);
        Assert.NotNull(createRes.Headers.Location);

        var created = await createRes.Content.ReadFromJsonAsync<EquipmentResponse>();
        Assert.NotNull(created);
        Assert.Equal("EQ-008", created.EquipmentCode);
        Assert.True(created.IsAvailable);

        var getLocRes = await _client.GetAsync(createRes.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, getLocRes.StatusCode);

        // Duplicate EQ-001 -> 409 Conflict
        var dupRes = await _client.PostAsJsonAsync(
            "/api/v1/equipment",
            new EquipmentRequest("EQ-001", "Duplicate Camera", "Dup"));
        Assert.Equal(HttpStatusCode.Conflict, dupRes.StatusCode);
    }

    [Fact]
    public async Task TC6_U16_UpdateEquipment_UpdatesDetailsAndPreservesAvailabilityAndHistory()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();

        var putRes = await _client.PutAsJsonAsync(
            $"/api/v1/equipment/{ids.E1CameraId}",
            new EquipmentRequest("EQ-001", "Camera Pro", "Updated DSLR Body"));
        Assert.Equal(HttpStatusCode.OK, putRes.StatusCode);

        var updated = await putRes.Content.ReadFromJsonAsync<EquipmentResponse>();
        Assert.NotNull(updated);
        Assert.Equal("Camera Pro", updated.Name);
        Assert.Equal("Updated DSLR Body", updated.Description);
        Assert.False(updated.IsAvailable);

        var histRes = await _client.GetAsync($"/api/v1/equipment/{ids.E1CameraId}/borrowings");
        Assert.Equal(HttpStatusCode.OK, histRes.StatusCode);
        var hist = await histRes.Content.ReadFromJsonAsync<List<BorrowingResponse>>();
        Assert.NotNull(hist);
        Assert.Single(hist);
    }
}


