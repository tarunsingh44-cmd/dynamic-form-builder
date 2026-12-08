using System.Text.RegularExpressions;

namespace MySetu.FormEngine.Infrastructure.Persistence.Conventions;

/// <summary>
/// Phase 12D — the places where the schema, as written for PostgreSQL, is not valid
/// Oracle, and the Oracle "EZConnect" address format. Pure string rules with no EF
/// Core and no Oracle driver, so the smoke checks can link this file and test every
/// rule without a database (like <see cref="SqlServerDialect"/>).
///
/// Two Oracle facts drive most of it:
///  - every table and column name in this model is lower case, which Oracle only
///    keeps when the name is in double quotes ("is_deleted"); unquoted, Oracle reads
///    it as IS_DELETED and does not find it. So any SQL written into the model
///    (filters, check constraints, computed columns) quotes the column names;
///  - Oracle has no filtered (partial) indexes. A unique index "among the rows that
///    are not deleted" is built instead on virtual columns that are NULL for deleted
///    rows, because Oracle leaves a row out of an index when all its keys are NULL.
/// </summary>
public static class OracleDialect
{
    // ------------------------------------------------------------------ column types

    /// <summary>
    /// Maps a PostgreSQL column type that was configured explicitly to its Oracle
    /// equivalent. False for anything that needs no change.
    ///
    /// jsonb becomes NCLOB: nothing in the engine queries inside the JSON (rules,
    /// formulas and validation all run in C#), and NCLOB works on every Oracle version
    /// from 19c, where the native JSON type does not exist yet.
    /// </summary>
    public static bool TryTranslateColumnType(string? postgreSqlType, out string oracleType)
    {
        string? translated = postgreSqlType?.Trim().ToLowerInvariant() switch
        {
            "jsonb" or "json" => "NCLOB",
            "timestamptz" or "timestamp with time zone" => "TIMESTAMP(7) WITH TIME ZONE",
            _ => null
        };

        oracleType = translated ?? string.Empty;
        return translated is not null;
    }

    /// <summary>NVARCHAR2 length for text in a key or index: short enough for Oracle's index key limit.</summary>
    public const int KeyTextLength = 450;

    /// <summary>NVARCHAR2 length for other text: the longest Oracle 19c allows by default.</summary>
    public const int MaxTextLength = 2000;

    /// <summary>
    /// The length given to text that has none, so it is NVARCHAR2 and never NCLOB:
    /// Oracle cannot compare NCLOB with "=", sort it or DISTINCT it, and ASP.NET
    /// Identity does all three (ConcurrencyStamp, permission claims). Null when the
    /// column already has a length or an explicit type.
    /// </summary>
    public static int? DefaultTextLength(int? maxLength, bool hasExplicitType, bool inKeyOrIndex)
        => maxLength is not null || hasExplicitType
            ? null
            : inKeyOrIndex ? KeyTextLength : MaxTextLength;

    // ------------------------------------------------------------------- identifiers

    /// <summary>"is_deleted" → "\"is_deleted\"". A double quote inside a name is doubled.</summary>
    public static string Quote(string identifier) => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    private static readonly Regex QuotedOrWord = new(
        @"""(?:[^""]|"""")*""|\b[A-Za-z_][A-Za-z0-9_$#]*\b",
        RegexOptions.CultureInvariant);

