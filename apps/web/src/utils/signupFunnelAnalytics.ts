import signupTestTrafficConfig from '@/config/signupTestTraffic.json';

export type SignupEntrySource = 'pricing' | 'header' | 'hero' | 'mode-pill' | 'direct';
export type SignupDeviceClass = 'desktop' | 'mobile';
export type SignupTrafficType = 'test' | 'external';
export type SignupErrorCode =
  | 'password_policy'
  | 'account_exists'
  | 'verification'
  | 'network'
  | 'other';

export type SignupEventBaseParams = {
  page_path: string;
  entry_source: SignupEntrySource;
  device_class: SignupDeviceClass;
  traffic_type: SignupTrafficType;
};

const SIGNUP_START_SESSION_KEY = 'gtm_signup_start_fired';

const PLUS_TAG_RE = new RegExp(signupTestTrafficConfig.plusTagPattern, 'i');
const ALLOWLISTED_EMAILS = new Set(
  (signupTestTrafficConfig.allowlistedEmails || []).map((e) => e.trim().toLowerCase())
);
const ALLOWLISTED_DOMAINS = new Set(
  (signupTestTrafficConfig.allowlistedDomains || []).map((d) => d.trim().toLowerCase())
);
const ALLOWLISTED_PREFIXES = (signupTestTrafficConfig.allowlistedPrefixes || []).map((p) =>
  p.trim().toLowerCase()
);

/**
 * Classify signup traffic as 'test' or 'external' using the single shared config.
 * Evaluates locally only — never include email in any emitted analytics event.
 */
export function classifyTrafficType(email: string | null | undefined): SignupTrafficType {
  const normalized = String(email || '').trim().toLowerCase();
  if (!normalized) return 'external';
  if (ALLOWLISTED_EMAILS.has(normalized)) return 'test';

  const atIndex = normalized.indexOf('@');
  if (atIndex > 0) {
    const localPart = normalized.slice(0, atIndex);
    const domain = normalized.slice(atIndex + 1);
    if (PLUS_TAG_RE.test(localPart)) return 'test';
    if (ALLOWLISTED_DOMAINS.has(domain)) return 'test';
    if (ALLOWLISTED_PREFIXES.some((prefix) => localPart.startsWith(prefix))) return 'test';
  }
  return 'external';
}

export function resolveDeviceClass(): SignupDeviceClass {
  if (typeof window === 'undefined') return 'desktop';
  if (window.innerWidth > 0 && window.innerWidth < 768) return 'mobile';
  const ua = typeof navigator !== 'undefined' ? navigator.userAgent || '' : '';
  if (/Mobi|Android|iPhone|iPad|iPod/i.test(ua) && window.innerWidth < 1024) {
    return 'mobile';
  }
  return 'desktop';
}

function normalizeEntrySource(raw: unknown): SignupEntrySource | null {
  const v = String(raw || '').trim().toLowerCase();
  if (!v) return null;
  if (v === 'pricing' || v.startsWith('pricing-') || v.startsWith('pricing_')) return 'pricing';
  if (v === 'header' || v === 'nav' || v === 'navbar') return 'header';
  if (
    v === 'hero' ||
    v === 'homepage' ||
    v === 'homepage_final' ||
    v === 'homepage_demo' ||
    v === 'how-it-works'
  ) {
    return 'hero';
  }
  if (
    v === 'mode-pill' ||
    v === 'mode_pill' ||
    v === 'workout-partner' ||
    v === 'meet-people' ||
    v === 'active-dating'
  ) {
    return 'mode-pill';
  }
  if (v === 'direct') return 'direct';
  return null;
}

