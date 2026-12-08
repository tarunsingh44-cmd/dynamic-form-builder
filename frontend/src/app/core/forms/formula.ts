/**
 * Mirror of Domain/Formulas/FormulaParser.cs and FormulaEvaluator.cs.
 *
 * This file and its C# twin must agree exactly. Where they disagree, an operator
 * sees one total while filling the form in and a different one gets stored — the
 * worst kind of bug, because nothing errors and the number looks plausible.
 *
 * So every decision is written down in BOTH files in the same words, the two are
 * covered by the same cases, and the Phase 6 browser suite compares this file's
 * answer against the server's `/evaluate` answer for the same inputs. A divergence
 * fails a test rather than a plant's monthly report.
 *
 * There is no eval, no Function constructor and no template-string execution
 * anywhere here. A formula is configuration typed by an admin; treating it as code
 * would make the form builder a remote code execution hole.
 */

export type FormulaNode =
  | { kind: 'number'; value: number }
  | { kind: 'field'; field: string }
  | { kind: 'column'; table: string; column: string }
  | { kind: 'unary'; op: string; operand: FormulaNode }
  | { kind: 'binary'; op: string; left: FormulaNode; right: FormulaNode }
  | { kind: 'call'; fn: string; args: FormulaNode[] };

export interface ParseResult {
  node: FormulaNode | null;
  error: string | null;
}

const FUNCTIONS = ['sum', 'avg', 'min', 'max', 'count', 'round', 'if', 'abs'];
const AGGREGATES = ['sum', 'avg', 'min', 'max', 'count'];

/** -1 means "one or more" — sum(a, b, c) is as valid as sum(lineItems.amount). */
const ARITY: Record<string, number> = { round: 2, if: 3, abs: 1 };

export function isAggregate(name: string): boolean {
  return AGGREGATES.includes(name.toLowerCase());
}

export const FORMULA_FUNCTIONS: readonly string[] = FUNCTIONS;

// ---------------------------------------------------------------------- tokens

type TokenKind = 'number' | 'identifier' | 'operator' | '(' | ')' | ',' | 'end';

interface Token {
  kind: TokenKind;
  text: string;
  value: number;
}

class SyntaxError_ extends Error {}

function tokenise(input: string): Token[] {
  const tokens: Token[] = [];
  let i = 0;

  while (i < input.length) {
    const c = input[i];

    if (/\s/.test(c)) {
      i += 1;
      continue;
    }

    if (/[0-9]/.test(c) || (c === '.' && /[0-9]/.test(input[i + 1] ?? ''))) {
      const start = i;
      let seenDot = false;

      while (i < input.length && (/[0-9]/.test(input[i]) || (input[i] === '.' && !seenDot))) {
        if (input[i] === '.') {
          seenDot = true;
        }
        i += 1;
      }

      const text = input.slice(start, i);
      const value = Number(text);

      if (!Number.isFinite(value)) {
        throw new SyntaxError_(`'${text}' is not a valid number.`);
      }

      tokens.push({ kind: 'number', text, value });
      continue;
    }

    if (/[a-zA-Z_]/.test(c)) {
      const start = i;

      while (i < input.length && /[a-zA-Z0-9_.]/.test(input[i])) {
        i += 1;
      }

      tokens.push({ kind: 'identifier', text: input.slice(start, i), value: 0 });
      continue;
    }

    if (c === '(' || c === ')' || c === ',') {
      tokens.push({ kind: c, text: c, value: 0 });
      i += 1;
      continue;
    }

    if ('+-*/%'.includes(c)) {
      tokens.push({ kind: 'operator', text: c, value: 0 });
      i += 1;
      continue;
    }

    if ('><=!'.includes(c)) {
      // Two-character comparisons first, so >= is not read as > then =.
      if (input[i + 1] === '=') {
        tokens.push({ kind: 'operator', text: input.slice(i, i + 2), value: 0 });
        i += 2;
        continue;
      }

      if (c === '=' || c === '!') {
        throw new SyntaxError_(c === '=' ? 'Use == to compare.' : 'Use != to compare.');
      }

      tokens.push({ kind: 'operator', text: c, value: 0 });
      i += 1;
      continue;
    }

    throw new SyntaxError_(`'${c}' is not allowed in a formula.`);
  }

  tokens.push({ kind: 'end', text: '', value: 0 });
  return tokens;
}

// ---------------------------------------------------------------------- parser

