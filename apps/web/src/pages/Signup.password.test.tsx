import React from 'react';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, fireEvent } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { ThemeProvider, createTheme } from '@mui/material/styles';
import { SignupPage } from './Signup';

vi.mock('@/hooks/useI18n', () => ({
  useI18n: () => ({
    t: (key: string) => {
      const map: Record<string, string> = {
        'auth.createAccount': 'Create Account',
        'auth.password': 'Password',
        'auth.fullName': 'Full Name',
        'auth.email': 'Email',
        'auth.haveAccount': 'Already have an account?',
        'auth.signInHere': 'Sign in here',
        'auth.creatingAccount': 'Creating…',
        'common.loading': 'Loading',
        'validation.nameRequired': 'Name is required',
        'validation.emailRequired': 'Email is required',
        'validation.emailInvalid': 'Invalid email',
        'validation.passwordRequired': 'Password is required',
      };
      return map[key] || key;
    },
  }),
}));

vi.mock('@/hooks/useAuthContext', () => ({
  useAuthContext: () => ({
    signup: vi.fn(),
    resendSignupCode: vi.fn(),
    isLoading: false,
    isAuthenticated: false,
  }),
}));

vi.mock('@/utils/analytics', () => ({
  trackEvent: vi.fn(),
  trackSignUp: vi.fn(),
}));

vi.mock('@/utils/signupFunnelAnalytics', async () => {
  const actual = await vi.importActual<typeof import('@/utils/signupFunnelAnalytics')>(
    '@/utils/signupFunnelAnalytics'
  );
  return {
    ...actual,
    hasFiredSignupStartInSession: () => true,
    markSignupStartFiredInSession: vi.fn(),
  };
});

function renderSignup() {
  return render(
    <ThemeProvider theme={createTheme()}>
      <MemoryRouter>
        <SignupPage />
      </MemoryRouter>
    </ThemeProvider>
  );
}

describe('Signup password UX', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('shows the full Cognito policy summary before typing', () => {
    renderSignup();
    expect(screen.getByTestId('password-policy-summary')).toHaveTextContent(/8\+ characters/i);
    expect(screen.getByTestId('password-policy-summary')).toHaveTextContent(/symbol/i);
    expect(screen.getByTestId('password-checklist')).toBeInTheDocument();
  });

  it('names the unmet symbol rule while typing an otherwise-valid password', () => {
    renderSignup();
    const input = screen.getByLabelText('Password');
    fireEvent.change(input, { target: { value: 'Train2026' } });
    expect(screen.getByText(/Add a symbol/i)).toBeInTheDocument();
    const symbolRule = screen.getByTestId('password-checklist').querySelector('[data-rule="symbol"]');
    expect(symbolRule).toHaveAttribute('data-met', 'false');
  });

  it('clears the password error for a compliant password', () => {
    renderSignup();
    const input = screen.getByLabelText('Password');
    fireEvent.change(input, { target: { value: 'Train2026' } });
    expect(screen.getByText(/Add a symbol/i)).toBeInTheDocument();
    fireEvent.change(input, { target: { value: 'Train2026!' } });
    expect(screen.queryByText(/Add a symbol/i)).not.toBeInTheDocument();
    const checklist = screen.getByTestId('password-checklist');
    expect(checklist.querySelectorAll('[data-met="true"]')).toHaveLength(5);
  });

  it('toggles show/hide password', () => {
    renderSignup();
    const input = screen.getByLabelText('Password') as HTMLInputElement;
    expect(input.type).toBe('password');
    fireEvent.click(screen.getByTestId('password-visibility-toggle'));
    expect(input.type).toBe('text');
    fireEvent.click(screen.getByTestId('password-visibility-toggle'));
    expect(input.type).toBe('password');
  });
});
