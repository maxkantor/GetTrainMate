/**
 * SES send-raw-email using a prebuilt MIME buffer.
 * Do not use for partner outreach except via outreach.mjs send gates.
 */
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

const REGION = process.env.AWS_REGION || 'us-east-1';

function parseDestinationEmails(...fields) {
  const seen = new Set();
  const out = [];
  for (const field of fields) {
    for (const part of String(field || '').split(/[,;]/)) {
      const email = part.trim();
      if (!email) continue;
      const key = email.toLowerCase();
      if (seen.has(key)) continue;
      seen.add(key);
      out.push(email);
    }
  }
  return out;
}

export function sendRawMime({ fromEmail, raw, destinations }) {
  if (!fromEmail) throw new Error('fromEmail required');
  if (!raw) throw new Error('raw required');
  const tmpDir = fs.mkdtempSync(
    path.join(process.env.TEMP || process.env.TMPDIR || '/tmp', 'gtm-ses-raw-')
  );
  const jsonPath = path.join(tmpDir, 'raw-message.json');
  try {
    const b64 = Buffer.isBuffer(raw) ? raw.toString('base64') : Buffer.from(raw).toString('base64');
    fs.writeFileSync(jsonPath, JSON.stringify({ Data: b64 }), 'utf8');
    const fileUri = `file://${jsonPath.replace(/\\/g, '/')}`;
    const args = [
      'ses',
      'send-raw-email',
      '--region',
      REGION,
      // --from uniquely prefixes --from-arn and is treated as an identity ARN.
      '--source',
      fromEmail,
      '--cli-binary-format',
      'base64',
      '--raw-message',
      fileUri
    ];
    // Explicit Destinations so multi-inbox Admin To: lists are delivered.
    // AWS CLI list args must be: --destinations a@x b@y (NOT repeated --destinations flags).
    const dest = Array.isArray(destinations)
      ? destinations.filter(Boolean)
      : parseDestinationEmails(destinations);
    if (dest.length) {
      args.push('--destinations', ...dest);
    }
    const r = spawnSync('aws', args, { encoding: 'utf8' });
    if (r.status !== 0) {
      throw new Error((r.stderr || r.stdout || 'SES send-raw-email failed').slice(0, 500));
    }
    let messageId = null;
    try {
      messageId = JSON.parse(r.stdout || '{}').MessageId ?? null;
    } catch {
      /* ignore */
    }
    return { ok: true, messageId };
  } finally {
    try {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    } catch {
      /* ignore */
    }
  }
}

export async function sendRawSesEmail({
  fromName = 'GetTrainMate',
  fromEmail,
  to,
  bcc,
  replyTo = 'partners@gettrainmate.com',
  subject,
  text,
  html
}) {
  const { buildAdminMime } = await import('./lib/admin-email-mime.mjs');
  const destinations = parseDestinationEmails(to, bcc);
  const raw = await buildAdminMime({
    fromName,
    fromEmail,
    to,
    bcc,
    replyTo,
    subject,
    text,
    html: html || `<pre>${String(text || '').replace(/[<>&]/g, (c) => ({ '<': '&lt;', '>': '&gt;', '&': '&amp;' }[c]))}</pre>`
  });
  return { ...sendRawMime({ fromEmail, raw, destinations }), to, destinations };
}
