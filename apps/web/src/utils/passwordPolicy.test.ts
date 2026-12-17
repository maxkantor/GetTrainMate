import { describe, it, expect } from 'vitest';
import {
  evaluatePasswordRules,
  getPasswordPolicyError,
  isPasswordPolicySatisfied,
  PASSWORD_POLICY_SUMMARY,
} from './passwordPolicy';

describe('passwordPolicy', () => {
  it('exposes a plain-language summary matching Cognito rules', () => {
    expect(PASSWORD_POLICY_SUMMARY).toMatch(/8\+/);
    expect(PASSWORD_POLICY_SUMMARY.toLowerCase()).toContain('uppercase');
    expect(PASSWORD_POLICY_SUMMARY.toLowerCase()).toContain('lowercase');
    expect(PASSWORD_POLICY_SUMMARY.toLowerCase()).toContain('number');
    expect(PASSWORD_POLICY_SUMMARY.toLowerCase()).toContain('symbol');
  });

  it('marks only symbol unmet for "Train2026" (8+ but no symbol)', () => {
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

  it('names uppercase unmet inline', () => {
    expect(getPasswordPolicyError('train2026!')).toBe(
      'Add an uppercase letter (A–Z) to finish your password.'
    );
  });

  it('names lowercase unmet inline', () => {
    expect(getPasswordPolicyError('TRAIN2026!')).toBe(
      'Add a lowercase letter (a–z) to finish your password.'
    );
  });

  it('names number unmet inline', () => {
    expect(getPasswordPolicyError('TrainMate!')).toBe(
      'Add a number (0–9) to finish your password.'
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
