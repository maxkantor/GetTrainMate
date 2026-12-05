#!/usr/bin/env node
/**
 * One-off CRM partner-outreach follow-up send (same path as the Admin dashboard).
 *
 * Default is dry-run. Pass --send to approve-and-send once.
 * Duplicate guard: if the same subject + body was already sent/delivered to the
 * recipient on/after --since (default 2026-12-04), refuse to send.
 *
 * Usage:
 *   node scripts/growth/send-crm-followup.mjs --email ktreblas@wrrfc.com --template katie-dec5
 *   node scripts/growth/send-crm-followup.mjs --email ktreblas@wrrfc.com --template katie-dec5 --send
 *   node scripts/growth/send-crm-followup.mjs --email a@b.com --subject "..." --body-file ./body.txt --dry-run
 */
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { loadSsmSecretsIntoEnv, readSsmParameterDetailed } from './load-ssm-secrets-into-env.mjs';

function readSsm(name, secure) {
  const got = readSsmParameterDetailed(name, secure);
  return got.ok ? got.value : null;
}

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const REGION = process.env.AWS_REGION || 'us-east-1';
const API = (
  process.env.GROWTH_CRM_API_BASE_URL ||
  process.env.GTM_API_BASE_URL ||
  'https://goskwzjzjg.execute-api.us-east-1.amazonaws.com'
).replace(/\/$/, '');

const ADMIN_FROM = 'admin@gettrainmate.com';
const DEFAULT_SINCE = '2026-12-04T00:00:00.000Z';

/** Named templates for repeatable one-offs. */
export const TEMPLATES = {
  'katie-dec5': {
    subject: 'Re: Free practice-partner tool for your Winter Pickleball League players',
    bodyText:
      "Hi Katie — quick follow-up on my note from Dec 2, before Wednesday's session. Hope league night one went well. Happy to send the one-paragraph blurb + link for your league players to arrange practice between Wednesdays, if useful.\n\nBest regards,\nMax Kantor\nGetTrainMate",
  },
};

export function normalizeEmail(value) {
  return String(value || '')
    .trim()
    .toLowerCase();
}

export function normalizeBody(text) {
  return String(text || '')
    .replace(/\r\n/g, '\n')
    .replace(/\u2014/g, '-') // em dash → hyphen (CRM may normalize)
    .replace(/\u2013/g, '-')
    .replace(/\s+/g, ' ')
    .trim()
    .toLowerCase();
}

export function bodiesMatch(a, b) {
  const na = normalizeBody(a);
  const nb = normalizeBody(b);
  if (!na || !nb) return false;
  if (na === nb) return true;
  // Allow CRM auto-follow-up wrappers that embed the original body.
  return na.includes(nb) || nb.includes(na);
}

export function isSentStatus(status) {
  const s = String(status || '').toLowerCase();
  return s === 'sent' || s === 'delivered' || s === 'sending';
}

/**
 * Find duplicate send of the same follow-up on/after sinceIso.
 */
export function findDuplicateSend(queueItems, { email, subject, bodyText, sinceIso = DEFAULT_SINCE }) {
  const wantEmail = normalizeEmail(email);
  const wantSubject = String(subject || '').trim();
  const sinceMs = Date.parse(sinceIso);
  const hits = [];
  for (const item of queueItems || []) {
    const recipient = normalizeEmail(item.recipient ?? item.Recipient);
    if (recipient !== wantEmail) continue;
    const itemSubject = String(item.subject ?? item.Subject ?? '').trim();
    if (itemSubject !== wantSubject) continue;
    const itemBody = item.bodyText ?? item.BodyText ?? '';
    if (!bodiesMatch(itemBody, bodyText)) continue;
    const status = item.status ?? item.Status ?? '';
    if (!isSentStatus(status)) continue;
    const sentAt = item.sentAt ?? item.SentAt ?? item.createdAt ?? item.CreatedAt ?? '';
    const sentMs = Date.parse(sentAt);
    if (!Number.isFinite(sentMs) || sentMs < sinceMs) continue;
    hits.push({
      queueId: item.queueId ?? item.QueueId,
      prospectId: item.prospectId ?? item.ProspectId,
      status,
      subject: itemSubject,
      sesMessageId: item.sesMessageId ?? item.SesMessageId ?? null,
      rfcMessageId: item.rfcMessageId ?? item.RfcMessageId ?? null,
      internalMessageId: item.internalMessageId ?? item.InternalMessageId ?? null,
      sentAt,
    });
  }
  return hits;
}

