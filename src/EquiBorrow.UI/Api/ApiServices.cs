using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using EquiBorrow.Application;
using EquiBorrow.Application.Interfaces;
using EquiBorrow.Domain;

namespace EquiBorrow.UI.Api;

public sealed record ApiResponse(int Status, string Body, bool NoResponse, string Message);

public sealed record CreateStudentBody(string StudentNumber, string FullName, string? Contact);
public sealed record UpdateStudentBody(string StudentNumber, string FullName, string? Contact);
public sealed record EligibilityBody(bool IsEligible);
public sealed record CreateEquipmentBody(string EquipmentCode, string Name, string? Description);
public sealed record UpdateEquipmentBody(string EquipmentCode, string Name, string? Description);
public sealed record CreateBorrowingBody(int StudentId, int EquipmentId, DateOnly ExpectedReturnDate);
public sealed record CheckoutRequestBody(int StudentId, List<int> EquipmentIds, DateOnly ExpectedReturnDate);

public sealed class ApiClient
{
    public static readonly JsonSerializerOptions Json =
        new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _http;

    public ApiClient(HttpClient http) => _http = http;

    public Uri BaseUri => _http.BaseAddress!;

    public async Task<ApiResponse> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path.TrimStart('/'));
            if (body is not null)
                request.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");

            using var response = await _http.SendAsync(request, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            return new ApiResponse((int)response.StatusCode, text, false, string.Empty);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return new ApiResponse(0, string.Empty, true,
                $"The EquiBorrow API at {BaseUri} did not answer in time. Check that it is running, then retry.");
        }
        catch (HttpRequestException)
        {
            return new ApiResponse(0, string.Empty, true,
                $"Cannot reach the EquiBorrow API at {BaseUri}. Check that the API is running, then retry.");
        }
    }

    public async Task<OperationResult<IReadOnlyList<Student>>> GetStudentsAsync(string? search = null, CancellationToken ct = default)
    {
        var path = string.IsNullOrWhiteSpace(search)
            ? "/api/v1/students"
            : $"/api/v1/students?search={Uri.EscapeDataString(search.Trim())}";
        var r = await SendAsync(HttpMethod.Get, path, null, ct);
        return ApiResults.List<Student, StudentDto>(r, ApiMapping.ToStudent, n => $"Loaded {n} student(s).");
    }

    public async Task<OperationResult<IReadOnlyList<Equipment>>> GetEquipmentAsync(bool availableOnly = false, CancellationToken ct = default)
    {
        var path = availableOnly ? "/api/v1/equipment?available=true" : "/api/v1/equipment";
        var r = await SendAsync(HttpMethod.Get, path, null, ct);
        return ApiResults.List<Equipment, EquipmentDto>(r, ApiMapping.ToEquipment, n => $"Loaded {n} equipment item(s).");
    }

    public async Task<OperationResult<IReadOnlyList<BorrowingDetails>>> GetBorrowingsAsync(
        string? search = null, string status = "All", string sort = "borrowedDate", string direction = "asc",
        CancellationToken ct = default)
    {
        var query = $"status={Uri.EscapeDataString(status)}&sort={Uri.EscapeDataString(sort)}&direction={Uri.EscapeDataString(direction)}";
        if (!string.IsNullOrWhiteSpace(search))
            query += $"&search={Uri.EscapeDataString(search.Trim())}";
        var r = await SendAsync(HttpMethod.Get, $"/api/v1/borrowings?{query}", null, ct);
        return ApiResults.List<BorrowingDetails, BorrowingDto>(r, ApiMapping.ToBorrowing, n => $"Loaded {n} borrowing(s).");
    }

    public async Task<OperationResult<IReadOnlyList<BorrowingDetails>>> GetStudentBorrowingsAsync(int studentId, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"/api/v1/students/{studentId}/borrowings", null, ct);
        return ApiResults.List<BorrowingDetails, BorrowingDto>(r, ApiMapping.ToBorrowing, n => $"Loaded {n} history record(s).");
    }

    public async Task<OperationResult<IReadOnlyList<BorrowingDetails>>> GetEquipmentBorrowingsAsync(int equipmentId, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Get, $"/api/v1/equipment/{equipmentId}/borrowings", null, ct);
        return ApiResults.List<BorrowingDetails, BorrowingDto>(r, ApiMapping.ToBorrowing, n => $"Loaded {n} history record(s).");
    }

    public async Task<OperationResult<Student>> RegisterStudentAsync(CreateStudentBody body, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "/api/v1/students", body, ct);
        return ApiResults.One<Student, StudentDto>(r, ApiMapping.ToStudent, "Student registered.");
    }

    public async Task<OperationResult<Student>> UpdateStudentAsync(int id, UpdateStudentBody body, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Put, $"/api/v1/students/{id}", body, ct);
        return ApiResults.One<Student, StudentDto>(r, ApiMapping.ToStudent, "Student updated.");
    }

    public async Task<OperationResult<Student>> SetStudentEligibilityAsync(int id, bool isEligible, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Patch, $"/api/v1/students/{id}/eligibility", new EligibilityBody(isEligible), ct);
        return ApiResults.One<Student, StudentDto>(r, ApiMapping.ToStudent, "Student eligibility updated.");
    }

    public async Task<OperationResult<Equipment>> RegisterEquipmentAsync(CreateEquipmentBody body, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "/api/v1/equipment", body, ct);
        return ApiResults.One<Equipment, EquipmentDto>(r, ApiMapping.ToEquipment, "Equipment registered.");
    }

    public async Task<OperationResult<Equipment>> UpdateEquipmentAsync(int id, UpdateEquipmentBody body, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Put, $"/api/v1/equipment/{id}", body, ct);
        return ApiResults.One<Equipment, EquipmentDto>(r, ApiMapping.ToEquipment, "Equipment updated.");
    }

    public async Task<OperationResult<BorrowingDetails>> BorrowEquipmentAsync(CreateBorrowingBody body, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "/api/v1/borrowings", body, ct);
        return ApiResults.One<BorrowingDetails, BorrowingDto>(r, ApiMapping.ToBorrowing, "Equipment borrowed.");
    }

    public async Task<OperationResult<IReadOnlyList<BorrowingDetails>>> CheckoutMultipleAsync(CheckoutRequestBody body, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, "/api/v1/checkout-requests", body, ct);
        if (!r.NoResponse && r.Status is >= 200 and < 300)
        {
            try
            {
                var dto = JsonSerializer.Deserialize<CheckoutDto>(r.Body, Json);
                if (dto is not null)
                {
                    var mapped = dto.Borrowings.Select(ApiMapping.ToBorrowing).ToList();
                    return OperationResult<IReadOnlyList<BorrowingDetails>>.Succeeded(mapped, $"Checked out {mapped.Count} item(s).");
                }
            }
            catch { }
            return OperationResult<IReadOnlyList<BorrowingDetails>>.Failed("The API answered with data this application cannot read.");
        }
        var (outcome, kind, message) = ApiResults.Describe(r);
        return new OperationResult<IReadOnlyList<BorrowingDetails>>(outcome, message, default, kind);
    }

    public async Task<OperationResult<BorrowingDetails>> ReturnBorrowingAsync(int borrowingId, CancellationToken ct = default)
    {
        var r = await SendAsync(HttpMethod.Post, $"/api/v1/borrowings/{borrowingId}/return", new { }, ct);
        return ApiResults.One<BorrowingDetails, BorrowingDto>(r, ApiMapping.ToBorrowing, "Equipment returned.");
    }
}

