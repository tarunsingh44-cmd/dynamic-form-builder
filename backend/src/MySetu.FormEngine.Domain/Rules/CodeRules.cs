using System.Text;

namespace MySetu.FormEngine.Domain.Rules;

/// <summary>
/// Every configuration row carries a <c>Code</c> — a stable, human-readable key that
/// survives export/import between tenants, appears in URLs, and will become the key
/// a dropdown stores in submission data from Phase 3 onwards.
///
/// Because of that it has to be predictable, so the rules live here (pure, no
/// dependencies) rather than being re-implemented in each service and again in
/// Angular. The smoke checks exercise this class directly.
/// </summary>
public static class CodeRules
{
    public const int MinLength = 2;
    public const int MaxLength = 50;

    /// <summary>
    /// Normalises user input into the canonical form actually stored:
    /// trimmed, upper-cased, spaces and dots folded to underscores, runs collapsed.
    /// "  incident type " becomes "INCIDENT_TYPE".
    /// </summary>
    public static string Normalise(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        StringBuilder builder = new(raw.Length);
        bool lastWasSeparator = false;

        foreach (char current in raw.Trim())
        {
            if (char.IsLetterOrDigit(current))
            {
                builder.Append(char.ToUpperInvariant(current));
                lastWasSeparator = false;
                continue;
            }

            bool isSeparator = current is ' ' or '.' or '-' or '_' or '/' or '\\';

            // Collapse runs of separators, and never start with one.
            if (isSeparator && !lastWasSeparator && builder.Length > 0)
            {
                builder.Append('_');
                lastWasSeparator = true;
            }
        }

        // A trailing separator is meaningless.
        while (builder.Length > 0 && builder[^1] == '_')
        {
            builder.Length--;
        }

        return builder.ToString();
    }

    /// <summary>
    /// Validates an already-normalised code. Returns null when valid, otherwise a
    /// message suitable for showing under the Code field.
    /// </summary>
    public static string? Validate(string? normalisedCode)
    {
        if (string.IsNullOrWhiteSpace(normalisedCode))
        {
            return "Code is required.";
        }

        if (normalisedCode.Length < MinLength)
        {
            return $"Code must be at least {MinLength} characters.";
        }

        if (normalisedCode.Length > MaxLength)
        {
            return $"Code must be {MaxLength} characters or fewer.";
        }

        if (!char.IsLetter(normalisedCode[0]))
        {
            return "Code must start with a letter.";
        }

        foreach (char current in normalisedCode)
        {
            if (!char.IsLetterOrDigit(current) && current != '_')
            {
                return "Code may contain only letters, digits and underscores.";
            }
        }

        return null;
    }

    public static bool IsValid(string? normalisedCode) => Validate(normalisedCode) is null;

    /// <summary>
    /// Route segment for a module, derived rather than stored: one less field to keep
    /// in sync, and it guarantees the URL and the code can never disagree.
    /// </summary>
    public static string ToRouteSegment(string code) => code.ToLowerInvariant().Replace('_', '-');
}
