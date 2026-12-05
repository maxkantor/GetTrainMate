import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import {
  bodiesMatch,
  findDuplicateSend,
  isSentStatus,
  normalizeBody,
  TEMPLATES,
} from '../send-crm-followup.mjs';

describe('send-crm-followup duplicate guard', () => {
  const template = TEMPLATES['katie-dec5'];

  it('normalizes em dash variants for body match', () => {
    assert.equal(
      bodiesMatch(template.bodyText, template.bodyText.replace(/\u2014/g, '-')),
      true,
    );
    assert.ok(normalizeBody(template.bodyText).includes('quick follow-up'));
  });

  it('detects delivered Dec 4 Katie follow-up as duplicate', () => {
    const hits = findDuplicateSend(
      [
        {
          QueueId: 'f9d7c40c-b733-4999-bf26-19d709b236ea',
          ProspectId: 'd655c376-10de-48e3-ad3e-ba5c84fa77a8',
          Recipient: 'ktreblas@wrrfc.com',
          Status: 'delivered',
          Subject: template.subject,
          BodyText: template.bodyText.replace(/\u2014/g, '-'),
          SesMessageId: '010001a242a2508f-d49eaabd-89bc-4bfe-859f-4dab612f740c-000000',
          SentAt: '2026-12-04T19:57:43.606Z',
        },
        {
          QueueId: 'sched-1',
          Recipient: 'ktreblas@wrrfc.com',
          Status: 'scheduled',
          Subject: template.subject,
          BodyText: template.bodyText,
          SentAt: null,
          CreatedAt: '2026-12-04T19:57:44.229Z',
        },
      ],
      {
        email: 'ktreblas@wrrfc.com',
        subject: template.subject,
        bodyText: template.bodyText,
        sinceIso: '2026-12-04T00:00:00.000Z',
      },
    );
    assert.equal(hits.length, 1);
    assert.equal(hits[0].queueId, 'f9d7c40c-b733-4999-bf26-19d709b236ea');
    assert.equal(hits[0].sesMessageId, '010001a242a2508f-d49eaabd-89bc-4bfe-859f-4dab612f740c-000000');
  });

  it('does not treat scheduled-only rows as duplicates', () => {
    const hits = findDuplicateSend(
      [
        {
          QueueId: 'sched-1',
          Recipient: 'ktreblas@wrrfc.com',
          Status: 'scheduled',
          Subject: template.subject,
          BodyText: template.bodyText,
          CreatedAt: '2026-12-04T19:57:44.229Z',
        },
      ],
      {
        email: 'ktreblas@wrrfc.com',
        subject: template.subject,
        bodyText: template.bodyText,
      },
    );
    assert.equal(hits.length, 0);
    assert.equal(isSentStatus('scheduled'), false);
    assert.equal(isSentStatus('delivered'), true);
  });
});