function parseArgs(argv) {
  const out = {
    email: null,
    subject: null,
    bodyText: null,
    bodyFile: null,
    template: null,
    since: DEFAULT_SINCE,
    send: false,
    dryRun: true,
    confirmOverride: true,
  };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === '--email') out.email = argv[++i];
    else if (a === '--subject') out.subject = argv[++i];
    else if (a === '--body') out.bodyText = argv[++i];
    else if (a === '--body-file') out.bodyFile = argv[++i];
    else if (a === '--template') out.template = argv[++i];
    else if (a === '--since') out.since = argv[++i];
    else if (a === '--send') {
      out.send = true;
      out.dryRun = false;
    } else if (a === '--dry-run') {
      out.dryRun = true;
      out.send = false;
    } else if (a === '--no-confirm-override') out.confirmOverride = false;
  }
  return out;
}

function resolveCopy(args) {
  if (args.template) {
    const t = TEMPLATES[args.template];
    if (!t) throw new Error(`Unknown --template ${args.template}. Known: ${Object.keys(TEMPLATES).join(', ')}`);
    return { subject: args.subject || t.subject, bodyText: args.bodyText || t.bodyText };
  }
  let bodyText = args.bodyText;
  if (args.bodyFile) {
    bodyText = fs.readFileSync(path.resolve(args.bodyFile), 'utf8');
  }
  if (!args.subject || !bodyText) {
    throw new Error('Provide --template NAME, or both --subject and --body/--body-file');
  }
  return { subject: args.subject, bodyText };
}

function awsJson(args) {
  const r = spawnSync('aws', [...args, '--region', REGION, '--output', 'json'], {
    encoding: 'utf8',
    maxBuffer: 8 * 1024 * 1024,
  });
  if (r.status !== 0) {
    throw new Error(`aws ${args[0]} failed: ${(r.stderr || r.stdout || '').slice(0, 300)}`);
  }
  return JSON.parse(r.stdout || 'null');
}

