/**
 * Signup funnel telemetry aggregation (GA4 + companion /api/admin/activity stream).
 * Shares test-traffic config with apps/web/src/config/signupTestTraffic.json.
 * Excludes traffic_type='test' from headline external signup counts without deleting events.
 */
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
export const SIGNUP_TEST_TRAFFIC_CONFIG_PATH = path.resolve(
  __dirname,
  '../../../apps/web/src/config/signupTestTraffic.json'
);

export const SIGNUP_ERROR_CODES = [
  'password_policy',
  'account_exists',
  'verification',
  'network',
  'other'
];

const DEFAULT_API =
  process.env.GROWTH_CRM_API_BASE_URL ||
  process.env.GTM_API_BASE_URL ||
  'https://goskwzjzjg.execute-api.us-east-1.amazonaws.com';

export function loadSignupTestTrafficConfig() {
  return JSON.parse(fs.readFileSync(SIGNUP_TEST_TRAFFIC_CONFIG_PATH, 'utf8'));
}

export function formatEtTimestamp(isoUtc) {
  const dt = new Date(isoUtc);
  if (Number.isNaN(dt.getTime())) return String(isoUtc || '');
  const formatted = new Intl.DateTimeFormat('en-US', {
    timeZone: 'America/New_York',
    month: 'short',
    day: 'numeric',
    year: 'numeric',
    hour: 'numeric',
    minute: '2-digit',
    hour12: true
  }).format(dt);
  return `${formatted} ET`;
}

function safeParseParams(paramsJson) {
  if (!paramsJson) return {};
  if (typeof paramsJson === 'object') return paramsJson;
  try {
    const parsed = JSON.parse(String(paramsJson));
    return parsed && typeof parsed === 'object' ? parsed : {};
  } catch {
    return {};
  }
}

function normalizeErrorCode(code) {
  const v = String(code || '').trim().toLowerCase();
  return SIGNUP_ERROR_CODES.includes(v) ? v : 'other';
}

function normalizeTrafficType(raw) {
  return String(raw || '').trim().toLowerCase() === 'test' ? 'test' : 'external';
}

/**
 * Pure aggregator for signup funnel events.
 * @param {{
 *   events: Array<{ eventType: string, timestamp: string, path?: string, paramsJson?: string|object }>,
 *   ga4SignupPageViews?: number|null,
 *   ga4ByEvent?: Record<string, { eventCount?: number }>|null,
 *   windowStart?: string,
 *   windowEnd?: string
 * }} input
 */
export function summarizeSignupFunnel({
  events = [],
  ga4SignupPageViews = null,
  ga4ByEvent = null,
  windowStart = null,
  windowEnd = null
} = {}) {
  const counts = {
    signup_view: { total: 0, external: 0, test: 0 },
    signup_start: { total: 0, external: 0, test: 0 },
    signup_submit_attempt: { total: 0, external: 0, test: 0 },
    signup_submit_error: { total: 0, external: 0, test: 0 },
    signup_success: { total: 0, external: 0, test: 0 }
  };

  const errorsByCode = Object.fromEntries(
    SIGNUP_ERROR_CODES.map((c) => [c, { total: 0, external: 0, test: 0 }])
  );

  const externalSignups = [];
  const testSignups = [];

  for (const item of events) {
    const type = String(item?.eventType || '').trim();
    if (!(type in counts)) continue;
    const params = safeParseParams(item.paramsJson);
    const trafficType = normalizeTrafficType(params.traffic_type);

    counts[type].total += 1;
    counts[type][trafficType] += 1;

    if (type === 'signup_submit_error') {
      const code = normalizeErrorCode(params.error_code);
      errorsByCode[code].total += 1;
      errorsByCode[code][trafficType] += 1;
    }

    if (type === 'signup_success') {
      const row = {
        timestampUtc: item.timestamp,
        timestampEt: formatEtTimestamp(item.timestamp),
        entrySource: String(params.entry_source || 'direct'),
        deviceClass: String(params.device_class || 'desktop'),
        trafficType
      };
      if (trafficType === 'test') {
        testSignups.push(row);
      } else {
        externalSignups.push(row);
      }
    }
  }

  externalSignups.sort((a, b) => String(a.timestampUtc).localeCompare(String(b.timestampUtc)));
  testSignups.sort((a, b) => String(a.timestampUtc).localeCompare(String(b.timestampUtc)));

  const ga4Views =
    ga4SignupPageViews != null && Number.isFinite(Number(ga4SignupPageViews))
      ? Number(ga4SignupPageViews)
      : Number(ga4ByEvent?.signup_view?.eventCount ?? 0);

  const signupPageViews = Math.max(ga4Views, counts.signup_view.total);
  const ga4Start = Number(ga4ByEvent?.signup_start?.eventCount ?? 0);
  const ga4Submit = Number(ga4ByEvent?.signup_submit_attempt?.eventCount ?? 0);

  return {
    status: 'ok',
    source: 'activity_stream+ga4',
    windowStart,
    windowEnd,
    configPath: 'apps/web/src/config/signupTestTraffic.json',
    signupPageViews,
    ga4SignupPageViews: ga4Views,
    activitySignupPageViews: counts.signup_view.total,
    signupStart: {
      total: Math.max(counts.signup_start.total, ga4Start),
      external: counts.signup_start.external,
      test: counts.signup_start.test
    },
    signupSubmitAttempt: {
      total: Math.max(counts.signup_submit_attempt.total, ga4Submit),
      external: counts.signup_submit_attempt.external,
      test: counts.signup_submit_attempt.test
    },
    errorsByCode,
    totalErrors: counts.signup_submit_error.total,
    externalSignups,
    testSignups,
    externalSignupCount: externalSignups.length,
    testSignupCount: testSignups.length
  };
}

