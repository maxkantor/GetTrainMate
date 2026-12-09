#!/usr/bin/env node
/**
 * Collect 7d + 30d funnel/revenue snapshot for GetTrainMate growth experiments.
 * Uses canonical metric definitions — never sums duplicate event aliases.
 * Never prints secret values. Missing sources are reported, not invented.
 */
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { loadSsmSecretsIntoEnv } from './load-ssm-secrets-into-env.mjs';
import { ensureGrowthDeps } from './lib/ensure-growth-deps.mjs';
import { GA4_FUNNEL_EVENT_NAMES, EXP001, SITE } from './lib/metric-definitions.mjs';
import {
  aggregateGa4ByEvent,
  normalizeGa4Window,
  normalizeStripe,
  buildScoreboardRow,
  alignNestedGa4Windows
} from './lib/normalize-metrics.mjs';
import {
  overlayCrmOnScoreboard,
  parseGa4Overview,
  parseGa4Campaigns
} from './lib/crm-scoreboard.mjs';
import { reconcileSnapshot, applyReconciliationBlocks } from './lib/reconcile.mjs';
import { fetchMetroDensity } from './lib/crm-metro.mjs';
import { attributeExp001PaidConversions } from './lib/exp001-attribution.mjs';
import { fetchPartnerOutreachSnapshot } from './lib/partner-outreach-crm.mjs';
import { fetchSignupFunnel } from './lib/signup-funnel.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const MEASUREMENT_ID = 'G-C29M8NWNY4';

const ssmLoad = loadSsmSecretsIntoEnv();
const deps = await ensureGrowthDeps();
const outDir = path.join(__dirname, '../../docs/growth/snapshots');
const now = new Date();

/** Calendar YMD in America/New_York (growth evaluation timezone). */
function etYmd(date = now) {
  return new Intl.DateTimeFormat('en-CA', {
    timeZone: 'America/New_York',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit'
  }).format(date);
}

const stampEt = etYmd(now);

/** GA4 is typically complete through yesterday ET — use as inclusive window end. */
function ga4DataThroughYmd() {
  const [y, m, d] = stampEt.split('-').map(Number);
  const dt = new Date(Date.UTC(y, m - 1, d));
  dt.setUTCDate(dt.getUTCDate() - 1);
  return dt.toISOString().slice(0, 10);
}

/**
 * Inclusive N-day window ending at endYmd (both ends inclusive in GA4).
 * Example: days=7, end=2026-10-04 → start=2026-09-28.
 */
function windowStartInclusive(endYmd, days) {
  const [y, m, d] = endYmd.split('-').map(Number);
  const dt = new Date(Date.UTC(y, m - 1, d));
  dt.setUTCDate(dt.getUTCDate() - (days - 1));
  return dt.toISOString().slice(0, 10);
}

const ga4End = ga4DataThroughYmd();
const windows = [
  { label: '7d', start: windowStartInclusive(ga4End, 7), end: ga4End },
  { label: '30d', start: windowStartInclusive(ga4End, 30), end: ga4End }
];

const report = {
  generatedAt: now.toISOString(),
  timezone: 'America/New_York',
  ga4DataThrough: ga4End,
  product: 'GetTrainMate',
  measurementId: MEASUREMENT_ID,
  site: SITE.origin,
  ssm: ssmLoad,
  growthDeps: deps,
  sources: { ga4: 'missing', stripe: 'missing', adminCrm: 'unavailable' },
  marketplaceDensity: {
    assumptionMetro: 'Atlanta, Georgia',
    assumptionNote:
      'Default focus metro until aggregated CRM/GA4 metro data is available. Validate on each growth run.',
    byMetro: null,
    status: 'unavailable',
    reason:
      'GA4 customEvent:metro not populated; Admin CRM metro aggregates require app datastore access not granted to the growth SES IAM user.'
  },
  windows: {},
  scoreboard: {},
  signupFunnel: null,
  campaignAttribution: {},
  experimentAttribution: {},
  reconciliation: null,
  notes: []
};

if (!deps.ok) {
  report.notes.push(
    `Growth script dependencies missing (google-auth-library): ${deps.error || 'install failed'}. Run: npm run growth:install`
  );
}

