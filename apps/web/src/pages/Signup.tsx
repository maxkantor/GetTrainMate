import React, { useState, useEffect, useRef, useCallback } from 'react';
import { useNavigate, Link, useSearchParams, useLocation, Navigate } from 'react-router-dom';
import {
  Box,
  Button,
  Container,
  TextField,
  Typography,
  Alert,
  CircularProgress,
  IconButton,
  InputAdornment,
} from '@mui/material';
import Visibility from '@mui/icons-material/Visibility';
import VisibilityOff from '@mui/icons-material/VisibilityOff';
import CheckCircleOutline from '@mui/icons-material/CheckCircleOutline';
import RadioButtonUnchecked from '@mui/icons-material/RadioButtonUnchecked';
import { useI18n } from '@/hooks/useI18n';
import { useAuthContext } from '@/hooks/useAuthContext';
import { PageShell } from '@/components/layout/PageShell';
import { trackEvent, trackSignUp } from '@/utils/analytics';
import {
  buildSignupEventParams,
  classifySignupErrorCode,
  classifyTrafficType,
  hasFiredSignupStartInSession,
  markSignupStartFiredInSession,
  resolveSignupEntrySource,
} from '@/utils/signupFunnelAnalytics';
import { savePendingSignup } from '@/utils/pendingSignupStorage';
import {
  captureAcquisitionFromSearch,
  mergeAndPersistAcquisition,
} from '@/utils/acquisitionAttribution';
import { setAuthReturn } from '@/utils/authReturn';
import {
  evaluatePasswordRules,
  getPasswordPolicyError,
  PASSWORD_POLICY_SUMMARY,
} from '@/utils/passwordPolicy';

const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

