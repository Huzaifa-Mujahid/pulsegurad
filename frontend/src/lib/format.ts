import type { Monitor, MonitorStatus } from '../types';

export const STATUS_LABELS: Record<MonitorStatus, string> = {
  Operational: 'Operational',
  Degraded: 'Degraded',
  Down: 'Down',
  Pending: 'Pending',
};

export const STATUS_ORDER: MonitorStatus[] = ['Operational', 'Degraded', 'Down', 'Pending'];

export function formatMs(value: number | null | undefined): string {
  if (value === null || value === undefined || Number.isNaN(value)) return '—';
  return `${Math.round(value).toLocaleString('en-US')} ms`;
}

export function formatPercent(value: number | null | undefined): string {
  if (value === null || value === undefined || Number.isNaN(value)) return '—';
  return `${value.toFixed(2)}%`;
}

export function formatInterval(seconds: number): string {
  if (seconds < 60) return `${seconds}s`;
  if (seconds % 3600 === 0) return `${seconds / 3600}h`;
  if (seconds % 60 === 0) return `${seconds / 60}m`;
  return `${Math.floor(seconds / 60)}m ${seconds % 60}s`;
}

export function formatDuration(totalSeconds: number): string {
  const seconds = Math.max(0, Math.round(totalSeconds));
  if (seconds < 60) return `${seconds}s`;
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes}m ${seconds % 60}s`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return `${hours}h ${minutes % 60}m`;
  const days = Math.floor(hours / 24);
  return `${days}d ${hours % 24}h`;
}

export function formatRelativeTime(iso: string | null | undefined): string {
  if (!iso) return 'Never';
  const then = new Date(iso).getTime();
  if (Number.isNaN(then)) return 'Never';
  const diffSeconds = Math.round((Date.now() - then) / 1000);
  const abs = Math.abs(diffSeconds);
  const suffix = diffSeconds >= 0 ? 'ago' : 'from now';
  if (abs < 5) return 'Just now';
  if (abs < 60) return `${abs}s ${suffix}`;
  if (abs < 3600) return `${Math.floor(abs / 60)}m ${suffix}`;
  if (abs < 86400) return `${Math.floor(abs / 3600)}h ${suffix}`;
  return `${Math.floor(abs / 86400)}d ${suffix}`;
}

// All displayed clock times are UTC, matching the API and the Stitch design exports.
const dateTimeFormatter = new Intl.DateTimeFormat('en-GB', {
  day: '2-digit',
  month: 'short',
  year: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
  hour12: false,
  timeZone: 'UTC',
});

const shortDateTimeFormatter = new Intl.DateTimeFormat('en-GB', {
  day: '2-digit',
  month: 'short',
  hour: '2-digit',
  minute: '2-digit',
  hour12: false,
  timeZone: 'UTC',
});

const clockFormatter = new Intl.DateTimeFormat('en-GB', {
  hour: '2-digit',
  minute: '2-digit',
  hour12: false,
  timeZone: 'UTC',
});

export function formatDateTime(iso: string | null | undefined): string {
  if (!iso) return '—';
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? '—' : `${dateTimeFormatter.format(date)} UTC`;
}

export function formatShortDateTime(iso: string | null | undefined): string {
  if (!iso) return '—';
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? '—' : `${shortDateTimeFormatter.format(date)} UTC`;
}

export function formatUtcTimestamp(iso: string | null | undefined): string {
  if (!iso) return '—';
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '—';
  return `${date.toISOString().slice(0, 19).replace('T', ' ')} UTC`;
}

export function formatClockTime(iso: string | null | undefined): string {
  if (!iso) return '—';
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? '—' : clockFormatter.format(date);
}

export function monitorProtocol(url: string): 'HTTPS' | 'HTTP' {
  return url.trim().toLowerCase().startsWith('https://') ? 'HTTPS' : 'HTTP';
}

export function monitorHost(url: string): string {
  try {
    return new URL(url).host;
  } catch {
    return url;
  }
}

export function monitorSubtitle(monitor: Pick<Monitor, 'url' | 'intervalSeconds'>): string {
  return `${monitorProtocol(monitor.url)} • Checked every ${formatInterval(monitor.intervalSeconds)}`;
}

export function checkTypeLabel(url: string): string {
  return `${monitorProtocol(url)} GET`;
}

export function resultLabel(success: boolean, statusCode: number | null): string {
  if (!success) return statusCode ? `Failed (${statusCode})` : 'Failed';
  return statusCode ? `${statusCode} OK` : 'OK';
}

export function daysUntil(iso: string | null | undefined): number | null {
  if (!iso) return null;
  const time = new Date(iso).getTime();
  if (Number.isNaN(time)) return null;
  return Math.floor((time - Date.now()) / 86_400_000);
}

export interface CertificateSummary {
  value: string;
  detail: string;
}

export function certificateSummary(url: string, expiresAt: string | null | undefined): CertificateSummary {
  if (monitorProtocol(url) === 'HTTP') {
    return { value: 'Not applicable', detail: 'Monitor uses plain HTTP' };
  }
  const days = daysUntil(expiresAt);
  if (days === null) {
    return { value: '—', detail: 'No certificate data yet' };
  }
  if (days < 0) {
    return { value: 'Expired', detail: `Expired ${formatRelativeTime(expiresAt)}` };
  }
  const value = days <= 14 ? 'Expiring soon' : 'Valid';
  const detail = days === 0 ? 'Expires today' : `Expires in ${days} day${days === 1 ? '' : 's'}`;
  return { value, detail };
}

export function initialsFor(email: string | undefined): string {
  if (!email) return 'PG';
  return email.trim().slice(0, 2).toUpperCase();
}
