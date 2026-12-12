# Signup headline correction — Dec 12, 2026

## Verdict

**Do not count** the Dec 12 growth report’s “External Signups 1” (Dec 11, 2026, 10:28 AM ET, direct, desktop). It was implementer QA, not a real external user.

## Evidence (DynamoDB `gettrainmate-analytics`)

| EventId | Timestamp (UTC) | ET | `traffic_type` (as emitted) | SessionId |
|---------|-----------------|----|-----------------------------|-----------|
| `223ecb15-09f1-4ae5-8962-d88c2bd3a674` | `2026-12-11T15:28:21.036Z` | Dec 11, 10:28 AM | `external` | `0c0742a7-2357-45e0-a96a-732213339fc8` |
| `9804534f-b805-4519-82c2-20471cb46795` | `2026-12-11T15:29:16.970Z` | Dec 11, 10:29 AM | `test` | `0c0742a7-2357-45e0-a96a-732213339fc8` |

Same browser session as Amplify Job **739** live verification (`41e3c2a`, verified 10:28–10:32 ET). Cursor report: non-flagged `qa+pwcheck20261211@gettrainmate.com` during T1–T4, then flagged T5 `signup-proof-20261211@mailinator.com`. Both Cognito users deleted afterward. Analytics events intentionally store **no email** (PII ban); identity is established by session co-occurrence + verification report.

## Corrected 7d headline (window containing Dec 11)

- External signups: **0**
- Activated profiles: **0**
- Paying: **0**
- Revenue: **$0**

First genuine external attempt remains the Dec 10/11 password-policy stop. Dec 16 decisive read unchanged.

## Reporting fix

- Shared config `apps/web/src/config/signupTestTraffic.json`: `gettrainmate.com`, `qa+` / `qa-` prefixes, explicit allowlisted QA emails, and `headlineCorrections` for event `223ecb15-…`.
- `scripts/growth/lib/signup-funnel.mjs`: reclassifies configured / same-session QA leaks external→test for the headline only; emits a loud CORRECTION line so the Dec 12 “1” is not carried forward.
