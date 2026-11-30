using System.Globalization;
using System.Text.Json.Serialization;
using EquiBorrow.Api;
using EquiBorrow.Application;
using EquiBorrow.Application.Interfaces;
using EquiBorrow.Application.Services;
using EquiBorrow.Domain;
using EquiBorrow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Real credentials never live in the repository: environment variable or git-ignored local file.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);
builder.Configuration.AddEnvironmentVariables();

var connectionString = builder.Configuration.GetConnectionString("EquiBorrow")
    ?? "Host=localhost;Port=5432;Database=equiborrow";

// JSON contract: unknown request fields (for example isAvailable on an equipment update) are rejected with 400.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

// Bad request syntax (bad JSON, bad date, non-numeric id) throws, so we can answer with our own { code, message } body.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

builder.Services.AddOpenApi();

// Fault injection is configured explicitly on the test host's DbContext factory, not inherited from the process environment.
var faultMode = builder.Environment.IsEnvironment("Testing")
    ? null
    : builder.Configuration["Fault:Mode"];
if (!string.IsNullOrEmpty(faultMode) && !TestDatabaseGuard.IsTestDatabase(connectionString))
    throw new InvalidOperationException("Fault injection is only allowed on a database whose name contains 'test'.");

// A short-lived DbContext per unit of work (never shared across overlapping async requests).
builder.Services.AddDbContextFactory<EquipmentBorrowingDbContext>(options =>
{
    options.UseNpgsql(connectionString);
    if (string.Equals(faultMode, "AfterWriteBeforeCommit", StringComparison.OrdinalIgnoreCase))
        options.AddInterceptors(new FaultInjectionInterceptor());
});
builder.Services.AddSingleton<IUnitOfWorkFactory, EfUnitOfWorkFactory>();

// Optional fixed test clock (Clock:FixedDate = yyyy-MM-dd); otherwise the real system clock.
var fixedDateText = builder.Configuration["Clock:FixedDate"];
if (DateOnly.TryParseExact(fixedDateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fixedDate))
    builder.Services.AddSingleton<TimeProvider>(new FixedTimeProvider(fixedDate));
else
    builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddTransient<BorrowEquipmentService>();
builder.Services.AddTransient<CheckOutMultipleEquipmentService>();
builder.Services.AddTransient<ReturnEquipmentService>();
builder.Services.AddTransient<RegisterStudentService>();
builder.Services.AddTransient<RegisterEquipmentService>();
builder.Services.AddTransient<UpdateStudentService>();
builder.Services.AddTransient<UpdateEquipmentService>();
builder.Services.AddTransient<ChangeStudentEligibilityService>();
builder.Services.AddTransient<ListStudentsService>();
builder.Services.AddTransient<ViewEquipmentCatalogService>();
builder.Services.AddTransient<FindAvailableEquipmentService>();
builder.Services.AddTransient<SearchBorrowingsService>();
builder.Services.AddTransient<ViewStudentBorrowingHistoryService>();
builder.Services.AddTransient<ViewEquipmentBorrowingHistoryService>();
builder.Services.AddTransient<GetStudentService>();
builder.Services.AddTransient<GetEquipmentService>();
builder.Services.AddTransient<GetBorrowingService>();

var app = builder.Build();

// Apply migrations and insert the sample data once (only into an EMPTY database), but never stop the API
// if the database is down: database routes then return a safe 500 until it is reachable again.
try
{
    var contextFactory = app.Services.GetRequiredService<IDbContextFactory<EquipmentBorrowingDbContext>>();
    var skipDefaultSeed = app.Environment.IsEnvironment("Testing") ||
                          builder.Configuration.GetValue<bool>("Database:SkipDefaultSeed");
    await DatabaseInitializer.InitializeAsync(contextFactory, skipDefaultSeed: skipDefaultSeed);
}
catch (Exception ex)
{
    app.Logger.LogWarning(
        "Database initialization at startup failed ({ExceptionType}). The API is running; database routes return 500 until the database is reachable.",
        ex.GetType().Name);
}

if (string.Equals(faultMode, "AfterWriteBeforeCommit", StringComparison.OrdinalIgnoreCase))
    app.Logger.LogWarning("FAULT INJECTION ENABLED: every transaction fails just before COMMIT (test database only).");

