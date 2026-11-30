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
    public static OperationResult Rejected(string message, ResultKind kind = ResultKind.Conflict) => new(OperationOutcome.Rejected, message, kind);
    public static OperationResult Stale(string message, ResultKind kind = ResultKind.Conflict) => new(OperationOutcome.Stale, message, kind);
    public static OperationResult Failed(string message) => new(OperationOutcome.Failed, message);
    public static OperationResult UnknownOutcome(string message) => new(OperationOutcome.UnknownOutcome, message);
}

public sealed record OperationResult<T>(OperationOutcome Outcome, string Message, T? Value, ResultKind Kind = ResultKind.None)
{
    public bool Success => Outcome == OperationOutcome.Success;

    public static OperationResult<T> Succeeded(T value, string message) => new(OperationOutcome.Success, message, value);
    public static OperationResult<T> Rejected(string message, ResultKind kind = ResultKind.Conflict) => new(OperationOutcome.Rejected, message, default, kind);
    public static OperationResult<T> Stale(string message, ResultKind kind = ResultKind.Conflict) => new(OperationOutcome.Stale, message, default, kind);
    public static OperationResult<T> Failed(string message) => new(OperationOutcome.Failed, message, default);
    public static OperationResult<T> UnknownOutcome(string message) => new(OperationOutcome.UnknownOutcome, message, default);
}
