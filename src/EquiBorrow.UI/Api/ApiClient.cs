using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EquiBorrow.Application;
using EquiBorrow.Application.Interfaces;
using EquiBorrow.Domain;

namespace EquiBorrow.UI.Api;

/// <summary>One HTTP exchange. NoResponse = the API never answered (not running, wrong address, timeout).</summary>
public sealed record ApiResponse(int Status, string Body, bool NoResponse, string Message, bool OutcomeUnknown = false);

/// <summary>The only way the desktop application talks to the system: HTTP + JSON, always async.</summary>
public sealed class ApiClient
{
    public static readonly JsonSerializerOptions Json =
        new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _http;

    public ApiClient(HttpClient http) => _http = http;

    public Uri BaseUri => _http.BaseAddress!;

    public async Task<ApiResponse> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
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
            var unknown = IsWrite(method);
            return new ApiResponse(0, string.Empty, true,
                unknown
                    ? "The API connection ended before the write result was confirmed. Refresh and verify the result before retrying."
                    : $"The EquiBorrow API at {BaseUri} did not answer in time. Check that it is running, then retry.",
                unknown);
        }
        catch (HttpRequestException)
        {
            var unknown = IsWrite(method);
            return new ApiResponse(0, string.Empty, true,
                unknown
                    ? "The API connection ended before the write result was confirmed. Refresh and verify the result before retrying."
                    : $"Cannot reach the EquiBorrow API at {BaseUri}. Check that the API is running, then retry.",
                unknown);
        }
    }

    private static bool IsWrite(HttpMethod method) =>
        method != HttpMethod.Get && method != HttpMethod.Head && method != HttpMethod.Options;
}

// ---- JSON shapes published by the API ----
public sealed record StudentDto(int Id, string StudentNumber, string FullName, string? Contact, bool IsEligible);
public sealed record EquipmentDto(int Id, string EquipmentCode, string Name, string? Description, bool IsAvailable);
public sealed record BorrowingDto(
    int Id, int StudentId, int EquipmentId,
    DateOnly BorrowedDate, DateOnly ExpectedReturnDate, DateOnly? ReturnedDate, string Status,
    string StudentNumber, string StudentName, string EquipmentCode, string EquipmentName);
public sealed record CheckoutDto(List<BorrowingDto> Borrowings);

internal static class ApiMapping
{
    // The API does not expose concurrency versions: the server re-checks current state at the transaction boundary.
    public static Student ToStudent(StudentDto d) =>
        new(d.Id, d.FullName, d.IsEligible, d.StudentNumber) { Contact = d.Contact };

    public static Equipment ToEquipment(EquipmentDto d) =>
        new(d.Id, d.Name, d.IsAvailable, d.EquipmentCode) { Description = d.Description };

    public static BorrowingDetails ToBorrowing(BorrowingDto d) =>
        new(d.Id, d.StudentId, d.StudentNumber, d.StudentName, d.EquipmentId, d.EquipmentCode, d.EquipmentName,
            d.BorrowedDate, d.ExpectedReturnDate, d.ReturnedDate,
            Enum.Parse<BorrowingStatus>(d.Status, ignoreCase: true), 0u);
}

/// <summary>
/// Turns HTTP outcomes into the same OperationResult values the screens already understand.
/// No response at all and a received 500 are different messages: "cannot reach" vs "server reported an error".
/// </summary>
internal static class ApiResults
{
    private static (OperationOutcome Outcome, ResultKind Kind, string Message) Describe(ApiResponse r)
    {
        if (r.NoResponse)
            return r.OutcomeUnknown
                ? (OperationOutcome.UnknownOutcome, ResultKind.None, r.Message)
                : (OperationOutcome.Failed, ResultKind.None, r.Message);

        string code = string.Empty, message = string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(r.Body);
            if (doc.RootElement.TryGetProperty("code", out var c)) code = c.GetString() ?? string.Empty;
            if (doc.RootElement.TryGetProperty("message", out var m)) message = m.GetString() ?? string.Empty;
        }
        catch (Exception)
        {
            // Not our error body.
        }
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
            catch (Exception)
            {
                // fall through
            }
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
            catch (Exception)
            {
                // fall through
            }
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
