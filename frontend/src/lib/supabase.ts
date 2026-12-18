import { createClient } from '@supabase/supabase-js';

const RAW_URL = (import.meta.env.VITE_SUPABASE_URL as string | undefined)?.trim() ?? '';
const RAW_KEY = ((import.meta.env.VITE_SUPABASE_ANON_KEY ??
  import.meta.env.VITE_SUPABASE_PUBLISHABLE_KEY) as string | undefined)?.trim() ?? '';

/** True only when VITE_SUPABASE_URL and a key are configured. */
export const isSupabaseConfigured = Boolean(RAW_URL && RAW_KEY);

export const SUPABASE_URL = RAW_URL.replace(/\/+$/, '');
const SUPABASE_KEY = RAW_KEY || 'placeholder-anon-key';

/** Supabase client for sign-in (email/password). Sessions are stored by supabase-js. */
export const supabase = createClient(
  isSupabaseConfigured ? SUPABASE_URL : 'https://placeholder.supabase.co',
  isSupabaseConfigured ? SUPABASE_KEY : 'placeholder-anon-key',
  {
    auth: {
      persistSession: true,
      autoRefreshToken: true,
      detectSessionInUrl: false,
    },
  },
);

/**
 * Returns the current Supabase access token (refreshes the session when needed).
 * The backend validates it; the API sends it as `Authorization: Bearer <token>`.
 */
export async function getAccessToken(): Promise<string | null> {
  if (!isSupabaseConfigured) return null;
  const { data } = await supabase.auth.getSession();
  return data.session?.access_token ?? null;
}
