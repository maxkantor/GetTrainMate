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
    assert.ok(cfg.allowlistedDomains.includes('gettrainmate.com'));
    assert.ok(cfg.allowlistedPrefixes.includes('qa+'));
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

  it('reclassifies Dec 11 QA leak signup_success from external to test via configured eventId', () => {
    const summary = summarizeSignupFunnel({
      events: [
        {
          eventId: '223ecb15-09f1-4ae5-8962-d88c2bd3a674',
          eventType: 'signup_success',
          timestamp: '2026-12-11T15:28:21.036Z',
          sessionId: '0c0742a7-2357-45e0-a96a-732213339fc8',
          paramsJson: JSON.stringify({
            page_path: '/signup',
            entry_source: 'direct',
            device_class: 'desktop',
            traffic_type: 'external'
          })
        },
        {
          eventId: '9804534f-b805-4519-82c2-20471cb46795',
          eventType: 'signup_success',
          timestamp: '2026-12-11T15:29:16.970Z',
          sessionId: '0c0742a7-2357-45e0-a96a-732213339fc8',
          paramsJson: JSON.stringify({
            page_path: '/signup',
            entry_source: 'direct',
            device_class: 'desktop',
            traffic_type: 'test'
          })
        }
      ]
    });

    assert.equal(summary.externalSignupCount, 0);
    assert.equal(summary.testSignupCount, 2);
    assert.equal(summary.headlineCorrections.length, 1);
    assert.match(summary.loudFail || '', /HEADLINE CORRECTION/);
    assert.match(summary.testSignups[0].timestampEt, /Dec 11, 2026.*10:28 AM ET/);
  });

  it('reclassifies same-session external signup_success when a test signup shares the session', () => {
    const summary = summarizeSignupFunnel({
      testTrafficConfig: {
        plusTagPattern: '\\+test(?:[^@]*)$',
        allowlistedEmails: [],
        allowlistedDomains: [],
        allowlistedPrefixes: [],
        headlineCorrections: []
      },
      events: [
        {
          eventId: 'ext-1',
          eventType: 'signup_success',
          timestamp: '2026-12-11T15:28:21.036Z',
          sessionId: 'same-session',
          paramsJson: JSON.stringify({
            traffic_type: 'external',
            entry_source: 'direct',
            device_class: 'desktop'
          })
        },
        {
          eventId: 'test-1',
          eventType: 'signup_success',
          timestamp: '2026-12-11T15:29:16.970Z',
          sessionId: 'same-session',
          paramsJson: JSON.stringify({
            traffic_type: 'test',
            entry_source: 'direct',
            device_class: 'desktop'
          })
        }
      ]
    });

    assert.equal(summary.externalSignupCount, 0);
    assert.equal(summary.testSignupCount, 2);
    assert.equal(summary.headlineCorrections.length, 1);
  });
});
