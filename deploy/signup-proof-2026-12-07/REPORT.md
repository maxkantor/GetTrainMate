# GetTrainMate — signup proof + deploy provenance (2026-12-07)

**Verdict: PASS** (2a–2e)

No production code changed.

---

## 1. Provenance

### Is commit `6c58da4` the signup-fix deploy?

**No.** `6c58da4` is *Point HRW SES dispatch allow-list at admin@ and outline per-app split* (Amplify job **730**, 2026-12-05 18:52–18:55 ET). The Dec 6 growth report linked that commit as “current main HEAD at send time,” not as the signup fix.

### Signup-fix deploy (actual)

| Field | Value |
|--------|--------|
| Branch | `fix/signup-conversion-dec3` → `main` |
| Head (pre-merge) | `fbea74aaa7c72ee0131afaa26cf335ffb6b36c9f` |
| PR | https://github.com/maxkantor/GetTrainMate/pull/17 — *Fix signup conversion: Cognito password policy + friction* |
| Merge commit | `66ab8baaecff1b30b35acee52f340cb55d8d9647` (*Fix signup conversion: align Cognito password policy and signup friction. (#17)*) |
| Merged at | 2026-12-04T15:00:46Z (10:00 AM ET) |
| Deploy method | AWS Amplify app `d3tocp1533tn5q` / branch `main` (auto on push) |
| Amplify job | **726** SUCCEED |
| Deploy window | start `2026-12-04T10:00:49-05:00` → end `2026-12-04T10:04:57-05:00` |
| CI | Amplify job 726 is the web deploy record (no separate GH Actions web deploy required for this path) |

### Map to Dec 3 prompt (shipped in `#17` / `66ab8ba`)

| Prompt item | Shipped? | Evidence |
|-------------|----------|----------|
| Password-rule copy + client validation vs Cognito | Yes | Live helper: *At least 8 characters, with uppercase, lowercase, a number, and a symbol (!@#$…).* Pool policy (read 2026-12-07): MinimumLength=8, RequireUppercase/Lowercase/Numbers/Symbols=**true** |
| Backend-error surfacing | Yes (already true Dec 3; kept) | Readable field/alert errors; this proof 2a |
| Verification path | Yes | `/verify-email` + resend; this proof 2c |
| Mode pills/cards linking | Yes | Homepage TRAIN/VIBE/DATE → mode landings (commit files: `Hero.tsx`, `JourneyProgression.tsx`) |
| Pricing free CTA + logged-out paid → signup | Yes | `Pricing.tsx` |
| Show-password toggle | Yes | Live eye control on `/signup` |
| Terms/Privacy + “Free to join” | Yes | Live on `/signup` |
| Mobile ~390 Sign Up visible | Yes | Sticky header Sign Up (commit screenshots + this run mobile dashboard/header) |

### Step 1 reproduction log (Dec 3)

**Captured** (not missing):

- `docs/growth/signup-conversion-2026-12-03/step1-repro.md` (also `deploy/signup-conversion-step1-repro-2026-12-03.md`)
- Raw CLI: `deploy/signup-repro-step1-20261203152731.txt`
- UI nosymbol: `docs/growth/signup-conversion-2026-12-03/repro-ui-nosymbol-error.png`
- Pre-fix: form said “At least 8 characters”; client omitted symbol; Cognito `RequireSymbols=true` → `InvalidPasswordException` for `Password1`

---

## 2. Test-signup log (2026-12-07, America/New_York)

Pool: `us-east-1_MRv5xL2l5` · Client: SPA on https://gettrainmate.com  
Final account: `gtmproof62142745@euploading.com` · Cognito username `c87b4606-3f61-4120-9ced-c3f34ff0a867`

| Step | Time (ET) | Result |
|------|-----------|--------|
| **2a** lowercase-only `password123` | 10:04:56 | UI error (readable): **Password must be at least 8 characters and include uppercase, lowercase, a number, and a symbol.** Screenshot: `2a-lowercase-password-error.png` |
| **2b** compliant `Password1!` | 10:08:13 | Account created → `/verify-email` (“Sent to gtmproof62142745@euploading.com”). Cognito `UNCONFIRMED` |
| **2c** verification email | 10:08:36–10:08:59 | Email arrived (mail.tm): subject *Your verification code*, from `no-reply@verificationemail.com`, code **134184**. Entered on `/verify-email` → Cognito `CONFIRMED`, `email_verified=true`. Screens: `2b-2c-verify-email.png`, `2c-2d-app-after-verify.png` |
| **2d** login | 10:08:59 (auto after verify) + ~10:10 (explicit `/login`) | Landed `/app` authenticated; re-login after cleared storage → “Welcome back”. Screen: `2d-login-welcome-back.png` |
| **2e** profile creation reachable | 10:09:39 | `/app/profile` Edit Profile with name “Signup Proof Test”; Quick Setup “Continue — add photo”. Screen: `2e-edit-profile.png` |

**Cleanup:** Cognito user **deleted** via `admin_delete_user` at 10:10:47 ET (`c87b4606-…`). List-users for that email returns `[]`.

Note: First attempt used `signup-proof-20261207a@mailinator.com` (created UNCONFIRMED at 10:05:24; Cognito claimed EMAIL delivery; public Mailinator inbox empty). That user was deleted at 10:06:53 before switching to mail.tm. 2a evidence is from that first form fill; 2b–2e used the mail.tm address.

### Mobile

- Live ~390 emulation: Sign Up present in header chrome; post-auth dashboard usable (`mobile-390-post-login-dashboard.png`).
- Prior deploy evidence (in `#17`): `docs/growth/signup-conversion-2026-12-03/mobile-390-signup.png`.

---

## 3. Verdict

**PASS** — 2a, 2b, 2c, 2d, and 2e all succeeded. No fix required.
