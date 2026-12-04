import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import {
  MOJIBAKE_MARKERS,
  TEMPLATE_VERSION,
  assertNoMojibake,
  buildPartnerMime,
  decodeQuotedPrintable,
  escapeHtml,
  messageFingerprint,
  renderPartnerCopy
} from '../lib/partner-email.mjs';
import {
  DAILY_SEND_LIMIT,
  assertCanSend,
  isScheduledAutomation,
  isSendEnabled,
  loadApprovals
} from '../lib/partner-outreach-auth.mjs';
import { fetchMetroDensity } from '../lib/crm-metro.mjs';
import { composeGrowthEmailBody } from '../lib/growth-report.mjs';
import { buildAdminMime } from '../lib/admin-email-mime.mjs';
import { resolveAdminFromEmail } from '../notify-admin-email.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.join(__dirname, '../../..');

function sampleCopy() {
  return renderPartnerCopy({
    organizationName: 'Example Pickleball Club',
    partnerUrl: 'https://gettrainmate.com/partners/atlanta/atl-example-pickleball',
    partnerCode: 'atl-example-pickleball',
    activity: 'pickleball'
  });
}

describe('partner email UTF-8 / MIME', () => {
  it('keeps brand-led copy without personal Max identity', async () => {
    const copy = sampleCopy();
    assert.match(copy.text, /GetTrainMate helps people connect/);
    assert.match(copy.subject, /Help Example Pickleball Club members find local training partners/);
    assert.doesNotMatch(copy.text, /I[\u2019']m Max|Founder, GetTrainMate|Partner code|partnership/i);
    assert.doesNotMatch(copy.html, /I[\u2019']m Max|Founder, GetTrainMate|Partner code/i);
    assert.match(copy.html, /Explore GetTrainMate/);
    assert.doesNotMatch(copy.text, /TRAIN-mode|not dating-first|Reply to this email/);
    assertNoMojibake(copy.html);
    for (const m of MOJIBAKE_MARKERS) assert.equal(copy.html.includes(m), false);

    const raw = (await buildPartnerMime({
      to: 'partners@example.test',
      replyTo: 'admin@gettrainmate.com',
      subject: copy.subject,
      text: copy.text,
      html: copy.html
    })).toString('utf8');

    assert.match(raw, /Content-Type:\s*text\/plain;\s*charset=UTF-8/i);
    assert.match(raw, /Content-Type:\s*text\/html;\s*charset=UTF-8/i);
    assert.match(raw, /Content-Transfer-Encoding:\s*quoted-printable/i);
    assert.match(raw, /^Reply-To:.*admin@gettrainmate.com/mi);
    assert.match(raw, /^From: GetTrainMate </mi);
    assert.match(raw, /\r\n/);
    assertNoMojibake(raw, 'raw');
    const decoded = decodeQuotedPrintable(raw);
    assert.match(decoded, /GetTrainMate helps people connect/);
    assert.doesNotMatch(decoded, /I[\u2019']m Max|Founder, GetTrainMate/);
    assert.doesNotMatch(decoded, /Weâ€™re|donâ€™t|Â/);
  });

  it('escapes HTML in organization fields', () => {
    const copy = renderPartnerCopy({
      organizationName: 'Club <script>alert(1)</script>',
      partnerUrl: 'https://gettrainmate.com/partners/atlanta/x',
      partnerCode: 'x',
      activity: 'pickleball'
    });
    assert.match(copy.html, /Club &lt;script&gt;/);
    assert.equal(copy.html.includes('<script>alert'), false);
    assert.equal(escapeHtml('<b>'), '&lt;b&gt;');
  });

  it('includes mobile-friendly markup', () => {
    const copy = sampleCopy();
    assert.match(copy.html, /max-width:600px/);
    assert.match(copy.html, /viewport/);
    assert.match(copy.html, /Explore GetTrainMate/);
    assert.doesNotMatch(copy.html, /fonts\.google|tracking\.gif|pixel/i);
  });
});

describe('partner outreach authorization', () => {
  const copy = sampleCopy();
  const intended = {
    to: 'partners@example.test',
    subject: copy.subject,
    text: copy.text,
    templateVersion: TEMPLATE_VERSION
  };

  function writeApprovals(dir, extra = {}) {
    const fp = messageFingerprint(intended);
    const file = path.join(dir, 'approvals.json');
    fs.writeFileSync(
      file,
      JSON.stringify({
        approvals: [
          {
            approvalId: 'appr-example-001',
            status: 'approved',
            recipient: 'partners@example.test',
            subject: copy.subject,
            templateVersion: TEMPLATE_VERSION,
            approvedAt: '2026-08-14T18:00:00.000Z',
            messageFingerprint: fp,
            ...extra
          }
        ]
      }),
      'utf8'
    );
    return file;
  }

  it('defaults send disabled and scheduled automation blocked', () => {
    assert.equal(isSendEnabled({}), false);
    assert.equal(isScheduledAutomation({ GROWTH_SCHEDULED_AUTOMATION: 'true' }, []), true);
    assert.equal(DAILY_SEND_LIMIT, 3);
  });

  it('preview never sends', () => {
    const r = spawnSync(process.execPath, [path.join(ROOT, 'scripts/growth/outreach.mjs'), 'preview'], {
      encoding: 'utf8',
      cwd: ROOT
    });
    assert.equal(r.status, 0);
    const out = JSON.parse(r.stdout);
    assert.equal(out.sent, false);
  });

  it('scheduled automation never sends', () => {
    const r = spawnSync(
      process.execPath,
      [path.join(ROOT, 'scripts/growth/outreach.mjs'), 'send', '--approval-id', 'x', '--send'],
      {
        encoding: 'utf8',
        cwd: ROOT,
        env: { ...process.env, GROWTH_SCHEDULED_AUTOMATION: 'true', PARTNER_OUTREACH_SEND_ENABLED: 'true' }
      }
    );
    assert.notEqual(r.status, 0);
    assert.match(r.stderr, /scheduled_automation_blocked/);
  });

  it('legacy send script is disabled', () => {
    const r = spawnSync(process.execPath, [path.join(ROOT, 'scripts/growth/send-atlanta-partner-outreach.mjs')], {
      encoding: 'utf8',
      cwd: ROOT
    });
    assert.equal(r.status, 2);
    assert.match(r.stderr, /partner_outreach_send_disabled/);
  });

  it('rejects missing send flag, missing approval, mismatched recipient/version, duplicates, and daily limit', () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'gtm-appr-'));
    const approvalsPath = writeApprovals(dir);
    const ledgerPath = path.join(dir, 'ledger.json');
    const env = { PARTNER_OUTREACH_SEND_ENABLED: 'true' };

    assert.equal(
      assertCanSend({ env, argv: [], approvalId: 'appr-example-001', sendFlag: false, approvalsPath, ledgerPath, intended }).code,
      'missing_send_flag'
    );
    assert.equal(
      assertCanSend({
        env: {},
        argv: [],
        approvalId: 'appr-example-001',
        sendFlag: true,
        approvalsPath,
        ledgerPath,
        intended
      }).code,
      'send_disabled'
    );
    assert.equal(
      assertCanSend({ env, argv: [], approvalId: null, sendFlag: true, approvalsPath, ledgerPath, intended }).code,
      'missing_approval_id'
    );
    assert.equal(
      assertCanSend({
        env,
        argv: [],
        approvalId: 'nope',
        sendFlag: true,
        approvalsPath,
        ledgerPath,
        intended
      }).code,
      'missing_authorization_record'
    );
    assert.equal(
      assertCanSend({
        env,
        argv: [],
        approvalId: 'appr-example-001',
        sendFlag: true,
        approvalsPath,
        ledgerPath,
        intended: { ...intended, to: 'other@example.test' }
      }).code,
      'mismatched_recipient'
    );
    assert.equal(
      assertCanSend({
        env,
        argv: [],
        approvalId: 'appr-example-001',
        sendFlag: true,
        approvalsPath,
        ledgerPath,
        intended: { ...intended, templateVersion: 'old' }
      }).code,
      'mismatched_message_version'
    );

    fs.writeFileSync(
      ledgerPath,
      JSON.stringify({
        sends: [
          {
            approvalId: 'appr-example-001',
            to: intended.to,
            fingerprint: messageFingerprint(intended),
            status: 'accepted',
            at: new Date().toISOString()
          }
        ]
      }),
      'utf8'
    );
    assert.equal(
      assertCanSend({ env, argv: [], approvalId: 'appr-example-001', sendFlag: true, approvalsPath, ledgerPath, intended }).code,
      'duplicate_send'
    );

    const dir2 = fs.mkdtempSync(path.join(os.tmpdir(), 'gtm-lim-'));
    const ap2 = writeApprovals(dir2);
    const led2 = path.join(dir2, 'ledger.json');
    const today = new Date().toISOString();
    fs.writeFileSync(
      led2,
      JSON.stringify({
        sends: [
          { approvalId: 'a', to: 'a@example.test', status: 'accepted', at: today },
          { approvalId: 'b', to: 'b@example.test', status: 'accepted', at: today },
          { approvalId: 'c', to: 'c@example.test', status: 'accepted', at: today }
        ]
      }),
      'utf8'
    );
    assert.equal(
      assertCanSend({ env, argv: [], approvalId: 'appr-example-001', sendFlag: true, approvalsPath: ap2, ledgerPath: led2, intended }).code,
      'daily_send_limit'
    );
  });

  it('rejects wildcard approvals', () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'gtm-wild-'));
    const file = path.join(dir, 'a.json');
    fs.writeFileSync(file, JSON.stringify({ approvals: [{ approvalId: 'x', approveAll: true }] }));
    assert.throws(() => loadApprovals(file));
  });
});

