using System.Net;
using System.Net.Http.Json;
using EquiBorrow.Domain;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EquiBorrow.Tests;

[Collection(PostgreSqlTestCollection.Name)]
public sealed class HistoryAndCrudTests(TestDatabaseFixture fixture)
{
    [Fact]
    [Trait("TC6", "TC6-U07")]
    [Trait("API", "API-15")]
    public async Task Student_history_includes_active_and_returned_records_and_handles_empty_or_missing()
    {
        await fixture.ResetAsync();
        using (var response = await fixture.Client.GetAsync("/api/v1/students/1/borrowings"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var rows = (await TestAssertions.ReadJsonAsync(response)).RootElement.EnumerateArray().ToArray();
            Assert.Equal(new[] { "EQ-003", "EQ-001" }, rows.Select(row => TestAssertions.ReadString(row, "equipmentCode")));
            Assert.Equal(new[] { "Returned", "Active" }, rows.Select(row => TestAssertions.ReadString(row, "status")));
            Assert.Equal(TestDatabaseFixture.Today.AddDays(-2), TestAssertions.ReadDate(rows[0], "returnedDate"));
        }
        using (var response = await fixture.Client.GetAsync("/api/v1/students/4/borrowings"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Empty((await TestAssertions.ReadJsonAsync(response)).RootElement.EnumerateArray());
        }
        using var missing = await fixture.Client.GetAsync("/api/v1/students/9999/borrowings");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    [Trait("TC6", "TC6-U08")]
    [Trait("API", "API-16")]
    public async Task Equipment_history_contains_expected_states_and_empty_or_missing_items()
    {
        await fixture.ResetAsync();
        using (var response = await fixture.Client.GetAsync("/api/v1/equipment/1/borrowings"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var rows = (await TestAssertions.ReadJsonAsync(response)).RootElement.EnumerateArray().ToArray();
            Assert.Single(rows);
            Assert.Equal("ST-100", TestAssertions.ReadString(rows[0], "studentNumber"));
            Assert.Equal("Active", TestAssertions.ReadString(rows[0], "status"));
        }
        using (var response = await fixture.Client.GetAsync("/api/v1/equipment/3/borrowings"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var rows = (await TestAssertions.ReadJsonAsync(response)).RootElement.EnumerateArray().ToArray();
            Assert.Single(rows);
            Assert.Equal("Returned", TestAssertions.ReadString(rows[0], "status"));
            Assert.Equal(TestDatabaseFixture.Today.AddDays(-2), TestAssertions.ReadDate(rows[0], "returnedDate"));
        }
        using (var response = await fixture.Client.GetAsync("/api/v1/equipment/2/borrowings"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Empty((await TestAssertions.ReadJsonAsync(response)).RootElement.EnumerateArray());
        }
        using var missing = await fixture.Client.GetAsync("/api/v1/equipment/9999/borrowings");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    [Trait("TC6", "TC6-U12")]
    [Trait("API", "API-04")]
    public async Task Student_registration_returns_created_location_and_persists_eligible_student()
    {
        await fixture.ResetAsync();
        using var response = await TestAssertions.PostAsync(fixture.Client, "/api/v1/students", new
        {
            studentNumber = "ST-500",
            fullName = "Eli New",
            contact = (string?)null
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        using var followup = await fixture.Client.GetAsync(response.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, followup.StatusCode);
        using var body = await TestAssertions.ReadJsonAsync(followup);
        var id = body.RootElement.GetProperty("id").GetInt32();
        Assert.True(body.RootElement.GetProperty("isEligible").GetBoolean());

        await using var db = await fixture.CreateFreshContextAsync();
        var student = await db.Students.AsNoTracking().SingleAsync(row => row.Id == id);
        Assert.Equal("ST-500", student.StudentNumber);
        Assert.Equal("Eli New", student.Name);
        Assert.True(student.IsActive);
    }

    [Fact]
    [Trait("TC6", "TC6-U13")]
    [Trait("API", "API-02")]
    public async Task Student_search_and_update_preserve_identity_and_borrowing_history()
    {
        await fixture.ResetAsync();
        using (var search = await fixture.Client.GetAsync("/api/v1/students?search=ST-100"))
        {
            Assert.Equal(HttpStatusCode.OK, search.StatusCode);
            var rows = (await TestAssertions.ReadJsonAsync(search)).RootElement.EnumerateArray().ToArray();
            Assert.Single(rows);
            Assert.Equal("ST-100", TestAssertions.ReadString(rows[0], "studentNumber"));
        }
        using (var noMatch = await fixture.Client.GetAsync("/api/v1/students?search=missing"))
        {
            Assert.Equal(HttpStatusCode.OK, noMatch.StatusCode);
            Assert.Empty((await TestAssertions.ReadJsonAsync(noMatch)).RootElement.EnumerateArray());
        }

        using var update = await TestAssertions.PutAsync(fixture.Client, "/api/v1/students/1", new
        {
            studentNumber = "ST-100",
            fullName = "Ada Updated",
            contact = "ada@example.test"
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using var updated = await TestAssertions.ReadJsonAsync(update);
        Assert.Equal(1, updated.RootElement.GetProperty("id").GetInt32());
        Assert.Equal("Ada Updated", TestAssertions.ReadString(updated.RootElement, "fullName"));

        await using var db = await fixture.CreateFreshContextAsync();
        Assert.Equal(2, await db.Borrowings.AsNoTracking().CountAsync(row => row.StudentId == 1));
        Assert.All(await db.Borrowings.AsNoTracking().Where(row => row.StudentId == 1).ToListAsync(), row => Assert.Equal(1, row.StudentId));
    }

    [Fact]
    [Trait("TC6", "TC6-U14")]
    [Trait("API", "API-06")]
    public async Task Eligibility_restriction_blocks_new_borrowing_but_allows_return_and_later_permit()
    {
        await fixture.ResetAsync();
        using (var restricted = await TestAssertions.PatchAsync(fixture.Client, "/api/v1/students/1/eligibility", new { isEligible = false }))
            Assert.Equal(HttpStatusCode.OK, restricted.StatusCode);
        using (var denied = await TestAssertions.PostAsync(fixture.Client, "/api/v1/borrowings", new
        {
            studentId = 1,
            equipmentId = 2,
            expectedReturnDate = TestDatabaseFixture.Today.AddDays(2)
        }))
            Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
        using (var returned = await fixture.Client.PostAsJsonAsync("/api/v1/borrowings/1/return", new { }, TestAssertions.Json))
            Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        using (var permitted = await TestAssertions.PatchAsync(fixture.Client, "/api/v1/students/1/eligibility", new { isEligible = true }))
            Assert.Equal(HttpStatusCode.OK, permitted.StatusCode);
        using var borrowed = await TestAssertions.PostAsync(fixture.Client, "/api/v1/borrowings", new
        {
            studentId = 1,
            equipmentId = 2,
            expectedReturnDate = TestDatabaseFixture.Today.AddDays(2)
        });
        Assert.Equal(HttpStatusCode.Created, borrowed.StatusCode);
        Assert.Equal(1, await TestAssertions.ActiveCountForStudentAsync(fixture, 1));
    }

    [Fact]
    [Trait("TC6", "TC6-U15")]
    [Trait("API", "API-08")]
    public async Task Equipment_registration_is_available_and_duplicate_code_conflicts()
    {
        await fixture.ResetAsync();
        using var response = await TestAssertions.PostAsync(fixture.Client, "/api/v1/equipment", new
        {
            equipmentCode = "EQ-008",
            name = "New item",
            description = "New description"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        using var body = await TestAssertions.ReadJsonAsync(response);
        Assert.True(body.RootElement.GetProperty("isAvailable").GetBoolean());

        using var duplicate = await TestAssertions.PostAsync(fixture.Client, "/api/v1/equipment", new
        {
            equipmentCode = "eq-001",
            name = "Duplicate",
            description = (string?)null
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        await using var db = await fixture.CreateFreshContextAsync();
        Assert.True(await db.Equipment.AsNoTracking().AnyAsync(row => row.Identifier == "EQ-008" && row.IsAvailable));
    }

    [Fact]
    [Trait("TC6", "TC6-U16")]
    [Trait("API", "API-09")]
    public async Task Equipment_descriptive_update_preserves_availability_and_active_history()
    {
        await fixture.ResetAsync();
        using var response = await TestAssertions.PutAsync(fixture.Client, "/api/v1/equipment/1", new
        {
            equipmentCode = "EQ-001",
            name = "Camera Updated",
            description = "Updated description"
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await TestAssertions.ReadJsonAsync(response);
        Assert.False(body.RootElement.GetProperty("isAvailable").GetBoolean());

        await using var db = await fixture.CreateFreshContextAsync();
        var equipment = await db.Equipment.AsNoTracking().SingleAsync(row => row.Id == 1);
        Assert.False(equipment.IsAvailable);
        Assert.Equal("Camera Updated", equipment.Name);
        Assert.Single(await db.Borrowings.AsNoTracking().Where(row => row.EquipmentId == 1 && row.Status == BorrowingStatus.Active).ToListAsync());
    }
}
