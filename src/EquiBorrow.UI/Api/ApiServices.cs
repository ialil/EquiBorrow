using EquiBorrow.Application;
using EquiBorrow.Application.Interfaces;
using EquiBorrow.Domain;

// HTTP versions of the application services the screens already use. Same class names and ExecuteAsync
// signatures, so the ViewModels only changed their "using". None of them touches a database: every call is
// an asynchronous HTTP request to the EquiBorrow API, which owns all business rules and persistence.
namespace EquiBorrow.UI.Api;

public sealed class ListStudentsService
{
    private readonly ApiClient _api;
    public ListStudentsService(ApiClient api) => _api = api;

    public async Task<OperationResult<IReadOnlyList<Student>>> ExecuteAsync(CancellationToken cancellationToken = default) =>
        ApiResults.List<Student, StudentDto>(
            await _api.SendAsync(HttpMethod.Get, "api/v1/students", null, cancellationToken),
            ApiMapping.ToStudent, n => $"Loaded {n} students.");
}

public sealed class ViewEquipmentCatalogService
{
    private readonly ApiClient _api;
    public ViewEquipmentCatalogService(ApiClient api) => _api = api;

    public async Task<OperationResult<IReadOnlyList<Equipment>>> ExecuteAsync(CancellationToken cancellationToken = default) =>
        ApiResults.List<Equipment, EquipmentDto>(
            await _api.SendAsync(HttpMethod.Get, "api/v1/equipment", null, cancellationToken),
            ApiMapping.ToEquipment, n => $"Loaded {n} equipment items.");
}

public sealed class FindAvailableEquipmentService
{
    private readonly ApiClient _api;
    public FindAvailableEquipmentService(ApiClient api) => _api = api;

    public async Task<OperationResult<IReadOnlyList<Equipment>>> ExecuteAsync(CancellationToken cancellationToken = default) =>
        ApiResults.List<Equipment, EquipmentDto>(
            await _api.SendAsync(HttpMethod.Get, "api/v1/equipment?available=true", null, cancellationToken),
            ApiMapping.ToEquipment, n => $"Found {n} available items.");
}

public sealed class ViewActiveBorrowingsService
{
    private readonly ApiClient _api;
    public ViewActiveBorrowingsService(ApiClient api) => _api = api;

    public async Task<OperationResult<IReadOnlyList<BorrowingDetails>>> ExecuteAsync(
        int? studentId = null, CancellationToken cancellationToken = default)
    {
        if (studentId is null)
            return ApiResults.List<BorrowingDetails, BorrowingDto>(
                await _api.SendAsync(HttpMethod.Get,
                    "api/v1/borrowings?status=Active&sort=borrowedDate&direction=desc", null, cancellationToken),
                ApiMapping.ToBorrowing, n => $"Loaded {n} active borrowings.");

        return ApiResults.List<BorrowingDetails, BorrowingDto>(
            await _api.SendAsync(HttpMethod.Get, $"api/v1/students/{studentId.Value}/borrowings", null, cancellationToken),
            ApiMapping.ToBorrowing, n => $"Loaded {n} active borrowings.",
            keep: b => b.Status == BorrowingStatus.Active);
    }
}

public sealed class SearchBorrowingsService
{
    private readonly ApiClient _api;
    public SearchBorrowingsService(ApiClient api) => _api = api;

    public async Task<OperationResult<IReadOnlyList<BorrowingDetails>>> ExecuteAsync(
        BorrowingQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var status = query.Status switch
        {
            BorrowingStatus.Active => "Active",
            BorrowingStatus.Returned => "Returned",
            _ => "All"
        };
        var sort = query.SortField == BorrowingSortField.ExpectedReturnDate ? "expectedReturnDate" : "borrowedDate";
        var direction = query.SortDirection == SortDirection.Ascending ? "asc" : "desc";

        var path = $"api/v1/borrowings?status={status}&sort={sort}&direction={direction}";
        if (!string.IsNullOrWhiteSpace(query.SearchText))
            path += "&search=" + Uri.EscapeDataString(query.SearchText.Trim());

        // The API contract has no student filter; narrow it here when a screen asks for one.
        return ApiResults.List<BorrowingDetails, BorrowingDto>(
            await _api.SendAsync(HttpMethod.Get, path, null, cancellationToken),
            ApiMapping.ToBorrowing, n => $"Found {n} borrowings.",
            keep: b => query.StudentId is null || b.StudentId == query.StudentId.Value);
    }
}

