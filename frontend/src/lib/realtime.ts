import { useEffect, useRef, useState } from 'react';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
  type IRetryPolicy,
  type RetryContext,
} from '@microsoft/signalr';
import type { MonitorCheckedEvent } from '../types';
import { API_BASE_URL } from './api';
import { getAccessToken } from './supabase';

export type RealtimeStatus = 'connecting' | 'live' | 'reconnecting';

/** SignalR authenticates the hub with the same JWT the REST client stores. */
export const MONITOR_HUB_URL = `${API_BASE_URL}/hubs/monitors`;

const MAX_AUTO_RECONNECT_ATTEMPTS = 6;
const BASE_RETRY_DELAY_MS = 1_000;
const MAX_RETRY_DELAY_MS = 30_000;

/** Exponential backoff with jitter, capped so reconnect storms stay gentle on the API. */
export function computeRetryDelay(attempt: number): number {
  const exponent = Math.min(Math.max(attempt, 0), 5);
  const capped = Math.min(MAX_RETRY_DELAY_MS, BASE_RETRY_DELAY_MS * 2 ** exponent);
  const jitter = 0.75 + Math.random() * 0.5;
  return Math.round(capped * jitter);
}

class JitteredBackoffRetryPolicy implements IRetryPolicy {
  nextRetryDelayInMilliseconds(context: RetryContext): number | null {
    if (context.previousRetryCount >= MAX_AUTO_RECONNECT_ATTEMPTS) return null;
    return computeRetryDelay(context.previousRetryCount);
  }
}

/**
 * Keeps one SignalR connection to `/hubs/monitors` for the signed-in user.
 *
 * - Receives `monitorChecked` events and forwards them to `onChecked` (latest callback, no reconnect).
 * - Reconnects with SignalR's automatic reconnect (jittered backoff), then falls back to a fresh
 *   start loop; also retries immediately when the browser comes back online or the tab is visible.
 * - Calls `onResync` after every initial connect and reconnect so callers can re-fetch what they
 *   missed while disconnected.
 */
export function useMonitorRealtime(
  onChecked: (event: MonitorCheckedEvent) => void,
  onResync?: () => void,
): RealtimeStatus {
  const [status, setStatus] = useState<RealtimeStatus>('connecting');
  const onCheckedRef = useRef(onChecked);
  const onResyncRef = useRef(onResync);
  onCheckedRef.current = onChecked;
  onResyncRef.current = onResync;

  useEffect(() => {
    let disposed = false;
    let connection: HubConnection | null = null;
    let retryTimer: number | null = null;
    let retryAttempt = 0;
    let starting = false;

    const clearRetryTimer = () => {
      if (retryTimer !== null) {
        window.clearTimeout(retryTimer);
        retryTimer = null;
      }
    };

    const createConnection = (): HubConnection => {
      const conn = new HubConnectionBuilder()
        .withUrl(MONITOR_HUB_URL, {
          accessTokenFactory: async () => (await getAccessToken()) ?? '',
          // Auth is a bearer token, not cookies; avoids requiring credentialed CORS on the API.
          withCredentials: false,
        })
        .withAutomaticReconnect(new JitteredBackoffRetryPolicy())
        .configureLogging(LogLevel.Warning)
        .build();

      conn.on('monitorChecked', (event: MonitorCheckedEvent) => {
        if (!disposed) onCheckedRef.current(event);
      });
      conn.onreconnecting(() => {
        if (!disposed && connection === conn) setStatus('reconnecting');
      });
      conn.onreconnected(() => {
        if (disposed || connection !== conn) return;
        retryAttempt = 0;
        setStatus('live');
        onResyncRef.current?.();
      });
      conn.onclose(() => {
        if (disposed || connection !== conn) return;
        setStatus('reconnecting');
        connection = null;
        scheduleStart();
      });
      return conn;
    };

    function scheduleStart() {
      if (disposed || retryTimer !== null) return;
      const delay = computeRetryDelay(retryAttempt++);
      retryTimer = window.setTimeout(() => {
        retryTimer = null;
        void ensureStarted();
      }, delay);
    }

    async function ensureStarted() {
      if (disposed || starting) return;
      if (
        connection &&
        (connection.state === HubConnectionState.Connected ||
          connection.state === HubConnectionState.Connecting ||
          connection.state === HubConnectionState.Reconnecting)
      ) {
        return;
      }

      starting = true;
      if (!connection) connection = createConnection();
      const target = connection;
      try {
        await target.start();
        if (disposed || connection !== target) return;
        retryAttempt = 0;
        setStatus('live');
        onResyncRef.current?.();
      } catch {
        if (disposed || connection !== target) return;
        connection = null;
        setStatus('reconnecting');
        void target.stop().catch(() => undefined);
        scheduleStart();
      } finally {
        starting = false;
      }
    }

    const restartIfDown = () => {
      if (disposed || starting) return;
      const state = connection?.state;
      if (state === HubConnectionState.Connected || state === HubConnectionState.Connecting) return;
      // Disconnected or stuck reconnecting: drop the old connection and retry right away.
      clearRetryTimer();
      retryAttempt = 0;
      if (connection) {
        const stale = connection;
        connection = null;
        void stale.stop().catch(() => undefined);
      }
      void ensureStarted();
    };

    const handleOnline = () => restartIfDown();
    const handleVisibilityChange = () => {
      if (document.visibilityState === 'visible') restartIfDown();
    };

    window.addEventListener('online', handleOnline);
    document.addEventListener('visibilitychange', handleVisibilityChange);
    void ensureStarted();

    return () => {
      disposed = true;
      clearRetryTimer();
      window.removeEventListener('online', handleOnline);
      document.removeEventListener('visibilitychange', handleVisibilityChange);
      const current = connection;
      connection = null;
      if (current) void current.stop().catch(() => undefined);
    };
  }, []);

  return status;
}
