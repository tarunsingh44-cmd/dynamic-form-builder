using System.Globalization;
using System.Text;

namespace MySetu.FormEngine.Domain.Formulas;

/// <summary>
/// Turns "quantity * rate" into a tree. Hand-written, dependency-free, and mirrored
/// character-for-character in TypeScript.
///
/// Hand-written for two reasons that both matter more than the convenience of a
/// library. First, this lives in Domain, which has no NuGet references at all — that
/// is what lets the 40-odd formula assertions run on a build agent with no package
/// feed. Second, it has to behave identically in the browser, and the only way to be
/// sure of that is to write both and test them against the same cases.
///
/// There is no eval, no compilation and no reflection anywhere in this file. A
/// formula is configuration typed by an admin; treating it as code would make the
/// form builder a remote code execution hole.
/// </summary>
public static class FormulaParser
{
    public sealed record Result(FormulaNode? Node, string? Error)
    {
        public bool IsValid => Error is null && Node is not null;
    }

    public static Result Parse(string? formula)
    {
        if (string.IsNullOrWhiteSpace(formula))
        {
            return new Result(null, "A formula is required.");
        }

        if (formula.Length > 500)
        {
            return new Result(null, "A formula must be 500 characters or fewer.");
        }

        try
        {
            List<Token> tokens = Tokenise(formula);
            Parser parser = new(tokens);
            FormulaNode node = parser.ParseExpression();

            if (!parser.AtEnd)
            {
                return new Result(null, $"Unexpected '{parser.Current.Text}' in the formula.");
            }

            return new Result(node, null);
        }
        catch (FormulaSyntaxException error)
        {
            return new Result(null, error.Message);
        }
    }

    /// <summary>
    /// Every field name a formula reads, including the tables it aggregates over.
    ///
    /// The dependency graph is built from this, which is why it walks the AST rather
    /// than matching identifiers in the source text — a second scanner would find
    /// "sum" and "if" as field names and be wrong in a way nothing would catch.
    /// </summary>
    public static void CollectReferences(
        FormulaNode node,
        ICollection<string> fields,
        ICollection<string> tables)
    {
        switch (node)
        {
            case FieldNode field:
                fields.Add(field.FieldName);
                break;

            case ColumnNode column:
                tables.Add(column.TableName);
                break;

            case UnaryNode unary:
                CollectReferences(unary.Operand, fields, tables);
                break;

            case BinaryNode binary:
                CollectReferences(binary.Left, fields, tables);
                CollectReferences(binary.Right, fields, tables);
                break;

            case CallNode call:
                foreach (FormulaNode argument in call.Arguments)
                {
                    CollectReferences(argument, fields, tables);
                }

                break;
        }
    }

    // ----------------------------------------------------------------- tokens

    internal enum TokenKind { Number, Identifier, Operator, LeftParen, RightParen, Comma, End }

    internal readonly record struct Token(TokenKind Kind, string Text, decimal Number);

    private static List<Token> Tokenise(string input)
    {
        List<Token> tokens = [];
        int index = 0;

        while (index < input.Length)
        {
            char current = input[index];

            if (char.IsWhiteSpace(current))
            {
                index++;
                continue;
            }

            if (char.IsDigit(current) || (current == '.' && index + 1 < input.Length && char.IsDigit(input[index + 1])))
            {
                int start = index;
                bool seenDot = false;

                while (index < input.Length && (char.IsDigit(input[index]) || (input[index] == '.' && !seenDot)))
                {
                    if (input[index] == '.')
                    {
                        seenDot = true;
                    }

                    index++;
                }

                string text = input[start..index];

                // InvariantCulture, always. A build agent or a server set to a locale
                // that uses a comma for the decimal point would otherwise read 1.5 as
                // 15 — silently, and only in production.
                if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value))
                {
                    throw new FormulaSyntaxException($"'{text}' is not a valid number.");
                }

                tokens.Add(new Token(TokenKind.Number, text, value));
                continue;
            }

