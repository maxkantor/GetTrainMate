import { describe, it, expect } from 'vitest';
import {
  evaluatePasswordRules,
  getPasswordPolicyError,
  isPasswordPolicySatisfied,
} from './passwordPolicy';

describe('passwordPolicy', () => {
  it('marks only symbol unmet for "Train2026"', () => {
    const rules = evaluatePasswordRules('Train2026');
    const byId = Object.fromEntries(rules.map((r) => [r.id, r.met]));
    expect(byId).toEqual({
      length: true,
      uppercase: true,
      lowercase: true,
      number: true,
      symbol: false,
    });
    expect(isPasswordPolicySatisfied('Train2026')).toBe(false);
    expect(getPasswordPolicyError('Train2026')).toBe(
      'Add a symbol (like !, @, #, or $) to finish your password.'
    );
  });

  it('satisfies all rules for "Train2026!"', () => {
    const rules = evaluatePasswordRules('Train2026!');
    expect(rules.every((r) => r.met)).toBe(true);
    expect(isPasswordPolicySatisfied('Train2026!')).toBe(true);
    expect(getPasswordPolicyError('Train2026!')).toBeNull();
  });

  it('lists multiple missing requirements specifically', () => {
    expect(getPasswordPolicyError('train')).toBe(
      'Add at least 8 characters, an uppercase letter (A–Z), a number (0–9), and a symbol (like !, @, #, or $) to finish your password.'
    );
  });

  it('handles length-only failure cleanly', () => {
    expect(getPasswordPolicyError('Tr1!a')).toBe(
      'Use at least 8 characters to finish your password.'
    );
  });
});
