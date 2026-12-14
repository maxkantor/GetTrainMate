#!/usr/bin/env node
/**
 * Backup-runner probe: exit 0 always; stdout COMPLETE | OPEN | UNKNOWN.
 * COMPLETE = Admin email already sent today (America/New_York) via S3 day guard.
 * Used by GitHub Actions so the cloud backup no-ops when Cursor (or Windows) already finished.
 */
import { alreadyPublishedToday, easternIsoDate } from './lib/owned-social-catalog.mjs';
import { readAdminEmailDayMarker } from './lib/admin-email-day-guard.mjs';
import { readPublishedLog } from './lib/owned-social-log.mjs';

function main() {
  const isoDate = easternIsoDate(new Date());
  let emailSent = false;
  let socialDone = false;
  try {
    const r = readAdminEmailDayMarker({ isoDate });
    const m = r?.marker;
    emailSent = Boolean(m && (m.status === 'sent' || m.messageId));
  } catch (err) {
    process.stderr.write(`check-growth-day-complete: email marker error: ${err?.message || err}\n`);
    process.stdout.write('UNKNOWN\n');
    process.exit(0);
  }
  try {
    const log = readPublishedLog();
    socialDone = alreadyPublishedToday(log?.entries || [], isoDate);
  } catch {
    socialDone = false;
  }

  if (emailSent) {
    process.stdout.write(
      `COMPLETE emailSent=1 socialPublished=${socialDone ? 1 : 0} isoDate=${isoDate}\n`
    );
    process.exit(0);
  }
  process.stdout.write(
    `OPEN emailSent=0 socialPublished=${socialDone ? 1 : 0} isoDate=${isoDate}\n`
  );
  process.exit(0);
}

main();
