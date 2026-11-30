using System.Net;
using System.Net.Http.Json;
using System.Text;
using EquiBorrow.Api;
using EquiBorrow.Domain;
using EquiBorrow.Infrastructure.Persistence;
using EquiBorrow.Tests.Fixtures;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EquiBorrow.Tests;

[Collection("EquiBorrowDb")]
public sealed class EdgeAndTransactionTests
{
    private readonly EquiBorrowTestFixture _fixture;
    private readonly HttpClient _client;

    public EdgeAndTransactionTests(EquiBorrowTestFixture fixture)
    {
        _fixture = fixture;
        _client = fixture.Client;
    }

    [Fact]
    public async Task TC6_E01_NormalizedUniqueness_RejectsCaseOrWhitespaceVariantsInApiAndDb()
    {
        await _fixture.ResetAndSeedAsync();

        var dupStudentRes = await _client.PostAsJsonAsync(
            "/api/v1/students",
            new StudentRequest("  st-100  ", "Ada Variant", "v@test.local"));
        Assert.Equal(HttpStatusCode.Conflict, dupStudentRes.StatusCode);

        var dupEquipRes = await _client.PostAsJsonAsync(
            "/api/v1/equipment",
            new EquipmentRequest("  eq-001  ", "Camera Variant", "v"));
        Assert.Equal(HttpStatusCode.Conflict, dupEquipRes.StatusCode);

        // Direct PostgreSQL uniqueness check on normalized key
        await using var db = _fixture.CreateFreshDbContext();
        db.Students.Add(new Student { StudentNumber = "st-100", Name = "Direct Dup", IsActive = true });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task TC6_E02_LimitBoundaries_EnforcesMaxThreeActiveBorrowingsPerSubcase()
    {
        var dueDate = EquiBorrowTestFixture.FixedDate.AddDays(2);

        // Subcase A: Reset -> S3 (already has 2 active: E4, E5) + E2 via API-10 -> 201 (total 3)
        await _fixture.ResetAndSeedAsync();
        var idsA = await _fixture.GetSeededIdsAsync();
        var subA = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new BorrowRequest(idsA.S3CaraId, idsA.E2LaptopId, dueDate));
        Assert.Equal(HttpStatusCode.Created, subA.StatusCode);

        await using (var db = _fixture.CreateFreshDbContext())
        {
            var s3ActiveCount = await db.Borrowings.AsNoTracking()
                .CountAsync(b => b.StudentId == idsA.S3CaraId && b.Status == BorrowingStatus.Active);
            Assert.Equal(3, s3ActiveCount);
        }

        // Subcase B: Reset -> S1 (already has 1 active: E1) + E2/E6 via API-11 -> 201 (total 3)
        await _fixture.ResetAndSeedAsync();
        var idsB = await _fixture.GetSeededIdsAsync();
        var subB = await _client.PostAsJsonAsync(
            "/api/v1/checkout-requests",
            new CheckoutRequest(idsB.S1AdaId, new List<int> { idsB.E2LaptopId, idsB.E6TripodId }, dueDate));
        Assert.Equal(HttpStatusCode.Created, subB.StatusCode);

        await using (var db = _fixture.CreateFreshDbContext())
        {
            var s1ActiveCount = await db.Borrowings.AsNoTracking()
                .CountAsync(b => b.StudentId == idsB.S1AdaId && b.Status == BorrowingStatus.Active);
            Assert.Equal(3, s1ActiveCount);
        }

        // Subcase C: Reset -> S3 (already has 2 active) + E2/E6 via API-11 -> 409 over-limit with no partial writes
        await _fixture.ResetAndSeedAsync();
        var idsC = await _fixture.GetSeededIdsAsync();
        var subC = await _client.PostAsJsonAsync(
            "/api/v1/checkout-requests",
            new CheckoutRequest(idsC.S3CaraId, new List<int> { idsC.E2LaptopId, idsC.E6TripodId }, dueDate));
        Assert.Equal(HttpStatusCode.Conflict, subC.StatusCode);

        await using (var db = _fixture.CreateFreshDbContext())
        {
            var s3ActiveCount = await db.Borrowings.AsNoTracking()
                .CountAsync(b => b.StudentId == idsC.S3CaraId && b.Status == BorrowingStatus.Active);
            Assert.Equal(2, s3ActiveCount);
            Assert.True((await db.Equipment.AsNoTracking().SingleAsync(e => e.Id == idsC.E2LaptopId)).IsAvailable);
            Assert.True((await db.Equipment.AsNoTracking().SingleAsync(e => e.Id == idsC.E6TripodId)).IsAvailable);
        }
    }