export function runRoutePreflight() {
  const ssm = awsJson(['ssm', 'get-parameter', '--name', '/gettrainmate/ses-from-email']);
  const sesFrom = ssm?.Parameter?.Value?.trim() || '';
  const lambda = awsJson([
    'lambda',
    'get-function-configuration',
    '--function-name',
    'GetTrainMateStack-ApiFunctionCE271BD4-nktpjXfuOe0u',
    '--query',
    'Environment.Variables',
  ]);
  const identity = awsJson([
    'sesv2',
    'get-email-identity',
    '--email-identity',
    'gettrainmate.com',
    '--query',
    '{VerificationStatus:VerificationStatus,DkimStatus:DkimAttributes.Status,SigningEnabled:DkimAttributes.SigningEnabled}',
  ]);
  const mx = awsJson([
    'route53',
    'list-resource-record-sets',
    '--hosted-zone-id',
    'Z08866133PJDU82LGQ9B3',
    '--query',
    "ResourceRecordSets[?Type=='MX' || Name=='_dmarc.gettrainmate.com.']",
  ]);
  const rules = awsJson([
    'ses',
    'describe-active-receipt-rule-set',
    '--query',
    "Rules[?contains(Name, 'gettrainmate')].{Name:Name,Recipients:Recipients,Enabled:Enabled}",
  ]);

  const partnerFrom = (lambda?.PARTNER_FROM_EMAIL || '').trim() || ADMIN_FROM;
  const partnerReply = (lambda?.PARTNER_REPLY_TO_EMAIL || '').trim() || partnerFrom;
  const lambdaSesFrom = (lambda?.SES_FROM_EMAIL || '').trim();

  const mxOk = (mx || []).some(
    (r) =>
      r.Type === 'MX' &&
      (r.ResourceRecords || []).some((rr) => /inbound-smtp\.us-east-1\.amazonaws\.com/i.test(rr.Value || '')),
  );
  const dmarcOk = (mx || []).some(
    (r) => r.Name === '_dmarc.gettrainmate.com.' && (r.ResourceRecords || []).some((rr) => /v=DMARC1/i.test(rr.Value || '')),
  );
  const adminRule = (rules || []).some(
    (r) => r.Enabled && (r.Recipients || []).some((x) => /admin@gettrainmate\.com/i.test(x)),
  );
  const partnersRule = (rules || []).some(
    (r) => r.Enabled && (r.Recipients || []).some((x) => /partners@gettrainmate\.com/i.test(x)),
  );

  const checks = {
    ssmFrom: sesFrom,
    ssmFromOk: sesFrom.toLowerCase() === ADMIN_FROM,
    partnerFrom,
    partnerReply,
    partnerFromOk: partnerFrom.toLowerCase() === ADMIN_FROM,
    partnerReplyOk: partnerReply.toLowerCase() === ADMIN_FROM,
    lambdaSesFrom,
    domainVerification: identity?.VerificationStatus,
    dkimStatus: identity?.DkimStatus,
    dkimSigningEnabled: identity?.SigningEnabled === true,
    mxOk,
    dmarcOk,
    adminRule,
    partnersRule,
  };
  const ok =
    checks.ssmFromOk &&
    checks.partnerFromOk &&
    checks.partnerReplyOk &&
    checks.domainVerification === 'SUCCESS' &&
    checks.dkimStatus === 'SUCCESS' &&
    checks.dkimSigningEnabled &&
    checks.mxOk &&
    checks.dmarcOk &&
    checks.adminRule &&
    checks.partnersRule;
  return { ok, checks, from: ADMIN_FROM, replyTo: ADMIN_FROM };
}

/**
 * Admin portal password token (X-Admin-Token). Prefer `token` over Cognito `sessionToken`
 * — matches approve-partner-queue.mjs / working dashboard login.
 */
async function tryLogin(email, password) {
  const res = await fetch(`${API}/api/admin/login`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
    body: JSON.stringify({ email, password }),
  });
  if (!res.ok) return null;
  const body = await res.json();
  return body?.token || body?.Token || body?.sessionToken || null;
}

async function adminToken() {
  const direct = process.env.GROWTH_CRM_ADMIN_TOKEN?.trim();
  if (direct) return direct;
  const email =
    process.env.GROWTH_CRM_ADMIN_EMAIL?.trim() ||
    readSsm('/gettrainmate/growth/crm-admin-email', false) ||
    '';
  if (!email) throw new Error('Set GROWTH_CRM_ADMIN_EMAIL (or SSM /gettrainmate/growth/crm-admin-email)');

  // Prefer Admin portal password (proven for partner-outreach). Growth-scoped CRM
  // password may exist but fail Authorization on some endpoints.
  const candidates = [
    readSsm('/gettrainmate/admin/password', true),
    process.env.GROWTH_CRM_ADMIN_PASSWORD,
    readSsm('/gettrainmate/growth/crm-admin-password', true),
  ].filter((p) => p != null && String(p) !== '');

  const tried = new Set();
  for (const password of candidates) {
    if (tried.has(password)) continue;
    tried.add(password);
    const token = await tryLogin(email, password);
    if (token) return token;
  }
  throw new Error('Admin CRM login failed for all password candidates');
}

async function api(token, path, { method = 'GET', body } = {}) {
  const res = await fetch(`${API}${path}`, {
    method,
    headers: {
      Accept: 'application/json',
      'Content-Type': 'application/json',
      'X-Admin-Token': token,
    },
    body: body != null ? JSON.stringify(body) : undefined,
  });
  const text = await res.text();
  let json;
  try {
    json = text ? JSON.parse(text) : null;
  } catch {
    json = { raw: text.slice(0, 400) };
  }
  if (!res.ok) {
    throw new Error(`${method} ${path} → ${res.status}: ${text.slice(0, 300)}`);
  }
  return json;
}

