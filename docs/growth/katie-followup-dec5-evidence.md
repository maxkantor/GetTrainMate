# Katie Treblas CRM follow-up automation — Dec 5, 2026

## Verdict

**STOP — no send.** Identical follow-up already **delivered** Dec 4 via CRM. Automation script added with duplicate guard; `--dry-run` blocks `--send`.

## Prospect

- ProspectId: `d655c376-10de-48e3-ad3e-ba5c84fa77a8`
- Email: `ktreblas@wrrfc.com`
- Org: Winter Pickleball League (WRRFC)
- Match count: **1** (via CRM queue recipient; `/prospects` list currently 500s Authorization check)

## Existing send (duplicate)

| Field | Value |
|-------|-------|
| QueueId | `f9d7c40c-b733-4999-bf26-19d709b236ea` |
| Status | `delivered` |
| Subject | `Re: Free practice-partner tool for your Winter Pickleball League players` |
| SES MessageId | `010001a242a2508f-d49eaabd-89bc-4bfe-859f-4dab612f740c-000000` |
| RFC MessageId | `<po_ec50fe26e17043a2@gettrainmate.com>` |
| InternalMessageId | `po_ec50fe26e17043a2` |
| SentAt | `2026-12-04T19:57:43.606Z` |

Body matches the permission-ask template (Dec 2 follow-up; no blurb/link).

## Scheduled rows (not sent; risk)

Auto-created after the Dec 4 send; same subject, still `scheduled`:

- FU#1 `02049b61-3cab-4590-a3de-9fb9a9ca4e2d` (created `2026-12-04T19:57:44.229Z`)
- FU#2 `d994bc1c-be5a-4360-a8b2-d723a37dbe3f` (created `2026-12-04T19:57:44.246Z`)

Recommend rejecting these so dispatch does not re-send similar copy.

## Preflight (pass)

- SSM `/gettrainmate/ses-from-email` = `admin@gettrainmate.com` v3
- Lambda `PARTNER_FROM_EMAIL` / `PARTNER_REPLY_TO_EMAIL` / `SES_FROM_EMAIL` = `admin@gettrainmate.com`
- Domain `gettrainmate.com` Verification SUCCESS; DKIM SUCCESS + signing enabled
- MX `10 inbound-smtp.us-east-1.amazonaws.com`; DMARC `v=DMARC1; p=none;`
- Receipt rules enabled for `admin@` and `partners@`
- Dec 5 inbound: DMARC → `partners@` S3 then forward Lambda → `maximkantor@gmail.com`
  - `partners/121t6s7h…` @ `2026-12-05T09:51:06Z` → forward MessageId `010001a2459d4fd8-…`
  - `partners/9nvol8gi…` @ `2026-12-05T10:59:59Z` → forward MessageId `010001a245dc5e38-…`

## Dry-run

```bash
node scripts/growth/send-crm-followup.mjs --email ktreblas@wrrfc.com --template katie-dec5 --dry-run
```

Result: `stopped: duplicate_already_sent` — rendered From/Reply-To `admin@gettrainmate.com`, To `ktreblas@wrrfc.com`, subject as above. **No `--send` executed.**

## Deploy

None. Script calls existing CRM Admin API (`drafts` → update queue → `approve-and-send`) already live with `admin@` env.