describe('admin growth email reply-to', () => {
  it('does not use Gmail on the Admin notify path', () => {
    const notify = fs.readFileSync(path.join(ROOT, 'scripts/growth/notify-admin-email.mjs'), 'utf8');
    const raw = fs.readFileSync(path.join(ROOT, 'scripts/growth/ses-send-raw.mjs'), 'utf8');
    assert.match(notify, /admin@gettrainmate\.com/);
    assert.doesNotMatch(notify, /gettrainmate@gmail\.com/);
    assert.match(raw, /admin@gettrainmate\.com/);
    assert.doesNotMatch(raw, /gettrainmate@gmail\.com/);
    assert.match(raw, /buildAdminMime/);
    assert.match(raw, /--source/);
    assert.doesNotMatch(raw, /'--from'/);
  });

  it('rewrites noreply/partners From to admin@', () => {
    assert.equal(resolveAdminFromEmail('noreply@gettrainmate.com'), 'admin@gettrainmate.com');
    assert.equal(resolveAdminFromEmail('partners@gettrainmate.com'), 'admin@gettrainmate.com');
    assert.equal(resolveAdminFromEmail('hello@gettrainmate.com'), 'hello@gettrainmate.com');
    assert.equal(resolveAdminFromEmail('owner@gmail.com'), 'owner@gmail.com');
    assert.equal(resolveAdminFromEmail(''), 'admin@gettrainmate.com');
  });

  it('allows a Gmail Admin To and From while forbidding noreply', async () => {
    const raw = (
      await buildAdminMime({
        fromEmail: 'owner@gmail.com',
        to: 'gettrainmate@gmail.com',
        replyTo: 'admin@gettrainmate.com',
        subject: 'GetTrainMate Growth',
        text: 'Required owner approval: YES',
        html: '<p>Required owner approval: YES</p>'
      })
    ).toString('utf8');
    assert.match(raw, /From: GetTrainMate Growth <owner@gmail.com>/);
    assert.match(raw, /To: gettrainmate@gmail.com/);
    assert.match(raw, /Reply-To: admin@gettrainmate.com/);
    await assert.rejects(
      () =>
        buildAdminMime({
          fromEmail: 'noreply@gettrainmate.com',
          to: 'gettrainmate@gmail.com',
          replyTo: 'admin@gettrainmate.com',
          subject: 'x',
          text: 'x',
          html: '<p>x</p>'
        }),
      /must not use noreply/
    );
  });
});

