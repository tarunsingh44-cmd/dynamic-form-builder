namespace MySetu.FormEngine.Application.Common.Errors;

/// <summary>
/// Thrown only for genuinely exceptional paths (a caller reached a state the engine
/// cannot represent). Expected failures travel back as <see cref="Result"/>.
/// </summary>
public class AppException : Exception
{
    public AppException(string code, string message, ErrorKind kind = ErrorKind.Unexpected)
        : base(message)
    {
        Code = code;
        Kind = kind;
    }

    public string Code { get; }
    public ErrorKind Kind { get; }

    public AppError ToError() => new(Code, Message, Kind);
}

public sealed class NotFoundException : AppException
{
    public NotFoundException(string entity, object key)
        : base("not_found", $"{entity} '{key}' was not found.", ErrorKind.NotFound) { }
}

public sealed class ConflictException : AppException
{
    public ConflictException(string message)
        : base("conflict", message, ErrorKind.Conflict) { }
}

public sealed class ForbiddenException : AppException
{
    public ForbiddenException(string message = "You are not allowed to perform this action.")
        : base("forbidden", message, ErrorKind.Forbidden) { }
}

public sealed class ValidationAppException : AppException
{
    public ValidationAppException(IReadOnlyDictionary<string, string[]> fieldErrors)
        : base("validation_failed", "One or more fields are invalid.", ErrorKind.Validation)
    {
        FieldErrors = fieldErrors;
    }

    public IReadOnlyDictionary<string, string[]> FieldErrors { get; }
}
