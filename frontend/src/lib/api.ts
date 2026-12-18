import type {
  AlertSettings,
  AlertTestResponse,
  AuthResponse,
  Monitor,
  MonitorDetail,
  MonitorOverview,
  MonitorRequest,
  UpdateAlertSettingsRequest,
  User,
} from '../types';

const RAW_BASE_URL = import.meta.env.VITE_API_URL as string | undefined;

/** Backend base URL from VITE_API_URL (build-time env var), with a safe local default. */
export const API_BASE_URL = (
  RAW_BASE_URL && RAW_BASE_URL.trim() ? RAW_BASE_URL.trim() : 'http://localhost:5080'
).replace(/\/+$/, '');

const TOKEN_KEY = 'pulseguard.token';
const USER_KEY = 'pulseguard.user';

export function getStoredToken(): string | null {
  try {
    return localStorage.getItem(TOKEN_KEY);
  } catch {
    return null;
  }
}

export function setStoredToken(token: string | null): void {
  try {
    if (token) localStorage.setItem(TOKEN_KEY, token);
    else localStorage.removeItem(TOKEN_KEY);
  } catch {
    // Storage can be unavailable in private mode; the app still works for the session.
  }
}

export function getStoredUser(): User | null {
  try {
    const raw = localStorage.getItem(USER_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as Partial<User>;
    if (typeof parsed.id === 'string' && typeof parsed.email === 'string' && typeof parsed.plan === 'string') {
      return parsed as User;
    }
    return null;
  } catch {
    return null;
  }
}

export function setStoredUser(user: User | null): void {
  try {
    if (user) localStorage.setItem(USER_KEY, JSON.stringify(user));
    else localStorage.removeItem(USER_KEY);
  } catch {
    // Ignore storage failures.
  }
}

export class ApiError extends Error {
  readonly status: number;

  constructor(status: number, message: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
  }
}

let unauthorizedHandler: (() => void) | null = null;

export function setUnauthorizedHandler(handler: (() => void) | null): void {
  unauthorizedHandler = handler;
}

export function getErrorMessage(error: unknown): string {
  if (error instanceof ApiError) return error.message;
  if (error instanceof Error && error.message) return error.message;
  return 'Something went wrong. Please try again.';
}

interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE';
  body?: unknown;
  signal?: AbortSignal;
  auth?: boolean;
}

function isErrorPayload(value: unknown): value is { error: string } {
  return (
    typeof value === 'object' &&
    value !== null &&
    'error' in value &&
    typeof (value as { error: unknown }).error === 'string'
  );
}

function defaultMessage(status: number): string {
  switch (status) {
    case 400:
      return 'The request was invalid. Please check the details and try again.';
    case 401:
      return 'Your session has expired. Please sign in again.';
    case 403:
      return 'You do not have permission to do that.';
    case 404:
      return 'We could not find that resource.';
    case 409:
      return 'That already exists.';
    default:
      if (status >= 500) return 'The server ran into a problem. Please try again shortly.';
      return `Request failed (${status}).`;
  }
}

async function request<T>(path: string, options: RequestOptions = {}): Promise<T> {
  const { method = 'GET', body, signal, auth = true } = options;
  const headers: Record<string, string> = { Accept: 'application/json' };
  if (body !== undefined) headers['Content-Type'] = 'application/json';

  const token = getStoredToken();
  if (auth && token) headers.Authorization = `Bearer ${token}`;

  let response: Response;
  try {
    response = await fetch(`${API_BASE_URL}${path}`, {
      method,
      headers,
      body: body !== undefined ? JSON.stringify(body) : undefined,
      signal,
    });
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error;
    throw new ApiError(
      0,
      'Unable to reach the PulseGuard API. Check your connection and that the backend is running.',
    );
  }

  if (response.status === 204) return undefined as T;

  let payload: unknown = null;
  const text = await response.text();
  if (text) {
    try {
      payload = JSON.parse(text);
    } catch {
      payload = null;
    }
  }

  if (!response.ok) {
    const message = isErrorPayload(payload) ? payload.error : defaultMessage(response.status);
    if (response.status === 401 && auth) {
      unauthorizedHandler?.();
    }
    throw new ApiError(response.status, message);
  }

  return payload as T;
}

function buildQuery(params: Record<string, number | undefined>): string {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined) search.set(key, String(value));
  }
  const text = search.toString();
  return text ? `?${text}` : '';
}

export const api = {
  register(email: string, password: string): Promise<AuthResponse> {
    return request<AuthResponse>('/api/auth/register', {
      method: 'POST',
      body: { email, password },
      auth: false,
    });
  },

  login(email: string, password: string): Promise<AuthResponse> {
    return request<AuthResponse>('/api/auth/login', {
      method: 'POST',
      body: { email, password },
      auth: false,
    });
  },

  me(): Promise<User> {
    return request<User>('/api/auth/me');
  },

  overview(params: { hours?: number; buckets?: number } = {}, signal?: AbortSignal): Promise<MonitorOverview> {
    return request<MonitorOverview>(`/api/monitors/overview${buildQuery(params)}`, { signal });
  },

  detail(
    id: string,
    params: { hours?: number; buckets?: number; logLimit?: number; incidentLimit?: number } = {},
    signal?: AbortSignal,
  ): Promise<MonitorDetail> {
    return request<MonitorDetail>(
      `/api/monitors/${encodeURIComponent(id)}/detail${buildQuery(params)}`,
      { signal },
    );
  },

  createMonitor(body: MonitorRequest): Promise<Monitor> {
    return request<Monitor>('/api/monitors', { method: 'POST', body });
  },

  updateMonitor(id: string, body: MonitorRequest): Promise<Monitor> {
    return request<Monitor>(`/api/monitors/${encodeURIComponent(id)}`, { method: 'PUT', body });
  },

  deleteMonitor(id: string): Promise<void> {
    return request<void>(`/api/monitors/${encodeURIComponent(id)}`, { method: 'DELETE' });
  },

  alertSettings(signal?: AbortSignal): Promise<AlertSettings> {
    return request<AlertSettings>('/api/alerts/settings', { signal });
  },

  updateAlertSettings(body: UpdateAlertSettingsRequest): Promise<AlertSettings> {
    return request<AlertSettings>('/api/alerts/settings', { method: 'PUT', body });
  },

  testAlerts(): Promise<AlertTestResponse> {
    return request<AlertTestResponse>('/api/alerts/test', { method: 'POST' });
  },
};
