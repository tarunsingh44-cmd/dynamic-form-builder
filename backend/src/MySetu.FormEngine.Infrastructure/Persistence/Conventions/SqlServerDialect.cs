using System.Text.RegularExpressions;

namespace MySetu.FormEngine.Infrastructure.Persistence.Conventions;

/// <summary>
/// Phase 12A — the handful of places where the schema, as written for PostgreSQL,
/// is not valid SQL Server. Pure string and graph rules, no EF Core, so the smoke
/// checks can link this file and test every rule without a database.
///
/// <see cref="ProviderConventions"/> applies these to the model, and only when the
/// provider is SQL Server. On PostgreSQL nothing here runs, so the PostgreSQL model
/// — and therefore every existing PostgreSQL migration — is exactly what it was.
/// </summary>
public static class SqlServerDialect
{
    // ------------------------------------------------------------------ column types

    /// <summary>
    /// Maps a PostgreSQL column type that was configured explicitly to its SQL Server
    /// equivalent. Returns false for anything that needs no change, which includes
    /// "no explicit type" — SQL Server's own defaults are right for those.
    ///
    /// jsonb becomes nvarchar(max): nothing in the engine queries inside the JSON
    /// (rules, formulas and validation all run in C#), so plain text loses nothing.
    /// </summary>
    public static bool TryTranslateColumnType(string? postgreSqlType, out string sqlServerType)
    {
        string? translated = postgreSqlType?.Trim().ToLowerInvariant() switch
        {
            "jsonb" or "json" => "nvarchar(max)",
            "timestamptz" or "timestamp with time zone" => "datetimeoffset",
            _ => null
        };

        sqlServerType = translated ?? string.Empty;
        return translated is not null;
    }

    // ---------------------------------------------------------------- index filters

