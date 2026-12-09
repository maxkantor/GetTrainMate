import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import {
  summarizeSignupFunnel,
  formatErrorsByCodeLine,
  loadSignupTestTrafficConfig
} from '../lib/signup-funnel.mjs';

describe('signup-funnel reporting', () => {
  it('loads the single shared test-traffic config from apps/web', () => {
    const cfg = loadSignupTestTrafficConfig();
    assert.ok(cfg.plusTagPattern);
    assert.ok(Array.isArray(cfg.allowlistedEmails));
  });

  it('separates external signups with ET timestamps from test signups and excludes test from headline', () => {
    const summary = summarizeSignupFunnel({
      ga4SignupPageViews: 14,
      events: [
        {
          eventType: 'signup_start',
          timestamp: '2026-12-09T15:10:00.000Z',
          paramsJson: JSON.stringify({
            page_path: '/signup',
            entry_source: 'pricing',
            device_class: 'desktop',
            traffic_type: 'test'
          })
        },
        {
          eventType: 'signup_submit_attempt',
          timestamp: '2026-12-09T15:10:15.000Z',
          paramsJson: JSON.stringify({
            page_path: '/signup',
            entry_source: 'pricing',
            device_class: 'desktop',
            traffic_type: 'test'
          })
        },
        {
          eventType: 'signup_submit_error',
          timestamp: '2026-12-09T15:10:16.000Z',
          paramsJson: JSON.stringify({
            page_path: '/signup',
            entry_source: 'pricing',
            device_class: 'desktop',
            traffic_type: 'test',
            error_code: 'password_policy'
          })
        },
        {
          eventType: 'signup_success',
          timestamp: '2026-12-09T15:11:00.000Z',
          paramsJson: JSON.stringify({
            page_path: '/signup',
            entry_source: 'pricing',
            device_class: 'desktop',
            traffic_type: 'test'
          })
        },
        {
          eventType: 'signup_success',
          timestamp: '2026-12-09T16:30:00.000Z',
          paramsJson: JSON.stringify({
            page_path: '/signup',
            entry_source: 'hero',
            device_class: 'mobile',
            traffic_type: 'external'
          })
        }
      ]
    });

    assert.equal(summary.signupPageViews, 14);
    assert.equal(summary.signupStart.total, 1);
    assert.equal(summary.signupSubmitAttempt.total, 1);
    assert.equal(summary.errorsByCode.password_policy.total, 1);
    assert.equal(summary.errorsByCode.password_policy.test, 1);
    assert.equal(summary.externalSignupCount, 1);
    assert.equal(summary.testSignupCount, 1);
    assert.match(summary.externalSignups[0].timestampEt, /Dec 9, 2026.*11:30 AM ET/);
    assert.match(summary.testSignups[0].timestampEt, /Dec 9, 2026.*10:11 AM ET/);
    assert.match(formatErrorsByCodeLine(summary.errorsByCode), /password_policy=1 \(1 test\)/);
  });
});