// Maintenance command:  dotnet run --project src/EquiBorrow.Api -- --reset-test-data
if (args.Contains("--reset-test-data"))
{
    try
    {
        var resetFactory = app.Services.GetRequiredService<IDbContextFactory<EquipmentBorrowingDbContext>>();
        await TestDataset.ResetAsync(resetFactory, connectionString);
        Console.WriteLine("Test dataset restored (students S1-S4, equipment E1-E7).");
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine("Could not reset the test dataset: " + ex.Message);
        Environment.ExitCode = 1;
    }
    return;
}

// Safe error bodies: no stack traces, no connection strings.
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    if (error is BadHttpRequestException)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new ErrorResponse(
            "invalid_request", "The request is not valid. Check the JSON body, field names, values and ids."));
        return;
    }

    var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("EquiBorrow.Api");
    logger.LogError("Unhandled {ExceptionType}: {Message}", error?.GetType().Name, error?.Message);
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    await context.Response.WriteAsJsonAsync(new ErrorResponse(
        "server_error", "The server could not complete the request. Try again later."));
}));

// Unknown routes (404), wrong methods (405) and similar get the same { code, message } body.
app.UseStatusCodePages(async context =>
{
    var status = context.HttpContext.Response.StatusCode;
    var (code, message) = status switch
    {
        404 => ("not_found", "No such route."),
        405 => ("method_not_allowed", "That HTTP method is not allowed for this route."),
        415 => ("unsupported_media_type", "Send the request body as application/json."),
        _ => ("error", "The request could not be completed.")
    };
    await context.HttpContext.Response.WriteAsJsonAsync(new ErrorResponse(code, message));
});

app.MapOpenApi(); // machine-readable contract at /openapi/v1.json
app.MapGet("/api/v1/probe", () => Results.Ok(new { status = "ready" }));

var api = app.MapGroup("/api/v1");

// ===================== Equipment =====================

api.MapGet("/equipment", async (string? available, ViewEquipmentCatalogService catalog,
        FindAvailableEquipmentService availableItems, CancellationToken ct) =>
    {
        var onlyAvailable = false;
        if (available is not null && !bool.TryParse(available, out onlyAvailable))
            return ResultMapping.Error(400, "invalid_request", "Query parameter 'available' must be true or false.");

        var result = onlyAvailable
            ? await availableItems.ExecuteAsync(ct)
            : await catalog.ExecuteAsync(ct);
        return ResultMapping.List(result, e => e.ToResponse());
    })
    .WithName("API-01").WithSummary("List equipment; available=true returns only available items")
    .Produces<List<EquipmentResponse>>(200).Errors(400, 500);

api.MapGet("/equipment/{id}", async (int id, GetEquipmentService get, CancellationToken ct) =>
        ResultMapping.One(await get.ExecuteAsync(id, ct), e => e.ToResponse()))
    .WithName("API-07").WithSummary("Get one equipment item")
    .Produces<EquipmentResponse>(200).Errors(400, 404, 500);

api.MapPost("/equipment", async (EquipmentRequest request, RegisterEquipmentService register, CancellationToken ct) =>
        ResultMapping.Created(
            await register.ExecuteAsync(request.EquipmentCode, request.Name, request.Description, ct),
            e => e.ToResponse(), r => $"/api/v1/equipment/{r.Id}"))
    .WithName("API-08").WithSummary("Register equipment (starts available)")
    .Produces<EquipmentResponse>(201).Errors(400, 409, 500);

api.MapPut("/equipment/{id}", async (int id, EquipmentRequest request, GetEquipmentService get,
        UpdateEquipmentService update, CancellationToken ct) =>
    {
        var current = await get.ExecuteAsync(id, ct);
        if (!current.Success || current.Value is null)
            return ResultMapping.ToError(current);

        var result = await update.ExecuteAsync(
            id, current.Value.Version, request.EquipmentCode, request.Name, request.Description, ct);
        return ResultMapping.One(result, e => e.ToResponse());
    })
    .WithName("API-09").WithSummary("Update equipment identifier, name and description")
    .Produces<EquipmentResponse>(200).Errors(400, 404, 409, 500);