    private static readonly Regex BooleanComparison = new(
        @"\b([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(true|false)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// "is_deleted = false" is PostgreSQL; T-SQL has no boolean literal and wants
    /// "[is_deleted] = 0". Everything else in a filter is left exactly as written.
    /// </summary>
    public static string TranslateFilter(string filter)
        => BooleanComparison.Replace(filter, match =>
            $"[{match.Groups[1].Value}] = {(match.Groups[2].Value.Equals("true", StringComparison.OrdinalIgnoreCase) ? 1 : 0)}");

    /// <summary>
    /// PostgreSQL lets any number of NULLs share a unique index; SQL Server allows
    /// one. A unique index over a nullable column (a draft has no reference number
    /// yet) therefore also has to skip NULL rows on SQL Server, or the second draft
    /// is refused. Adds "[column] IS NOT NULL" for each nullable column the filter
    /// does not already exclude.
    /// </summary>
    public static string RequireNotNull(string filter, IEnumerable<string> nullableColumns)
    {
        List<string> additions = [];

        foreach (string column in nullableColumns)
        {
            Regex alreadyExcluded = new(
                $@"\[?{Regex.Escape(column)}\]?\s+IS\s+NOT\s+NULL",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            if (!alreadyExcluded.IsMatch(filter))
            {
                additions.Add($"[{column}] IS NOT NULL");
            }
        }

        if (additions.Count == 0)
        {
            return filter;
        }

        // An OR in the original must stay grouped, or AND would bind tighter than intended.
        string original = Regex.IsMatch(filter, @"\bOR\b", RegexOptions.IgnoreCase) ? $"({filter})" : filter;

        return string.Join(" AND ", new[] { original }.Concat(additions));
    }

    // ------------------------------------------------------------- check constraints

    private static readonly Regex ExactlyOneIsNull = new(
        @"\(\s*\[?([A-Za-z_][A-Za-z0-9_]*)\]?\s+IS\s+NULL\s*\)\s*<>\s*\(\s*\[?([A-Za-z_][A-Za-z0-9_]*)\]?\s+IS\s+NULL\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// "(a IS NULL) &lt;&gt; (b IS NULL)" — exactly one of the two is set — compares two
    /// booleans, which PostgreSQL allows and T-SQL does not (a predicate is not a
    /// value there). Spelled out as the equivalent pair of cases. Boolean literals
    /// are translated as in filters.
    /// </summary>
    public static string TranslateCheckConstraint(string sql)
    {
        string spelledOut = ExactlyOneIsNull.Replace(sql, match =>
        {
            string a = match.Groups[1].Value;
            string b = match.Groups[2].Value;

            return $"(([{a}] IS NULL AND [{b}] IS NOT NULL) OR ([{a}] IS NOT NULL AND [{b}] IS NULL))";
        });

        return TranslateFilter(spelledOut);
    }

    // ---------------------------------------------------------------- cascade paths

    /// <summary>One foreign key that deletes (or nulls) its dependents in the database.</summary>
    public sealed record CascadeEdge(string Id, string Principal, string Dependent);

    /// <summary>
    /// SQL Server refuses a foreign key that would give a table two cascading paths
    /// from the same ancestor, or a cycle — including a table pointing at itself.
    /// PostgreSQL allows both. Returns the ids of the keys that must stop cascading
    /// in the database on SQL Server; EF Core still cascades them for loaded rows
    /// (ClientCascade / ClientSetNull), which is how every hard delete in the engine
    /// already works.
    ///
    /// The choice is deterministic and keeps the natural chain: keys are taken from
    /// the deepest parent upwards, shortest hop first, so form → section → row →
    /// field is kept and the shortcut form → field is the one dropped.
    /// </summary>
    public static IReadOnlySet<string> FindCascadeConflicts(IEnumerable<CascadeEdge> edges)
    {
        List<CascadeEdge> all = edges.ToList();
        HashSet<string> demoted = new(StringComparer.Ordinal);

        Dictionary<string, int> depth = Depths(all.Where(e => e.Principal != e.Dependent));
        int DepthOf(string table) => depth.TryGetValue(table, out int d) ? d : 0;

        IEnumerable<CascadeEdge> ordered = all
            .OrderBy(e => e.Principal == e.Dependent ? 0 : 1)
            .ThenByDescending(e => DepthOf(e.Principal))
            .ThenBy(e => DepthOf(e.Dependent) - DepthOf(e.Principal))
            .ThenBy(e => e.Principal, StringComparer.Ordinal)
            .ThenBy(e => e.Dependent, StringComparer.Ordinal)
            .ThenBy(e => e.Id, StringComparer.Ordinal);

        Dictionary<string, HashSet<string>> accepted = new(StringComparer.Ordinal);

        foreach (CascadeEdge edge in ordered)
        {
            if (edge.Principal == edge.Dependent)
            {
                demoted.Add(edge.Id);
                continue;
            }

            HashSet<string> sources = Ancestors(accepted, edge.Principal);
            sources.Add(edge.Principal);

            HashSet<string> targets = Descendants(accepted, edge.Dependent);
            targets.Add(edge.Dependent);

            // A cycle (the dependent already reaches the principal), or a second
            // route from anything above the principal to anything below the dependent.
            bool conflict = sources.Overlaps(targets)
                || sources.Any(source => Descendants(accepted, source).Overlaps(targets));

            if (conflict)
            {
                demoted.Add(edge.Id);
                continue;
            }

            if (!accepted.TryGetValue(edge.Principal, out HashSet<string>? children))
            {
                children = new HashSet<string>(StringComparer.Ordinal);
                accepted[edge.Principal] = children;
            }

            children.Add(edge.Dependent);
        }

        return demoted;
    }

    private static Dictionary<string, int> Depths(IEnumerable<CascadeEdge> edges)
    {
        Dictionary<string, List<string>> parents = new(StringComparer.Ordinal);

        foreach (CascadeEdge edge in edges)
        {
            if (!parents.TryGetValue(edge.Dependent, out List<string>? list))
            {
                list = [];
                parents[edge.Dependent] = list;
            }

            list.Add(edge.Principal);

            if (!parents.ContainsKey(edge.Principal))
            {
                parents[edge.Principal] = [];
            }
        }

        Dictionary<string, int> memo = new(StringComparer.Ordinal);
        HashSet<string> visiting = new(StringComparer.Ordinal);

        int Depth(string table)
        {
            if (memo.TryGetValue(table, out int known))
            {
                return known;
            }

            if (!visiting.Add(table))
            {
                return 0; // a cycle: stop climbing, the conflict pass deals with it
            }

            int best = 0;

            foreach (string parent in parents[table])
            {
                best = Math.Max(best, Depth(parent) + 1);
            }

            visiting.Remove(table);
            memo[table] = best;
            return best;
        }

        foreach (string table in parents.Keys.ToList())
        {
            Depth(table);
        }

        return memo;
    }

    private static HashSet<string> Descendants(Dictionary<string, HashSet<string>> graph, string start)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> pending = new([start]);

        while (pending.Count > 0)
        {
            string current = pending.Pop();

            if (!graph.TryGetValue(current, out HashSet<string>? children))
            {
                continue;
            }

            foreach (string child in children)
            {
                if (seen.Add(child))
                {
                    pending.Push(child);
                }
            }
        }

        return seen;
    }

    private static HashSet<string> Ancestors(Dictionary<string, HashSet<string>> graph, string start)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> pending = new([start]);

        while (pending.Count > 0)
        {
            string current = pending.Pop();

            foreach ((string parent, HashSet<string> children) in graph)
            {
                if (children.Contains(current) && seen.Add(parent))
                {
                    pending.Push(parent);
                }
            }
        }

        return seen;
    }
}