async function fetchGa4Report(propertyId, credentialsJson, body) {
  const creds = JSON.parse(credentialsJson);
  const { GoogleAuth } = await import('google-auth-library').catch(() => ({ GoogleAuth: null }));
  if (!GoogleAuth) {
    report.notes.push('google-auth-library not installed; run: npm i --prefix scripts/growth --ignore-scripts');
    return null;
  }
  const auth = new GoogleAuth({
    credentials: creds,
    scopes: ['https://www.googleapis.com/auth/analytics.readonly']
  });
  const client = await auth.getClient();
  const token = await client.getAccessToken();
  const url = `https://analyticsdata.googleapis.com/v1beta/properties/${propertyId}:runReport`;
  const res = await fetch(url, {
    method: 'POST',
    headers: {
      Authorization: `Bearer ${token.token}`,
      'Content-Type': 'application/json'
    },
    body: JSON.stringify(body)
  });
  if (!res.ok) {
    report.notes.push(`GA4 error ${res.status}: ${(await res.text()).slice(0, 200)}`);
    return null;
  }
  return res.json();
}

/** Event-only report (no channel) so totalUsers is safe. */
async function fetchGa4Events(propertyId, credentialsJson, startDate, endDate) {
  return fetchGa4Report(propertyId, credentialsJson, {
    dateRanges: [{ startDate, endDate }],
    dimensions: [{ name: 'eventName' }],
    metrics: [{ name: 'eventCount' }, { name: 'totalUsers' }],
    dimensionFilter: {
      filter: {
        fieldName: 'eventName',
        inListFilter: { values: GA4_FUNNEL_EVENT_NAMES }
      }
    }
  });
}

/** Standard GA4 engagement metrics (not event-filtered). */
async function fetchGa4Overview(propertyId, credentialsJson, startDate, endDate) {
  return fetchGa4Report(propertyId, credentialsJson, {
    dateRanges: [{ startDate, endDate }],
    metrics: [
      { name: 'sessions' },
      { name: 'totalUsers' },
      { name: 'newUsers' },
      { name: 'activeUsers' }
    ]
  });
}

/** Campaign / source attribution for owned-social evaluation. */
async function fetchGa4Campaigns(propertyId, credentialsJson, startDate, endDate) {
  return fetchGa4Report(propertyId, credentialsJson, {
    dateRanges: [{ startDate, endDate }],
    dimensions: [{ name: 'sessionCampaignName' }],
    metrics: [{ name: 'sessions' }, { name: 'totalUsers' }, { name: 'newUsers' }],
    orderBys: [{ metric: { metricName: 'sessions' }, desc: true }],
    limit: 30
  });
}

/** EXP-001: page views for Atlanta landing. */
async function fetchGa4PagePath(propertyId, credentialsJson, startDate, endDate, pagePath) {
  return fetchGa4Report(propertyId, credentialsJson, {
    dateRanges: [{ startDate, endDate }],
    dimensions: [{ name: 'pagePath' }, { name: 'eventName' }],
    metrics: [{ name: 'eventCount' }, { name: 'totalUsers' }],
    dimensionFilter: {
      andGroup: {
        expressions: [
          {
            filter: {
              fieldName: 'pagePath',
              stringFilter: { matchType: 'EXACT', value: pagePath }
            }
          },
          {
            filter: {
              fieldName: 'eventName',
              inListFilter: {
                values: ['page_view', 'landing_page_view', 'signup_started', 'signup_completed', 'sign_up']
              }
            }
          }
        ]
      }
    }
  });
}

async function fetchStripeSessions(key, startUnix) {
  const params = new URLSearchParams({
    'created[gte]': String(startUnix),
    limit: '100',
    status: 'complete',
    'expand[]': 'data.line_items'
  });
  const res = await fetch(`https://api.stripe.com/v1/checkout/sessions?${params}`, {
    headers: { Authorization: `Bearer ${key}` }
  });
  if (!res.ok) {
    report.notes.push(`Stripe sessions error ${res.status}: ${(await res.text()).slice(0, 200)}`);
    return null;
  }
  return res.json();
}

