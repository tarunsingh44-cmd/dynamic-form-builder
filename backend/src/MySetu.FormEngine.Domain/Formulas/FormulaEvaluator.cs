using System.Globalization;

namespace MySetu.FormEngine.Domain.Formulas;

/// <summary>
/// Walks a parsed formula against a set of answers and produces a number.
///
/// Every rule here is a place the TypeScript mirror could disagree, so each one is
/// stated explicitly rather than left to the language:
///
///   - A missing or unanswered field is ZERO, not an error. A half-filled form must
///     still show a running total; refusing to compute until every input is present
///     would make a calculated field useless while it is being filled in.
///   - Division by zero is NULL, not an exception and not infinity. The field shows
///     empty, which is the honest answer to "what is x/0".
///   - Comparisons produce 1 or 0, so if(a > b, x, y) needs no separate boolean type.
///   - Arithmetic is decimal, never double. 0.1 + 0.2 must be 0.3 on a form that
///     totals money or tonnes.
/// </summary>
public static class FormulaEvaluator
{
    /// <summary>
    /// What the evaluator can see. A flat map of answers, plus the table rows, which
    /// are kept separate because a table's answer is a list and everything else is a
    /// single value.
    /// </summary>
    public sealed record Context(
        IReadOnlyDictionary<string, decimal?> Values,
        IReadOnlyDictionary<string, IReadOnlyList<IReadOnlyDictionary<string, decimal?>>> Tables)
    {
        public static Context Empty { get; } = new(
            new Dictionary<string, decimal?>(StringComparer.Ordinal),
            new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, decimal?>>>(StringComparer.Ordinal));
    }

    public static decimal? Evaluate(FormulaNode node, Context context)
    {
        switch (node)
        {
            case NumberNode number:
                return number.Value;

            case FieldNode field:
                return context.Values.TryGetValue(field.FieldName, out decimal? value) ? value ?? 0m : 0m;

            case ColumnNode:
                // A bare column is a list where a number belongs. The parser already
                // refuses it outside an aggregate, so reaching here means an aggregate
                // handled it — and this branch is the safety net, not the path.
                return null;

            case UnaryNode unary:
            {
                decimal? operand = Evaluate(unary.Operand, context);
                return operand is null ? null : unary.Operator == "-" ? -operand : operand;
            }

            case BinaryNode binary:
                return EvaluateBinary(binary, context);

            case CallNode call:
                return EvaluateCall(call, context);

            default:
                return null;
        }
    }

    private static decimal? EvaluateBinary(BinaryNode node, Context context)
    {
        decimal? left = Evaluate(node.Left, context);
        decimal? right = Evaluate(node.Right, context);

        if (left is null || right is null)
        {
            return null;
        }

        decimal a = left.Value;
        decimal b = right.Value;

        return node.Operator switch
        {
            "+" => a + b,
            "-" => a - b,
            "*" => a * b,

            // Null rather than an exception: a running total must not throw because
            // a divisor has not been typed yet.
            "/" => b == 0m ? null : a / b,
            "%" => b == 0m ? null : a % b,

            ">" => a > b ? 1m : 0m,
            "<" => a < b ? 1m : 0m,
            ">=" => a >= b ? 1m : 0m,
            "<=" => a <= b ? 1m : 0m,
            "==" => a == b ? 1m : 0m,
            "!=" => a != b ? 1m : 0m,
            _ => null
        };
    }

    private static decimal? EvaluateCall(CallNode node, Context context)
    {
        string function = node.Function.ToLowerInvariant();

        if (function == FormulaFunctions.If)
        {
            decimal? condition = Evaluate(node.Arguments[0], context);

            // Only a zero is false. A null condition is false too — an unanswered
            // question has not been answered "yes".
            bool isTrue = condition is not null && condition.Value != 0m;
            return Evaluate(node.Arguments[isTrue ? 1 : 2], context);
        }

        if (function == FormulaFunctions.Round)
        {
            decimal? subject = Evaluate(node.Arguments[0], context);
            decimal? places = Evaluate(node.Arguments[1], context);

            if (subject is null || places is null)
            {
                return null;
            }

            int digits = (int)Math.Clamp(Math.Truncate(places.Value), 0m, 10m);

            // AwayFromZero, not banker's rounding: 2.5 rounds to 3, which is what
            // anyone reading a safety report expects and what a spreadsheet does.
            return Math.Round(subject.Value, digits, MidpointRounding.AwayFromZero);
        }

        if (function == FormulaFunctions.Abs)
        {
            decimal? subject = Evaluate(node.Arguments[0], context);
            return subject is null ? null : Math.Abs(subject.Value);
        }

        List<decimal> collected = Collect(node.Arguments, context);

        return function switch
        {
            FormulaFunctions.Count => collected.Count,
            FormulaFunctions.Sum => collected.Count == 0 ? 0m : collected.Sum(),
            FormulaFunctions.Avg => collected.Count == 0 ? null : collected.Sum() / collected.Count,
            FormulaFunctions.Min => collected.Count == 0 ? null : collected.Min(),
            FormulaFunctions.Max => collected.Count == 0 ? null : collected.Max(),
            _ => null
        };
    }

    /// <summary>
    /// Flattens an aggregate's arguments into a list of numbers.
    ///
    /// A column contributes one entry per table ROW — that is the whole point of
    /// sum(lineItems.quantity). An empty cell contributes nothing rather than a zero,
    /// so avg() over three rows with one blank averages two values, not three.
    /// </summary>
    private static List<decimal> Collect(IReadOnlyList<FormulaNode> arguments, Context context)
    {
        List<decimal> values = [];

        foreach (FormulaNode argument in arguments)
        {
            if (argument is ColumnNode column)
            {
                if (!context.Tables.TryGetValue(column.TableName,
                        out IReadOnlyList<IReadOnlyDictionary<string, decimal?>>? rows))
                {
                    continue;
                }

                foreach (IReadOnlyDictionary<string, decimal?> row in rows)
                {
                    if (row.TryGetValue(column.ColumnName, out decimal? cell) && cell is not null)
                    {
                        values.Add(cell.Value);
                    }
                }

                continue;
            }

            decimal? single = Evaluate(argument, context);

            if (single is not null)
            {
                values.Add(single.Value);
            }
        }

        return values;
    }

    /// <summary>
    /// The value as it goes into a submission: a plain invariant string, or null.
    /// Shared so the API and the browser agree on how a computed number is written
    /// down, not only on what it is.
    /// </summary>
    public static string? Format(decimal? value, int decimalPlaces)
    {
        if (value is null)
        {
            return null;
        }

        int places = Math.Clamp(decimalPlaces, 0, 10);

        return Math.Round(value.Value, places, MidpointRounding.AwayFromZero)
            .ToString($"F{places}", CultureInfo.InvariantCulture);
    }
}
