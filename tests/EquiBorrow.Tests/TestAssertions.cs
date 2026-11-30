using System.Net.Http.Json;
using System.Text.Json;
using EquiBorrow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EquiBorrow.Tests;

internal static class TestAssertions
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object body) =>
        client.PostAsJsonAsync(path, body, Json);

    public static Task<HttpResponseMessage> PutAsync(HttpClient client, string path, object body) =>
        client.PutAsJsonAsync(path, body, Json);

    public static Task<HttpResponseMessage> PatchAsync(HttpClient client, string path, object body) =>
        client.PatchAsJsonAsync(path, body, Json);

    public static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    public static async Task<string> SnapshotAsync(TestDatabaseFixture fixture)
    {
        await using var db = await fixture.CreateFreshContextAsync();
        var students = await db.Students.AsNoTracking().OrderBy(row => row.Id)
            .Select(row => $"S:{row.Id}:{row.StudentNumber}:{row.Name}:{row.Contact}:{row.IsActive}:{row.Version}")
            .ToListAsync();
        var equipment = await db.Equipment.AsNoTracking().OrderBy(row => row.Id)
            .Select(row => $"E:{row.Id}:{row.Identifier}:{row.Name}:{row.Description}:{row.IsAvailable}:{row.Version}")
            .ToListAsync();
        var borrowings = await db.Borrowings.AsNoTracking().OrderBy(row => row.Id)
            .Select(row => $"B:{row.Id}:{row.StudentId}:{row.EquipmentId}:{row.Status}:{row.BorrowDate}:{row.ExpectedReturnDate}:{row.ReturnDate}:{row.Version}")
            .ToListAsync();
        return string.Join("|", students.Concat(equipment).Concat(borrowings));
    }

    public static async Task<(int Count, bool Available)> EquipmentStateAsync(TestDatabaseFixture fixture, int equipmentId)
    {
        await using var db = await fixture.CreateFreshContextAsync();
        var available = await db.Equipment.AsNoTracking()
            .Where(item => item.Id == equipmentId)
            .Select(item => item.IsAvailable)
            .SingleAsync();
        var activeCount = await db.Borrowings.AsNoTracking()
            .CountAsync(borrowing => borrowing.EquipmentId == equipmentId && borrowing.Status == EquiBorrow.Domain.BorrowingStatus.Active);
        return (activeCount, available);
    }

    public static async Task<int> ActiveCountForStudentAsync(TestDatabaseFixture fixture, int studentId)
    {
        await using var db = await fixture.CreateFreshContextAsync();
        return await db.Borrowings.AsNoTracking()
            .CountAsync(row => row.StudentId == studentId && row.Status == EquiBorrow.Domain.BorrowingStatus.Active);
    }

    public static async Task<int> BorrowingCountAsync(TestDatabaseFixture fixture)
    {
        await using var db = await fixture.CreateFreshContextAsync();
        return await db.Borrowings.AsNoTracking().CountAsync();
    }

    public static string? ReadString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null
            ? value.GetString()
            : null;

    public static DateOnly? ReadDate(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null
            ? DateOnly.Parse(value.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
            : null;
}
