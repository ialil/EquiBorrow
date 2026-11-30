using EquiBorrow.Application.Interfaces;
using EquiBorrow.Domain;

namespace EquiBorrow.Api;

public sealed record StudentRequest(string? StudentNumber, string? FullName, string? Contact);
public sealed record EquipmentRequest(string? EquipmentCode, string? Name, string? Description);
public sealed record EligibilityRequest(bool? IsEligible);
public sealed record BorrowRequest(int? StudentId, int? EquipmentId, DateOnly? ExpectedReturnDate);
public sealed record CheckoutRequest(int? StudentId, int[]? EquipmentIds, DateOnly? ExpectedReturnDate);
public sealed record ErrorResponse(string Code, string Message);
public sealed record StudentResponse(int Id, string StudentNumber, string FullName, string? Contact, bool IsEligible);
public sealed record EquipmentResponse(int Id, string EquipmentCode, string Name, string? Description, bool IsAvailable);
public sealed record BorrowingResponse(
    int Id,
    int StudentId,
    int EquipmentId,
    DateOnly BorrowedDate,
    DateOnly ExpectedReturnDate,
    DateOnly? ReturnedDate,
    BorrowingStatus Status,
    string StudentNumber,
    string StudentName,
    string EquipmentCode,
    string EquipmentName);
public sealed record CheckoutResponse(IReadOnlyList<BorrowingResponse> Borrowings);

internal static class ContractMappings
{
    public static StudentResponse ToResponse(this Student student) =>
        new(student.Id, student.StudentNumber, student.Name, student.Contact, student.IsActive);

    public static EquipmentResponse ToResponse(this Equipment equipment) =>
        new(equipment.Id, equipment.Identifier, equipment.Name, equipment.Description, equipment.IsAvailable);

    public static BorrowingResponse ToResponse(this BorrowingDetails borrowing) =>
        new(borrowing.BorrowingId, borrowing.StudentId, borrowing.EquipmentId, borrowing.BorrowDate,
            borrowing.ExpectedReturnDate, borrowing.ReturnDate, borrowing.Status, borrowing.StudentNumber,
            borrowing.StudentName, borrowing.EquipmentIdentifier, borrowing.EquipmentName);
}

public sealed class FixedTimeProvider(DateOnly localDate) : TimeProvider
{
    private readonly DateTimeOffset _now = new(localDate.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}