public sealed record StudentDto(int Id, string StudentNumber, string FullName, string? Contact, bool IsEligible);
public sealed record EquipmentDto(int Id, string EquipmentCode, string Name, string? Description, bool IsAvailable);
public sealed record BorrowingDto(
    int Id, int StudentId, int EquipmentId,
    DateOnly BorrowedDate, DateOnly ExpectedReturnDate, DateOnly? ReturnedDate, string Status,
    string StudentNumber, string StudentName, string EquipmentCode, string EquipmentName);
public sealed record CheckoutDto(List<BorrowingDto> Borrowings);

internal static class ApiMapping
{
    public static Student ToStudent(StudentDto d) =>
        new(d.Id, d.FullName, d.IsEligible, d.StudentNumber) { Contact = d.Contact };

    public static Equipment ToEquipment(EquipmentDto d) =>
        new(d.Id, d.Name, d.IsAvailable, d.EquipmentCode) { Description = d.Description };

    public static BorrowingDetails ToBorrowing(BorrowingDto d) =>
        new(d.Id, d.StudentId, d.StudentNumber, d.StudentName, d.EquipmentId, d.EquipmentCode, d.EquipmentName,
            d.BorrowedDate, d.ExpectedReturnDate, d.ReturnedDate,
            Enum.Parse<BorrowingStatus>(d.Status, ignoreCase: true), 0u);
}