async function fetchStripeCharges(key, startUnix) {
  const params = new URLSearchParams({
    'created[gte]': String(startUnix),
    limit: '100'
  });
  const res = await fetch(`https://api.stripe.com/v1/charges?${params}`, {
    headers: { Authorization: `Bearer ${key}` }
  });
  if (!res.ok) {
    report.notes.push(`Stripe charges error ${res.status}: ${(await res.text()).slice(0, 200)}`);
    return null;
  }
  return res.json();
}

function summarizeExp001(pagePathReport, windowLabel, stripeNormalized) {
  const byEvent = {};
  let pageViews = 0;
  let pageViewUsers = null;
  for (const row of pagePathReport?.rows ?? []) {
    const pathDim = row.dimensionValues?.[0]?.value ?? '';
    const eventName = row.dimensionValues?.[1]?.value ?? '';
    const eventCount = Number(row.metricValues?.[0]?.value ?? 0);
    const totalUsers = Number(row.metricValues?.[1]?.value ?? 0);
    if (pathDim !== EXP001.path) continue;
    byEvent[eventName] = (byEvent[eventName] || 0) + eventCount;
    if (eventName === 'page_view' || eventName === 'landing_page_view') {
      pageViews += eventCount;
      pageViewUsers = (pageViewUsers ?? 0) + totalUsers;
    }
  }

  const signupStarts = byEvent.signup_started ?? 0;
  // Prefer signup_completed; do not sum with sign_up.
  const signupCompleted =
    byEvent.signup_completed > 0 ? byEvent.signup_completed : byEvent.sign_up ?? 0;

  const landings = pageViews;
  const toStart =
    landings > 0 ? Number((signupStarts / landings).toFixed(4)) : null;
  const toComplete =
    landings > 0 ? Number((signupCompleted / landings).toFixed(4)) : null;
  const paid = attributeExp001PaidConversions(stripeNormalized?.live_paid_sessions || []);

  return {
    experimentId: EXP001.id,
    window: windowLabel,
    path: EXP001.path,
    landings: { value: landings, unit: 'events', available: pagePathReport != null },
    landing_users: {
      value: pageViewUsers,
      unit: 'users',
      available: pageViewUsers != null
    },
    signup_starts: { value: signupStarts, unit: 'events', available: pagePathReport != null },
    completed_signups: {
      value: signupCompleted,
      unit: 'events',
      available: pagePathReport != null,
      note: 'Attributed only when event fired on Atlanta path; may undercount if signup happens on /signup.'
    },
    landing_to_signup_start: toStart,
    landing_to_completed_signup: toComplete,
    attributed_paid_conversions: paid,
    evaluationDate: EXP001.evaluationDate,
    rawPathEvents: byEvent
  };
}

const ga4Id = process.env.GA4_PROPERTY_ID;
const ga4Creds = process.env.GOOGLE_ANALYTICS_CREDENTIALS_JSON;
const stripeKey = process.env.STRIPE_RESTRICTED_READ_KEY;

if (ga4Id && ga4Creds) {
  report.sources.ga4 = 'configured';
} else {
  report.notes.push('GA4 secrets missing (GA4_PROPERTY_ID and/or GOOGLE_ANALYTICS_CREDENTIALS_JSON).');
}

if (stripeKey) {
  report.sources.stripe = 'configured';
} else {
  report.notes.push('STRIPE_RESTRICTED_READ_KEY missing — use read-only restricted key only.');
}

report.notes.push(
  'Admin CRM metro aggregates: use GROWTH_METRO_READ_TOKEN or GROWTH_CRM_ADMIN_* via HTTPS Admin API (not SES IAM DynamoDB).'
);

const ga4Ready = report.sources.ga4 === 'configured' && deps.ok;
const stripeReady = report.sources.stripe === 'configured';

