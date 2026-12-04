# Signup conversion fix — Dec 3, 2026

## STEP 1 — Reproduction (before code)

See [step1-repro.md](./step1-repro.md).

**Verdict:** Break is Cognito password policy mismatch — pool requires a **symbol**; form helper said “At least 8 characters” and client validation omitted symbols. Cognito errors **do** surface in the UI (not silent). Compliant passwords create `UNCONFIRMED` users; verification email is sent via `COGNITO_DEFAULT`.

## STEP 2 — Fix

- Aligned helper copy + client validation with pool policy (8+, upper, lower, number, symbol).
- Mapped `InvalidPasswordException` to a readable full-policy message.
- Post-signup `/verify-email` already has code entry + resend; after verify, honor `authReturn` (e.g. pricing → credits).

Retest log: Cognito SignUp with `Password1!` → `UNCONFIRMED` + email CodeDeliveryDetails (`signup-pass-retest-*.txt`).

## STEP 3 — Friction

- Homepage TRAIN/VIBE/DATE pills + journey cards → `/workout-partner/`, `/meet-people/`, `/active-dating/`.
- Pricing: Starter CTA → `/signup`; paid Get Credits → `/signup?return=/pricing` + `setAuthReturn`.
- Signup: show-password toggle, Terms/Privacy links, “Free to join — takes less than a minute.”
- Mobile ~390px: Sign Up stays in sticky header (not drawer-only).

## Evidence

| Artifact | Path |
|----------|------|
| Step 1 repro | `step1-repro.md` |
| Prod UI nosymbol error | `repro-ui-nosymbol-error.png` |
| Mobile signup @390 | `mobile-390-signup.png` |
| Mobile header @390 | `mobile-390-header-pricing.png` |
| Cognito pass retest | copied from `deploy/signup-pass-retest-*.txt` |

## Gates

Branch + PR only. **No production deploy** without owner explicit go after diff review.

Lint (changed files): 0 errors. Full-repo lint still exceeds max-warnings baseline. `vite build` + `tsc --noEmit`: pass.
