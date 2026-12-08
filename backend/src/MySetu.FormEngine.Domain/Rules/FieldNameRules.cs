namespace MySetu.FormEngine.Domain.Rules;

/// <summary>
/// A field's name is the key its answer is stored under in the submission's JSON,
/// and the name a Phase 5 rule or formula refers to ("IncidentDate", "Total").
///
/// That makes it permanent in a way a label is not: renaming a label is cosmetic,
/// renaming a field name orphans every answer already recorded under the old key.
/// So the rules are strict, they are enforced in one place, and the field name is
/// never editable after creation.
///
/// Unlike a Code it is NOT upper-cased — an admin writes "incidentDate" and that is
/// exactly what appears in the stored data, which is what makes a submission
/// readable to anyone who opens it.
/// </summary>
public static class FieldNameRules
{
    public const int MinLength = 2;
    public const int MaxLength = 64;

    /// <summary>
    /// Reserved because the engine writes these keys into submission data itself
    /// from Phase 7. A field called "id" would collide with the envelope.
    /// </summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "formId", "moduleId", "status", "createdBy", "createdAt",
        "modifiedBy", "modifiedAt", "submittedBy", "submittedAt", "__proto__",
        "constructor", "prototype"
    };

    /// <summary>
    /// Trims and strips separators, keeping the author's casing:
    /// "incident date" becomes "incidentDate", "Total  Cost" becomes "TotalCost".
    /// </summary>
    public static string Normalise(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        System.Text.StringBuilder builder = new(raw.Length);
        bool capitaliseNext = false;

        foreach (char current in raw.Trim())
        {
            if (char.IsLetterOrDigit(current))
            {
                builder.Append(capitaliseNext ? char.ToUpperInvariant(current) : current);
                capitaliseNext = false;
                continue;
            }

            if (current == '_' && builder.Length > 0)
            {
                builder.Append('_');
                capitaliseNext = false;
                continue;
            }

            // A space or punctuation joins the next word instead of separating it.
            if (builder.Length > 0)
            {
                capitaliseNext = true;
            }
        }

        return builder.ToString();
    }

    public static string? Validate(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Field name is required.";
        }

        if (name.Length < MinLength)
        {
            return $"Field name must be at least {MinLength} characters.";
        }

        if (name.Length > MaxLength)
        {
            return $"Field name must be {MaxLength} characters or fewer.";
        }

        if (!char.IsLetter(name[0]))
        {
            return "Field name must start with a letter.";
        }

        foreach (char current in name)
        {
            if (!char.IsLetterOrDigit(current) && current != '_')
            {
                return "Field name may contain only letters, digits and underscores.";
            }
        }

        if (Reserved.Contains(name))
        {
            return $"'{name}' is reserved by the engine. Choose another name.";
        }

        return null;
    }

    public static bool IsValid(string? name) => Validate(name) is null;
}
