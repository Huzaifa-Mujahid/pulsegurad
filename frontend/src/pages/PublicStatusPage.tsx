import { useEffect, useState } from 'react';
import { useParams } from 'react-router-dom';
import { LogoMark, MoonIcon, SunIcon } from '../components/icons';
import { ErrorBanner, IconButton, Skeleton, StatusDot, buttonSecondary } from '../components/ui';
import { ApiError, api, getErrorMessage } from '../lib/api';
import {
  formatDuration,
  formatMs,
  formatPercent,
  formatRelativeTime,
  formatShortDateTime,
} from '../lib/format';
import { useTheme } from '../lib/theme';
import type { MonitorStatus, PublicStatus, UptimeBucket } from '../types';

const STATUS_BANNER: Record<MonitorStatus, string> = {
  Operational: 'All systems operational',
  Degraded: 'Experiencing degraded performance',
  Down: 'Service outage in progress',
  Pending: 'Monitoring starting soon',
};

const incidentDateFormatter = new Intl.DateTimeFormat('en-US', {
  month: 'short',
  day: 'numeric',
  year: 'numeric',
  timeZone: 'UTC',
});

function bucketBarClass(bucket: UptimeBucket): string {
  if (bucket.checkCount === 0 || bucket.uptimePercent === null) return 'bg-hairline';
  if (bucket.uptimePercent >= 99.5) return 'bg-operational';
  if (bucket.uptimePercent >= 50) return 'bg-degraded';
  return 'bg-down';
}

function formatIncidentDate(iso: string): string {
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? '—' : incidentDateFormatter.format(date);
}

function StatusSkeleton() {
  return (
    <div role="status" aria-label="Loading status" className="flex flex-col gap-8">
      <div className="flex items-center justify-between gap-4 rounded-card border border-hairline bg-card px-6 py-4">
        <div className="flex items-center gap-3">
          <Skeleton className="h-1.5 w-1.5 rounded-full" />
          <Skeleton className="h-5 w-56 max-w-[60vw]" />
        </div>
        <Skeleton className="h-3.5 w-28" />
      </div>
      <div className="flex flex-col gap-3 rounded-card border border-hairline bg-surface p-6">
        <div className="flex items-center justify-between gap-4">
          <div className="flex items-center gap-2.5">
            <Skeleton className="h-1.5 w-1.5 rounded-full" />
            <Skeleton className="h-4 w-40" />
          </div>
          <Skeleton className="h-3.5 w-24" />
        </div>
        <Skeleton className="h-6 w-full" />
        <div className="flex items-center justify-between">
          <Skeleton className="h-3 w-20" />
          <Skeleton className="h-3 w-12" />
        </div>
      </div>
    </div>
  );
}

