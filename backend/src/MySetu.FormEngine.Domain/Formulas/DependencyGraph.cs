namespace MySetu.FormEngine.Domain.Formulas;

/// <summary>
/// Decides what order calculated fields are worked out in, and refuses a form where
/// that order does not exist.
///
/// The problem it solves: grandTotal depends on total, total depends on quantity.
/// Compute them in declaration order and grandTotal is one keystroke stale — the
/// classic spreadsheet bug, and invisible until someone reconciles a report.
///
/// A cycle (a depends on b depends on a) has no order at all. It is refused at SAVE
/// time, because the alternative is discovering it at render time when the browser
/// stops responding.
/// </summary>
public static class DependencyGraph
{
    public sealed record Result(IReadOnlyList<string> Order, IReadOnlyList<string> Cycle)
    {
        public bool HasCycle => Cycle.Count > 0;
    }

    private const int Unvisited = 0;
    private const int InProgress = 1;
    private const int Done = 2;

    /// <summary>
    /// Topological order of the calculated fields, or the cycle that prevents one.
    ///
    /// <paramref name="dependencies"/> maps a calculated field to the field names it
    /// reads. Names that are not themselves calculated are ignored — a plain input
    /// has no ordering requirement, it simply has a value.
    ///
    /// The returned order is dependencies-first, so evaluating it front to back
    /// means every field's inputs are already settled when its turn comes.
    /// </summary>
    public static Result Order(IReadOnlyDictionary<string, IReadOnlyCollection<string>> dependencies)
    {
        // Ordinal, not IgnoreCase: field names are case-sensitive keys in the
        // submission, and treating Total and total as one node here while the
        // submission treats them as two would hide a real clash.
        Dictionary<string, HashSet<string>> edges = new(StringComparer.Ordinal);

        foreach ((string node, IReadOnlyCollection<string> reads) in dependencies)
        {
            edges[node] = reads.Where(dependencies.ContainsKey).ToHashSet(StringComparer.Ordinal);
        }

        List<string> order = [];
        List<string> cycle = [];
        Dictionary<string, int> state = new(StringComparer.Ordinal);
        List<string> path = [];

        bool Walk(string node)
        {
            state.TryGetValue(node, out int mark);

            if (mark == Done)
            {
                return true;
            }

            if (mark == InProgress)
            {
                // Trim to the loop itself, so the message names the fields actually
                // involved rather than everything visited on the way in.
                int start = path.IndexOf(node);
                cycle.AddRange(path.Skip(start < 0 ? 0 : start));
                cycle.Add(node);
                return false;
            }

            state[node] = InProgress;
            path.Add(node);

            // Sorted, so the same form always produces the same order and the same
            // error message. A HashSet's iteration order is not a promise.
            foreach (string next in edges[node].OrderBy(name => name, StringComparer.Ordinal))
            {
                if (!Walk(next))
                {
                    return false;
                }
            }

            path.RemoveAt(path.Count - 1);
            state[node] = Done;
            order.Add(node);
            return true;
        }

        foreach (string node in dependencies.Keys.OrderBy(key => key, StringComparer.Ordinal))
        {
            if (!Walk(node))
            {
                return new Result([], cycle);
            }
        }

        return new Result(order, []);
    }
}
