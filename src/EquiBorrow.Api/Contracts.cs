using EquiBorrow.Application.Interfaces;
using EquiBorrow.Domain;

namespace EquiBorrow.Api;

// ---- Requests: only editable fields. IDs, availability and status are never accepted. ----
public sealed record StudentRequest(string? StudentNumber, string? FullName, string? Contact);
public sealed record EligibilityRequest(bool? IsEligible);
public sealed record EquipmentRequest(string? EquipmentCode, string? Name, string? Description);
public sealed record BorrowRequest(int? StudentId, int? EquipmentId, DateOnly? ExpectedReturnDate);
public sealed record CheckoutRequest(int? StudentId, List<int>? EquipmentIds, DateOnly? ExpectedReturnDate);

// ---- Responses ----
public sealed record StudentResponse(int Id, string StudentNumber, string FullName, string? Contact, bool IsEligible);
public sealed record EquipmentResponse(int Id, string EquipmentCode, string Name, string? Description, bool IsAvailable);
public sealed record BorrowingResponse(
    int Id, int StudentId, int EquipmentId,
    DateOnly BorrowedDate, DateOnly ExpectedReturnDate, DateOnly? ReturnedDate, string Status,
    string StudentNumber, string StudentName, string EquipmentCode, string EquipmentName);
public sealed record CheckoutResponse(IReadOnlyList<BorrowingResponse> Borrowings);
public sealed record ErrorResponse(string Code, string Message);

public static class Mapping
{
    public static StudentResponse ToResponse(this Student s) =>
        new(s.Id, s.StudentNumber, s.Name, s.Contact, s.IsActive);

    public static EquipmentResponse ToResponse(this Equipment e) =>
        new(e.Id, e.Identifier, e.Name, e.Description, e.IsAvailable);

    public static BorrowingResponse ToResponse(this BorrowingDetails b) =>
        new(b.BorrowingId, b.StudentId, b.EquipmentId,
            b.BorrowDate, b.ExpectedReturnDate, b.ReturnDate, b.Status.ToString(),
            b.StudentNumber, b.StudentName, b.EquipmentIdentifier, b.EquipmentName);
}