export function PublicStatusPage() {
  const { theme, toggleTheme } = useTheme();
  const { slug } = useParams<{ slug: string }>();
  const [status, setStatus] = useState<PublicStatus | null>(null);
  const [loading, setLoading] = useState(true);
  const [notFound, setNotFound] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [reloadKey, setReloadKey] = useState(0);

  useEffect(() => {
    if (!slug) {
      setNotFound(true);
      setLoading(false);
      return;
    }

    let active = true;
    let controller: AbortController | null = null;

    const load = async (initial: boolean) => {
      controller?.abort();
      controller = new AbortController();
      if (initial) setLoading(true);
      try {
        const data = await api.publicStatus(slug, controller.signal);
        if (!active) return;
        setStatus(data);
        setNotFound(false);
        setError(null);
      } catch (caught) {
        if (!active) return;
        if (caught instanceof DOMException && caught.name === 'AbortError') return;
        if (caught instanceof ApiError && caught.status === 404) {
          setStatus(null);
          setNotFound(true);
          setError(null);
          return;
        }
        setError(getErrorMessage(caught));
      } finally {
        if (active) setLoading(false);
      }
    };

    void load(true);
    const interval = window.setInterval(() => {
      if (document.visibilityState === 'visible') void load(false);
    }, 60_000);

    return () => {
      active = false;
      controller?.abort();
      window.clearInterval(interval);
    };
  }, [slug, reloadKey]);

  useEffect(() => {
    document.title = status ? `${status.name} — PulseGuard Status` : 'PulseGuard Status';
    return () => {
      document.title = 'PulseGuard';
    };
  }, [status]);

  return (
    <main className="min-h-screen bg-surface px-4 py-12 text-ink sm:px-6">
      <div className="mx-auto flex w-full max-w-[760px] flex-col gap-8">
        <header className="flex items-center justify-between gap-4">
          <div className="flex items-center gap-2.5">
            <LogoMark className="h-5 w-5 shrink-0 text-ink" />
            <span className="font-headline text-headline-md text-ink">PulseGuard Status</span>
          </div>
          <IconButton
            label={`Switch to ${theme === 'dark' ? 'light' : 'dark'} mode`}
            onClick={toggleTheme}
          >
            {theme === 'dark' ? <SunIcon /> : <MoonIcon />}
          </IconButton>
        </header>

        {loading && !status ? (
          <StatusSkeleton />
        ) : notFound ? (
          <section
            aria-label="Status page not found"
            className="flex flex-col items-center gap-2 rounded-card border border-hairline bg-card px-6 py-12 text-center"
          >
            <p className="font-metric text-metric-lg text-subtle tabular-nums">404</p>
            <h1 className="font-headline text-headline-md text-ink">Status page not found</h1>
            <p className="max-w-sm font-body text-body-sm text-subtle">
              This status page does not exist or the monitor is not public.
            </p>
          </section>
        ) : error && !status ? (
          <ErrorBanner
            message={error}
            onRetry={() => {
              setError(null);
              setReloadKey((key) => key + 1);
            }}
          />
        ) : status ? (
          <>
            {error && (
              <ErrorBanner message={error} onRetry={() => setReloadKey((key) => key + 1)} />
            )}

            <section
              aria-label="Overall system status"
              className="flex flex-wrap items-center justify-between gap-4 rounded-card border border-hairline bg-card px-6 py-4"
            >
              <div className="flex items-center gap-3">
                <StatusDot status={status.status} />
                <h1 className="font-headline text-headline-md text-ink">
                  {STATUS_BANNER[status.status]}
                </h1>
              </div>
              <span className="font-body text-body-sm text-subtle tabular-nums">
                Last check {formatRelativeTime(status.lastCheckedAt).toLowerCase()}
              </span>
            </section>

            <section
              aria-label="Service uptime"
              className="rounded-card border border-hairline bg-surface"
            >
              <div className="flex flex-col gap-3 p-6">
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <div className="flex min-w-0 items-center gap-2.5">
                    <StatusDot status={status.status} />
                    <h2 className="truncate font-headline text-headline-sm text-ink">
                      {status.name}
                    </h2>
                  </div>
                  <span className="font-metric text-metric-sm text-ink tabular-nums">
                    {formatPercent(status.uptimePercent)} uptime
                  </span>
                </div>

                <div
                  className="flex h-6 w-full items-center gap-[3px]"
                  role="img"
                  aria-label={`30-day uptime history for ${status.name}`}
                >
                  {status.buckets.map((bucket) => (
                    <span
                      key={bucket.startUtc}
                      title={
                        bucket.checkCount === 0
                          ? `${formatIncidentDate(bucket.startUtc)} — no checks`
                          : `${formatIncidentDate(bucket.startUtc)} • ${formatPercent(bucket.uptimePercent)} uptime • ${bucket.checkCount} checks`
                      }
                      className={`h-6 min-w-0 flex-1 rounded-[2px] ${bucketBarClass(bucket)}`}
                    />
                  ))}
                </div>

                <div className="flex items-center justify-between gap-3 font-body text-body-sm text-subtle tabular-nums">
                  <span>30 days ago</span>
                  <span className="hidden sm:inline">
                    Avg response {formatMs(status.avgLatencyMs)} · {status.checkCount} checks
                  </span>
                  <span>Today</span>
                </div>
                <div className="font-body text-body-sm text-subtle tabular-nums sm:hidden">
                  Avg response {formatMs(status.avgLatencyMs)} · {status.checkCount} checks
                </div>
              </div>
            </section>

            <section aria-label="Incident history" className="flex flex-col gap-4 pt-1">
              <h2 className="font-headline text-headline-md text-ink">Incident History</h2>
              {status.incidents.length === 0 ? (
                <p className="border-t border-hairline pt-6 font-body text-body-sm text-subtle">
                  No incidents reported in the last 30 days.
                </p>
              ) : (
                <div className="divide-y divide-hairline border-t border-hairline">
                  {status.incidents.map((incident) => (
                    <article key={incident.id} className="flex flex-col gap-1.5 py-6">
                      <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1">
                        <h3 className="font-headline text-headline-sm text-ink">
                          {incident.reason}
                        </h3>
                        <span className="shrink-0 font-body text-body-sm text-subtle tabular-nums">
                          {formatIncidentDate(incident.startedAt)}
                        </span>
                      </div>
                      <p className="font-body text-body-sm text-subtle">
                        {incident.endedAt ? 'Resolved' : 'Ongoing'} — Started{' '}
                        <span className="tabular-nums">{formatShortDateTime(incident.startedAt)}</span>.
                        Total duration: <span className="tabular-nums">{formatDuration(incident.durationSeconds)}</span>.
                      </p>
                    </article>
                  ))}
                </div>
              )}
            </section>
          </>
        ) : error ? (
          <ErrorBanner
            message={error}
            onRetry={() => {
              setError(null);
              setReloadKey((key) => key + 1);
            }}
          />
        ) : (
          <button type="button" onClick={() => setReloadKey((key) => key + 1)} className={buttonSecondary}>
            Retry
          </button>
        )}

        <footer className="flex items-center justify-between gap-4 border-t border-hairline pt-4 font-body text-body-sm text-subtle">
          <span>Powered by PulseGuard</span>
          <span className="tabular-nums">UTC Time</span>
        </footer>
      </div>
    </main>
  );
}
