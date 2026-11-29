using EquiBorrow.Application;

namespace EquiBorrow.Api;

public static class ResultMapping
{
    public static IResult Error(int status, string code, string message) =>
        Results.Json(new ErrorResponse(code, message), statusCode: status);

    // Invalid = 400, NotFound = 404, Conflict = 409 (code "stale" when the record changed underneath the request),
    // Failed / UnknownOutcome = 500 with a safe message and no stack trace or credentials.
    public static IResult ToError(OperationOutcome outcome, ResultKind kind, string message) => outcome switch
    {
        OperationOutcome.Failed => Error(500, "server_error", message),
        OperationOutcome.UnknownOutcome => Error(500, "outcome_unknown", message),
        _ => kind switch
        {
            ResultKind.Invalid => Error(400, "invalid_request", message),
            ResultKind.NotFound => Error(404, "not_found", message),
            _ => outcome == OperationOutcome.Stale
                ? Error(409, "stale", message)
                : Error(409, "conflict", message)
        }
    };

    public static IResult ToError(OperationResult result) =>
        ToError(result.Outcome, result.Kind, result.Message);

    public static IResult ToError<T>(OperationResult<T> result) =>
        ToError(result.Outcome, result.Kind, result.Message);

    public static IResult One<T, R>(OperationResult<T> result, Func<T, R> map) =>
        result.Success && result.Value is not null ? Results.Ok(map(result.Value)) : ToError(result);

    public static IResult List<T, R>(OperationResult<IReadOnlyList<T>> result, Func<T, R> map) =>
        result.Success && result.Value is not null
            ? Results.Ok(result.Value.Select(map).ToList())
            : ToError(result);

    public static IResult Created<T, R>(OperationResult<T> result, Func<T, R> map, Func<R, string> location)
    {
        if (!result.Success || result.Value is null)
            return ToError(result);
        var body = map(result.Value);
        return Results.Created(location(body), body);
    }
}

public static class EndpointDocs
{
    // Publishes the error status codes in the OpenAPI document, each with the { code, message } body.
    public static RouteHandlerBuilder Errors(this RouteHandlerBuilder builder, params int[] statusCodes)
    {
        foreach (var statusCode in statusCodes)
            builder.Produces<ErrorResponse>(statusCode);
        return builder;
    }
}