async function resolveAdminToken(base) {
  const existing = process.env.GROWTH_CRM_ADMIN_TOKEN?.trim();
  if (existing) return existing;
  const email = process.env.GROWTH_CRM_ADMIN_EMAIL?.trim();
  const password = process.env.GROWTH_CRM_ADMIN_PASSWORD;
  if (!email || !password) return null;

  const loginRes = await fetch(`${base}/api/admin/login`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
    body: JSON.stringify({ email, password })
  });
  if (!loginRes.ok) return null;
  const body = await loginRes.json();
  return body?.token || body?.Token || body?.sessionToken || null;
}

async function fetchActivityEventsByType(base, token, eventType, fromIso, toIso) {
  const out = [];
  let page = 1;
  const pageSize = 200;
  while (page <= 10) {
    const params = new URLSearchParams({
      eventType,
      from: fromIso,
      to: toIso,
      page: String(page),
      pageSize: String(pageSize)
    });
    const res = await fetch(`${base}/api/admin/activity?${params}`, {
      headers: { 'X-Admin-Token': token, Accept: 'application/json' }
    });
    if (!res.ok) {
      throw new Error(`Admin activity HTTP ${res.status} for ${eventType}`);
    }
    const data = await res.json();
    const items = Array.isArray(data?.items) ? data.items : [];
    out.push(...items);
    const totalPages = Number(data?.totalPages ?? 1);
    if (page >= totalPages || items.length < pageSize) break;
    page += 1;
  }
  return out;
}

/**
 * Fetch and summarize signup funnel telemetry from Admin Activity API + GA4 counts.
 */
export async function fetchSignupFunnel({
  fromIso,
  toIso,
  ga4SignupPageViews = null,
  ga4ByEvent = null
} = {}) {
  const base = String(DEFAULT_API).replace(/\/$/, '');
  const token = await resolveAdminToken(base);
  if (!token) {
    return {
      status: 'unavailable',
      reason: 'Admin CRM credentials not configured for /api/admin/activity',
      configPath: 'apps/web/src/config/signupTestTraffic.json'
    };
  }

  const eventTypes = [
    'signup_view',
    'signup_start',
    'signup_submit_attempt',
    'signup_submit_error',
    'signup_success'
  ];

  const batches = await Promise.all(
    eventTypes.map((ev) => fetchActivityEventsByType(base, token, ev, fromIso, toIso))
  );

  return summarizeSignupFunnel({
    events: batches.flat(),
    ga4SignupPageViews,
    ga4ByEvent,
    windowStart: fromIso,
    windowEnd: toIso
  });
}

export function formatErrorsByCodeLine(errorsByCode) {
  if (!errorsByCode) return 'none';
  const parts = SIGNUP_ERROR_CODES.map((code) => {
    const c = errorsByCode[code] || { total: 0, external: 0, test: 0 };
    return `${code}=${c.total}${c.test > 0 ? ` (${c.test} test)` : ''}`;
  });
  return parts.join(', ');
}
