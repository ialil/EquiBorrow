using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EquiBorrow.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace EquiBorrow.Tests;

[Collection(PostgreSqlTestCollection.Name)]
public sealed class EdgeCaseIntegrationTests(TestDatabaseFixture fixture)
{
    [Fact]
    [Trait("TC6", "TC6-E01")]
    [Trait("API", "API-04")]
    public async Task Normalized_uniqueness_is_enforced_by_api_and_postgresql()
    {
        await fixture.ResetAsync();
        using (var studentCreate = await TestAssertions.PostAsync(fixture.Client, "/api/v1/students", new
        {
            studentNumber = " st-100 ", fullName = "Duplicate Ada", contact = (string?)null
        }))
            Assert.Equal(HttpStatusCode.Conflict, studentCreate.StatusCode);
        using (var studentUpdate = await TestAssertions.PutAsync(fixture.Client, "/api/v1/students/4", new
        {
            studentNumber = "St-100", fullName = "Dani Ong", contact = (string?)null
        }))
            Assert.Equal(HttpStatusCode.Conflict, studentUpdate.StatusCode);
        using (var equipmentCreate = await TestAssertions.PostAsync(fixture.Client, "/api/v1/equipment", new
        {
            equipmentCode = " eq-001 ", name = "Duplicate camera", description = (string?)null
        }))
            Assert.Equal(HttpStatusCode.Conflict, equipmentCreate.StatusCode);
        using (var equipmentUpdate = await TestAssertions.PutAsync(fixture.Client, "/api/v1/equipment/2", new
        {
            equipmentCode = "Eq-001", name = "Laptop", description = (string?)null
        }))
            Assert.Equal(HttpStatusCode.Conflict, equipmentUpdate.StatusCode);

        await using var connection = fixture.CreateFreshConnection();
        await connection.OpenAsync();
        await using (var studentInsert = new NpgsqlCommand(
            "INSERT INTO \"Students\" (\"StudentNumber\", \"Name\", \"IsActive\") VALUES (' st-100 ', 'Direct duplicate', TRUE)", connection))
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() => studentInsert.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.UniqueViolation, exception.SqlState);
        }
        await using (var equipmentInsert = new NpgsqlCommand(
            "INSERT INTO \"Equipment\" (\"Identifier\", \"Name\", \"IsAvailable\") VALUES (' eq-001 ', 'Direct duplicate', TRUE)", connection))
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() => equipmentInsert.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.UniqueViolation, exception.SqlState);
        }
    }

    [Fact]
    [Trait("TC6", "TC6-E02")]
    [Trait("API", "API-10")]
    public async Task Single_and_multi_item_borrowing_limits_allow_exactly_three_and_reject_over_limit_atomically()
    {
        await fixture.ResetAsync();
        using (var single = await TestAssertions.PostAsync(fixture.Client, "/api/v1/borrowings", new
        {
            studentId = 3, equipmentId = 2, expectedReturnDate = TestDatabaseFixture.Today.AddDays(2)
        }))
            Assert.Equal(HttpStatusCode.Created, single.StatusCode);
        Assert.Equal(3, await TestAssertions.ActiveCountForStudentAsync(fixture, 3));

        await fixture.ResetAsync();
        using (var multiple = await TestAssertions.PostAsync(fixture.Client, "/api/v1/checkout-requests", new
        {
            studentId = 1, equipmentIds = new[] { 2, 6 }, expectedReturnDate = TestDatabaseFixture.Today.AddDays(2)
        }))
            Assert.Equal(HttpStatusCode.Created, multiple.StatusCode);
        Assert.Equal(3, await TestAssertions.ActiveCountForStudentAsync(fixture, 1));

        await fixture.ResetAsync();
        var before = await TestAssertions.SnapshotAsync(fixture);
        using (var overLimit = await TestAssertions.PostAsync(fixture.Client, "/api/v1/checkout-requests", new
        {
            studentId = 3, equipmentIds = new[] { 2, 6 }, expectedReturnDate = TestDatabaseFixture.Today.AddDays(2)
        }))
        {
            Assert.Equal(HttpStatusCode.Conflict, overLimit.StatusCode);
            using var error = await TestAssertions.ReadJsonAsync(overLimit);
            Assert.Contains("limit of 3", TestAssertions.ReadString(error.RootElement, "message"));
        }
        Assert.Equal(before, await TestAssertions.SnapshotAsync(fixture));
    }

    [Fact]
    [Trait("TC6", "TC6-E03")]
    [Trait("API", "API-10")]
    public async Task Protocol_and_validation_errors_have_correct_status_and_leave_data_unchanged()
    {
        await fixture.ResetAsync();
        var before = await TestAssertions.SnapshotAsync(fixture);

        using (var malformed = new HttpRequestMessage(HttpMethod.Post, "/api/v1/students")
        {
            Content = new StringContent("{", Encoding.UTF8, "application/json")
        })
        using (var response = await fixture.Client.SendAsync(malformed))
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using (var invalid = await TestAssertions.PostAsync(fixture.Client, "/api/v1/students", new
        {
            studentNumber = " ", fullName = "Valid Name", contact = (string?)null
        }))
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using (var badDate = await TestAssertions.PostAsync(fixture.Client, "/api/v1/borrowings", new
        {
            studentId = 4, equipmentId = 2, expectedReturnDate = TestDatabaseFixture.Today.AddDays(-1)
        }))
            Assert.Equal(HttpStatusCode.BadRequest, badDate.StatusCode);

        using (var wrongDate = new HttpRequestMessage(HttpMethod.Post, "/api/v1/borrowings")
        {
            Content = new StringContent("{\"studentId\":4,\"equipmentId\":2,\"expectedReturnDate\":\"not-a-date\"}", Encoding.UTF8, "application/json")
        })
        using (var response = await fixture.Client.SendAsync(wrongDate))
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using (var missing = await fixture.Client.GetAsync("/api/v1/students/99999"))
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using (var missing = await fixture.Client.GetAsync("/api/v1/equipment/99999"))
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using (var missing = await fixture.Client.GetAsync("/api/v1/borrowings/99999"))
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using (var unknown = await fixture.Client.GetAsync("/api/v1/not-a-route"))
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        using (var wrongMethod = await fixture.Client.DeleteAsync("/api/v1/equipment/1"))
            Assert.Equal(HttpStatusCode.MethodNotAllowed, wrongMethod.StatusCode);
        using (var conflict = await TestAssertions.PostAsync(fixture.Client, "/api/v1/borrowings", new
        {
            studentId = 2, equipmentId = 2, expectedReturnDate = TestDatabaseFixture.Today.AddDays(2)
        }))
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        Assert.Equal(before, await TestAssertions.SnapshotAsync(fixture));
    }

    [Fact]
    [Trait("TC6", "TC6-E04")]
    [Trait("API", "API-11")]
    public async Task Injected_postgresql_failure_after_save_attempt_rolls_back_multi_checkout()
    {
        await fixture.ResetAsync();
        var before = await TestAssertions.SnapshotAsync(fixture);
        using var faultFactory = fixture.CreateFactory(injectWriteFailure: true);
        using var client = faultFactory.CreateClient();
        using var response = await TestAssertions.PostAsync(client, "/api/v1/checkout-requests", new
        {
            studentId = 4, equipmentIds = new[] { 2, 6 }, expectedReturnDate = TestDatabaseFixture.Today.AddDays(2)
        });
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("server_error", body);
        Assert.DoesNotContain("Injected test failure", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Password", body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, await TestAssertions.SnapshotAsync(fixture));
        Assert.Equal((0, true), await TestAssertions.EquipmentStateAsync(fixture, 2));
        Assert.Equal((0, true), await TestAssertions.EquipmentStateAsync(fixture, 6));
    }

    [Fact]
    [Trait("TC6", "TC6-E05")]
    [Trait("API", "API-11")]
    public async Task Concurrent_overlapping_checkout_is_serialized_and_database_rejects_duplicate_active_item()
    {
        await fixture.ResetAsync();
        await using var blocker = fixture.CreateFreshConnection();
        await blocker.OpenAsync();
        await using var heldStudentLock = await blocker.BeginTransactionAsync();
        await using (var lockStudent = new NpgsqlCommand(
            """SELECT "Id" FROM "Students" WHERE "Id" = 1 FOR UPDATE""", blocker, heldStudentLock))
            await lockStudent.ExecuteScalarAsync();

        using var secondRequest = TestAssertions.PostAsync(fixture.Client, "/api/v1/checkout-requests", new
        {
            studentId = 1, equipmentIds = new[] { 2, 7 }, expectedReturnDate = TestDatabaseFixture.Today.AddDays(2)
        });
        var secondIsBlocked = false;
        await using (var activityConnection = fixture.CreateFreshConnection())
        {
            await activityConnection.OpenAsync();
            await using var waitForLock = new NpgsqlCommand(
                "SELECT COUNT(*) FROM pg_stat_activity WHERE datname = current_database() AND state = 'active' AND wait_event_type = 'Lock' AND query LIKE '%FOR UPDATE%'",
                activityConnection);
            for (var attempt = 0; attempt < 200; attempt++)
            {
                if (Convert.ToInt32(await waitForLock.ExecuteScalarAsync()) > 0)
                {
                    secondIsBlocked = true;
                    break;
                }
                await Task.Delay(25);
            }
        }
        Assert.True(secondIsBlocked, "The second checkout did not reach the held student-row lock.");

        using var first = await TestAssertions.PostAsync(fixture.Client, "/api/v1/checkout-requests", new
        {
            studentId = 4, equipmentIds = new[] { 2, 6 }, expectedReturnDate = TestDatabaseFixture.Today.AddDays(2)
        });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        await heldStudentLock.CommitAsync();
        using var second = await secondRequest;
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        await using (var db = await fixture.CreateFreshContextAsync())
        {
            Assert.Equal(1, await db.Borrowings.AsNoTracking().CountAsync(row => row.EquipmentId == 2 && row.Status == BorrowingStatus.Active));
            var rows = await db.Borrowings.AsNoTracking().Where(row => row.StudentId == 1 || row.StudentId == 4).ToListAsync();
            Assert.Equal(4, rows.Count);
            Assert.Equal(1, rows.Count(row => row.StudentId == 1 && row.Status == BorrowingStatus.Active));
            Assert.Equal(2, rows.Count(row => row.StudentId == 4 && row.Status == BorrowingStatus.Active));
            Assert.False(await db.Equipment.AsNoTracking().Where(row => row.Id == 6).Select(row => row.IsAvailable).SingleAsync());
            Assert.True(await db.Equipment.AsNoTracking().Where(row => row.Id == 7).Select(row => row.IsAvailable).SingleAsync());
        }

        await using var connection = fixture.CreateFreshConnection();
        await connection.OpenAsync();
        await using var duplicate = new NpgsqlCommand(
            "INSERT INTO \"Borrowings\" (\"StudentId\", \"EquipmentId\", \"BorrowDate\", \"ExpectedReturnDate\", \"Status\", \"ReturnDate\") VALUES (3, 2, @today, @due, 0, NULL)", connection);
        duplicate.Parameters.AddWithValue("today", TestDatabaseFixture.Today);
        duplicate.Parameters.AddWithValue("due", TestDatabaseFixture.Today.AddDays(2));
        var exception = await Assert.ThrowsAsync<PostgresException>(() => duplicate.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, exception.SqlState);
    }

    [Fact]
    [Trait("TC6", "TC6-E06")]
    [Trait("API", "API-05")]
    public async Task Optional_fields_clear_to_null_and_protected_or_required_fields_are_rejected()
    {
        await fixture.ResetAsync();
        using (var setContact = await TestAssertions.PutAsync(fixture.Client, "/api/v1/students/1", new
        {
            studentNumber = "ST-100", fullName = "Ada Cruz", contact = "ada@example.test"
        }))
            Assert.Equal(HttpStatusCode.OK, setContact.StatusCode);
        using (var clearContact = await TestAssertions.PutAsync(fixture.Client, "/api/v1/students/1", new
        {
            studentNumber = "ST-100", fullName = "Ada Cruz", contact = (string?)null
        }))
            Assert.Equal(HttpStatusCode.OK, clearContact.StatusCode);

        using (var setDescription = await TestAssertions.PutAsync(fixture.Client, "/api/v1/equipment/2", new
        {
            equipmentCode = "EQ-002", name = "Laptop", description = "Temporary description"
        }))
            Assert.Equal(HttpStatusCode.OK, setDescription.StatusCode);
        using (var clearDescription = await TestAssertions.PutAsync(fixture.Client, "/api/v1/equipment/2", new
        {
            equipmentCode = "EQ-002", name = "Laptop", description = " "
        }))
            Assert.Equal(HttpStatusCode.OK, clearDescription.StatusCode);

        using (var protectedField = await fixture.Client.PutAsJsonAsync("/api/v1/equipment/1", new
        {
            equipmentCode = "EQ-001", name = "Camera", description = (string?)null, isAvailable = true
        }, TestAssertions.Json))
            Assert.Equal(HttpStatusCode.BadRequest, protectedField.StatusCode);
        using (var blankStudent = await TestAssertions.PutAsync(fixture.Client, "/api/v1/students/1", new
        {
            studentNumber = "ST-100", fullName = " ", contact = (string?)null
        }))
            Assert.Equal(HttpStatusCode.BadRequest, blankStudent.StatusCode);
        using (var blankEquipment = await TestAssertions.PutAsync(fixture.Client, "/api/v1/equipment/1", new
        {
            equipmentCode = "EQ-001", name = " ", description = (string?)null
        }))
            Assert.Equal(HttpStatusCode.BadRequest, blankEquipment.StatusCode);
        using (var duplicate = await TestAssertions.PutAsync(fixture.Client, "/api/v1/equipment/2", new
        {
            equipmentCode = "EQ-001", name = "Laptop", description = (string?)null
        }))
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        await using var db = await fixture.CreateFreshContextAsync();
        Assert.Null(await db.Students.AsNoTracking().Where(row => row.Id == 1).Select(row => row.Contact).SingleAsync());
        Assert.Null(await db.Equipment.AsNoTracking().Where(row => row.Id == 2).Select(row => row.Description).SingleAsync());
        Assert.False(await db.Equipment.AsNoTracking().Where(row => row.Id == 1).Select(row => row.IsAvailable).SingleAsync());
    }
}
