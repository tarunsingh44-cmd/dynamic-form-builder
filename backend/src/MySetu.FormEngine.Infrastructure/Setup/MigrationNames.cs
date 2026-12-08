using System.Globalization;
using System.Text;

namespace MySetu.FormEngine.Infrastructure.Setup;

/// <summary>One EF Core migration as the Database page shows it.</summary>
public sealed record MigrationDto(string Id, string Name, DateTimeOffset? CreatedUtc);

/// <summary>
/// Phase 12C — reads an EF Core migration id ("20261008094512_Phase11ModuleFormTabs")
/// into a date and a readable name ("Phase 11 Module Form Tabs"). No EF Core here,
/// so the smoke checks link this file and test it.
/// </summary>
public static class MigrationNames
{
    public static MigrationDto Describe(string id)
    {
        int underscore = id.IndexOf('_', StringComparison.Ordinal);

        if (underscore == 14
            && DateTimeOffset.TryParseExact(
                id[..14],
                "yyyyMMddHHmmss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset created))
        {
            return new MigrationDto(id, Readable(id[15..]), created);
        }

        return new MigrationDto(id, id, null);
    }

    /// <summary>Spaces between words and around numbers: "Phase11ModuleFormTabs" → "Phase 11 Module Form Tabs".</summary>
    private static string Readable(string name)
    {
        StringBuilder text = new(name.Length + 8);

        for (int i = 0; i < name.Length; i++)
        {
            char current = name[i];

            if (i > 0)
            {
                char previous = name[i - 1];
                bool wordStart = char.IsUpper(current) && (char.IsLower(previous) || char.IsDigit(previous));
                bool numberStart = char.IsDigit(current) && char.IsLetter(previous);

                if (wordStart || numberStart)
                {
                    text.Append(' ');
                }
            }

            text.Append(current == '_' ? ' ' : current);
        }

        return text.ToString();
    }
}