public sealed class ViewStudentBorrowingHistoryService
{
    private readonly ApiClient _api;
    public ViewStudentBorrowingHistoryService(ApiClient api) => _api = api;

    public async Task<OperationResult<IReadOnlyList<BorrowingDetails>>> ExecuteAsync(
        int studentId, CancellationToken cancellationToken = default) =>
        ApiResults.List<BorrowingDetails, BorrowingDto>(
            await _api.SendAsync(HttpMethod.Get, $"api/v1/students/{studentId}/borrowings", null, cancellationToken),
            ApiMapping.ToBorrowing, n => $"Loaded {n} borrowing records.");
}

public sealed class ViewEquipmentBorrowingHistoryService
{
    private readonly ApiClient _api;
    public ViewEquipmentBorrowingHistoryService(ApiClient api) => _api = api;

    public async Task<OperationResult<IReadOnlyList<BorrowingDetails>>> ExecuteAsync(
        int equipmentId, CancellationToken cancellationToken = default) =>
        ApiResults.List<BorrowingDetails, BorrowingDto>(
            await _api.SendAsync(HttpMethod.Get, $"api/v1/equipment/{equipmentId}/borrowings", null, cancellationToken),
            ApiMapping.ToBorrowing, n => $"Loaded {n} borrowing records.");
}

public sealed class BorrowEquipmentService
{
    private readonly ApiClient _api;
    public BorrowEquipmentService(ApiClient api) => _api = api;

    public async Task<OperationResult<BorrowingDetails>> ExecuteAsync(
        int studentId, int equipmentId, DateOnly expectedReturnDate, CancellationToken cancellationToken = default) =>
        ApiResults.One<BorrowingDetails, BorrowingDto>(
            await _api.SendAsync(HttpMethod.Post, "api/v1/borrowings",
                new { studentId, equipmentId, expectedReturnDate }, cancellationToken),
            ApiMapping.ToBorrowing, "Borrowing recorded.");
}

public sealed class CheckOutMultipleEquipmentService
{
    private readonly ApiClient _api;
    public CheckOutMultipleEquipmentService(ApiClient api) => _api = api;

    public async Task<OperationResult<IReadOnlyList<BorrowingDetails>>> ExecuteAsync(
        int studentId, IReadOnlyCollection<int> equipmentIds, DateOnly expectedReturnDate,
        CancellationToken cancellationToken = default)
    {
        var response = await _api.SendAsync(HttpMethod.Post, "api/v1/checkout-requests",
            new { studentId, equipmentIds = equipmentIds.ToArray(), expectedReturnDate }, cancellationToken);

        var parsed = ApiResults.One<IReadOnlyList<BorrowingDetails>, CheckoutDto>(
            response,
            dto => dto.Borrowings.Select(ApiMapping.ToBorrowing).ToList(),
            "Items checked out.");

        return parsed.Success && parsed.Value is not null
            ? OperationResult<IReadOnlyList<BorrowingDetails>>.Succeeded(
                parsed.Value, $"{parsed.Value.Count} items checked out together.")
            : parsed;
    }
}

public sealed class ReturnEquipmentService
{
    private readonly ApiClient _api;
    public ReturnEquipmentService(ApiClient api) => _api = api;

    public async Task<OperationResult> ExecuteAsync(int borrowingId, CancellationToken cancellationToken = default) =>
        ApiResults.None(
            await _api.SendAsync(HttpMethod.Post, $"api/v1/borrowings/{borrowingId}/return", new { }, cancellationToken),
            "Equipment returned.");
}

public sealed class RegisterStudentService
{
    private readonly ApiClient _api;
    public RegisterStudentService(ApiClient api) => _api = api;