describe('metro configuration', () => {
  it('returns controlled 503-style payload when token is missing', async () => {
    const prev = process.env.GROWTH_METRO_READ_TOKEN;
    const admin = process.env.GROWTH_CRM_ADMIN_TOKEN;
    delete process.env.GROWTH_METRO_READ_TOKEN;
    delete process.env.GROWTH_CRM_ADMIN_TOKEN;
    delete process.env.GROWTH_CRM_ADMIN_EMAIL;
    delete process.env.GROWTH_CRM_ADMIN_PASSWORD;
    const metro = await fetchMetroDensity();
    assert.equal(metro.status, 'unavailable');
    assert.equal(metro.cause, 'GROWTH_METRO_READ_TOKEN is not configured');
    assert.equal(metro.httpStatus, 503);
    assert.equal(metro.customerDataExposed, false);
    if (prev) process.env.GROWTH_METRO_READ_TOKEN = prev;
    if (admin) process.env.GROWTH_CRM_ADMIN_TOKEN = admin;
  });
});

describe('growth report experiments and technical details', () => {
  it('shows EXP-001 and EXP-002 dates and owner actions without duplicated notes', () => {
    const { text, html } = composeGrowthEmailBody({
      snapshot: {
        sources: { ga4: 'ok', stripe: 'ok', adminCrm: 'unavailable' },
        scoreboard: {
          '7d': {
            landings: { value: 3, available: true, unit: 'events' },
            completed_signups: { value: 0, available: true, unit: 'users' },
            completed_profiles: { value: 0, available: true, unit: 'users' },
            discover_users: { value: 0, available: true, unit: 'users' },
            connections_sent: { value: 0, available: true, unit: 'events' },
            matches_created: { value: 0, available: true, unit: 'events' },
            first_messages: { value: 0, available: true, unit: 'events' },
            live_payments: { value: 0, available: true, unit: 'payments' },
            unattributed_live_payments: { value: 2, available: true, unit: 'payments' },
            unique_paying_customers: { value: 0, available: true, unit: 'customers' },
            revenue: { value: 0, available: true, unit: 'usd' }
          },
          '30d': {
            landings: { value: 16, available: true, unit: 'events' },
            completed_signups: { value: 1, available: true, unit: 'users' },
            completed_profiles: { value: 1, available: true, unit: 'users' },
            discover_users: { value: 0, available: true, unit: 'users' },
            connections_sent: { value: 2, available: true, unit: 'events' },
            matches_created: { value: 0, available: true, unit: 'events' },
            first_messages: { value: 0, available: true, unit: 'events' },
            live_payments: { value: 0, available: true, unit: 'payments' },
            unattributed_live_payments: { value: 1, available: true, unit: 'payments' },
            unique_paying_customers: { value: 0, available: true, unit: 'customers' },
            revenue: { value: 0, available: true, unit: 'usd' }
          }
        },
        reconciliation: { ok: true, warnings: [] },
        marketplaceDensity: {
          status: 'unavailable',
          cause: 'GROWTH_METRO_READ_TOKEN is not configured',
          httpStatus: 503,
          errorCode: 'metro_token_unconfigured',
          customerDataExposed: false
        },
        experimentAttribution: {
          '30d': {
            path: '/atlanta-training-partners',
            landings: { value: 2, available: true },
            signup_starts: { value: 0, available: true },
            completed_signups: { value: 0, available: true },
            attributed_paid_conversions: { available: false, label: 'Unknown' },
            evaluationDate: '2026-08-16'
          }
        },
        partnerOutreach: {
          status: 'ok',
          partnerPagesCreated: 10,
          inviteCodesCreated: 10,
          draftsPrepared: 9,
          recipientsApproved: 0,
          emailsSent: 5,
          emailsSentToday: 2,
          delivered: 'Unknown',
          partnerResponses: 0,
          partnerAttributedVisits: 'Unavailable',
          partnerAttributedSignups: 0,
          customersAcquired: 0,
          revenueAttributedCents: 0,
          ownerAction: 'Partner acquisition automation is operating normally. No owner action required.',
          ownerActions: [
            {
              id: 'none',
              text: 'Partner acquisition automation is operating normally. No owner action required.',
            },
          ],
          approvalsAdminUrl: 'https://gettrainmate.com/admin/partner-outreach',
          settings: { outreachMode: 'automatic', pauseAllOutreach: false, sendEnabled: true, automaticSending: true, sendQualifiedAutomatically: true, dryRun: false, sentToday: 2 },
          northStars: { customersAcquired: 0, activeUsersAcquired: 0, revenueAttributedCents: 0, referralSignups: 0 },
          autoEligible: 9,
          humanReview: 0,
          awaitingApproval: 0,
          funnel: {
            discovered: 10,
            qualified: 8,
            contactNeeded: 2,
            drafts: 9,
            autoEligible: 9,
            humanReview: 0,
            awaitingApproval: 0,
            approved: 9,
            scheduled: 0,
            sent: 0,
            contacted: 0,
            replied: 0,
            interested: 0,
            partners: 0
          },
          discovery: { verifiedPublicContacts: 5, draftsGenerated: 9 }
        }
      },
      health: { ok: true, checks: [{ name: 'homepage', ok: true }] },
      experiments: [
        {
          idLine: '2026-08-12 - EXP-001 Atlanta training partners landing page',
          status: 'active',
          evalDate: '2026-08-16',
          funnelStage: 'acquisition / SEO',
          commit: '4c8612a',
          amplify: 'jobs 460-462 SUCCEED'
        },
        {
          idLine: '2026-08-13 - EXP-002 Atlanta partner invite landings',
          status: 'active',
          evalDate: '2026-08-27',
          funnelStage: 'partner acquisition infrastructure',
          commit: '8b67f80'
        }
      ],
      notes: 'short note',
      generatedAt: new Date('2026-08-14T16:00:00Z')
    });

    assert.match(text, /EXP-001 — Atlanta training-partners landing page/);
    assert.match(text, /EXP-002 — Partner Outreach/);
    assert.match(text, /Partner funnel \(live CRM/);
    assert.match(text, /OWNER ACTION:/);
    assert.match(text, /Original evaluation date: Sunday, August 16, 2026 \(2026-08-16\)/);
    assert.match(text, /Actual evaluation date: Monday, August 17, 2026 \(2026-08-17\)/);
    assert.match(text, /Decision: KEEP \(treatment unchanged\)/);
    assert.match(text, /Thursday, August 27, 2026/);
    assert.match(text, /Sunday, August 16, 2026/);
    assert.match(text, /Existing customers: 0/);
    assert.match(text, /Owner action required/);
    assert.match(text, /Configure the metro read token/);
    assert.match(text, /metadata gtm_source=gettrainmate|Attribution rules: metadata|Stripe attribution metadata/);
    assert.match(text, /Metro CRM: Unavailable/);
    assert.match(text, /Cause: GROWTH_METRO_READ_TOKEN is not configured/);
    assert.match(text, /HTTP status: 503 Configuration unavailable/);
    assert.match(text, /Customer data exposed: No/);
    assert.match(text, /auto_eligible=9|drafts=9/);
    assert.match(text, /Partner acquisition automation is operating normally/);
    assert.match(text, /Unattributed payment: 1 — UNKNOWN/);
    assert.match(html, /EXP-001 — Atlanta training-partners landing page/);
    assert.match(html, /Customer Acquisition CRM/);
    assert.match(html, /EXP-002/);
    assert.doesNotMatch(html, /OPEN APPROVALS/);
    assert.doesNotMatch(text, /Truth rule: Only GetTrainMate-attributed Stripe payments count as revenue[\s\S]*Truth rule:/);
    assert.doesNotMatch(html, /Never include credentials[\s\S]*Never include credentials/);
    // When FB/IG published in fixture, do not demand Meta credential repair
    assert.doesNotMatch(text, /If Facebook\/Instagram Published=NO/);
    assert.match(text, /\$0\.00/);
    assert.doesNotMatch(text, /\$19\.99/);
    assert.match(text, /1\) GETTRAINMATE — TODAY/);
    assert.match(text, /6\) DECISION/);
    assert.match(text, /What was actually distributed:/);
    assert.match(text, /Newly attributed external customers: 0/);
    assert.match(text, /New customers acquired by the current run: 0/);
    assert.match(text, /Required owner approval:/);
    assert.match(text, /EXP-001 KEEP/);
    assert.match(text, /facebook\.com\/gettrainmate/);
    assert.match(html, /<h2[^>]*>Decision<\/h2>/);
    assert.match(html, /New customers acquired by the current run|Customers this run/);
    assert.match(html, /GetTrainMate — Customer Acquisition Report/);
    assert.match(html, /America\/New_York/);
    assert.doesNotMatch(text, /APPROVED IG-2026-08-17/);
    assert.doesNotMatch(html, /Looking for a consistent training partner in Atlanta/);
  });

  it('parses JSON notes into the acquisition lead and does not dump raw JSON', () => {
    const { text, html } = composeGrowthEmailBody({
      snapshot: {
        sources: { ga4: 'ok', stripe: 'ok' },
        scoreboard: { '7d': {}, '30d': { unique_paying_customers: { value: 0, available: true } } },
        reconciliation: { ok: true, warnings: [] }
      },
      health: { ok: true, checks: [] },
      experiments: [],
      notes: JSON.stringify({
        distributionExecuted: 'none - test override',
        audienceChannel: 'Instagram @gettrainmate test',
        attributedVisits: '0',
        activations: '0',
        checkoutStarts: '0',
        newlyAttributedExternalCustomers: '0',
        verifiedRevenue: '$0.00',
        requiredOwnerApproval: 'YES - test blocking',
        existingCustomers: '0',
        customersObservedInWindow: '0',
        customersCausallyAttributedToExperiment: '0',
        newCustomersAcquiredByThisRun: '0'
      }),
      generatedAt: new Date('2026-08-17T16:00:00Z')
    });
    assert.match(text, /What was actually distributed: none - test override/);
    assert.match(text, /Audience\/channel: Instagram @gettrainmate test/);
    assert.match(text, /Required owner approval: YES - test blocking/);
    assert.doesNotMatch(text, /Agent notes \(sanitized\): \{/);
    assert.match(html, /none - test override/);
  });
});