    private static readonly Regex BooleanComparison = new(
        @"(""(?:[^""]|"""")*"")\s*=\s*(true|false)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// A condition written for PostgreSQL ("is_deleted = false", "a IS NOT NULL"),
    /// rewritten for Oracle: the table's column names are quoted, and boolean literals
    /// become 0 and 1, because a bool column is NUMBER(1) on Oracle 19c and 21c.
    /// Keywords and anything already in double quotes are left as they are.
    /// </summary>
    public static string TranslateCondition(string condition, IReadOnlyCollection<string> columnNames)
    {
        HashSet<string> columns = new(columnNames, StringComparer.Ordinal);

        string quoted = QuotedOrWord.Replace(condition, match =>
            match.Value.StartsWith('"') || !columns.Contains(match.Value) ? match.Value : Quote(match.Value));

        return BooleanComparison.Replace(quoted, match =>
            $"{match.Groups[1].Value} = {(match.Groups[2].Value.Equals("true", StringComparison.OrdinalIgnoreCase) ? 1 : 0)}");
    }

    // ------------------------------------------------------------------ index filters

    private static readonly Regex IsNotNull = new(
        @"^\s*\(?\s*""?([A-Za-z_][A-Za-z0-9_$#]*)""?\s+IS\s+NOT\s+NULL\s*\)?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// True when a filter on a one-column index only says "that column IS NOT NULL".
    /// Oracle already leaves rows out of an index when all its keys are NULL, so such
    /// a filter can simply be dropped. Not true for several columns: Oracle still
    /// indexes a row where only some of the keys are NULL.
    /// </summary>
    public static bool IsOwnNotNullFilter(string filter, IReadOnlyList<string> indexColumns)
    {
        if (indexColumns.Count != 1)
        {
            return false;
        }

        Match match = IsNotNull.Match(filter);
        return match.Success && string.Equals(match.Groups[1].Value, indexColumns[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// The SQL of a virtual column that holds <paramref name="column"/> while the
    /// (already translated) condition holds, and NULL otherwise:
    /// CASE WHEN "is_deleted" = 0 THEN "code" END.
    /// </summary>
    public static string WhenActive(string translatedCondition, string column)
        => $"CASE WHEN {translatedCondition} THEN {Quote(column)} END";

    /// <summary>The virtual column's name: "code" → "code_live".</summary>
    public static string LiveColumnName(string column, int attempt = 0)
        => attempt == 0 ? $"{column}_live" : $"{column}_live{attempt + 1}";

    // -------------------------------------------------------------- check constraints

    private static readonly Regex ExactlyOneIsNull = new(
        @"\(\s*""?([A-Za-z_][A-Za-z0-9_]*)""?\s+IS\s+NULL\s*\)\s*<>\s*\(\s*""?([A-Za-z_][A-Za-z0-9_]*)""?\s+IS\s+NULL\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// "(a IS NULL) &lt;&gt; (b IS NULL)" compares two conditions, which Oracle (before
    /// 23ai) cannot do. Spelled out as the equivalent pair of cases, as for SQL Server,
    /// with the column names quoted.
    /// </summary>
    public static string TranslateCheckConstraint(string sql, IReadOnlyCollection<string> columnNames)
    {
        string spelledOut = ExactlyOneIsNull.Replace(sql, match =>
        {
            string a = match.Groups[1].Value;
            string b = match.Groups[2].Value;

            return $"(({a} IS NULL AND {b} IS NOT NULL) OR ({a} IS NOT NULL AND {b} IS NULL))";
        });

        return TranslateCondition(spelledOut, columnNames);
    }

    // ------------------------------------------------------------------- EZConnect

    /// <summary>"dbhost:1521/ORCLPDB1": host, port and service name in Oracle's EZConnect form.</summary>
    public static string FormatEasyConnect(string host, string port, string serviceName)
        => $"{host.Trim()}:{port.Trim()}/{serviceName.Trim()}";

    private static readonly Regex EasyConnect = new(
        @"^\s*(?://)?(?<host>\[[^\]]+\]|[^:/\s()]+)(?::(?<port>\d{1,5}))?/(?<service>[^\s()]+)\s*$",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// Reads host, port and service name back from an EZConnect data source
    /// ("dbhost:1521/ORCLPDB1", "//dbhost/ORCLPDB1"). False for a TNS alias or a full
    /// connect descriptor, which have no single host and service to show.
    /// </summary>
    public static bool TryParseEasyConnect(string? dataSource, out string host, out string port, out string serviceName)
    {
        Match match = EasyConnect.Match(dataSource ?? string.Empty);

        host = match.Success ? match.Groups["host"].Value : string.Empty;
        port = match.Success && match.Groups["port"].Success ? match.Groups["port"].Value : "1521";
        serviceName = match.Success ? match.Groups["service"].Value : string.Empty;

        return match.Success;
    }
}