export function parseFormula(formula: string | null | undefined): ParseResult {
  if (!formula || !formula.trim()) {
    return { node: null, error: 'A formula is required.' };
  }

  if (formula.length > 500) {
    return { node: null, error: 'A formula must be 500 characters or fewer.' };
  }

  try {
    const tokens = tokenise(formula);
    let position = 0;

    const current = (): Token => tokens[position];
    const advance = (): Token => tokens[position++];

    const matchOperator = (...ops: string[]): boolean =>
      current().kind === 'operator' && ops.includes(current().text);

    const expect = (kind: TokenKind, description: string): void => {
      if (current().kind !== kind) {
        throw new SyntaxError_(
          `Expected ${description} but found ` +
            (current().kind === 'end' ? 'the end of the formula' : `'${current().text}'`) +
            '.',
        );
      }
      advance();
    };

    const parseReference = (text: string): FormulaNode => {
      const dot = text.indexOf('.');

      if (dot < 0) {
        return { kind: 'field', field: text };
      }

      const table = text.slice(0, dot);
      const column = text.slice(dot + 1);

      if (!table || !column || column.includes('.')) {
        throw new SyntaxError_(`'${text}' is not a valid reference. Use tableName.columnName.`);
      }

      return { kind: 'column', table, column };
    };

    const parseExpression = (): FormulaNode => parseComparison();

    function parseComparison(): FormulaNode {
      let left = parseAdditive();

      while (matchOperator('>', '<', '>=', '<=', '==', '!=')) {
        const op = advance().text;
        left = { kind: 'binary', op, left, right: parseAdditive() };
      }

      return left;
    }

    function parseAdditive(): FormulaNode {
      let left = parseMultiplicative();

      while (matchOperator('+', '-')) {
        const op = advance().text;
        left = { kind: 'binary', op, left, right: parseMultiplicative() };
      }

      return left;
    }

    function parseMultiplicative(): FormulaNode {
      let left = parseUnary();

      while (matchOperator('*', '/', '%')) {
        const op = advance().text;
        left = { kind: 'binary', op, left, right: parseUnary() };
      }

      return left;
    }

    function parseUnary(): FormulaNode {
      if (matchOperator('-', '+')) {
        const op = advance().text;
        return { kind: 'unary', op, operand: parseUnary() };
      }

      return parsePrimary();
    }

    function parseCall(name: string): FormulaNode {
      if (!FUNCTIONS.includes(name.toLowerCase())) {
        throw new SyntaxError_(
          `'${name}' is not a function this engine knows. Available: ` +
            [...FUNCTIONS].sort().join(', ') +
            '.',
        );
      }

      expect('(', 'an opening bracket');

      const args: FormulaNode[] = [];

      if (current().kind !== ')') {
        args.push(parseExpression());

        while (current().kind === ',') {
          advance();
          args.push(parseExpression());
        }
      }

      expect(')', 'a closing bracket');

      const lower = name.toLowerCase();
      const arity = ARITY[lower] ?? -1;

      if (arity >= 0 && args.length !== arity) {
        throw new SyntaxError_(
          `${name}() takes ${arity} argument${arity === 1 ? '' : 's'}, not ${args.length}.`,
        );
      }

      if (arity < 0 && args.length === 0) {
        throw new SyntaxError_(`${name}() needs at least one argument.`);
      }

      if (!isAggregate(lower)) {
        for (const argument of args) {
          if (argument.kind === 'column') {
            throw new SyntaxError_(
              `'${argument.table}.${argument.column}' is a whole column. ` +
                `Wrap it in sum(), avg(), min(), max() or count() before using it in ${name}().`,
            );
          }
        }
      }

      return { kind: 'call', fn: lower, args };
    }

    function parsePrimary(): FormulaNode {
      const token = current();

      if (token.kind === 'number') {
        advance();
        return { kind: 'number', value: token.value };
      }

      if (token.kind === '(') {
        advance();
        const inner = parseExpression();
        expect(')', 'a closing bracket');
        return inner;
      }

      if (token.kind === 'identifier') {
        advance();
        return current().kind === '(' ? parseCall(token.text) : parseReference(token.text);
      }

      if (token.kind === 'end') {
        throw new SyntaxError_('The formula is incomplete.');
      }

      throw new SyntaxError_(`Unexpected '${token.text}' in the formula.`);
    }

    const node = parseExpression();

    if (current().kind !== 'end') {
      return { node: null, error: `Unexpected '${current().text}' in the formula.` };
    }

    return { node, error: null };
  } catch (error) {
    return { node: null, error: (error as Error).message };
  }
}

/**
 * Every field and table a formula reads.
 *
 * Walks the tree rather than scanning the text, for the same reason the C# does:
 * a text scanner would find "sum" and "if" and report them as field names.
 */
export function collectReferences(
  node: FormulaNode,
  fields: Set<string>,
  tables: Set<string>,
): void {
  switch (node.kind) {
    case 'field':
      fields.add(node.field);
      break;

    case 'column':
      tables.add(node.table);
      break;

    case 'unary':
      collectReferences(node.operand, fields, tables);
      break;

    case 'binary':
      collectReferences(node.left, fields, tables);
      collectReferences(node.right, fields, tables);
      break;

    case 'call':
      for (const argument of node.args) {
        collectReferences(argument, fields, tables);
      }
      break;
  }
}

// ------------------------------------------------------------------ evaluation

export interface FormulaContext {
  values: Record<string, number | null>;
  tables: Record<string, Record<string, number | null>[]>;
}

