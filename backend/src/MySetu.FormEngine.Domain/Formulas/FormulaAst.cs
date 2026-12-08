namespace MySetu.FormEngine.Domain.Formulas;

/// <summary>
/// The parsed shape of a formula.
///
/// An AST rather than a string that gets re-interpreted on every keystroke: parsing
/// once and walking the tree is what lets the dependency graph ask "which fields
/// does this formula read?" without a second, differently-buggy scanner.
/// </summary>
public abstract record FormulaNode;

/// <summary>A literal: 1, 0.5, 18.</summary>
public sealed record NumberNode(decimal Value) : FormulaNode;

/// <summary>A reference to another field's answer: quantity, rate.</summary>
public sealed record FieldNode(string FieldName) : FormulaNode;

/// <summary>
/// A reference to a column inside a table: lineItems.quantity.
///
/// Only ever appears inside an aggregate function. On its own it would be a list
/// where a number is expected, and the evaluator says so rather than guessing.
/// </summary>
public sealed record ColumnNode(string TableName, string ColumnName) : FormulaNode;

public sealed record UnaryNode(string Operator, FormulaNode Operand) : FormulaNode;

public sealed record BinaryNode(string Operator, FormulaNode Left, FormulaNode Right)
    : FormulaNode;

public sealed record CallNode(string Function, IReadOnlyList<FormulaNode> Arguments)
    : FormulaNode;

/// <summary>
/// The functions a formula may call. Deliberately short: every entry is something a
/// safety or maintenance form actually needs, and each one is a place the two
/// implementations could disagree.
/// </summary>
public static class FormulaFunctions
{
    public const string Sum = "sum";
    public const string Avg = "avg";
    public const string Min = "min";
    public const string Max = "max";
    public const string Count = "count";
    public const string Round = "round";
    public const string If = "if";
    public const string Abs = "abs";

    private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        Sum, Avg, Min, Max, Count, Round, If, Abs
    };

    /// <summary>Aggregates are the only functions that accept a table column.</summary>
    private static readonly HashSet<string> Aggregates = new(StringComparer.OrdinalIgnoreCase)
    {
        Sum, Avg, Min, Max, Count
    };

    public static bool IsKnown(string name) => Known.Contains(name);

    public static bool IsAggregate(string name) => Aggregates.Contains(name);

    public static IReadOnlyCollection<string> All => Known;

    /// <summary>
    /// How many arguments each function takes. -1 means "one or more" — sum(a, b, c)
    /// is as valid as sum(lineItems.amount).
    /// </summary>
    public static int Arity(string name) => name.ToLowerInvariant() switch
    {
        Round => 2,
        If => 3,
        Abs => 1,
        _ => -1
    };
}