try {
  const metro = await fetchMetroDensity({ minCohort: 3 });
  report.marketplaceDensity = {
    ...report.marketplaceDensity,
    status: metro.status,
    reason: metro.reason || null,
    cause: metro.cause || null,
    httpStatus: metro.httpStatus || null,
    errorCode: metro.errorCode || null,
    customerDataExposed: metro.customerDataExposed === true,
    minCohort: metro.minCohort ?? 3,
    suppressedMetroCount: metro.suppressedMetroCount ?? 0,
    discoverUsersNote: metro.discoverUsersNote || null,
    returningUsersNote: metro.returningUsersNote || null,
    byMetro: metro.status === 'ok' ? metro.metros : null,
    modeTotals: metro.status === 'ok' ? metro.modeTotals || null : null,
    pockets: metro.status === 'ok' ? metro.pockets || [] : [],
    authMethod: metro.authMethod || null
  };
  report.sources.adminCrm = metro.status === 'ok' ? 'ok' : 'unavailable';
  if (metro.status !== 'ok') {
    report.notes.push(
      metro.cause
        ? `Metro CRM: Unavailable (${metro.errorCode || 'unconfigured'})`
        : 'Metro CRM: Unavailable'
    );
  }
} catch (e) {
  report.notes.push(`Metro CRM fetch failed: ${e instanceof Error ? e.message : e}`);
  report.sources.adminCrm = 'unavailable';
}

