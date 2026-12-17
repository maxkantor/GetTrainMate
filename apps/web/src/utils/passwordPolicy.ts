/**
 * Password policy evaluation for GetTrainMate Cognito user pool (us-east-1_MRv5xL2l5):
 * MinimumLength: 8, RequireUppercase: true, RequireLowercase: true,
 * RequireNumbers: true, RequireSymbols: true.
 *
 * AWS Cognito's built-in symbol set for RequireSymbols:
 * ^ $ * . [ ] { } ( ) ? " ! @ # % & / \ , > < ' : ; | _ ~ ` + = -
 */
export const COGNITO_SYMBOL_RE = /[\^$*.\[\]{}()?"!@#%&/\\,><':;|_~`+=-]/;

export type PasswordRuleId = 'length' | 'uppercase' | 'lowercase' | 'number' | 'symbol';

export interface PasswordRuleResult {
  id: PasswordRuleId;
  label: string;
  met: boolean;
}

export const PASSWORD_SYMBOL_EXAMPLES = '! @ # $ % ^ & * ? _ -';

/** Plain-language summary shown under the password field before/while typing. Matches Cognito. */
export const PASSWORD_POLICY_SUMMARY =
  '8+ characters with an uppercase letter, a lowercase letter, a number, and a symbol (e.g. ! @ # $).';

export function evaluatePasswordRules(password: string): PasswordRuleResult[] {
  return [
    {
      id: 'length',
      label: 'At least 8 characters',
      met: password.length >= 8,
    },
    {
      id: 'uppercase',
      label: 'One uppercase letter (A–Z)',
      met: /[A-Z]/.test(password),
    },
    {
      id: 'lowercase',
      label: 'One lowercase letter (a–z)',
      met: /[a-z]/.test(password),
    },
    {
      id: 'number',
      label: 'One number (0–9)',
      met: /[0-9]/.test(password),
    },
    {
      id: 'symbol',
      label: `One symbol (e.g. ${PASSWORD_SYMBOL_EXAMPLES})`,
      met: COGNITO_SYMBOL_RE.test(password),
    },
  ];
}

export function isPasswordPolicySatisfied(password: string): boolean {
  return evaluatePasswordRules(password).every((rule) => rule.met);
}

const MISSING_PHRASE: Record<PasswordRuleId, string> = {
  length: 'at least 8 characters',
  uppercase: 'an uppercase letter (A–Z)',
  lowercase: 'a lowercase letter (a–z)',
  number: 'a number (0–9)',
  symbol: 'a symbol (like !, @, #, or $)',
};

function joinHumanList(items: string[]): string {
  if (items.length <= 1) return items[0] ?? '';
  if (items.length === 2) return `${items[0]} and ${items[1]}`;
  return `${items.slice(0, -1).join(', ')}, and ${items[items.length - 1]}`;
}

/**
 * Returns a specific, actionable error message naming the missing requirement(s),
 * or null when all password policy rules are satisfied.
 */
export function getPasswordPolicyError(password: string): string | null {
  const missing = evaluatePasswordRules(password).filter((r) => !r.met);
  if (missing.length === 0) return null;

  if (missing.length === 1 && missing[0].id === 'length') {
    return 'Use at least 8 characters to finish your password.';
  }

  const phrases = missing.map((r) => MISSING_PHRASE[r.id]);
  return `Add ${joinHumanList(phrases)} to finish your password.`;
}
