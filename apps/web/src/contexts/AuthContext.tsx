import React, { createContext, useState, useEffect } from 'react';
import { authService } from '@/services/authService';
import { checkRegistrationEmail } from '@/services/registrationCheckService';
import { fetchAuthSession } from 'aws-amplify/auth';
import { clearAuthScopeTracking } from '@/utils/authScopeReset';
import { clearPendingSignup } from '@/utils/pendingSignupStorage';
import { handleSessionInvalid } from '@/utils/sessionInvalid';

interface AuthUser {
  email: string;
  name?: string;
  sub: string;
  groups?: string[];
}

interface AuthContextType {
  user: AuthUser | null;
  isLoading: boolean;
  isAuthenticated: boolean;
  login: (email: string, password: string) => Promise<{ success: boolean; error?: string; requiresNewPassword?: boolean }>;
  confirmSignInWithNewPassword: (newPassword: string) => Promise<{ success: boolean; error?: string }>;
  logout: () => Promise<void>;
  signup: (email: string, password: string, name: string) => Promise<SignupResult>;
  confirmSignUp: (username: string, code: string) => Promise<{ success: boolean; error?: string }>;
  resendSignupCode: (username: string) => Promise<{ success: boolean; error?: string }>;
}

export type SignupResult = {
  success: boolean;
  error?: string;
  errorName?: string;
  username?: string;
  /** Cognito username for resendSignUpCode when email is already registered but unconfirmed */
  resendUsername?: string;
  registrationStatus?: string;
};

export const AuthContext = createContext<AuthContextType>({
  user: null,
  isLoading: false,
  isAuthenticated: false,
  login: async () => ({ success: false }),
  confirmSignInWithNewPassword: async () => ({ success: false }),
  logout: async () => {},
  signup: async () => ({ success: false }),
  confirmSignUp: async () => ({ success: false }),
  resendSignupCode: async () => ({ success: false }),
});

interface AuthProviderProps {
  children: React.ReactNode;
}

