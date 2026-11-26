namespace EquiBorrow.Application;

public enum ResultKind
{
    None,
    Invalid,
    NotFound,
    Conflict
}

public sealed record OperationResult(OperationOutcome Outcome, string Message, ResultKind Kind = ResultKind.None)
{
    public bool Success => Outcome == OperationOutcome.Success;

    public static OperationResult Succeeded(string message) => new(OperationOutcome.Success, message);
    public static OperationResult Rejected(string message) => new(OperationOutcome.Rejected, message, ResultKind.Conflict);
    public static OperationResult Invalid(string message) => new(OperationOutcome.Rejected, message, ResultKind.Invalid);
    public static OperationResult NotFound(string message) => new(OperationOutcome.Rejected, message, ResultKind.NotFound);
    public static OperationResult Stale(string message) => new(OperationOutcome.Stale, message, ResultKind.Conflict);
    public static OperationResult StaleNotFound(string message) => new(OperationOutcome.Stale, message, ResultKind.NotFound);
    public static OperationResult Failed(string message) => new(OperationOutcome.Failed, message);
    public static OperationResult UnknownOutcome(string message) => new(OperationOutcome.UnknownOutcome, message);
}

public sealed record OperationResult<T>(OperationOutcome Outcome, string Message, T? Value, ResultKind Kind = ResultKind.None)
{
    public bool Success => Outcome == OperationOutcome.Success;

    public static OperationResult<T> Succeeded(T value, string message) => new(OperationOutcome.Success, message, value);
    public static OperationResult<T> Rejected(string message) => new(OperationOutcome.Rejected, message, default, ResultKind.Conflict);
    public static OperationResult<T> Invalid(string message) => new(OperationOutcome.Rejected, message, default, ResultKind.Invalid);
    public static OperationResult<T> NotFound(string message) => new(OperationOutcome.Rejected, message, default, ResultKind.NotFound);
    public static OperationResult<T> Stale(string message) => new(OperationOutcome.Stale, message, default, ResultKind.Conflict);
    public static OperationResult<T> StaleNotFound(string message) => new(OperationOutcome.Stale, message, default, ResultKind.NotFound);
    public static OperationResult<T> Failed(string message) => new(OperationOutcome.Failed, message, default);
    public static OperationResult<T> UnknownOutcome(string message) => new(OperationOutcome.UnknownOutcome, message, default);
}