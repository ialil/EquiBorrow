using System.Net;
using System.Net.Http.Json;
using EquiBorrow.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace EquiBorrow.Tests;

[Collection(PostgreSqlTestCollection.Name)]
public sealed class CatalogAndBorrowingTests(TestDatabaseFixture fixture)
{
    [Fact]
    [Trait("TC6", "TC6-U01")]
    [Trait("API", "API-01")]
    public async Task Catalog_returns_seeded_records_and_empty_list_without_changing_data()
    {
        await fixture.ResetAsync();
        var before = await TestAssertions.SnapshotAsync(fixture);
        using (var response = await fixture.Client.GetAsync("/api/v1/equipment"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var json = await TestAssertions.ReadJsonAsync(response);
            var items = json.RootElement.EnumerateArray().ToArray();
            Assert.Equal(7, items.Length);
            Assert.Equal(new[] { "EQ-001", "EQ-002", "EQ-005", "EQ-003", "EQ-007", "EQ-004", "EQ-006" },
                items.Select(item => TestAssertions.ReadString(item, "equipmentCode")));
            Assert.Equal(new[] { "Camera", "Laptop", "Microphone", "Projector", "Speaker", "Tablet", "Tripod" },
                items.Select(item => TestAssertions.ReadString(item, "name")));
            Assert.Equal(new[] { false, true, false, true, true, false, true },
                items.Select(item => item.GetProperty("isAvailable").GetBoolean()));
        }
        Assert.Equal(before, await TestAssertions.SnapshotAsync(fixture));

        await using (var connection = fixture.CreateFreshConnection())
        {
            await connection.OpenAsync();
            await using var truncate = new NpgsqlCommand("TRUNCATE TABLE \"Borrowings\", \"Students\", \"Equipment\" RESTART IDENTITY CASCADE", connection);
            await truncate.ExecuteNonQueryAsync();
        }
        var emptyBefore = await TestAssertions.SnapshotAsync(fixture);
        using var emptyResponse = await fixture.Client.GetAsync("/api/v1/equipment");
        Assert.Equal(HttpStatusCode.OK, emptyResponse.StatusCode);
        Assert.Empty((await TestAssertions.ReadJsonAsync(emptyResponse)).RootElement.EnumerateArray());
        Assert.Equal(emptyBefore, await TestAssertions.SnapshotAsync(fixture));
    }

    [Fact]
    [Trait("TC6", "TC6-U02")]
    [Trait("API", "API-01")]
    public async Task Available_filter_includes_only_available_equipment_and_returns_empty_when_none()
    {
        await fixture.ResetAsync();
        var before = await TestAssertions.SnapshotAsync(fixture);
        using (var response = await fixture.Client.GetAsync("/api/v1/equipment?available=true"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var codes = (await TestAssertions.ReadJsonAsync(response)).RootElement.EnumerateArray()
                .Select(item => TestAssertions.ReadString(item, "equipmentCode"));
            Assert.Equal(new[] { "EQ-002", "EQ-003", "EQ-007", "EQ-006" }, codes);
        }
        Assert.Equal(before, await TestAssertions.SnapshotAsync(fixture));

        await using (var db = await fixture.CreateFreshContextAsync())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Equipment\" SET \"IsAvailable\" = FALSE");
        }
        using var emptyResponse = await fixture.Client.GetAsync("/api/v1/equipment?available=true");
        Assert.Equal(HttpStatusCode.OK, emptyResponse.StatusCode);
        Assert.Empty((await TestAssertions.ReadJsonAsync(emptyResponse)).RootElement.EnumerateArray());
    }

