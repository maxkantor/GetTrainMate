# STEP 1 — Signup conversion reproduction (2026-12-03)

Pool: `us-east-1_MRv5xL2l5` (Amplify prod `VITE_COGNITO_*`)  
Client: `7phu8vk1o9s4nmmqofvcfmbntq` (GetTrainMate SPA)

## Cognito pool settings (read-only)

| Setting | Value |
|--------|--------|
| Password MinimumLength | 8 |
| RequireUppercase | true |
| RequireLowercase | true |
| RequireNumbers | true |
| **RequireSymbols** | **true** |
| AutoVerifiedAttributes | email, phone_number |
| Verification | CONFIRM_WITH_CODE |
| EmailSendingAccount | COGNITO_DEFAULT |
| Username model | email as **alias** (username = UUID) |

Form helper text (prod): **"At least 8 characters"** only.  
Client validation (prod): length ≥ 8 + upper + lower + number — **missing symbol check**.

## API reproduction (CLI SignUp, UUID username)

Timestamp base: `2026-12-03T15:27:31-05:00`

### A — Form-stated rule only (`password123`, all lowercase)

- Result: `InvalidPasswordException` — `Password must have uppercase characters`
- Pool: no user created

### B — Client-valid, no symbol (`Password1`)

- Result: `InvalidPasswordException` — `Password must have symbol characters`
- Pool: no user created
- **This is the primary submission break:** UI lets the visitor submit; Cognito rejects.

### C — Fully compliant (`Password1!`)

- Result: success — `UserConfirmed: false`, `CodeDeliveryDetails` EMAIL
- Username: `240a5fce-cbe4-4d0e-8caa-0ce3e3354e45`
- Status: **UNCONFIRMED**, `email_verified=false`
- Verification email: Cognito reported delivery to `s***@m***` (mailinator)

## Live UI reproduction (https://gettrainmate.com/signup)

### A — `password123`

- UI: field error — `Password must include at least one uppercase letter, one lowercase letter, and one number.`
- No Cognito call (client blocked)

### B — `Password1` (no symbol)

- UI alert (readable, not silent):  
  **`Password did not conform with policy: Password must have symbol characters`**
- Helper under password still: **At least 8 characters**
- Screenshot: `page-2026-12-03T20-28-13-071Z.png`

## Verdict (before code)

**Break = password policy mismatch at submission.**  
Pool requires a **symbol**; form copy and client validation do not. Cognito rejections **do** surface as readable alerts (not silent). Compliant passwords create UNCONFIRMED users and Cognito Default sends a verification code. Verification UX already exists at `/verify-email` (code + resend). No inventing a separate “swallowed error” backend bug — fix is align copy + client validation (+ clearer Cognito password error mapping) and Step 3 friction.
