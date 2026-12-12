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

function eventIdOf(item) {
  return String(item?.eventId || item?.EventId || '').trim();
}

function sessionIdOf(item) {
  return String(item?.sessionId || item?.SessionId || '').trim();
}

function timestampOf(item) {
  return String(item?.timestamp || item?.Timestamp || '').trim();
}

function eventTypeOf(item) {
  return String(item?.eventType || item?.EventType || '').trim();
}

function paramsOf(item) {
  return safeParseParams(item?.paramsJson ?? item?.ParamsJson);
}

/**
 * Build correction lookup from shared config + same-session external/test co-occurrence.
 * Applied only to headline classification — does not rewrite stored analytics events.
 */
export function buildHeadlineCorrectionIndex(events = [], config = loadSignupTestTrafficConfig()) {
  const byEventId = new Map();
  const byTimestamp = new Map();
  const corrections = [];

  for (const row of config.headlineCorrections || []) {
    const reason = String(row?.reason || 'Configured headline correction').trim();
    const eventId = String(row?.eventId || '').trim();
    const timestampUtc = String(row?.timestampUtc || '').trim();
    if (eventId) byEventId.set(eventId, reason);
    if (timestampUtc) byTimestamp.set(timestampUtc, reason);
  }

  const testSessions = new Set();
  for (const item of events) {
    if (eventTypeOf(item) !== 'signup_success') continue;
    if (normalizeTrafficType(paramsOf(item).traffic_type) !== 'test') continue;
    const sid = sessionIdOf(item);
    if (sid) testSessions.add(sid);
  }

  for (const item of events) {
    if (eventTypeOf(item) !== 'signup_success') continue;
    const params = paramsOf(item);
    if (normalizeTrafficType(params.traffic_type) !== 'external') continue;
    const sid = sessionIdOf(item);
    if (!sid || !testSessions.has(sid)) continue;
    const reason =
      `Same-session QA leak: signup_success marked traffic_type=external shares session ${sid} with a traffic_type=test signup_success. Reclassified as test for headline.`;
    const eventId = eventIdOf(item);
    const ts = timestampOf(item);
    if (eventId && !byEventId.has(eventId)) byEventId.set(eventId, reason);
    if (ts && !byTimestamp.has(ts)) byTimestamp.set(ts, reason);
  }

  return { byEventId, byTimestamp, corrections };
}

function resolveTrafficType(item, correctionIndex) {
  const params = paramsOf(item);
  const raw = normalizeTrafficType(params.traffic_type);
  if (raw === 'test') return { trafficType: 'test', corrected: false, reason: null };

  const eventId = eventIdOf(item);
  const ts = timestampOf(item);
  const reason =
    (eventId && correctionIndex.byEventId.get(eventId)) ||
    (ts && correctionIndex.byTimestamp.get(ts)) ||
    null;
  if (reason) {
    return { trafficType: 'test', corrected: true, reason };
  }
  return { trafficType: 'external', corrected: false, reason: null };
}

/**
 * Pure aggregator for signup funnel events.
 * @param {{
 *   events: Array<{ eventType: string, timestamp: string, path?: string, paramsJson?: string|object }>,
 *   ga4SignupPageViews?: number|null,
 *   ga4ByEvent?: Record<string, { eventCount?: number }>|null,
 *   windowStart?: string,
 *   windowEnd?: string,
 *   testTrafficConfig?: object
 * }} input
 */
export function summarizeSignupFunnel({
  events = [],
  ga4SignupPageViews = null,
  ga4ByEvent = null,
  windowStart = null,
  windowEnd = null,
  testTrafficConfig = null
} = {}) {
  const config = testTrafficConfig || loadSignupTestTrafficConfig();
  const correctionIndex = buildHeadlineCorrectionIndex(events, config);
  const appliedCorrections = [];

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
    const type = eventTypeOf(item);
    if (!(type in counts)) continue;
    const params = paramsOf(item);
    const { trafficType, corrected, reason } = resolveTrafficType(item, correctionIndex);
    if (corrected && type === 'signup_success') {
      appliedCorrections.push({
        eventId: eventIdOf(item) || null,
        timestampUtc: timestampOf(item),
        timestampEt: formatEtTimestamp(timestampOf(item)),
        reason
      });
    }

    counts[type].total += 1;
    counts[type][trafficType] += 1;

    if (type === 'signup_submit_error') {
      const code = normalizeErrorCode(params.error_code);
      errorsByCode[code].total += 1;
      errorsByCode[code][trafficType] += 1;
    }

    if (type === 'signup_success') {
      const row = {
        timestampUtc: timestampOf(item),
        timestampEt: formatEtTimestamp(timestampOf(item)),
        entrySource: String(params.entry_source || 'direct'),
        deviceClass: String(params.device_class || 'desktop'),
        trafficType,
        corrected: Boolean(corrected)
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
  appliedCorrections.sort((a, b) => String(a.timestampUtc).localeCompare(String(b.timestampUtc)));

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
    testSignupCount: testSignups.length,
    headlineCorrections: appliedCorrections,
    loudFail:
      appliedCorrections.length > 0
        ? `HEADLINE CORRECTION: ${appliedCorrections.length} signup_success event(s) reclassified from external→test. Dec 12 report “External Signups 1” was QA, not a real user.`
        : null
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
