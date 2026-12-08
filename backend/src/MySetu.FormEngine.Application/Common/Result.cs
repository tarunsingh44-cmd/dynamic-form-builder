namespace MySetu.FormEngine.Application.Common;

/// <summary>
/// Outcome of a use case. Services return Result instead of throwing for expected
/// failures (bad credentials, validation, not found). Controllers translate it into
/// an HTTP status once, in one place, so every endpoint answers the same shape.
/// </summary>
public class Result
{
    protected Result(bool succeeded, AppError? error)
    {
        Succeeded = succeeded;
        Error = error;
    }

    public bool Succeeded { get; }
    public AppError? Error { get; }
    public bool Failed => !Succeeded;

    public static Result Success() => new(true, null);

    public static Result Failure(AppError error) => new(false, error);

    public static Result Failure(string code, string message, ErrorKind kind = ErrorKind.Validation)
        => new(false, new AppError(code, message, kind));

    public static Result<T> Success<T>(T value) => Result<T>.Ok(value);
}

public sealed class Result<T> : Result
{
    private Result(bool succeeded, T? value, AppError? error) : base(succeeded, error)
    {
        Value = value;
    }

    public T? Value { get; }

    internal static Result<T> Ok(T value) => new(true, value, null);

    public static new Result<T> Failure(AppError error) => new(false, default, error);

    public static new Result<T> Failure(string code, string message, ErrorKind kind = ErrorKind.Validation)
        => new(false, default, new AppError(code, message, kind));
}

/// <summary>
/// Kind maps to an HTTP status in exactly one place (ResultExtensions in the API layer).
/// Adding a new kind never means touching controllers.
/// </summary>
public enum ErrorKind
{
    Validation = 0,
    NotFound = 1,
    Conflict = 2,
    Unauthorized = 3,
    Forbidden = 4,
    Unexpected = 5
}

/// <summary>
/// A machine-readable code plus a human message, and optionally per-field messages
/// so Angular can bind server-side validation straight onto the reactive form.
/// </summary>
public sealed record AppError(
    string Code,
    string Message,
    ErrorKind Kind = ErrorKind.Validation,
    IReadOnlyDictionary<string, string[]>? FieldErrors = null);
