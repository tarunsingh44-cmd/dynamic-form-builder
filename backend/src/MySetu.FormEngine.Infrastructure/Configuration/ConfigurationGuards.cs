using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Domain.Rules;

namespace MySetu.FormEngine.Infrastructure.Configuration;

/// <summary>
/// The few checks every configuration service repeats. Small on purpose — this is a
/// place to stop copy-paste, not a framework.
/// </summary>
internal static class ConfigurationGuards
{
    /// <summary>
    /// Normalises a code and validates it, returning the failure already shaped as a
    /// field error so Angular can put the message under the Code input.
    /// </summary>
    internal static bool TryNormaliseCode(string? raw, out string code, out AppError? error)
    {
        code = CodeRules.Normalise(raw);
        string? message = CodeRules.Validate(code);

        if (message is null)
        {
            error = null;
            return true;
        }

        error = new AppError(
            "invalid_code",
            message,
            ErrorKind.Validation,
            new Dictionary<string, string[]> { ["code"] = [message] });

        return false;
    }

    internal static AppError DuplicateCode(string entityName, string code) => new(
        "duplicate_code",
        $"A {entityName} with code '{code}' already exists.",
        ErrorKind.Conflict,
        new Dictionary<string, string[]>
        {
            ["code"] = [$"'{code}' is already in use."]
        });

    internal static AppError NotFound(string entityName) => new(
        "not_found",
        $"That {entityName} was not found.",
        ErrorKind.NotFound);

    internal static AppError InUse(string message) => new("in_use", message, ErrorKind.Conflict);
}
