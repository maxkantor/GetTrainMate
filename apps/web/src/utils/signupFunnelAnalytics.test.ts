import { describe, it, expect } from 'vitest';
import {
  classifyTrafficType,
  resolveSignupEntrySource,
  classifySignupErrorCode,
  buildSignupEventParams,
} from './signupFunnelAnalytics';

describe('signupFunnelAnalytics', () => {
  it('flags +test plus-addresses and allowlisted proof accounts as test, others as external', () => {
    expect(classifyTrafficType('user+test@gmail.com')).toBe('test');
    expect(classifyTrafficType('max+test20261209@example.com')).toBe('test');
    expect(classifyTrafficType('gtmproof62142745@euploading.com')).toBe('test');
    expect(classifyTrafficType('signup-proof-abc@anything.com')).toBe('test');
    expect(classifyTrafficType('qa+pwcheck20261211@gettrainmate.com')).toBe('test');
    expect(classifyTrafficType('anyone@gettrainmate.com')).toBe('test');
    expect(classifyTrafficType('qa-check@example.com')).toBe('test');
    expect(classifyTrafficType('real.athlete@gmail.com')).toBe('external');
    expect(classifyTrafficType('')).toBe('external');
  });

  it('resolves entry_source from state, query params, and referrer', () => {
    expect(
      resolveSignupEntrySource({ routerState: { entrySource: 'header' } })
    ).toBe('header');
    expect(
      resolveSignupEntrySource({ searchParams: new URLSearchParams('src=pricing-starter') })
    ).toBe('pricing');
    expect(
      resolveSignupEntrySource({ searchParams: new URLSearchParams('src=homepage') })
    ).toBe('hero');
    expect(
      resolveSignupEntrySource({ searchParams: new URLSearchParams('mode=TRAIN') })
    ).toBe('mode-pill');
    expect(
      resolveSignupEntrySource({ referrer: 'https://gettrainmate.com/pricing' })
    ).toBe('pricing');
    expect(
      resolveSignupEntrySource({ referrer: 'https://gettrainmate.com/workout-partner/' })
    ).toBe('mode-pill');
    expect(resolveSignupEntrySource({})).toBe('direct');
  });

  it('maps Cognito and validation errors strictly to allowed error_code enum', () => {
    expect(classifySignupErrorCode({ validationErrors: { password: 'bad' } })).toBe('password_policy');
    expect(classifySignupErrorCode({ cognitoErrorName: 'InvalidPasswordException' })).toBe('password_policy');
    expect(classifySignupErrorCode({ cognitoErrorName: 'UsernameExistsException' })).toBe('account_exists');
    expect(classifySignupErrorCode({ registrationStatus: 'ExistsConfirmed' })).toBe('account_exists');
    expect(classifySignupErrorCode({ cognitoErrorName: 'CodeDeliveryFailureException' })).toBe('verification');
    expect(classifySignupErrorCode({ errorMessage: 'Failed to fetch' })).toBe('network');
    expect(classifySignupErrorCode({ errorMessage: 'Something weird' })).toBe('other');
  });

  it('builds strictly PII-free params', () => {
    const p = buildSignupEventParams({
      pagePath: '/signup?src=pricing-starter',
      entrySource: 'pricing',
      deviceClass: 'desktop',
      trafficType: 'test',
    });
    expect(p).toEqual({
      page_path: '/signup',
      entry_source: 'pricing',
      device_class: 'desktop',
      traffic_type: 'test',
    });
    expect(Object.keys(p).sort()).toEqual([
      'device_class',
      'entry_source',
      'page_path',
      'traffic_type',
    ]);
  });
});