function pick(obj, ...keys) {
  for (const k of keys) {
    if (obj?.[k] != null && String(obj[k]) !== '') return obj[k];
  }
  return null;
}

export async function main(argv = process.argv.slice(2)) {
  const args = parseArgs(argv);
  if (!args.email) throw new Error('--email is required');
  const copy = resolveCopy(args);
  const email = normalizeEmail(args.email);

  loadSsmSecretsIntoEnv();
  const preflight = runRoutePreflight();
  if (!preflight.ok) {
    return {
      ok: false,
      stopped: true,
      reason: 'preflight_failed',
      preflight,
    };
  }

  let token;
  try {
    token = await adminToken();
  } catch (e) {
    return {
      ok: false,
      stopped: true,
      reason: 'crm_auth_failed',
      detail: e instanceof Error ? e.message : String(e),
    };
  }

  // Prefer queue (recipient) over /prospects list — the list endpoint can 500
  // "Authorization check failed" while queue/detail still work for the same token.
  const queue = await api(token, '/api/admin/partner-outreach/queue');
  const queueItems = Array.isArray(queue) ? queue : [];
  const recipientRows = queueItems.filter(
    (q) => normalizeEmail(pick(q, 'recipient', 'Recipient')) === email,
  );
  const prospectIds = [
    ...new Set(
      recipientRows
        .map((q) => pick(q, 'prospectId', 'ProspectId'))
        .filter(Boolean)
        .map(String),
    ),
  ];
  if (prospectIds.length === 0) {
    return { ok: false, stopped: true, reason: 'prospect_not_found', email };
  }
  if (prospectIds.length > 1) {
    return {
      ok: false,
      stopped: true,
      reason: 'prospect_ambiguous',
      email,
      matches: prospectIds.map((id) => ({ prospectId: id })),
    };
  }
  const prospectId = prospectIds[0];
  let prospect = {
    prospectId,
    email,
    organizationName: pick(recipientRows[0], 'organizationName', 'OrganizationName'),
    campaignId: pick(recipientRows[0], 'campaignId', 'CampaignId') || '',
  };
  try {
    const detail = await api(
      token,
      `/api/admin/partner-outreach/prospects/${encodeURIComponent(prospectId)}/detail`,
    );
    const p = detail?.prospect || detail?.Prospect || detail;
    if (p) {
      prospect = {
        ...prospect,
        email: normalizeEmail(pick(p, 'email', 'Email')) || email,
        organizationName: pick(p, 'organizationName', 'OrganizationName') || prospect.organizationName,
        campaignId: pick(p, 'campaignId', 'CampaignId') || prospect.campaignId,
        partnerCode: pick(p, 'partnerCode', 'PartnerCode'),
        landingUrl: pick(p, 'landingUrl', 'LandingUrl'),
        status: pick(p, 'status', 'Status'),
      };
    }
  } catch {
    /* detail optional when queue already identifies a single prospect */
  }
  if (prospect.email && prospect.email !== email) {
    return {
      ok: false,
      stopped: true,
      reason: 'prospect_email_mismatch',
      email,
      prospect,
    };
  }
  const campaignId = prospect.campaignId || '';

  const duplicates = findDuplicateSend(queueItems, {
    email,
    subject: copy.subject,
    bodyText: copy.bodyText,
    sinceIso: args.since,
  });
  const scheduledSame = queueItems.filter((q) => {
    const recipient = normalizeEmail(pick(q, 'recipient', 'Recipient'));
    const subject = String(pick(q, 'subject', 'Subject') || '').trim();
    const status = String(pick(q, 'status', 'Status') || '').toLowerCase();
    return (
      recipient === email &&
      subject === copy.subject &&
      ['scheduled', 'draft', 'approved', 'queued'].includes(status)
    );
  });

  const render = {
    from: preflight.from,
    replyTo: preflight.replyTo,
    to: email,
    subject: copy.subject,
    bodyText: copy.bodyText,
    prospectId,
    organizationName: prospect.organizationName,
    campaignId,
    prospectStatus: prospect.status || null,
  };

  if (duplicates.length > 0) {
    return {
      ok: false,
      stopped: true,
      reason: 'duplicate_already_sent',
      dryRun: true,
      preflight,
      render,
      existingSends: duplicates,
      scheduledSameSubject: scheduledSame.map((q) => ({
        queueId: pick(q, 'queueId', 'QueueId'),
        status: pick(q, 'status', 'Status'),
        followUpNumber: pick(q, 'followUpNumber', 'FollowUpNumber'),
        createdAt: pick(q, 'createdAt', 'CreatedAt'),
      })),
      note: 'Send blocked: identical follow-up already sent after --since. No CRM send executed.',
    };
  }

  if (args.dryRun || !args.send) {
    return {
      ok: true,
      dryRun: true,
      preflight,
      render,
      scheduledSameSubject: scheduledSame.map((q) => ({
        queueId: pick(q, 'queueId', 'QueueId'),
        status: pick(q, 'status', 'Status'),
        followUpNumber: pick(q, 'followUpNumber', 'FollowUpNumber'),
      })),
      note: 'Dry-run only. Re-run with --send to create draft + approve-and-send via CRM.',
    };
  }

  // Ensure partner landing fields exist (CRM draft requires them).
  const partnerCode = pick(prospect, 'partnerCode', 'PartnerCode');
  const landingUrl = pick(prospect, 'landingUrl', 'LandingUrl');
  if (!partnerCode || !landingUrl) {
    const slug = `atl-${email.split('@')[0].replace(/[^a-z0-9]+/gi, '-').slice(0, 32)}`;
    await api(token, `/api/admin/partner-outreach/prospects/${encodeURIComponent(prospectId)}`, {
      method: 'PUT',
      body: {
        PartnerCode: partnerCode || slug,
        LandingUrl: landingUrl || `https://gettrainmate.com/partners/us/atlanta/${partnerCode || slug}`,
      },
    });
  }

  const draft = await api(token, '/api/admin/partner-outreach/drafts', {
    method: 'POST',
    body: { ProspectId: prospectId, CampaignId: campaignId },
  });
  const queueId = pick(draft, 'queueId', 'QueueId');
  if (!queueId) throw new Error('Draft created but no queueId returned');

  const bodyHtml = `<p>${String(copy.bodyText).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/\n/g, '<br>')}</p>`;
  await api(token, `/api/admin/partner-outreach/queue/${encodeURIComponent(queueId)}`, {
    method: 'PUT',
    body: { subject: copy.subject, bodyText: copy.bodyText, bodyHtml },
  });

  const sent = await api(token, `/api/admin/partner-outreach/queue/${encodeURIComponent(queueId)}/approve-and-send`, {
    method: 'POST',
    body: { confirm: true, confirmOverride: Boolean(args.confirmOverride) },
  });

  return {
    ok: true,
    dryRun: false,
    preflight,
    render,
    send: {
      queueId,
      prospectId,
      sent: Boolean(sent?.sent ?? sent?.Sent),
      status: sent?.status ?? sent?.Status ?? null,
      sesMessageId: sent?.sesMessageId ?? sent?.SesMessageId ?? null,
      rfcMessageId: sent?.rfcMessageId ?? sent?.RfcMessageId ?? null,
      internalMessageId: sent?.internalMessageId ?? sent?.InternalMessageId ?? null,
      sentAt: sent?.sentAt ?? sent?.SentAt ?? null,
      raw: sent,
    },
  };
}

const isMain =
  process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url;

if (isMain) {
  main()
    .then((result) => {
      console.log(JSON.stringify(result, null, 2));
      if (!result.ok || result.stopped) process.exitCode = 2;
    })
    .catch((err) => {
      console.error(err instanceof Error ? err.message : String(err));
      process.exitCode = 1;
    });
}