api.MapGet("/equipment/{id}/borrowings", async (int id, ViewEquipmentBorrowingHistoryService history, CancellationToken ct) =>
        ResultMapping.List(await history.ExecuteAsync(id, ct), b => b.ToResponse()))
    .WithName("API-16").WithSummary("Borrowing history of one equipment item")
    .Produces<List<BorrowingResponse>>(200).Errors(400, 404, 500);

// ===================== Students =====================

api.MapGet("/students", async (string? search, ListStudentsService list, CancellationToken ct) =>
        ResultMapping.List(await list.SearchAsync(search, ct), s => s.ToResponse()))
    .WithName("API-02").WithSummary("List students; optional search over name or student number")
    .Produces<List<StudentResponse>>(200).Errors(400, 500);

api.MapGet("/students/{id}", async (int id, GetStudentService get, CancellationToken ct) =>
        ResultMapping.One(await get.ExecuteAsync(id, ct), s => s.ToResponse()))
    .WithName("API-03").WithSummary("Get one student")
    .Produces<StudentResponse>(200).Errors(400, 404, 500);

api.MapPost("/students", async (StudentRequest request, RegisterStudentService register, CancellationToken ct) =>
        ResultMapping.Created(
            await register.ExecuteAsync(request.StudentNumber, request.FullName, request.Contact, ct),
            s => s.ToResponse(), r => $"/api/v1/students/{r.Id}"))
    .WithName("API-04").WithSummary("Register student (starts eligible)")
    .Produces<StudentResponse>(201).Errors(400, 409, 500);

api.MapPut("/students/{id}", async (int id, StudentRequest request, GetStudentService get,
        UpdateStudentService update, CancellationToken ct) =>
    {
        var current = await get.ExecuteAsync(id, ct);
        if (!current.Success || current.Value is null)
            return ResultMapping.ToError(current);

        var result = await update.ExecuteAsync(
            id, current.Value.Version, request.StudentNumber, request.FullName, request.Contact, ct);
        return ResultMapping.One(result, s => s.ToResponse());
    })
    .WithName("API-05").WithSummary("Update student number, full name and contact")
    .Produces<StudentResponse>(200).Errors(400, 404, 409, 500);

api.MapPatch("/students/{id}/eligibility", async (int id, EligibilityRequest request, GetStudentService get,
        ChangeStudentEligibilityService change, CancellationToken ct) =>
    {
        if (request.IsEligible is null)
            return ResultMapping.Error(400, "invalid_request", "isEligible is required and must be true or false.");

        var current = await get.ExecuteAsync(id, ct);
        if (!current.Success || current.Value is null)
            return ResultMapping.ToError(current);

        var result = await change.ExecuteAsync(id, current.Value.Version, request.IsEligible.Value, ct);
        return ResultMapping.One(result, s => s.ToResponse());
    })
    .WithName("API-06").WithSummary("Permit or restrict borrowing; the same value is a no-op")
    .Produces<StudentResponse>(200).Errors(400, 404, 409, 500);

api.MapGet("/students/{id}/borrowings", async (int id, ViewStudentBorrowingHistoryService history, CancellationToken ct) =>
        ResultMapping.List(await history.ExecuteAsync(id, ct), b => b.ToResponse()))
    .WithName("API-15").WithSummary("Borrowing history of one student")
    .Produces<List<BorrowingResponse>>(200).Errors(400, 404, 500);

// ===================== Borrowings =====================

api.MapPost("/borrowings", async (BorrowRequest request, BorrowEquipmentService borrow, CancellationToken ct) =>
    {
        if (request.StudentId is null || request.EquipmentId is null || request.ExpectedReturnDate is null)
            return ResultMapping.Error(400, "invalid_request",
                "studentId, equipmentId and expectedReturnDate are required.");

        var result = await borrow.ExecuteAsync(
            request.StudentId.Value, request.EquipmentId.Value, request.ExpectedReturnDate.Value, ct);
        return ResultMapping.Created(result, b => b.ToResponse(), r => $"/api/v1/borrowings/{r.Id}");
    })
    .WithName("API-10").WithSummary("Borrow one item")
    .Produces<BorrowingResponse>(201).Errors(400, 404, 409, 500);

