# SES dispatch: per-app workflow split (outline only)

Owner direction (Dec 5, 2026): one shared `ses-dispatch.yml` in GetTrainMate for all businesses is not the long-term home. This document outlines a split into each app’s own repo. **Do not implement the split from this outline** — review only.

Today’s shared pieces live in `maxkantor/GetTrainMate`:

- Workflow: `.github/workflows/ses-dispatch.yml`
- Audit log: `docs/ses-dispatch-log.json`
- Suppressions: `docs/ses-suppressions.json`
- OIDC role: `vars.AWS_GROWTH_ROLE_ARN` → `arn:aws:iam::718522948657:role/GetTrainMateGitHubGrowth`

---

## 1. OIDC trust

**What would move:** each app repo would need its own `workflow_dispatch` workflow that assumes an AWS role via GitHub OIDC (same pattern as today: no long-lived access keys).

**Current fact (live IAM, Dec 5, 2026):** `GetTrainMateGitHubGrowth` trust policy allows **only**:

```text
token.actions.githubusercontent.com:sub = repo:maxkantor/GetTrainMate:ref:refs/heads/main
```

So HybridRaceWorkouts / LuckyNumbersLab / MaxKantorCooking workflows in other repos **cannot** assume this role today.

**Blocks (owner/AWS console):**

- Either broaden this role’s trust to additional `repo:maxkantor/<app>:ref:refs/heads/main` subjects (tightening risk: one role, many apps), **or**
- Create per-app growth roles (recommended direction) with SES send scoped to that domain’s identities only.
- GitHub Actions `vars.AWS_GROWTH_ROLE_ARN` (or a new var) must be set in each target repo.
- Confirm each app repo exists on GitHub and has Actions enabled.

Do not guess further IAM policy contents here — open the role in the AWS console / IAM before changing trust.

---

## 2. Audit-log home (`docs/ses-dispatch-log.json`)

**What would move:** each business’s send records into that app’s repo (e.g. `docs/ses-dispatch-log.json` or `docs/growth/ses-dispatch-log.json` in the HRW repo).

**Existing HRW rows already in the shared GetTrainMate log:** 4 recorded sends, all historically:

- `from`: `noreply@hybridraceworkouts.com`
- `reply_to`: `mykantor@bellsouth.net`

**Duplicate / 14-day protection across the move:**

- Fingerprint + 14-day same-recipient checks today read **only** the shared file in this repo.
- After split, each workflow must read **its own** log **plus** either:
  - a one-time seed copy of that business’s historical records from the shared log, or
  - a temporary dual-read (own log ∪ filtered shared log) until the seed is committed.
- Leaving HRW history only in GetTrainMate after the HRW workflow moves would allow accidental re-sends that the old shared checker would have blocked.

**Blocks:** decide seed ownership (who copies the 4 HRW records), and whether GetTrainMate keeps a frozen archive or deletes business-foreign rows after migration.

---

## 3. Suppression list (`docs/ses-suppressions.json`)

**What would move:** suppression emails relevant to each business into that app’s repo (or a shared SSM/S3 list if cross-business suppressions must stay global).

**Today:** single JSON (`emails` list) checked by the shared validate step before send.

**Across the move:**

- Per-app lists are simpler operationally but can diverge (same person opted out of HRW vs GTM).
- If global opt-outs must apply everywhere, suppressions should live outside any one app repo (SSM SecureString / S3 object) with each workflow reading the same source.

**Blocks:** owner decision on global vs per-app suppressions; if global, IAM read access on the new store for each per-app role.

---

## 4. Config sets per business

| Business | Config set today (allow-list) | Notes |
|----------|-------------------------------|--------|
| gettrainmate | `gettrainmate-partner-outreach` | Stays with GTM; event destinations still a separate gap. |
| hybridraceworkouts | _(empty)_ | No HRW SES configuration set — remains a gap until owner creates one. |
| luckynumberslab | `luckynumberslab-marketing` | Moves with LNL workflow when that repo owns dispatch. |
| maxkantorcooking | `maxkantorcooking-growth-reports` | Moves with MKC; outreach still prepare-only until separately approved. |
| youtubeboosterai | _(absent)_ | Outreach paused; stay excluded. |

**What stays / changes:** config set **names** and SES resources stay in AWS; only the workflow allow-list entry that **references** them moves with each app. Creating an HRW config set is optional follow-on work, not required for the admin@ From/Reply-To identity change.

---

## Suggested migration order (when owner approves implementation)

1. Create/adjust IAM roles + OIDC trust (console).
2. Seed per-app audit log from filtered shared log (HRW first: 4 rows).
3. Decide suppressions (copy vs global store).
4. Add workflow in the app repo; dry-run validate.
5. Retire that business from GetTrainMate’s shared allow-list in a separate PR.
6. Repeat per business; leave YBA excluded.

This outline intentionally does **not** create workflows in other repos or change OIDC/IAM.