/**
 * The rules, stated here exactly as they are stated in the C#:
 *
 *   - A missing or unanswered field is ZERO, not an error.
 *   - Division by zero is NULL, not Infinity and not NaN.
 *   - Comparisons produce 1 or 0.
 *   - Rounding is away from zero, like a spreadsheet, not JavaScript's Math.round
 *     which rounds -2.5 to -2.
 */
export function evaluateFormula(node: FormulaNode, context: FormulaContext): number | null {
  switch (node.kind) {
    case 'number':
      return node.value;

    case 'field': {
      const value = context.values[node.field];
      return value === undefined || value === null ? 0 : value;
    }

    case 'column':
      // A bare column is a list where a number belongs. The parser refuses it
      // outside an aggregate, so this is the safety net rather than the path.
      return null;

    case 'unary': {
      const operand = evaluateFormula(node.operand, context);
      return operand === null ? null : node.op === '-' ? -operand : operand;
    }

    case 'binary':
      return evaluateBinary(node, context);

    case 'call':
      return evaluateCall(node, context);
  }
}

function evaluateBinary(
  node: Extract<FormulaNode, { kind: 'binary' }>,
  context: FormulaContext,
): number | null {
  const left = evaluateFormula(node.left, context);
  const right = evaluateFormula(node.right, context);

  if (left === null || right === null) {
    return null;
  }

  switch (node.op) {
    case '+':
      return left + right;
    case '-':
      return left - right;
    case '*':
      return left * right;
    case '/':
      return right === 0 ? null : left / right;
    case '%':
      return right === 0 ? null : left % right;
    case '>':
      return left > right ? 1 : 0;
    case '<':
      return left < right ? 1 : 0;
    case '>=':
      return left >= right ? 1 : 0;
    case '<=':
      return left <= right ? 1 : 0;
    case '==':
      return left === right ? 1 : 0;
    case '!=':
      return left !== right ? 1 : 0;
    default:
      return null;
  }
}

function evaluateCall(
  node: Extract<FormulaNode, { kind: 'call' }>,
  context: FormulaContext,
): number | null {
  if (node.fn === 'if') {
    const condition = evaluateFormula(node.args[0], context);
    const isTrue = condition !== null && condition !== 0;
    return evaluateFormula(node.args[isTrue ? 1 : 2], context);
  }

  if (node.fn === 'round') {
    const subject = evaluateFormula(node.args[0], context);
    const places = evaluateFormula(node.args[1], context);

    if (subject === null || places === null) {
      return null;
    }

    return roundHalfAwayFromZero(subject, Math.min(Math.max(Math.trunc(places), 0), 10));
  }

  if (node.fn === 'abs') {
    const subject = evaluateFormula(node.args[0], context);
    return subject === null ? null : Math.abs(subject);
  }

  const collected = collect(node.args, context);

  switch (node.fn) {
    case 'count':
      return collected.length;
    case 'sum':
      return collected.reduce((total, value) => total + value, 0);
    case 'avg':
      return collected.length === 0
        ? null
        : collected.reduce((total, value) => total + value, 0) / collected.length;
    case 'min':
      return collected.length === 0 ? null : Math.min(...collected);
    case 'max':
      return collected.length === 0 ? null : Math.max(...collected);
    default:
      return null;
  }
}

/**
 * A column contributes one entry per table ROW. An empty cell contributes nothing
 * rather than a zero, so avg() over three rows with one blank averages two values.
 */
function collect(args: FormulaNode[], context: FormulaContext): number[] {
  const values: number[] = [];

  for (const argument of args) {
    if (argument.kind === 'column') {
      for (const row of context.tables[argument.table] ?? []) {
        const cell = row[argument.column];

        if (cell !== undefined && cell !== null && Number.isFinite(cell)) {
          values.push(cell);
        }
      }

      continue;
    }

    const single = evaluateFormula(argument, context);

    if (single !== null) {
      values.push(single);
    }
  }

  return values;
}

/**
 * 2.5 rounds to 3 and -2.5 rounds to -3.
 *
 * JavaScript's Math.round rounds -2.5 UP to -2, and toFixed uses whatever the
 * engine feels like at the boundary. C# is told MidpointRounding.AwayFromZero, so
 * this has to match it explicitly or the two sides disagree on exactly the values
 * an auditor checks by hand.
 */
export function roundHalfAwayFromZero(value: number, places: number): number {
  const factor = 10 ** places;
  const scaled = value * factor;

  // The epsilon absorbs binary representation error: 1.005 * 100 is 100.49999…,
  // which would otherwise round down and disagree with the decimal arithmetic the
  // server does.
  const nudged = scaled >= 0 ? scaled + 1e-9 : scaled - 1e-9;

  return (scaled >= 0 ? Math.floor(nudged + 0.5) : Math.ceil(nudged - 0.5)) / factor;
}

/** The value as it goes into a submission — the same text the server would write. */
export function formatComputed(value: number | null, decimalPlaces: number): string | null {
  if (value === null || !Number.isFinite(value)) {
    return null;
  }

  const places = Math.min(Math.max(decimalPlaces, 0), 10);
  return roundHalfAwayFromZero(value, places).toFixed(places);
}
