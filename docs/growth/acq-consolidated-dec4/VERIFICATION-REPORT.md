# GetTrainMate consolidated acquisition correction — verification report

**Branch:** `fix/acq-consolidated-dec4` (from `origin/main` @ `66ab8ba`)  
**Date:** 2026-12-04  
**Gates:** No production deploy of this branch. No outbound partner emails sent by this work. Interim hold left in place.

---

## Interim hold (§2A.11) — verified still ON

| Setting | Observed |
|---------|----------|
| AutomaticSending | **OFF (0)** |
| SendQualifiedAutomatically | **OFF (0)** |
| PauseAllOutreach | OFF (0) |
| DryRun | OFF (0) |
| DailyLimit | 100 |
| FollowUpsEnabled | ON |
| AutoDiscoverProspects / Contacts / PrepareMessages | ON |

Do **not** restore AutomaticSending / SendQualifiedAutomatically until owner go after reviewing this branch.

---

## §1 claim verification

| Claim | Result |
|-------|--------|
| 1A Approval bypass on both send paths | **CONFIRMED** |
| 1B OfficialDomain from email domain | **CONFIRMED** |
| 1C Scoring / Overpass venues → community | **CONFIRMED** (min score never below threshold historically) |
| 1D Create API exists; UI missing; Update lacked Email | **CONFIRMED** |
| 1E Poll-only discovery advance | **CONFIRMED** |
| 1F Failed label lumps statuses; RetireUnsendable not in DispatchDue | **PARTLY WRONG on Retire callers** — RetireUnsendableDraftAsync also used from approve-and-send/dedupe; still **not** called from DispatchDueAsync before this branch |
| StampAutomaticApproval Approver | Often `eventbridge` / `scheduler` with Status=`automatic` (not only literal `"automatic"`) |

**System approval stamps left untouched:** 46 records with Approver=`eventbridge` Status=`automatic`. Owner approvals: 134 (`mykantor@bellsouth.net` / `approved`). Total scanned: 180.

---

## A — Approval enforcement (implemented)

- `EvaluateSendGate`: initials always require `Approved`; `AutomaticQualifiedSend` no longer substitutes.
- `PartnerApprovalIdentity`: system approvers (`automatic`, `scheduler`, `eventbridge`, …) do not satisfy the gate.
- `DispatchDueAsync`: FO0 drafts never selected; only `approved` / `approved_for_next_send`; claim → `sending` before SES; permanent blocks retired including `prospect_ineligible`.
- `SendReadyAsync`: drafts removed from sendable set; StampAutomaticApproval **not** called for initials; claim + owner-approval gate.
- Dashboard: `awaitingApproval` / `drafts` / `approved` report true counts even when auto-send settings are on.
- **Putt In Glow** (`50cb73da-…`): Status=`ineligible`, AcquisitionStatus=`INELIGIBLE`, CrmLifecycle=`CLOSED`, notes recorded. Suppression row for `info@puttingedge.com` (`ineligible_mismatch`). Queue row already `delivered` (FO0) — left as historical send.
- **Little Gym** (`318c6a2b-…`): Email `xu.pei@thelittlegym.com.cn`, Website `thelittlegym.com/SeattleMapleLeafWA`, OfficialDomain overwritten to `thelittlegym.com.cn`. Already **DELIVERED**. Franchise China contact vs Seattle page — report only; **not** suppressed (prompt: do not suppress a verified contact without clear mismatch policy). New association rules would have required review before attach.

---

## B — Contact accuracy (implemented)

- `ContactDiscoveryRules.AssessEmailAssociation` / `ResolveOfficialDomain`.
- Discovery + apply-discovered-email paths no longer overwrite OfficialDomain from email; mismatches → `REVIEW_REQUIRED`.
- Manual contact / accept / create paths aligned.

**Putt In Glow trace:** Live record shows Website/SourceUrl/ContactSourceUrl/OfficialDomain all `puttingedge.com` while OrganizationName is `Putt In Glow`. Email attach path set OfficialDomain from email domain (`AutomatedMarketDiscoveryService` line ~282 pre-fix). The association check in this branch would block attaching a Putting Edge email to a prospect whose **website** is a different business; here the stored Website was also Putting Edge (name mismatch remains a human ineligible).

---

## C — Commercial qualification (implemented)

- Overpass: removed `events_venue` / `nightclub` from fitness query; leftover maps to non-qualifying `event_venue`.
- Allowlist auto-qualify types; community/creator/influencer/unknown/event_venue capped below threshold.
- Name boosts club/crew/community/collective/social removed for qualification push.

---

## D — Manual prospect creation (implemented in branch)

- Admin **Add prospect** dialog → existing `POST …/prospects`.
- `UpdateProspectAsync` accepts Email / OfficialDomain / SourceUrl / Website / verification fields; sparse PUT DTO.
- Manual-contact drawer shows errors in-form; website field before contact save.
- Suppression check added on create.
- **Pickle Place / Elite Gym:** not seeded in prod in this pass (form not deployed). Create after deploy via new UI; do not draft/approve/send.

---

## E — Discovery performance (implemented)

- EventBridge automatic run advances idle market discovery jobs (chunk budget 26s / 4 markets) and contact-discovery jobs without admin page open.
- 18s HTTP scheduler path still too short to advance jobs (unchanged budget gate); EventBridge 70s path is the unattended driver.
- Contact stall causes: poll-only advance + discovery starving research window + backoff; addressed by scheduler advance + research reserve.

---

## F — Failure handling (implemented)

### Live “Failed 49” breakdown (queue scan, Dec 4)

| Status | Count | Notes |
|--------|------:|-------|
| rejected | 45 | 21 `duplicate_organization`, 9 `duplicate_recipient`, 15 no LastError |
| bounced | 4 | |
| failed | 0 | |
| opted_out | 0 | |
| suppressed | 0 | |

**Interpretation:** The Approvals “Failed 49” was almost entirely **rejected duplicates + bounces**, not SES send failures.

UI now shows separate category counts; DispatchDue retires permanent blocks.

---

## G — Signup conversion / 66ab8ba

| Check | Result |
|-------|--------|
| Commit on `main` | `66ab8ba` |
| Amplify job | **726 SUCCEED** for that commit |
| CDK/API deploy (prior owner go Dec 4) | Completed earlier same day |
| Live signup helper | Must state full Cognito policy (symbol required) — fixed in that commit |

Journey CTAs from 66ab8ba are in production. **This branch does not redeploy or change signup.** Dec 4 growth report (0 signups) predates/overlaps deploy; re-measure after traffic post-deploy.

---

## H — Tests

```
dotnet test apps/api/GetTrainMate.Api.csproj -c Debug
Passed!  Failed: 0, Passed: 271, Skipped: 0, Total: 271
```

Admin panel vitest (ProspectsPanel / ApprovalsPanel) reported passing in implementation pass.

---

## Emails / queue touch

- **No partner emails sent** by this work.
- Data corrections only: Putt In Glow → ineligible; `info@puttingedge.com` suppression.
- Bandit / Siena thread: **not touched**.
- Crunch: left held/rejected.

---

## Owner next steps

1. Review branch `fix/acq-consolidated-dec4` (diff + this report).
2. Explicit go to deploy (API/CDK + Amplify).
3. After live gate verified: restore AutomaticSending + SendQualifiedAutomatically ON.
4. Seed Pickle Place + Elite Gym via Add-prospect UI (create only).
5. Confirm discovery job advances on next EventBridge window without admin page open.
