import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useState,
  type ReactNode,
} from 'react';
import type { AuthError } from '@supabase/supabase-js';
import { supabase, isSupabaseConfigured } from './supabase';
import {
  ApiError,
  api,
  getStoredUser,
  setStoredUser,
  setUnauthorizedHandler,
} from './api';
import type { User } from '../types';

interface RegisterOutcome {
  /** True when Supabase requires email confirmation before the session starts. */
  requiresEmailConfirmation: boolean;
}

interface AuthContextValue {
  user: User | null;
  initializing: boolean;
  login: (email: string, password: string) => Promise<void>;
  register: (email: string, password: string) => Promise<RegisterOutcome>;
  logout: () => void;
}

const AuthContext = createContext<AuthContextValue | null>(null);

function requireSupabase(): never {
  throw new ApiError(
    0,
    'Supabase is not configured. Set VITE_SUPABASE_URL and VITE_SUPABASE_ANON_KEY in the frontend environment.',
  );
}

function mapSupabaseAuthError(error: AuthError | null): never {
  if (!error) {
    throw new ApiError(0, 'Authentication failed. Please try again.');
  }
  const message = (error.message ?? '').toLowerCase();
  if (message.includes('invalid login credentials')) {
    throw new ApiError(401, 'Invalid email or password.');
  }
  if (message.includes('email not confirmed')) {
    throw new ApiError(401, 'Confirm your email address before signing in.');
  }
  if (message.includes('already registered')) {
    throw new ApiError(409, 'An account with this email already exists.');
  }
  if (message.includes('password should be at least') || message.includes('password is too short')) {
    throw new ApiError(400, 'Password must be at least 8 characters.');
  }
  if (message.includes('unable to validate email') || message.includes('invalid email')) {
    throw new ApiError(400, 'Enter a valid email address.');
  }
  if (message.includes('rate limit') || message.includes('too many')) {
    throw new ApiError(429, 'Too many attempts. Please wait a moment and try again.');
  }
  throw new ApiError(0, error.message || 'Authentication failed. Please try again.');
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<User | null>(() => getStoredUser());
  const [initializing, setInitializing] = useState(() => Boolean(getStoredUser()));

  const applyProfile = useCallback(async (profile: User) => {
    setStoredUser(profile);
    setUser(profile);
  }, []);

  const logout = useCallback(() => {
    void supabase.auth.signOut();
    setStoredUser(null);
    setUser(null);
  }, []);

  useEffect(() => {
    setUnauthorizedHandler(() => {
      void supabase.auth.signOut();
      setStoredUser(null);
      setUser(null);
    });
    return () => setUnauthorizedHandler(null);
  }, []);

  // Validate a saved Supabase session once on startup so stale/expired sessions land on sign-in.
  useEffect(() => {
    let cancelled = false;

    const initialize = async () => {
      if (!isSupabaseConfigured) {
        setInitializing(false);
        return;
      }

      const { data } = await supabase.auth.getSession();
      if (data.session && !cancelled) {
        try {
          const profile = await api.me();
          if (cancelled) return;
          await applyProfile(profile);
        } catch (error: unknown) {
          if (cancelled) return;
          if (error instanceof ApiError && error.status === 401) {
            await supabase.auth.signOut();
            setStoredUser(null);
            setUser(null);
          }
          // Network errors keep the saved session so pages can show their own retry state.
        }
      }

      if (!cancelled) setInitializing(false);
    };

    void initialize();

    return () => {
      cancelled = true;
    };
  }, [applyProfile]);

  // Sign out (Supabase sets its session to null) should clear the cached profile too.
  useEffect(() => {
    if (!isSupabaseConfigured) return;
    const { data } = supabase.auth.onAuthStateChange((_event, session) => {
      if (!session) {
        setStoredUser(null);
        setUser(null);
      }
    });
    return () => data.subscription.unsubscribe();
  }, []);

  const login = useCallback(
    async (email: string, password: string) => {
      if (!isSupabaseConfigured) requireSupabase();
      const { data, error } = await supabase.auth.signInWithPassword({
        email: email.trim(),
        password,
      });
      if (error) mapSupabaseAuthError(error);
      if (!data.session) {
        throw new ApiError(401, 'Sign in did not return a session. Confirm your email address and try again.');
      }
      await applyProfile(await api.me());
    },
    [applyProfile],
  );

  const register = useCallback(
    async (email: string, password: string) => {
      if (!isSupabaseConfigured) requireSupabase();
      const { data, error } = await supabase.auth.signUp({
        email: email.trim(),
        password,
        options: { emailRedirectTo: `${window.location.origin}/login` },
      });
      if (error) mapSupabaseAuthError(error);
      if (!data.session || !data.user) {
        // With email confirmation enabled Supabase creates the user but returns no session yet.
        return { requiresEmailConfirmation: true };
      }
      await applyProfile(await api.me());
      return { requiresEmailConfirmation: false };
    },
    [applyProfile],
  );

  const value = useMemo(
    () => ({ user, initializing, login, register, logout }),
    [user, initializing, login, register, logout],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const context = useContext(AuthContext);
  if (!context) throw new Error('useAuth must be used inside AuthProvider.');
  return context;
}