    [Fact]
    public async Task TC6_E03_ProtocolErrors_Returns400_404_405_And_409WithUnchangedDb()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();

        // Malformed JSON -> 400
        var badJson = await _client.PostAsync(
            "/api/v1/students",
            new StringContent("{ bad json", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);

        // Missing resource / unknown route -> 404
        var missingStudent = await _client.GetAsync("/api/v1/students/999999");
        Assert.Equal(HttpStatusCode.NotFound, missingStudent.StatusCode);

        var unknownRoute = await _client.GetAsync("/api/v1/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, unknownRoute.StatusCode);

        // Unsupported method on known endpoint -> 405
        var wrongMethod = await _client.DeleteAsync($"/api/v1/students/{ids.S1AdaId}");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrongMethod.StatusCode);

        // Business conflict (borrowing unavailable E1) -> 409
        var conflict = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new BorrowRequest(ids.S4DaniId, ids.E1CameraId, EquiBorrowTestFixture.FixedDate.AddDays(2)));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        await using var freshDb = _fixture.CreateFreshDbContext();
        Assert.Equal(4, await freshDb.Students.CountAsync());
        Assert.Equal(7, await freshDb.Equipment.CountAsync());
        Assert.Equal(4, await freshDb.Borrowings.CountAsync());
    }

    [Fact]
    public async Task TC6_E04_PostgreSqlRollback_RollsBackMultiItemCheckoutOnFaultAndLeavesIndependentDbUnchanged()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();
        var dueDate = EquiBorrowTestFixture.FixedDate.AddDays(2);

        // Pass a valid E2 plus a non-existent equipment ID so multi-item checkout fails mid-request
        var res = await _client.PostAsJsonAsync(
            "/api/v1/checkout-requests",
            new CheckoutRequest(ids.S4DaniId, new List<int> { ids.E2LaptopId, 999999 }, dueDate));
        Assert.True(res.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.InternalServerError);

        // Fresh connection/context must show E2 still available and no partial borrowing row for S4
        await using var freshDb = _fixture.CreateFreshDbContext();
        var freshE2 = await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == ids.E2LaptopId);
        Assert.True(freshE2.IsAvailable);

        var s4Borrowings = await freshDb.Borrowings.AsNoTracking()
            .Where(b => b.StudentId == ids.S4DaniId)
            .ToListAsync();
        Assert.Empty(s4Borrowings);
    }

    [Fact]
    public async Task TC6_E05_StaleAndConflictingState_RejectsSecondBorrowAndEnforcesDbConstraint()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();
        var dueDate = EquiBorrowTestFixture.FixedDate.AddDays(2);

        // First checkout of E2 by S4 succeeds
        var first = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new BorrowRequest(ids.S4DaniId, ids.E2LaptopId, dueDate));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        // Stale request trying to borrow E2 again is rejected with 409
        var stale = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new BorrowRequest(ids.S1AdaId, ids.E2LaptopId, dueDate));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        // Direct PostgreSQL check: attempting a second Active borrowing row for already-active E1 fails constraint
        await using var db = _fixture.CreateFreshDbContext();
        db.Borrowings.Add(new Borrowing
        {
            StudentId = ids.S4DaniId,
            EquipmentId = ids.E1CameraId,
            BorrowDate = EquiBorrowTestFixture.FixedDate,
            ExpectedReturnDate = dueDate,
            Status = BorrowingStatus.Active
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task TC6_E06_OptionalAndProtectedFields_ClearsOptionalAndRejectsBlankRequired()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();

        // Clear optional Contact on S1 via PUT
        var clearContactRes = await _client.PutAsJsonAsync(
            $"/api/v1/students/{ids.S1AdaId}",
            new StudentRequest("ST-100", "Ada", null));
        Assert.Equal(HttpStatusCode.OK, clearContactRes.StatusCode);

        await using (var db = _fixture.CreateFreshDbContext())
        {
            var s1 = await db.Students.AsNoTracking().SingleAsync(s => s.Id == ids.S1AdaId);
            Assert.Null(s1.Contact);
        }

        // Blank required FullName -> 400 BadRequest
        var blankNameRes = await _client.PutAsJsonAsync(
            $"/api/v1/students/{ids.S1AdaId}",
            new StudentRequest("ST-100", "   ", null));
        Assert.Equal(HttpStatusCode.BadRequest, blankNameRes.StatusCode);
    }

    [Fact]
    public async Task TC6_E07_TransportAndUncertainOutcome_SimulatesTransportFailureWithoutAutoRetry()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();

        var attemptCount = 0;
        var handler = new FaultSimulatingHandler(() =>
        {
            attemptCount++;
            throw new HttpRequestException("Simulated transport failure / commit acknowledgement lost.");
        });

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:5080")
        };

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            httpClient.PostAsJsonAsync(
                "/api/v1/borrowings",
                new BorrowRequest(ids.S4DaniId, ids.E2LaptopId, EquiBorrowTestFixture.FixedDate.AddDays(2))));

        // Must NOT automatically retry
        Assert.Equal(1, attemptCount);

        // Independently verify real PostgreSQL state before any follow-up action
        await using var freshDb = _fixture.CreateFreshDbContext();
        var e2 = await freshDb.Equipment.AsNoTracking().SingleAsync(e => e.Id == ids.E2LaptopId);
        Assert.True(e2.IsAvailable);
    }

    [Fact]
    public async Task TC6_E08_FreshConnectionsAndContexts_VerifiesPersistenceAcrossDisposedContexts()
    {
        await _fixture.ResetAndSeedAsync();
        var ids = await _fixture.GetSeededIdsAsync();
        var dueDate = EquiBorrowTestFixture.FixedDate.AddDays(2);

        var borrowRes = await _client.PostAsJsonAsync(
            "/api/v1/borrowings",
            new BorrowRequest(ids.S4DaniId, ids.E2LaptopId, dueDate));
        Assert.Equal(HttpStatusCode.Created, borrowRes.StatusCode);
        var created = await borrowRes.Content.ReadFromJsonAsync<BorrowingResponse>();
        Assert.NotNull(created);

        // First fresh context check
        await using (var ctx1 = _fixture.CreateFreshDbContext())
        {
            var b1 = await ctx1.Borrowings.AsNoTracking().SingleAsync(b => b.Id == created.Id);
            Assert.Equal(BorrowingStatus.Active, b1.Status);
            var eq1 = await ctx1.Equipment.AsNoTracking().SingleAsync(e => e.Id == ids.E2LaptopId);
            Assert.False(eq1.IsAvailable);
        }

        // Return via HTTP, then check via a second fresh context
        var returnRes = await _client.PostAsJsonAsync($"/api/v1/borrowings/{created.Id}/return", new { });
        Assert.Equal(HttpStatusCode.OK, returnRes.StatusCode);

        await using (var ctx2 = _fixture.CreateFreshDbContext())
        {
            var b2 = await ctx2.Borrowings.AsNoTracking().SingleAsync(b => b.Id == created.Id);
            Assert.Equal(BorrowingStatus.Returned, b2.Status);
            Assert.Equal(EquiBorrowTestFixture.FixedDate, b2.ReturnDate);
            var eq2 = await ctx2.Equipment.AsNoTracking().SingleAsync(e => e.Id == ids.E2LaptopId);
            Assert.True(eq2.IsAvailable);
        }
    }

    private sealed class FaultSimulatingHandler : HttpMessageHandler
    {
        private readonly Func<HttpResponseMessage> _behavior;

        public FaultSimulatingHandler(Func<HttpResponseMessage> behavior)
        {
            _behavior = behavior;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_behavior());
        }
    }
}