export const AuthProvider: React.FC<AuthProviderProps> = ({ children }) => {
  const [user, setUser] = useState<AuthUser | null>(null);
  const [isLoading, setIsLoading] = useState(true);

  // Helper to extract user data from Amplify user
  const extractUserData = async (amplifyUser: any): Promise<AuthUser> => {
    try {
      // Get groups from JWT token
      const session = await fetchAuthSession();
      const groups = (session.tokens?.accessToken?.payload['cognito:groups'] as string[]) || [];

      return {
        email: amplifyUser.signInDetails?.loginId || amplifyUser.username,
        name: amplifyUser.username,
        sub: amplifyUser.userId,
        groups,
      };
    } catch (error) {
      console.error('Error extracting user data:', error);
      // Return basic user data even if session fetch fails
      return {
        email: amplifyUser.signInDetails?.loginId || amplifyUser.username || '',
        name: amplifyUser.username || '',
        sub: amplifyUser.userId || '',
        groups: [],
      };
    }
  };

  // Initialize auth on mount — confirm session with API (Cognito GetUser); client-only refresh is not enough after admin delete
  useEffect(() => {
    const initAuth = async () => {
      try {
        const currentUser = await authService.getCurrentUser();
        if (currentUser) {
          const apiOk = await authService.validateSessionWithApi();
          if (!apiOk) {
            await handleSessionInvalid();
            return;
          }
          const userData = await extractUserData(currentUser);
          setUser(userData);
        }
      } catch (error) {
        console.error('Failed to initialize auth:', error);
      } finally {
        setIsLoading(false);
      }
    };

    initAuth();
  }, []);

  // After admin deletes a user, force another server check when the tab becomes visible (covers long-lived tabs).
  useEffect(() => {
    const onVisible = () => {
      if (document.visibilityState !== 'visible') return;
      void (async () => {
        try {
          const cu = await authService.getCurrentUser();
          if (!cu) return;
          const ok = await authService.validateSessionWithApi();
          if (!ok) await handleSessionInvalid();
        } catch {
          await handleSessionInvalid();
        }
      })();
    };
    document.addEventListener('visibilitychange', onVisible);
    return () => document.removeEventListener('visibilitychange', onVisible);
  }, []);

  const login = async (email: string, password: string) => {
    try {
      setIsLoading(true);
      console.log('Attempting login for:', email);
      const result = await authService.login(email, password);
      console.log('SignIn result:', result);
      
      // Check if sign-in requires additional steps
      if (result.nextStep) {
        const nextStepType = result.nextStep.signInStep;
        console.log('SignIn nextStep:', nextStepType);
        
        if (nextStepType === 'CONFIRM_SIGN_IN_WITH_SMS_CODE' || 
            nextStepType === 'CONFIRM_SIGN_IN_WITH_TOTP_CODE') {
          return { 
            success: false, 
            error: `Additional authentication required: ${nextStepType}` 
          };
        }
        
        if (nextStepType === 'CONFIRM_SIGN_IN_WITH_NEW_PASSWORD_REQUIRED') {
          return { 
            success: false, 
            requiresNewPassword: true,
            error: 'Please set a new password to continue' 
          };
        }
        
        if (nextStepType === 'DONE') {
          // Sign-in is complete, wait a moment for session to be established
          await new Promise(resolve => setTimeout(resolve, 100));
          
          // Fetch user data after successful login
          const currentUser = await authService.getCurrentUser();
          console.log('Current user after login:', currentUser);
          
          if (currentUser) {
            const apiOk = await authService.validateSessionWithApi();
            if (!apiOk) {
              await handleSessionInvalid();
              return { success: false, error: 'This account is no longer available.' };
            }
            const userData = await extractUserData(currentUser);
            console.log('Extracted user data:', userData);
            setUser(userData);
            if (import.meta.env.DEV) console.log('Auth OK');
            return { success: true };
          } else {
            return { success: false, error: 'Login completed but unable to fetch user data' };
          }
        }
      }
      
      // If no nextStep, try to get current user anyway (for backwards compatibility)
      await new Promise(resolve => setTimeout(resolve, 100));
      const currentUser = await authService.getCurrentUser();
      console.log('Current user (no nextStep):', currentUser);
      
      if (currentUser) {
        const apiOk = await authService.validateSessionWithApi();
        if (!apiOk) {
          await handleSessionInvalid();
          return { success: false, error: 'This account is no longer available.' };
        }
        const userData = await extractUserData(currentUser);
        setUser(userData);
        if (import.meta.env.DEV) console.log('Auth OK');
        return { success: true };
      }
      
      return { success: false, error: 'Login completed but unable to fetch user data' };
    } catch (error: any) {
      console.error('Login error:', error);
      
      // Provide more helpful error messages
      let message = 'Login failed';
      if (error.name === 'NotAuthorizedException') {
        message = 'Incorrect email or password. Please check your credentials and try again.';
      } else if (error.name === 'UserNotConfirmedException') {
        message = 'Your account needs to be confirmed. Please check your email for a verification code.';
      } else if (error.name === 'UserNotFoundException') {
        message = import.meta.env.DEV
          ? 'No account found in this Cognito pool. If login works on Amplify, use the same pool: copy VITE_COGNITO_USER_POOL_ID and VITE_COGNITO_CLIENT_ID from Amplify → Environment variables into apps/web/.env and restart the dev server.'
          : 'No account found with this email. Please sign up first.';
      } else if (error.message) {
        message = error.message;
      }
      
      return { success: false, error: message };
    } finally {
      setIsLoading(false);
    }
  };

  const logout = async () => {
    try {
      await authService.logout();
      clearPendingSignup();
      clearAuthScopeTracking();
      setUser(null);
    } catch (error) {
      console.error('Logout failed:', error);
    }
  };

  const signup = async (email: string, password: string, name: string): Promise<SignupResult> => {
    try {
      setIsLoading(true);
      const check = await checkRegistrationEmail(email);
      if (!check.available) {
        return {
          success: false,
          error:
            check.message?.trim() ||
            'This email is already associated with an account. Try signing in instead.',
          resendUsername: check.resendUsername ?? undefined,
          registrationStatus: check.status,
        };
      }
      const { username } = await authService.signup(email, password, name);
      return { success: true, username };
    } catch (error: unknown) {
      const errName =
        error && typeof error === 'object' && 'name' in error
          ? String((error as { name: string }).name)
          : '';
      const raw = error instanceof Error ? error.message : 'Signup failed';
      if (errName === 'InvalidPasswordException' || /Password did not conform with policy/i.test(raw)) {
        return {
          success: false,
          errorName: errName || 'InvalidPasswordException',
          error:
            'Password must be at least 8 characters and include uppercase, lowercase, a number, and a symbol.',
        };
      }
      return { success: false, errorName: errName || undefined, error: raw };
    } finally {
      setIsLoading(false);
    }
  };

  const resendSignupCode = async (username: string) => {
    try {
      setIsLoading(true);
      await authService.resendSignupVerificationCode(username);
      return { success: true };
    } catch (error: unknown) {
      const message = error instanceof Error ? error.message : 'Could not resend code';
      return { success: false, error: message };
    } finally {
      setIsLoading(false);
    }
  };

  const confirmSignUp = async (username: string, code: string) => {
    try {
      setIsLoading(true);
      await authService.confirmSignUp(username, code);
      return { success: true };
    } catch (error: any) {
      const message = error.message || 'Confirmation failed';
      return { success: false, error: message };
    } finally {
      setIsLoading(false);
    }
  };

  const confirmSignInWithNewPassword = async (newPassword: string) => {
    try {
      setIsLoading(true);
      const result = await authService.confirmSignInWithNewPassword(newPassword);
      console.log('ConfirmSignIn result:', result);
      
      // Check if sign-in is now complete
      if (result.nextStep?.signInStep === 'DONE' || result.isSignedIn) {
        await new Promise(resolve => setTimeout(resolve, 100));
        const currentUser = await authService.getCurrentUser();
        if (currentUser) {
          const apiOk = await authService.validateSessionWithApi();
          if (!apiOk) {
            await handleSessionInvalid();
            return { success: false, error: 'This account is no longer available.' };
          }
          const userData = await extractUserData(currentUser);
          setUser(userData);
          return { success: true };
        }
      }
      
      return { success: false, error: 'Password updated but unable to complete sign-in' };
    } catch (error: any) {
      console.error('ConfirmSignIn error:', error);
      const message = error.message || 'Failed to set new password';
      return { success: false, error: message };
    } finally {
      setIsLoading(false);
    }
  };

  return (
    <AuthContext.Provider
      value={{
        user,
        isLoading,
        isAuthenticated: !!user,
        login,
        confirmSignInWithNewPassword,
        logout,
        signup,
        confirmSignUp,
        resendSignupCode,
      }}
    >
      {children}
    </AuthContext.Provider>
  );
};