api.MapPost("/checkout-requests", async (CheckoutRequest request, CheckOutMultipleEquipmentService checkout, CancellationToken ct) =>
    {
        if (request.StudentId is null || request.EquipmentIds is null || request.ExpectedReturnDate is null)
            return ResultMapping.Error(400, "invalid_request",
                "studentId, equipmentIds and expectedReturnDate are required.");

        var result = await checkout.ExecuteAsync(
            request.StudentId.Value, request.EquipmentIds, request.ExpectedReturnDate.Value, ct);
        if (!result.Success || result.Value is null)
            return ResultMapping.ToError(result);

        var body = new CheckoutResponse(result.Value.Select(b => b.ToResponse()).ToList());
        return Results.Json(body, statusCode: StatusCodes.Status201Created);
    })
    .WithName("API-11").WithSummary("Check out two or more items atomically")
    .Produces<CheckoutResponse>(201).Errors(400, 404, 409, 500);

api.MapPost("/borrowings/{id}/return", async (int id, ReturnEquipmentService returnService,
        GetBorrowingService get, CancellationToken ct) =>
    {
        var result = await returnService.ExecuteAsync(id, ct);
        if (!result.Success)
            return ResultMapping.ToError(result);

        return ResultMapping.One(await get.ExecuteAsync(id, ct), b => b.ToResponse());
    })
    .WithName("API-12").WithSummary("Return an active borrowing (request body is an empty JSON object)")
    .Produces<BorrowingResponse>(200).Errors(400, 404, 409, 500);

api.MapGet("/borrowings/{id}", async (int id, GetBorrowingService get, CancellationToken ct) =>
        ResultMapping.One(await get.ExecuteAsync(id, ct), b => b.ToResponse()))
    .WithName("API-13").WithSummary("Get one borrowing")
    .Produces<BorrowingResponse>(200).Errors(400, 404, 500);

api.MapGet("/borrowings", async (string? search, string? status, string? sort, string? direction,
        SearchBorrowingsService searchService, CancellationToken ct) =>
    {
        BorrowingStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(status) && !status.Trim().Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            if (status.Trim().Equals("Active", StringComparison.OrdinalIgnoreCase))
                statusFilter = BorrowingStatus.Active;
            else if (status.Trim().Equals("Returned", StringComparison.OrdinalIgnoreCase))
                statusFilter = BorrowingStatus.Returned;
            else
                return ResultMapping.Error(400, "invalid_request", "status must be Active, Returned or All.");
        }

        var sortKey = string.IsNullOrWhiteSpace(sort) ? "borrowedDate" : sort.Trim();
        BorrowingSortField sortField;
        if (sortKey.Equals("borrowedDate", StringComparison.OrdinalIgnoreCase))
            sortField = BorrowingSortField.BorrowDate;
        else if (sortKey.Equals("expectedReturnDate", StringComparison.OrdinalIgnoreCase))
            sortField = BorrowingSortField.ExpectedReturnDate;
        else
            return ResultMapping.Error(400, "invalid_request", "sort must be borrowedDate or expectedReturnDate.");

        var directionKey = string.IsNullOrWhiteSpace(direction) ? "asc" : direction.Trim();
        SortDirection sortDirection;
        if (directionKey.Equals("asc", StringComparison.OrdinalIgnoreCase))
            sortDirection = SortDirection.Ascending;
        else if (directionKey.Equals("desc", StringComparison.OrdinalIgnoreCase))
            sortDirection = SortDirection.Descending;
        else
            return ResultMapping.Error(400, "invalid_request", "direction must be asc or desc.");

        var query = new BorrowingQuery
        {
            SearchText = search,
            Status = statusFilter,
            SortField = sortField,
            SortDirection = sortDirection
        };
        return ResultMapping.List(await searchService.ExecuteAsync(query, ct), b => b.ToResponse());
    })
    .WithName("API-14").WithSummary("Search, filter and sort borrowings (default: All, borrowedDate, asc)")
    .Produces<List<BorrowingResponse>>(200).Errors(400, 500);

app.Run();

public partial class Program { }