            if (char.IsLetter(current) || current == '_')
            {
                int start = index;

                while (index < input.Length &&
                       (char.IsLetterOrDigit(input[index]) || input[index] == '_' || input[index] == '.'))
                {
                    index++;
                }

                tokens.Add(new Token(TokenKind.Identifier, input[start..index], 0));
                continue;
            }

            switch (current)
            {
                case '(':
                    tokens.Add(new Token(TokenKind.LeftParen, "(", 0));
                    index++;
                    continue;

                case ')':
                    tokens.Add(new Token(TokenKind.RightParen, ")", 0));
                    index++;
                    continue;

                case ',':
                    tokens.Add(new Token(TokenKind.Comma, ",", 0));
                    index++;
                    continue;

                case '+':
                case '-':
                case '*':
                case '/':
                case '%':
                    tokens.Add(new Token(TokenKind.Operator, current.ToString(), 0));
                    index++;
                    continue;

                case '>':
                case '<':
                case '=':
                case '!':
                {
                    // Two-character comparisons first, so >= is not read as > then =.
                    if (index + 1 < input.Length && input[index + 1] == '=')
                    {
                        tokens.Add(new Token(TokenKind.Operator, input.Substring(index, 2), 0));
                        index += 2;
                        continue;
                    }

                    if (current is '=' or '!')
                    {
                        throw new FormulaSyntaxException(
                            current == '=' ? "Use == to compare." : "Use != to compare.");
                    }

                    tokens.Add(new Token(TokenKind.Operator, current.ToString(), 0));
                    index++;
                    continue;
                }

                default:
                    throw new FormulaSyntaxException($"'{current}' is not allowed in a formula.");
            }
        }

        tokens.Add(new Token(TokenKind.End, string.Empty, 0));
        return tokens;
    }

    // ----------------------------------------------------------------- parser

    private sealed class Parser(List<Token> tokens)
    {
        private int _position;

        internal Token Current => tokens[_position];

        internal bool AtEnd => Current.Kind == TokenKind.End;

        private Token Advance() => tokens[_position++];

        private bool MatchOperator(params string[] operators)
        {
            if (Current.Kind != TokenKind.Operator)
            {
                return false;
            }

            return operators.Contains(Current.Text, StringComparer.Ordinal);
        }

        /// <summary>
        /// Comparison sits lowest, so `a + b > c` parses as `(a + b) > c` rather than
        /// `a + (b > c)`. Only if() has any use for the result today, but getting the
        /// precedence right now is cheaper than changing it later.
        /// </summary>
        internal FormulaNode ParseExpression() => ParseComparison();

        private FormulaNode ParseComparison()
        {
            FormulaNode left = ParseAdditive();

            while (MatchOperator(">", "<", ">=", "<=", "==", "!="))
            {
                string op = Advance().Text;
                FormulaNode right = ParseAdditive();
                left = new BinaryNode(op, left, right);
            }

            return left;
        }

        private FormulaNode ParseAdditive()
        {
            FormulaNode left = ParseMultiplicative();

            while (MatchOperator("+", "-"))
            {
                string op = Advance().Text;
                FormulaNode right = ParseMultiplicative();
                left = new BinaryNode(op, left, right);
            }

            return left;
        }

        private FormulaNode ParseMultiplicative()
        {
            FormulaNode left = ParseUnary();

            while (MatchOperator("*", "/", "%"))
            {
                string op = Advance().Text;
                FormulaNode right = ParseUnary();
                left = new BinaryNode(op, left, right);
            }

            return left;
        }

        private FormulaNode ParseUnary()
        {
            if (MatchOperator("-", "+"))
            {
                string op = Advance().Text;
                return new UnaryNode(op, ParseUnary());
            }

            return ParsePrimary();
        }

        private FormulaNode ParsePrimary()
        {
            Token token = Current;

            switch (token.Kind)
            {
                case TokenKind.Number:
                    Advance();
                    return new NumberNode(token.Number);

                case TokenKind.LeftParen:
                {
                    Advance();
                    FormulaNode inner = ParseExpression();
                    Expect(TokenKind.RightParen, "a closing bracket");
                    return inner;
                }

                case TokenKind.Identifier:
                {
                    Advance();

                    if (Current.Kind == TokenKind.LeftParen)
                    {
                        return ParseCall(token.Text);
                    }

                    return ParseReference(token.Text);
                }

                case TokenKind.End:
                    throw new FormulaSyntaxException("The formula is incomplete.");

                default:
                    throw new FormulaSyntaxException($"Unexpected '{token.Text}' in the formula.");
            }
        }

        private FormulaNode ParseCall(string name)
        {
            if (!FormulaFunctions.IsKnown(name))
            {
                throw new FormulaSyntaxException(
                    $"'{name}' is not a function this engine knows. Available: " +
                    string.Join(", ", FormulaFunctions.All.OrderBy(f => f)) + ".");
            }

            Expect(TokenKind.LeftParen, "an opening bracket");

            List<FormulaNode> arguments = [];

            if (Current.Kind != TokenKind.RightParen)
            {
                arguments.Add(ParseExpression());

                while (Current.Kind == TokenKind.Comma)
                {
                    Advance();
                    arguments.Add(ParseExpression());
                }
            }

            Expect(TokenKind.RightParen, "a closing bracket");

            int arity = FormulaFunctions.Arity(name);

            if (arity >= 0 && arguments.Count != arity)
            {
                throw new FormulaSyntaxException(
                    $"{name}() takes {arity} argument{(arity == 1 ? "" : "s")}, not {arguments.Count}.");
            }

            if (arity < 0 && arguments.Count == 0)
            {
                throw new FormulaSyntaxException($"{name}() needs at least one argument.");
            }

            if (!FormulaFunctions.IsAggregate(name))
            {
                foreach (FormulaNode argument in arguments)
                {
                    if (argument is ColumnNode column)
                    {
                        throw new FormulaSyntaxException(
                            $"'{column.TableName}.{column.ColumnName}' is a whole column. " +
                            $"Wrap it in sum(), avg(), min(), max() or count() before using it in {name}().");
                    }
                }
            }

            return new CallNode(name.ToLowerInvariant(), arguments);
        }

        private static FormulaNode ParseReference(string text)
        {
            int dot = text.IndexOf('.');

            if (dot < 0)
            {
                return new FieldNode(text);
            }

            string table = text[..dot];
            string column = text[(dot + 1)..];

            if (table.Length == 0 || column.Length == 0 || column.Contains('.'))
            {
                throw new FormulaSyntaxException(
                    $"'{text}' is not a valid reference. Use tableName.columnName.");
            }

            return new ColumnNode(table, column);
        }

        private void Expect(TokenKind kind, string description)
        {
            if (Current.Kind != kind)
            {
                throw new FormulaSyntaxException(
                    $"Expected {description} but found " +
                    (Current.Kind == TokenKind.End ? "the end of the formula" : $"'{Current.Text}'") + ".");
            }

            Advance();
        }
    }

    private sealed class FormulaSyntaxException(string message) : Exception(message);

    /// <summary>Renders an AST back to text. Used by the smoke checks to prove the parse.</summary>
    public static string ToText(FormulaNode node)
    {
        StringBuilder builder = new();
        Write(node, builder);
        return builder.ToString();
    }

    private static void Write(FormulaNode node, StringBuilder builder)
    {
        switch (node)
        {
            case NumberNode number:
                builder.Append(number.Value.ToString(CultureInfo.InvariantCulture));
                break;

            case FieldNode field:
                builder.Append(field.FieldName);
                break;

            case ColumnNode column:
                builder.Append(column.TableName).Append('.').Append(column.ColumnName);
                break;

            case UnaryNode unary:
                builder.Append('(').Append(unary.Operator);
                Write(unary.Operand, builder);
                builder.Append(')');
                break;

            case BinaryNode binary:
                builder.Append('(');
                Write(binary.Left, builder);
                builder.Append(' ').Append(binary.Operator).Append(' ');
                Write(binary.Right, builder);
                builder.Append(')');
                break;

            case CallNode call:
                builder.Append(call.Function).Append('(');

                for (int i = 0; i < call.Arguments.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(", ");
                    }

                    Write(call.Arguments[i], builder);
                }

                builder.Append(')');
                break;
        }
    }
}