    public async Task<OperationResult<Student>> ExecuteAsync(
        string? studentNumber, string? fullName, string? contact, CancellationToken cancellationToken = default) =>
        ApiResults.One<Student, StudentDto>(
            await _api.SendAsync(HttpMethod.Post, "api/v1/students", new { studentNumber, fullName, contact }, cancellationToken),
            ApiMapping.ToStudent, "Student registered.");
}

public sealed class RegisterEquipmentService
{
    private readonly ApiClient _api;
    public RegisterEquipmentService(ApiClient api) => _api = api;

    public async Task<OperationResult<Equipment>> ExecuteAsync(
        string? identifier, string? name, string? description, CancellationToken cancellationToken = default) =>
        ApiResults.One<Equipment, EquipmentDto>(
            await _api.SendAsync(HttpMethod.Post, "api/v1/equipment",
                new { equipmentCode = identifier, name, description }, cancellationToken),
            ApiMapping.ToEquipment, "Equipment registered.");
}

public sealed class UpdateStudentService
{
    private readonly ApiClient _api;
    public UpdateStudentService(ApiClient api) => _api = api;

    // expectedVersion is accepted for compatibility with the screens; the API revalidates current state itself.
    public async Task<OperationResult<Student>> ExecuteAsync(
        int studentId, uint expectedVersion, string? studentNumber, string? fullName, string? contact,
        CancellationToken cancellationToken = default) =>
        ApiResults.One<Student, StudentDto>(
            await _api.SendAsync(HttpMethod.Put, $"api/v1/students/{studentId}",
                new { studentNumber, fullName, contact }, cancellationToken),
            ApiMapping.ToStudent, "Student updated.");
}

public sealed class UpdateEquipmentService
{
    private readonly ApiClient _api;
    public UpdateEquipmentService(ApiClient api) => _api = api;

    public async Task<OperationResult<Equipment>> ExecuteAsync(
        int equipmentId, uint expectedVersion, string? identifier, string? name, string? description,
        CancellationToken cancellationToken = default) =>
        ApiResults.One<Equipment, EquipmentDto>(
            await _api.SendAsync(HttpMethod.Put, $"api/v1/equipment/{equipmentId}",
                new { equipmentCode = identifier, name, description }, cancellationToken),
            ApiMapping.ToEquipment, "Equipment updated.");
}

public sealed class ChangeStudentEligibilityService
{
    private readonly ApiClient _api;
    public ChangeStudentEligibilityService(ApiClient api) => _api = api;

    public async Task<OperationResult<Student>> ExecuteAsync(
        int studentId, uint expectedVersion, bool isEligible, CancellationToken cancellationToken = default)
    {
        // Read the current value first so a repeated choice gets understandable "already set" feedback (BR-04).
        var current = await _api.SendAsync(HttpMethod.Get, $"api/v1/students/{studentId}", null, cancellationToken);
        var existing = ApiResults.One<Student, StudentDto>(current, ApiMapping.ToStudent, "Student loaded.");
        if (!existing.Success)
            return existing;

        var response = await _api.SendAsync(HttpMethod.Patch, $"api/v1/students/{studentId}/eligibility",
            new { isEligible }, cancellationToken);

        var changed = existing.Value!.IsActive != isEligible;
        var message = changed
            ? (isEligible ? "Student is now eligible to borrow." : "Student is now restricted from new borrowing.")
            : (isEligible ? "Student was already eligible. No change was made."
                          : "Student was already restricted. No change was made.");

        return ApiResults.One<Student, StudentDto>(response, ApiMapping.ToStudent, message);
    }
}

/// <summary>The SQL panel from the earlier laboratories cannot exist here: SQL now runs only inside the API.</summary>
public sealed class ApiInspectionService : IInspectionService
{
    public Task<string> GetGeneratedSqlAsync() =>
        Task.FromResult(
            "-- SQL inspection is not available in the desktop application.\n" +
            "-- The desktop talks to the EquiBorrow API over HTTP; all SQL runs inside the API process.\n" +
            "-- See the API console output (EF Core command log) for the statements it executes.");
}