for (const w of windows) {
  const entry = {
    start: w.start,
    end: w.end,
    ga4: null,
    ga4ByEvent: null,
    ga4Normalized: null,
    ga4Overview: null,
    ga4Campaigns: null,
    stripe: null,
    stripeNormalized: null,
    exp001: null
  };

  if (ga4Ready) {
    try {
      entry.ga4Overview = parseGa4Overview(
        await fetchGa4Overview(ga4Id, ga4Creds, w.start, w.end)
      );
      entry.ga4 = await fetchGa4Events(ga4Id, ga4Creds, w.start, w.end);
      if (entry.ga4) {
        report.sources.ga4 = 'ok';
        entry.ga4ByEvent = aggregateGa4ByEvent(entry.ga4, { hasChannelDimension: false });
        entry.ga4Normalized = normalizeGa4Window(entry.ga4ByEvent);
        for (const warn of entry.ga4Normalized.warnings) {
          report.notes.push(`[${w.label}] ${warn}`);
        }
      } else {
        report.sources.ga4 = 'query_failed';
        report.notes.push(`[${w.label}] GA4 event report returned no data.`);
      }
      entry.ga4Campaigns = parseGa4Campaigns(
        await fetchGa4Campaigns(ga4Id, ga4Creds, w.start, w.end)
      );
      entry._pathReport = await fetchGa4PagePath(
        ga4Id,
        ga4Creds,
        w.start,
        w.end,
        EXP001.path
      );
      const signupPathReport = await fetchGa4Report(ga4Id, ga4Creds, {
        dateRanges: [{ startDate: w.start, endDate: w.end }],
        dimensions: [{ name: 'pagePath' }, { name: 'eventName' }],
        metrics: [{ name: 'eventCount' }],
        dimensionFilter: {
          andGroup: {
            expressions: [
              {
                filter: {
                  fieldName: 'pagePath',
                  stringFilter: { matchType: 'BEGINS_WITH', value: '/signup' }
                }
              },
              {
                filter: {
                  fieldName: 'eventName',
                  inListFilter: { values: ['page_view', 'signup_view'] }
                }
              }
            ]
          }
        }
      });
      let ga4SignupPv = 0;
      let ga4SignupViewEv = 0;
      for (const row of signupPathReport?.rows ?? []) {
        const ev = row.dimensionValues?.[1]?.value ?? '';
        const cnt = Number(row.metricValues?.[0]?.value ?? 0);
        if (ev === 'page_view') ga4SignupPv += cnt;
        if (ev === 'signup_view') ga4SignupViewEv += cnt;
      }
      entry._ga4SignupPageViews = Math.max(ga4SignupPv, ga4SignupViewEv);
    } catch (e) {
      report.sources.ga4 = 'query_failed';
      report.notes.push(`GA4 ${w.label} failed: ${e instanceof Error ? e.message : e}`);
    }
  } else if (report.sources.ga4 === 'configured' && !deps.ok) {
    report.sources.ga4 = 'deps_missing';
  }

  if (stripeReady) {
    try {
      const startUnix = Math.floor(new Date(`${w.start}T00:00:00Z`).getTime() / 1000);
      const sessions = await fetchStripeSessions(stripeKey, startUnix);
      const charges = await fetchStripeCharges(stripeKey, startUnix);
      entry.stripeNormalized = normalizeStripe({ sessions, charges });
      entry.stripe = {
        livePaidSessions: entry.stripeNormalized.live_checkout_sessions,
        livePayments: entry.stripeNormalized.live_payments,
        attributedLivePayments: entry.stripeNormalized.attributed_live_payments,
        unattributedLivePayments: entry.stripeNormalized.unattributed_live_payments,
        uniquePayingCustomers: entry.stripeNormalized.unique_paying_customers,
        uniquePayingCustomersAvailable: entry.stripeNormalized.unique_paying_customers_available,
        uniquePayingCustomersMethod: entry.stripeNormalized.unique_paying_customers_method,
        revenueLiveUsd: entry.stripeNormalized.revenue_live_usd,
        testPaidSessions: entry.stripeNormalized.test_paid_sessions,
        liveSucceededCharges: entry.stripeNormalized.live_succeeded_charges,
        accountWideLiveSessions: entry.stripeNormalized.account_wide_live_sessions,
        reconciliationComplete: entry.stripeNormalized.reconciliation_complete,
        verifiedBaselineCustomers: entry.stripeNormalized.verified_baseline_customers
      };
      report.sources.stripe = 'ok';
      for (const warn of entry.stripeNormalized.warnings) {
        report.notes.push(`[${w.label}] ${warn}`);
      }
    } catch (e) {
      report.notes.push(`Stripe ${w.label} failed: ${e instanceof Error ? e.message : e}`);
    }
  }

  if (entry._pathReport || entry.stripeNormalized) {
    entry.exp001 = summarizeExp001(entry._pathReport, w.label, entry.stripeNormalized);
  }
  delete entry._pathReport;

  try {
    entry.signupFunnel = await fetchSignupFunnel({
      fromIso: `${w.start}T00:00:00.000Z`,
      toIso: now.toISOString(),
      ga4SignupPageViews: entry._ga4SignupPageViews ?? null,
      ga4ByEvent: entry.ga4ByEvent
    });
  } catch (e) {
    entry.signupFunnel = {
      status: 'unavailable',
      reason: e instanceof Error ? e.message : String(e),
      configPath: 'apps/web/src/config/signupTestTraffic.json'
    };
    report.notes.push(`[${w.label}] signupFunnel fetch failed: ${entry.signupFunnel.reason}`);
  }
  delete entry._ga4SignupPageViews;
  if (w.label === '7d') {
    report.signupFunnel = entry.signupFunnel;
  }

  report.windows[w.label] = entry;
  let board = buildScoreboardRow(entry.ga4Normalized, entry.stripeNormalized);
  if (entry.ga4Overview?.available) {
    board = {
      ...board,
      sessions: {
        value: entry.ga4Overview.sessions,
        unit: 'sessions',
        label: 'sessions',
        available: true,
        method: 'ga4_sessions_metric'
      },
      active_users: {
        value: entry.ga4Overview.totalUsers,
        unit: 'users',
        label: 'users',
        available: true,
        method: 'ga4_total_users_metric'
      },
      new_users: {
        value: entry.ga4Overview.newUsers,
        unit: 'users',
        label: 'new users',
        available: true,
        method: 'ga4_new_users_metric'
      }
    };
  }
  board = overlayCrmOnScoreboard(board, {
    ga4Ok: report.sources.ga4 === 'ok',
    marketplaceDensity: report.marketplaceDensity
  });
  report.scoreboard[w.label] = board;
  if (entry.ga4Campaigns?.length) {
    report.campaignAttribution = report.campaignAttribution || {};
    report.campaignAttribution[w.label] = entry.ga4Campaigns;
  }
  if (entry.exp001) {
    report.experimentAttribution[w.label] = entry.exp001;
  }
}

function rebuildScoreboardForWindow(report, label) {
  const entry = report.windows[label];
  if (!entry) return report.scoreboard[label];
  let board = buildScoreboardRow(entry.ga4Normalized, entry.stripeNormalized);
  if (entry.ga4Overview?.available) {
    board = {
      ...board,
      sessions: {
        value: entry.ga4Overview.sessions,
        unit: 'sessions',
        label: 'sessions',
        available: true,
        method: 'ga4_sessions_metric'
      },
      active_users: {
        value: entry.ga4Overview.totalUsers,
        unit: 'users',
        label: 'users',
        available: true,
        method: 'ga4_total_users_metric'
      },
      new_users: {
        value: entry.ga4Overview.newUsers,
        unit: 'users',
        label: 'new users',
        available: true,
        method: 'ga4_new_users_metric'
      }
    };
  }
  return overlayCrmOnScoreboard(board, {
    ga4Ok: report.sources.ga4 === 'ok',
    marketplaceDensity: report.marketplaceDensity
  });
}

