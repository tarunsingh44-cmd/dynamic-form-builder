using System.Text;

namespace MySetu.FormEngine.Infrastructure.Persistence.Conventions;

/// <summary>
/// PascalCase -> snake_case for database identifiers.
///
/// Deliberately dependency-free so it can be exercised by a plain test harness:
/// if this is wrong, every column name in the schema is wrong, so it is the one
/// piece of the persistence layer worth testing in isolation.
///
/// Rules: insert an underscore before an upper-case letter that follows a lower-case
/// letter or digit, and before the last upper-case letter of a run that is followed
/// by a lower-case letter (so "IsDeleted" -> is_deleted, "FormIdValue" -> form_id_value,
/// "JSONBData" -> jsonb_data). Dots, spaces and hyphens become underscores.
/// </summary>
public static class SnakeCaseNamer
{
    public static string ToSnakeCase(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name;
        }

        StringBuilder builder = new(name.Length + 10);

        for (int i = 0; i < name.Length; i++)
        {
            char current = name[i];

            if (current is '.' or ' ' or '-')
            {
                builder.Append('_');
                continue;
            }

            if (char.IsUpper(current))
            {
                bool previousIsLowerOrDigit = i > 0 && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]));
                bool previousIsUpper = i > 0 && char.IsUpper(name[i - 1]);
                bool nextIsLower = i + 1 < name.Length && char.IsLower(name[i + 1]);

                bool needsSeparator =
                    i > 0 &&
                    name[i - 1] != '_' &&
                    (previousIsLowerOrDigit || (previousIsUpper && nextIsLower));

                if (needsSeparator)
                {
                    builder.Append('_');
                }

                builder.Append(char.ToLowerInvariant(current));
                continue;
            }

            builder.Append(current);
        }

        return builder.ToString();
    }
}