export const SignupPage: React.FC = () => {
  const navigate = useNavigate();
  const location = useLocation();
  const [searchParams] = useSearchParams();
  const { t } = useI18n();

  useEffect(() => {
    const plan = searchParams.get('plan');
    if (plan === 'pro' || plan === 'elite') {
      localStorage.setItem('selectedPlanKey', plan);
    }
    const ret = searchParams.get('return')?.trim();
    if (ret?.startsWith('/')) {
      setAuthReturn(ret);
    }
  }, [searchParams]);
  const { signup, resendSignupCode, isLoading, isAuthenticated } = useAuthContext();

  const [name, setName] = useState('');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [passwordTouched, setPasswordTouched] = useState(false);
  const [error, setError] = useState('');
  const [submitResendUsername, setSubmitResendUsername] = useState<string | null>(null);
  const [failedRegistrationStatus, setFailedRegistrationStatus] = useState<string | null>(null);
  const [resendNotice, setResendNotice] = useState<{ kind: 'success' | 'error'; text: string } | null>(null);
  const [validationErrors, setValidationErrors] = useState<{
    name?: string;
    email?: string;
    password?: string;
  }>({});
  const startedRef = useRef(false);
  const completedRef = useRef(false);
  const viewTrackedRef = useRef(false);
  const signupStartFiredRef = useRef(hasFiredSignupStartInSession());
  const emailTouchedRef = useRef(false);
  const emailLatestRef = useRef('');
  const signupStartTimerRef = useRef<number | null>(null);

  const src = searchParams.get('src') || undefined;
  const metro = searchParams.get('metro') || undefined;
  const modeParam = (searchParams.get('mode') || '').toUpperCase();
  const mode =
    modeParam === 'TRAIN' || modeParam === 'VIBE' || modeParam === 'DATE' ? modeParam : undefined;
  const entrySource = resolveSignupEntrySource({
    searchParams,
    routerState: location.state,
  });

  const emitSignupStartOnce = useCallback(
    (currentEmail: string) => {
      if (signupStartFiredRef.current || hasFiredSignupStartInSession()) return;
      if (signupStartTimerRef.current !== null) {
        window.clearTimeout(signupStartTimerRef.current);
        signupStartTimerRef.current = null;
      }
      signupStartFiredRef.current = true;
      markSignupStartFiredInSession();
      trackEvent(
        'signup_start',
        buildSignupEventParams({
          pagePath: location.pathname,
          entrySource,
          trafficType: classifyTrafficType(currentEmail),
        })
      );
    },
    [entrySource, location.pathname]
  );

  useEffect(() => {
    emailLatestRef.current = email;
  }, [email]);

  useEffect(() => {
    return () => {
      if (signupStartTimerRef.current !== null) {
        window.clearTimeout(signupStartTimerRef.current);
        signupStartTimerRef.current = null;
      }
      if (emailTouchedRef.current && !signupStartFiredRef.current) {
        emitSignupStartOnce(emailLatestRef.current);
      }
    };
  }, [emitSignupStartOnce]);

  const modeHeadline =
    mode === 'TRAIN'
      ? 'Create your TRAIN account'
      : mode === 'VIBE'
        ? 'Create your VIBE account'
        : mode === 'DATE'
          ? 'Create your DATE account'
          : t('auth.signup_title');

  const modeSubhead =
    mode === 'TRAIN'
      ? 'Free to join. Find workout partners after you verify your email.'
      : mode === 'VIBE'
        ? 'Free to join. Meet active people after you verify your email.'
        : mode === 'DATE'
          ? 'Free to join. Start activity-based dating after you verify your email.'
          : t('auth.joinUs');

  useEffect(() => {
    if (viewTrackedRef.current) return;
    viewTrackedRef.current = true;
    // Persist acquisition params as soon as signup is viewed (no PII).
    mergeAndPersistAcquisition(captureAcquisitionFromSearch(searchParams));
    trackEvent('signup_view', {
      source_page: '/signup',
      ...(src ? { acquisition_source: src } : {}),
      ...(metro ? { metro } : {}),
      ...(mode ? { mode } : {}),
    });
  }, [searchParams, src, metro, mode]);

  useEffect(() => {
    return () => {
      if (startedRef.current && !completedRef.current) {
        trackEvent('signup_abandoned', {
          source_page: '/signup',
          ...(mode ? { mode } : {}),
          ...(src ? { acquisition_source: src } : {}),
        });
      }
    };
  }, [mode, src]);

  useEffect(() => {
    setError('');
    setSubmitResendUsername(null);
    setFailedRegistrationStatus(null);
    setResendNotice(null);
  }, [email]);

  const getValidationErrors = () => {
    const errors: typeof validationErrors = {};

    if (!name || name.trim().length < 2) {
      errors.name = t('validation.nameRequired');
    }

    if (!email) {
      errors.email = t('validation.emailRequired');
    } else if (!EMAIL_RE.test(email)) {
      errors.email = t('validation.emailInvalid');
    }

    if (!password) {
      errors.password = t('validation.passwordRequired');
    } else {
      const passwordPolicyError = getPasswordPolicyError(password);
      if (passwordPolicyError) {
        errors.password = passwordPolicyError;
      }
    }

    setValidationErrors(errors);
    return errors;
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    setSubmitResendUsername(null);
    setFailedRegistrationStatus(null);
    setResendNotice(null);

    emitSignupStartOnce(email);
    const funnelParams = buildSignupEventParams({
      pagePath: location.pathname,
      entrySource,
      trafficType: classifyTrafficType(email),
    });
    trackEvent('signup_submit_attempt', funnelParams);

    const errors = getValidationErrors();
    if (Object.keys(errors).length > 0) {
      trackEvent('signup_submit_error', {
        ...funnelParams,
        error_code: classifySignupErrorCode({ validationErrors: errors }),
      });
      trackEvent('signup_error', {
        source_page: '/signup',
        error_category: 'validation',
        ...(mode ? { mode } : {}),
        ...(src ? { acquisition_source: src } : {}),
      });
      return;
    }

    startedRef.current = true;
    // Persist acquisition params across verify-email → app → pricing/checkout (no PII).
    mergeAndPersistAcquisition(captureAcquisitionFromSearch(searchParams));
    trackEvent('signup_started', {
      source_page: '/signup',
      ...(src ? { acquisition_source: src } : {}),
      ...(metro ? { metro } : {}),
      ...(mode ? { mode } : {}),
    });
    trackEvent('signup_submit', {
      source_page: '/signup',
      ...(src ? { acquisition_source: src } : {}),
      ...(metro ? { metro } : {}),
      ...(mode ? { mode } : {}),
    });
    trackEvent('email_submitted', { source_page: '/signup', ...(src ? { acquisition_source: src } : {}) });

    try {
      // signup() runs check-email first; only calls Cognito signUp when email is available
      const result = await signup(email, password, name);
      if (result.success && result.username) {
        completedRef.current = true;
        trackEvent('signup_success', funnelParams);
        trackEvent('signup_verification_sent', {
          source_page: '/signup',
          ...(mode ? { mode } : {}),
          ...(src ? { acquisition_source: src } : {}),
        });
        trackEvent('verification_code_sent', { source_page: '/signup' });
        trackSignUp('email');
        savePendingSignup({
          email: email.trim(),
          username: result.username,
          password,
          fullName: name.trim(),
        });
        navigate('/verify-email', { state: { email: email.trim(), username: result.username } });
      } else if (!result.success) {
        const errorCategory = result.registrationStatus ?? 'signup_failed';
        trackEvent('signup_submit_error', {
          ...funnelParams,
          error_code: classifySignupErrorCode({
            cognitoErrorName: result.errorName,
            registrationStatus: result.registrationStatus,
            errorMessage: result.error,
          }),
        });
        trackEvent('signup_error', {
          source_page: '/signup',
          error_category: errorCategory,
          ...(mode ? { mode } : {}),
          ...(src ? { acquisition_source: src } : {}),
        });
        trackEvent('signup_failed', {
          source_page: '/signup',
          error_type: errorCategory,
        });
        setError(result.error ?? t('errors.signupFailed'));
        if (result.resendUsername) setSubmitResendUsername(result.resendUsername);
        if (result.registrationStatus) setFailedRegistrationStatus(result.registrationStatus);
      }
    } catch (err) {
      trackEvent('signup_submit_error', {
        ...funnelParams,
        error_code: classifySignupErrorCode({
          cognitoErrorName: err instanceof Error ? err.name : undefined,
          errorMessage: err instanceof Error ? err.message : undefined,
        }),
      });
      trackEvent('signup_error', {
        source_page: '/signup',
        error_category: 'exception',
        ...(mode ? { mode } : {}),
        ...(src ? { acquisition_source: src } : {}),
      });
      trackEvent('signup_failed', {
        source_page: '/signup',
        error_type: 'exception',
      });
      const errMessage = err instanceof Error ? err.message : t('errors.signupFailed');
      setError(errMessage);
    }
  };

  const showResendCta =
    failedRegistrationStatus === 'ExistsUnconfirmed' && submitResendUsername != null;

  const showSignInFromError =
    failedRegistrationStatus === 'ExistsConfirmed' ||
    (error && /already exists|sign in instead/i.test(error));

  const signupAlertSeverity = failedRegistrationStatus === 'ExistsUnconfirmed' ? 'warning' : 'error';

  const handleResendCode = async () => {
    if (!submitResendUsername) return;
    setResendNotice(null);
    const r = await resendSignupCode(submitResendUsername);
    if (r.success) {
      trackEvent('verification_code_sent', {
        source_page: '/signup',
        trigger: 'resend',
      });
      setResendNotice({
        kind: 'success',
        text: 'A new verification code was sent. Check your inbox and spam folder.',
      });
    } else {
      setResendNotice({ kind: 'error', text: r.error ?? 'Could not resend the code.' });
    }
  };

  if (isAuthenticated) {
    return <Navigate to="/app" replace />;
  }

  return (
    <PageShell variant="form" showBackLink>
      <Container maxWidth="sm" sx={{ py: 4 }}>
        <Box sx={{ padding: 3 }}>
          <Typography variant="h4" component="h1" gutterBottom sx={{ marginBottom: 1 }}>
            {modeHeadline}
          </Typography>
          <Typography variant="body2" color="textSecondary" sx={{ marginBottom: 1 }}>
            {modeSubhead}
          </Typography>
          <Typography variant="body2" color="text.secondary" sx={{ marginBottom: 3 }}>
            Free to join — takes less than a minute.
          </Typography>
          {mode ? (
            <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mb: 2 }}>
              Mode selected: {mode}. You can change this after signup.
            </Typography>
          ) : null}

          {error && (
            <Alert severity={signupAlertSeverity} sx={{ marginBottom: 2 }}>
              {error}
              {showSignInFromError && (
                <Box sx={{ mt: 1.5 }}>
                  <Button
                    component={Link}
                    to="/login"
                    variant="contained"
                    size="small"
                    onClick={() => trackEvent('login_clicked', { source_page: '/signup' })}
                  >
                    Sign in
                  </Button>
                </Box>
              )}
              {showResendCta && (
                <Box sx={{ mt: 2, display: 'flex', flexDirection: 'column', gap: 1, alignItems: 'flex-start' }}>
                  <Button
                    type="button"
                    variant="outlined"
                    size="small"
                    onClick={() => void handleResendCode()}
                    disabled={isLoading}
                  >
                    Resend verification email
                  </Button>
                  <Typography variant="caption" color="text.secondary">
                    <Link
                      to="/verify-email"
                      state={{ email: email.trim(), username: submitResendUsername ?? undefined }}
                    >
                      I have my code — verify now
                    </Link>
                  </Typography>
                </Box>
              )}
            </Alert>
          )}

          {resendNotice && (
            <Alert severity={resendNotice.kind === 'success' ? 'success' : 'error'} sx={{ marginBottom: 2 }}>
              {resendNotice.text}
            </Alert>
          )}

          <form onSubmit={handleSubmit}>
            <TextField
              fullWidth
              label={t('auth.name')}
              type="text"
              value={name}
              onChange={(e) => setName(e.target.value)}
              error={!!validationErrors.name}
              helperText={validationErrors.name}
              disabled={isLoading}
              margin="normal"
              autoComplete="name"
            />

            <TextField
              fullWidth
              label={t('auth.email')}
              type="email"
              value={email}
              onFocus={() => {
                emailTouchedRef.current = true;
                if (email.trim()) emitSignupStartOnce(email);
              }}
              onChange={(e) => {
                const next = e.target.value;
                emailTouchedRef.current = true;
                setEmail(next);
                if (!signupStartFiredRef.current && !hasFiredSignupStartInSession()) {
                  if (signupStartTimerRef.current !== null) {
                    window.clearTimeout(signupStartTimerRef.current);
                  }
                  signupStartTimerRef.current = window.setTimeout(() => {
                    emitSignupStartOnce(next);
                  }, 450);
                }
              }}
              onBlur={() => {
                if (emailTouchedRef.current) emitSignupStartOnce(email);
              }}
              error={!!validationErrors.email}
              helperText={validationErrors.email}
              disabled={isLoading}
              margin="normal"
              autoComplete="email"
            />

            <TextField
              fullWidth
              label={t('auth.password')}
              type={showPassword ? 'text' : 'password'}
              value={password}
              onFocus={() => {
                setPasswordTouched(true);
                emitSignupStartOnce(email);
              }}
              onChange={(e) => {
                const next = e.target.value;
                setPassword(next);
                setPasswordTouched(true);
                emitSignupStartOnce(email);
                // Live as-you-type: name unmet rules immediately (not only after submit).
                setValidationErrors((prev) => {
                  if (!next) {
                    const { password: _removed, ...rest } = prev;
                    return rest;
                  }
                  const nextPwErr = getPasswordPolicyError(next);
                  if (!nextPwErr) {
                    if (!prev.password) return prev;
                    const { password: _removed, ...rest } = prev;
                    return rest;
                  }
                  return nextPwErr === prev.password ? prev : { ...prev, password: nextPwErr };
                });
              }}
              error={passwordTouched && !!validationErrors.password}
              helperText={
                passwordTouched && validationErrors.password ? validationErrors.password : undefined
              }
              disabled={isLoading}
              margin="normal"
              autoComplete="new-password"
              InputProps={{
                endAdornment: (
                  <InputAdornment position="end">
                    <IconButton
                      aria-label={showPassword ? 'Hide password' : 'Show password'}
                      onClick={() => setShowPassword((v) => !v)}
                      edge="end"
                      disabled={isLoading}
                      size="small"
                      data-testid="password-visibility-toggle"
                    >
                      {showPassword ? <VisibilityOff /> : <Visibility />}
                    </IconButton>
                  </InputAdornment>
                ),
              }}
            />

            <Typography
              variant="caption"
              color="text.secondary"
              data-testid="password-policy-summary"
              sx={{ display: 'block', mt: 0.25, mb: 0.5 }}
            >
              {PASSWORD_POLICY_SUMMARY}
            </Typography>

            <Box
              component="ul"
              aria-label="Password requirements"
              data-testid="password-checklist"
              sx={{
                listStyle: 'none',
                m: 0,
                mt: 0.5,
                mb: 1,
                p: 0,
                display: 'flex',
                flexDirection: 'column',
                gap: 0.35,
              }}
            >
              {evaluatePasswordRules(password).map((rule) => {
                const showUnmetError = passwordTouched && !!password && !rule.met;
                return (
                  <Box
                    key={rule.id}
                    component="li"
                    data-rule={rule.id}
                    data-met={rule.met ? 'true' : 'false'}
                    sx={{
                      display: 'flex',
                      alignItems: 'center',
                      gap: 0.75,
                      fontSize: '0.78rem',
                      lineHeight: 1.35,
                      color: rule.met
                        ? 'success.main'
                        : showUnmetError
                          ? 'error.main'
                          : 'text.secondary',
                    }}
                  >
                    {rule.met ? (
                      <CheckCircleOutline sx={{ fontSize: 15, flexShrink: 0 }} aria-hidden="true" />
                    ) : (
                      <RadioButtonUnchecked sx={{ fontSize: 15, flexShrink: 0 }} aria-hidden="true" />
                    )}
                    <span>{rule.label}</span>
                  </Box>
                );
              })}
            </Box>

            <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mt: 1 }}>
              By creating an account you agree to our{' '}
              <Link to="/terms" style={{ color: 'inherit' }}>
                Terms
              </Link>{' '}
              and{' '}
              <Link to="/privacy" style={{ color: 'inherit' }}>
                Privacy Policy
              </Link>
              .
            </Typography>

            <Button
              fullWidth
              variant="contained"
              color="primary"
              type="submit"
              disabled={isLoading}
              sx={{
                marginY: 2,
                padding: '12px',
                fontWeight: 700,
                bgcolor: 'primary.main',
                color: 'primary.contrastText',
                '&:hover': { bgcolor: 'primary.dark' },
              }}
            >
              {isLoading ? <CircularProgress size={24} color="inherit" /> : t('auth.signup')}
            </Button>
          </form>

          <Box sx={{ marginTop: 3, textAlign: 'center' }}>
            <Typography variant="body2">
              {t('auth.hasAccount')}{' '}
              <Link
                to="/login"
                style={{ textDecoration: 'none', color: '#1976d2' }}
                onClick={() => trackEvent('login_clicked', { source_page: '/signup' })}
              >
                {t('auth.loginLink')}
              </Link>
            </Typography>
          </Box>
        </Box>
      </Container>
    </PageShell>
  );
};