internal static class ApiResults
{
    internal static (OperationOutcome Outcome, ResultKind Kind, string Message) Describe(ApiResponse r)
    {
        if (r.NoResponse)
            return (OperationOutcome.Failed, ResultKind.None, r.Message);

        string code = string.Empty, message = string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(r.Body);
            if (doc.RootElement.TryGetProperty("code", out var c)) code = c.GetString() ?? string.Empty;
            if (doc.RootElement.TryGetProperty("message", out var m)) message = m.GetString() ?? string.Empty;
        }
        catch { }

        if (message.Length == 0)
            message = $"The API answered HTTP {r.Status} without a readable message.";

        return r.Status switch
        {
            400 => (OperationOutcome.Rejected, ResultKind.Invalid, message),
            404 => (OperationOutcome.Stale, ResultKind.NotFound, message),
            409 when code == "stale" => (OperationOutcome.Stale, ResultKind.Conflict, message),
            409 => (OperationOutcome.Rejected, ResultKind.Conflict, message),
            500 when code == "outcome_unknown" => (OperationOutcome.UnknownOutcome, ResultKind.None, message),
            500 => (OperationOutcome.Failed, ResultKind.None, $"The server reported an error (HTTP 500). {message}"),
            _ => (OperationOutcome.Failed, ResultKind.None, $"Unexpected answer from the API (HTTP {r.Status}). {message}")
        };
    }

    private const string Unreadable = "The API answered with data this application cannot read.";

    public static OperationResult<T> One<T, TDto>(ApiResponse r, Func<TDto, T> map, string success)
    {
        if (!r.NoResponse && r.Status is >= 200 and < 300)
        {
            try
            {
                var dto = JsonSerializer.Deserialize<TDto>(r.Body, ApiClient.Json);
                if (dto is not null)
                    return OperationResult<T>.Succeeded(map(dto), success);
            }
            catch { }
            return OperationResult<T>.Failed(Unreadable);
        }

        var (outcome, kind, message) = Describe(r);
        return new OperationResult<T>(outcome, message, default, kind);
    }

    public static OperationResult<IReadOnlyList<T>> List<T, TDto>(
        ApiResponse r, Func<TDto, T> map, Func<int, string> success, Func<T, bool>? keep = null)
    {
        if (!r.NoResponse && r.Status is >= 200 and < 300)
        {
            try
            {
                var dtos = JsonSerializer.Deserialize<List<TDto>>(r.Body, ApiClient.Json);
                if (dtos is not null)
                {
                    var items = dtos.Select(map).Where(i => keep is null || keep(i)).ToList();
                    return OperationResult<IReadOnlyList<T>>.Succeeded(items, success(items.Count));
                }
            }
            catch { }
            return OperationResult<IReadOnlyList<T>>.Failed(Unreadable);
        }

        var (outcome, kind, message) = Describe(r);
        return new OperationResult<IReadOnlyList<T>>(outcome, message, default, kind);
    }

    public static OperationResult None(ApiResponse r, string success)
    {
        if (!r.NoResponse && r.Status is >= 200 and < 300)
            return OperationResult.Succeeded(success);

        var (outcome, kind, message) = Describe(r);
        return new OperationResult(outcome, message, kind);
    }
}