export function resolveSignupEntrySource(opts: {
  searchParams?: URLSearchParams | null;
  routerState?: unknown;
  referrer?: string;
}): SignupEntrySource {
  const state = opts.routerState as { entrySource?: unknown } | null | undefined;
  const fromState = normalizeEntrySource(state?.entrySource);
  if (fromState) return fromState;

  const sp = opts.searchParams;
  if (sp) {
    const explicit = normalizeEntrySource(sp.get('entry_source'));
    if (explicit) return explicit;
    const fromSrc = normalizeEntrySource(sp.get('src'));
    if (fromSrc) return fromSrc;
    const mode = (sp.get('mode') || '').trim().toUpperCase();
    if (mode === 'TRAIN' || mode === 'VIBE' || mode === 'DATE') return 'mode-pill';
  }

  const ref = opts.referrer ?? (typeof document !== 'undefined' ? document.referrer : '');
  if (ref) {
    try {
      const refPath = new URL(ref).pathname.toLowerCase();
      if (refPath.startsWith('/pricing')) return 'pricing';
      if (
        refPath.startsWith('/workout-partner') ||
        refPath.startsWith('/meet-people') ||
        refPath.startsWith('/active-dating')
      ) {
        return 'mode-pill';
      }
      if (refPath === '/' || refPath === '') return 'hero';
    } catch {
      /* ignore malformed referrer */
    }
  }

  return 'direct';
}

export function classifySignupErrorCode(input: {
  validationErrors?: { name?: string; email?: string; password?: string };
  cognitoErrorName?: string;
  registrationStatus?: string;
  errorMessage?: string;
}): SignupErrorCode {
  if (input.validationErrors?.password) return 'password_policy';
  if (input.validationErrors && Object.keys(input.validationErrors).length > 0) return 'other';

  const name = String(input.cognitoErrorName || '').trim();
  const status = String(input.registrationStatus || '').trim();
  const msg = String(input.errorMessage || '').trim();

  if (
    name === 'InvalidPasswordException' ||
    /password did not conform|password must be at least|password.*policy|uppercase.*lowercase/i.test(msg)
  ) {
    return 'password_policy';
  }

  if (
    name === 'UsernameExistsException' ||
    name === 'AliasExistsException' ||
    status === 'ExistsConfirmed' ||
    status === 'ExistsUnconfirmed' ||
    /already exists|already associated|already registered/i.test(msg)
  ) {
    return 'account_exists';
  }

  if (
    name === 'CodeDeliveryFailureException' ||
    name === 'CodeMismatchException' ||
    name === 'ExpiredCodeException' ||
    name === 'UserNotConfirmedException' ||
    /verif(y|ication)|confirmation code|code delivery/i.test(msg)
  ) {
    return 'verification';
  }

  if (
    name === 'NetworkError' ||
    name === 'TypeError' ||
    /network|failed to fetch|load failed|timeout|timed out|offline|err_network/i.test(msg)
  ) {
    return 'network';
  }

  return 'other';
}

/** Strict parameter builder — guarantees no PII (email, password, name) ever enters GA4 payloads. */
export function buildSignupEventParams(opts: {
  pagePath?: string;
  entrySource: SignupEntrySource;
  deviceClass?: SignupDeviceClass;
  trafficType: SignupTrafficType;
}): SignupEventBaseParams {
  const rawPath =
    opts.pagePath ?? (typeof window !== 'undefined' ? window.location.pathname : '/signup');
  const cleanPath = (rawPath || '/signup').split('?')[0] || '/signup';
  return {
    page_path: cleanPath,
    entry_source: opts.entrySource,
    device_class: opts.deviceClass ?? resolveDeviceClass(),
    traffic_type: opts.trafficType,
  };
}

export function hasFiredSignupStartInSession(): boolean {
  try {
    return typeof sessionStorage !== 'undefined' && sessionStorage.getItem(SIGNUP_START_SESSION_KEY) === '1';
  } catch {
    return false;
  }
}

export function markSignupStartFiredInSession(): void {
  try {
    if (typeof sessionStorage !== 'undefined') {
      sessionStorage.setItem(SIGNUP_START_SESSION_KEY, '1');
    }
  } catch {
    /* ignore private mode storage errors */
  }
}