const aligned = alignNestedGa4Windows(
  report.windows['7d']?.ga4Normalized,
  report.windows['30d']?.ga4Normalized
);
if (aligned.alignments?.length) {
  report.notes.push(
    `Aligned ${aligned.alignments.length} nested GA4 metric(s) to a shared event source so 7d ⊆ 30d.`
  );
  for (const a of aligned.alignments) {
    report.notes.push(
      `Align ${a.metric}: source=${a.sharedSource} (was 7d=${a.before7 || 'n/a'}, 30d=${a.before30 || 'n/a'}) → 7d=${a.value7}, 30d=${a.value30}`
    );
  }
  if (report.windows['7d'] && aligned.norm7) {
    report.windows['7d'].ga4Normalized = aligned.norm7;
    report.scoreboard['7d'] = rebuildScoreboardForWindow(report, '7d');
  }
  if (report.windows['30d'] && aligned.norm30) {
    report.windows['30d'].ga4Normalized = aligned.norm30;
    report.scoreboard['30d'] = rebuildScoreboardForWindow(report, '30d');
  }
}

const recon = reconcileSnapshot({
  scoreboard7d: report.scoreboard['7d'],
  scoreboard30d: report.scoreboard['30d'],
  stripe7d: report.windows['7d']?.stripeNormalized,
  stripe30d: report.windows['30d']?.stripeNormalized
});
report.reconciliation = recon;
if (!recon.ok) {
  report.scoreboard['7d'] = applyReconciliationBlocks(
    report.scoreboard['7d'],
    recon.blockedMetrics,
    '7d'
  );
  report.scoreboard['30d'] = applyReconciliationBlocks(
    report.scoreboard['30d'],
    recon.blockedMetrics,
    '30d'
  );
  report.notes.push('Reconciliation failed — affected metrics marked Unknown.');
  for (const w of recon.warnings) report.notes.push(`Reconcile: ${w}`);
}

try {
  report.partnerOutreach = await fetchPartnerOutreachSnapshot();
  report.sources.partnerOutreach =
    report.partnerOutreach?.status === 'ok'
      ? 'ok'
      : report.partnerOutreach?.status === 'error'
        ? 'error'
        : 'unavailable';
  if (report.partnerOutreach?.status !== 'ok') {
    report.notes.push(
      `Partner Outreach CRM: ${report.partnerOutreach?.status?.toUpperCase() || 'UNAVAILABLE'} — ${report.partnerOutreach?.reason || 'unavailable'}`
    );
  }
} catch (e) {
  report.partnerOutreach = {
    status: 'error',
    reason: e instanceof Error ? e.message : String(e),
  };
  report.sources.partnerOutreach = 'error';
  report.notes.push(`Partner Outreach CRM fetch failed: ${report.partnerOutreach.reason}`);
}

fs.mkdirSync(outDir, { recursive: true });
// Filename must match America/New_York calendar day (stampEt). Using undefined `stamp`
// previously threw after a full GA4 fetch and left compose/run-weekday silently reusing
// the newest funnel-*.json on disk (stale ga4DataThrough).
const outPath = path.join(outDir, `funnel-${stampEt}.json`);
report.snapshotStale = false;
report.snapshotFreshness = {
  expectedThrough: ga4End,
  actualThrough: ga4End,
  fresh: true,
  stale: false,
  collectFailed: false,
  flag: null,
  note: null
};
fs.writeFileSync(outPath, JSON.stringify(report, null, 2));
console.log(
  JSON.stringify(
    {
      wrote: outPath,
      stampEt,
      ga4DataThrough: ga4End,
      sources: report.sources,
      reconciliationOk: recon.ok,
      notes: report.notes
    },
    null,
    2
  )
);
