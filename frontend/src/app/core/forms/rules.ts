/**
 * Mirror of Domain/Rules/RuleEvaluator.cs.
 *
 * Same contract as formula.ts: this file and its C# twin must agree exactly, and
 * the browser suite compares them against the server's /evaluate answer.
 */

export type ConditionOperator =
  | 'equals'
  | 'notEquals'
  | 'greaterThan'
  | 'greaterOrEqual'
  | 'lessThan'
  | 'lessOrEqual'
  | 'contains'
  | 'startsWith'
  | 'isEmpty'
  | 'isNotEmpty'
  | 'isOneOf';

export type RuleActionKind =
  | 'show'
  | 'hide'
  | 'require'
  | 'optional'
  | 'lock'
  | 'unlock';

export type RuleTargetKind = 'field' | 'section';

export interface RuleCondition {
  field: string;
  operator: ConditionOperator;
  value?: string | null;
  values?: string[];
}

export interface ConditionGroup {
  condition?: RuleCondition | null;
  all?: ConditionGroup[];
  any?: ConditionGroup[];
}

export interface RuleActionItem {
  kind: RuleTargetKind;
  target: string;
  action: RuleActionKind;
}

export interface FormRule {
  id?: string;
  code: string;
  name: string;
  description?: string | null;
  priority: number;
  isActive: boolean;
  condition: ConditionGroup;
  actions: RuleActionItem[];
}

export const CONDITION_OPERATORS: readonly ConditionOperator[] = [
  'equals',
  'notEquals',
  'greaterThan',
  'greaterOrEqual',
  'lessThan',
  'lessOrEqual',
  'contains',
  'startsWith',
  'isEmpty',
  'isNotEmpty',
  'isOneOf',
] as const;

export const RULE_ACTIONS: readonly RuleActionKind[] = [
  'show',
  'hide',
  'require',
  'optional',
  'lock',
  'unlock',
] as const;

/** Labels for the builder. Kept here so the editor has no list of its own. */
export const OPERATOR_LABELS: Record<ConditionOperator, string> = {
  equals: 'is',
  notEquals: 'is not',
  greaterThan: 'is more than',
  greaterOrEqual: 'is at least',
  lessThan: 'is less than',
  lessOrEqual: 'is at most',
  contains: 'contains',
  startsWith: 'starts with',
  isEmpty: 'is empty',
  isNotEmpty: 'is answered',
  isOneOf: 'is one of',
};

export const ACTION_LABELS: Record<RuleActionKind, string> = {
  show: 'show',
  hide: 'hide',
  require: 'make required',
  optional: 'make optional',
  lock: 'make read-only',
  unlock: 'make editable',
};

export function operatorNeedsValue(op: ConditionOperator): boolean {
  return op !== 'isEmpty' && op !== 'isNotEmpty' && op !== 'isOneOf';
}

export function operatorNeedsValues(op: ConditionOperator): boolean {
  return op === 'isOneOf';
}

/** Only these two make sense on a whole section. */
export function actionAppliesToSection(action: RuleActionKind): boolean {
  return action === 'show' || action === 'hide';
}

// ------------------------------------------------------------------ evaluation

/**
 * An empty group is TRUE — a rule whose condition an admin has not finished
 * writing should not start hiding half the form. The validator refuses an empty
 * condition at save time; this is the runtime being harmless, not clever.
 */
export function matchesGroup(
  group: ConditionGroup,
  answers: Record<string, string | null | undefined>,
): boolean {
  const all = group.all ?? [];
  const any = group.any ?? [];

  if (!group.condition && all.length === 0 && any.length === 0) {
    return true;
  }

  if (group.condition) {
    return matchesCondition(group.condition, answers);
  }

  if (all.length > 0 && !all.every((child) => matchesGroup(child, answers))) {
    return false;
  }

  if (any.length > 0 && !any.some((child) => matchesGroup(child, answers))) {
    return false;
  }

  return true;
}

export function matchesCondition(
  condition: RuleCondition,
  answers: Record<string, string | null | undefined>,
): boolean {
  const value = answers[condition.field] ?? '';

  switch (condition.operator) {
    case 'isEmpty':
      return value.trim().length === 0;

    case 'isNotEmpty':
      return value.trim().length > 0;

    case 'isOneOf':
      return (condition.values ?? []).some((candidate) => same(candidate, value));

    case 'equals':
      return same(condition.value, value);

    case 'notEquals':
      return !same(condition.value, value);

    case 'contains':
      return (
        !!condition.value &&
        value.toLowerCase().includes(condition.value.toLowerCase())
      );

    case 'startsWith':
      return (
        !!condition.value &&
        value.toLowerCase().startsWith(condition.value.toLowerCase())
      );

    default:
      return compareNumbers(condition, value);
  }
}

/**
 * Case-insensitive; booleans compare as booleans and numbers as numbers.
 *
 * A checkbox arrives as "true" from one path and "True" from another, and an admin
 * types "YES" against a stored "yes". Being strict here would produce rules that
 * work in the preview and not in production.
 */
function same(expected: string | null | undefined, actual: string): boolean {
  const left = (expected ?? '').trim();
  const right = actual.trim();

  const leftBool = asBoolean(left);
  const rightBool = asBoolean(right);

  if (leftBool !== null && rightBool !== null) {
    return leftBool === rightBool;
  }

  const leftNumber = asNumber(left);
  const rightNumber = asNumber(right);

  if (leftNumber !== null && rightNumber !== null) {
    return leftNumber === rightNumber;
  }

  return left.toLowerCase() === right.toLowerCase();
}

/**
 * A comparison against something that is not a number is FALSE, never an error —
 * otherwise a rule throws while someone is halfway through typing a number.
 */
function compareNumbers(condition: RuleCondition, actual: string): boolean {
  const left = asNumber(actual);
  const right = asNumber(condition.value ?? '');

  if (left === null || right === null) {
    return false;
  }

  switch (condition.operator) {
    case 'greaterThan':
      return left > right;
    case 'greaterOrEqual':
      return left >= right;
    case 'lessThan':
      return left < right;
    case 'lessOrEqual':
      return left <= right;
    default:
      return false;
  }
}

function asBoolean(text: string): boolean | null {
  const lower = text.toLowerCase();
  return lower === 'true' ? true : lower === 'false' ? false : null;
}

function asNumber(text: string): number | null {
  const trimmed = text.trim();

  // Number('') is 0, which would make an empty answer compare equal to zero.
  if (trimmed.length === 0) {
    return null;
  }

  const parsed = Number(trimmed);
  return Number.isFinite(parsed) ? parsed : null;
}