    [Fact]
    [Trait("TC6", "TC6-U03")]
    [Trait("API", "API-10")]
    public async Task Single_checkout_returns_created_location_and_persists_with_fresh_context()
    {
        await fixture.ResetAsync();
        using var response = await TestAssertions.PostAsync(fixture.Client, "/api/v1/borrowings", new
        {
            studentId = 4,
            equipmentId = 2,
            expectedReturnDate = TestDatabaseFixture.Today.AddDays(2)
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        using var followup = await fixture.Client.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, followup.StatusCode);
        using var body = await TestAssertions.ReadJsonAsync(followup);
        Assert.Equal("ST-400", TestAssertions.ReadString(body.RootElement, "studentNumber"));
        Assert.Equal("EQ-002", TestAssertions.ReadString(body.RootElement, "equipmentCode"));
        Assert.Equal("Active", TestAssertions.ReadString(body.RootElement, "status"));

        await using var db = await fixture.CreateFreshContextAsync();
        var borrowing = await db.Borrowings.AsNoTracking().SingleAsync(row => row.StudentId == 4 && row.EquipmentId == 2);
        Assert.Equal(TestDatabaseFixture.Today, borrowing.BorrowDate);
        Assert.Equal(TestDatabaseFixture.Today.AddDays(2), borrowing.ExpectedReturnDate);
        Assert.Equal(BorrowingStatus.Active, borrowing.Status);
        Assert.False(await db.Equipment.AsNoTracking().Where(item => item.Id == 2).Select(item => item.IsAvailable).SingleAsync());
    }

    [Fact]
    [Trait("TC6", "TC6-U04")]
    [Trait("API", "API-14")]
    public async Task Active_borrowings_list_returns_related_students_and_excludes_returned_rows()
    {
        await fixture.ResetAsync();
        using var response = await fixture.Client.GetAsync("/api/v1/borrowings?status=Active");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = (await TestAssertions.ReadJsonAsync(response)).RootElement.EnumerateArray().ToArray();
        Assert.Equal(new[] { "EQ-001", "EQ-004", "EQ-005" }, rows.Select(row => TestAssertions.ReadString(row, "equipmentCode")));
        Assert.Equal(new[] { "ST-100", "ST-300", "ST-300" }, rows.Select(row => TestAssertions.ReadString(row, "studentNumber")));
        Assert.DoesNotContain(rows, row => TestAssertions.ReadString(row, "equipmentCode") == "EQ-003");
    }

    [Fact]
    [Trait("TC6", "TC6-U05")]
    [Trait("API", "API-12")]
    public async Task Return_records_today_keeps_history_and_rejects_a_second_return()
    {
        await fixture.ResetAsync();
        using var response = await fixture.Client.PostAsJsonAsync("/api/v1/borrowings/1/return", new { }, TestAssertions.Json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await TestAssertions.ReadJsonAsync(response);
        Assert.Equal("Returned", TestAssertions.ReadString(body.RootElement, "status"));
        Assert.Equal(TestDatabaseFixture.Today, TestAssertions.ReadDate(body.RootElement, "returnedDate"));

        await using (var db = await fixture.CreateFreshContextAsync())
        {
            var original = await db.Borrowings.AsNoTracking().SingleAsync(row => row.Id == 1);
            Assert.Equal(BorrowingStatus.Returned, original.Status);
            Assert.Equal(TestDatabaseFixture.Today, original.ReturnDate);
            Assert.True(await db.Equipment.AsNoTracking().Where(item => item.Id == 1).Select(item => item.IsAvailable).SingleAsync());
        }
        using var repeat = await fixture.Client.PostAsJsonAsync("/api/v1/borrowings/1/return", new { }, TestAssertions.Json);
        Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
    }

    [Fact]
    [Trait("TC6", "TC6-U06")]
    [Trait("API", "API-11")]
    public async Task Multi_item_checkout_persists_all_borrowings_and_availability_changes()
    {
        await fixture.ResetAsync();
        using var response = await TestAssertions.PostAsync(fixture.Client, "/api/v1/checkout-requests", new
        {
            studentId = 4,
            equipmentIds = new[] { 2, 6 },
            expectedReturnDate = TestDatabaseFixture.Today.AddDays(2)
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var body = await TestAssertions.ReadJsonAsync(response);
        Assert.Equal(2, body.RootElement.GetProperty("borrowings").GetArrayLength());

        await using var db = await fixture.CreateFreshContextAsync();
        var rows = await db.Borrowings.AsNoTracking().Where(row => row.StudentId == 4 && row.Status == BorrowingStatus.Active).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal(TestDatabaseFixture.Today.AddDays(2), row.ExpectedReturnDate));
        Assert.All(await db.Equipment.AsNoTracking().Where(item => item.Id == 2 || item.Id == 6).ToListAsync(), item => Assert.False(item.IsAvailable));
    }

    [Fact]
    [Trait("TC6", "TC6-U09")]
    [Trait("API", "API-14")]
    public async Task Borrowing_search_filters_sorts_combines_and_resets_with_stable_ties()
    {
        await fixture.ResetAsync();
        async Task<string[]> Codes(string query)
        {
            using var response = await fixture.Client.GetAsync("/api/v1/borrowings" + query);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await TestAssertions.ReadJsonAsync(response)).RootElement.EnumerateArray()
                .Select(row => TestAssertions.ReadString(row, "equipmentCode")!).ToArray();
        }

        Assert.Equal(new[] { "EQ-001", "EQ-003" }, await Codes("?search=st-100"));
        Assert.Equal(new[] { "EQ-001", "EQ-003" }, await Codes("?search=ada"));
        Assert.Equal(new[] { "EQ-001", "EQ-003" }, await Codes("?search=%20Ada%20"));
        Assert.Equal(new[] { "EQ-001" }, await Codes("?search=eq-001"));
        Assert.Equal(new[] { "EQ-001" }, await Codes("?search=cAmErA"));
        Assert.Equal(new[] { "EQ-001", "EQ-004", "EQ-005" }, await Codes("?status=Active"));
        Assert.Equal(new[] { "EQ-003" }, await Codes("?status=Returned"));
        Assert.Equal(new[] { "EQ-001", "EQ-003", "EQ-004", "EQ-005" }, await Codes("?status=All"));
        Assert.Equal(new[] { "EQ-001", "EQ-003", "EQ-004", "EQ-005" }, await Codes("?sort=borrowedDate&direction=asc"));
        Assert.Equal(new[] { "EQ-004", "EQ-005", "EQ-003", "EQ-001" }, await Codes("?sort=borrowedDate&direction=desc"));
        Assert.Equal(new[] { "EQ-001", "EQ-003", "EQ-004", "EQ-005" }, await Codes("?sort=expectedReturnDate&direction=asc"));
        Assert.Equal(new[] { "EQ-003", "EQ-004", "EQ-005", "EQ-001" }, await Codes("?sort=expectedReturnDate&direction=desc"));
        Assert.Equal(new[] { "EQ-003" }, await Codes("?search=ada&status=Returned&sort=expectedReturnDate&direction=desc"));
        Assert.Empty(await Codes("?search=does-not-match"));
        Assert.Equal(new[] { "EQ-001", "EQ-003", "EQ-004", "EQ-005" }, await Codes(string.Empty));

        await using var db = await fixture.CreateFreshContextAsync();
        await db.Database.ExecuteSqlRawAsync("""UPDATE "Equipment" SET "Name" = 'Tablet%Case' WHERE "Id" = 4""");
        await db.Database.ExecuteSqlRawAsync("""UPDATE "Equipment" SET "Name" = 'Micro_phone' WHERE "Id" = 5""");
        Assert.Equal(new[] { "EQ-004" }, await Codes("?search=Tablet%"));
        Assert.Empty(await Codes("?search=Tablet_"));
        Assert.Equal(new[] { "EQ-005" }, await Codes("?search=Micro_"));
        Assert.Empty(await Codes("?search=Micro%"));
    }
}
