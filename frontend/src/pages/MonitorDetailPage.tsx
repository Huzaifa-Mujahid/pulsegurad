import {
  useCallback,
  useEffect,
  useRef,
  useState,
  type ReactNode,
} from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { DeleteMonitorDialog } from '../components/DeleteMonitorDialog';
import { LatencyChart } from '../components/LatencyChart';
import { MonitorFormModal } from '../components/MonitorFormModal';
import {
  AlertCircleIcon,
  ClockIcon,
  EditIcon,
  RefreshIcon,
  SearchIcon,
  TrashIcon,
} from '../components/icons';
import {
  EmptyState,
  ErrorBanner,
  IconButton,
  Skeleton,
  StatusDot,
  buttonSecondary,
} from '../components/ui';
import { ApiError, api, getErrorMessage } from '../lib/api';
import {
  certificateSummary,
  checkTypeLabel,
  formatDateTime,
  formatDuration,
  formatMs,
  formatPercent,
  formatRelativeTime,
  formatShortDateTime,
  formatUtcTimestamp,
  resultLabel,
} from '../lib/format';
import { useMonitorRealtime } from '../lib/realtime';
import type { MonitorCheckedEvent, MonitorDetail } from '../types';

function DetailSkeleton() {
  return (
    <div className="flex flex-col gap-6" role="status" aria-label="Loading monitor details">
      <div className="grid grid-cols-1 gap-px overflow-hidden rounded-card border border-hairline bg-hairline sm:grid-cols-2 xl:grid-cols-4">
        {[0, 1, 2, 3].map((cell) => (
          <div key={cell} className="flex flex-col gap-2 bg-card p-5">
            <Skeleton className="h-3 w-20" />
            <Skeleton className="h-5 w-28" />
            <Skeleton className="h-3 w-32" />
          </div>
        ))}
      </div>
      <div className="rounded-card border border-hairline bg-card p-5 sm:p-6">
        <Skeleton className="h-4 w-40" />
        <Skeleton className="mt-2 h-3 w-64" />
        <Skeleton className="mt-5 h-52 w-full rounded-card" />
      </div>
      <div className="flex flex-col gap-3">
        <Skeleton className="h-4 w-36" />
        <div className="divide-y divide-hairline rounded-card border border-hairline bg-card">
          {[0, 1, 2, 3].map((row) => (
            <div key={row} className="flex items-center gap-4 px-4 py-3">
              <Skeleton className="h-3 w-36" />
              <Skeleton className="h-3 w-20" />
              <Skeleton className="ml-auto h-3 w-14" />
              <Skeleton className="h-3 w-12" />
            </div>
          ))}
        </div>
      </div>
    </div>
  );
}

export function MonitorDetailPage() {
  const { id = '' } = useParams<{ id: string }>();
  const navigate = useNavigate();

  const [detail, setDetail] = useState<MonitorDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notFound, setNotFound] = useState(false);
  const [editing, setEditing] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const requestIdRef = useRef(0);
  const syncTimerRef = useRef<number | null>(null);

  const load = useCallback(
    async (mode: 'initial' | 'refresh' | 'silent') => {
      const requestId = ++requestIdRef.current;
      if (mode === 'initial') setLoading(true);
      if (mode === 'refresh') setRefreshing(true);
      try {
        const data = await api.detail(id, {
          hours: 24,
          buckets: 48,
          logLimit: 50,
          incidentLimit: 25,
        });
        if (requestId !== requestIdRef.current) return;
        setDetail(data);
        setError(null);
        setNotFound(false);
      } catch (caught) {
        if (requestId !== requestIdRef.current) return;
        if (caught instanceof ApiError && caught.status === 401) return;
        if (caught instanceof DOMException && caught.name === 'AbortError') return;
        if (caught instanceof ApiError && caught.status === 404) {
          setNotFound(true);
          setDetail(null);
          setError(null);
          return;
        }
        setError(getErrorMessage(caught));
      } finally {
        if (requestId === requestIdRef.current) {
          setLoading(false);
          setRefreshing(false);
        }
      }
    },
    [id],
  );

  useEffect(() => {
    setDetail(null);
    setError(null);
    setNotFound(false);
    setEditing(false);
    setDeleting(false);
    void load('initial');
  }, [load]);

  // Coalesce bursts of live check events into one silent REST refresh for logs, incidents and series.
  const scheduleResync = useCallback(() => {
    if (syncTimerRef.current !== null) window.clearTimeout(syncTimerRef.current);
    syncTimerRef.current = window.setTimeout(() => {
      syncTimerRef.current = null;
      void load('silent');
    }, 350);
  }, [load]);

  useEffect(
    () => () => {
      if (syncTimerRef.current !== null) window.clearTimeout(syncTimerRef.current);
    },
    [],
  );

  const handleChecked = useCallback(
    (event: MonitorCheckedEvent) => {
      if (event.monitorId !== id) return;
      setDetail((current) => {
        if (!current || current.monitor.id !== event.monitorId) return current;
        const wasDown = current.monitor.status === 'Down';
        const isDown = event.status === 'Down';
        return {
          ...current,
          monitor: { ...current.monitor, status: event.status },
          stats: {
            ...current.stats,
            lastCheckedAt: event.checkedAt,
            lastLatencyMs: event.latencyMs,
            lastSuccess: event.success,
            lastStatusCode: event.statusCode,
            lastError: event.error,
            openIncidentCount: Math.max(
              0,
              current.stats.openIncidentCount + (isDown && !wasDown ? 1 : 0) - (!isDown && wasDown ? 1 : 0),
            ),
          },
        };
      });
      scheduleResync();
    },
    [id, scheduleResync],
  );

  const realtimeStatus = useMonitorRealtime(handleChecked, scheduleResync);

  // Polling is a fallback only while the SignalR connection is not live.
  useEffect(() => {
    if (notFound || realtimeStatus === 'live') return;
    const interval = window.setInterval(() => {
      if (document.visibilityState === 'visible') void load('silent');
    }, 15_000);
    return () => window.clearInterval(interval);
  }, [load, notFound, realtimeStatus]);

  const realtimeLabel =
    realtimeStatus === 'live'
      ? 'Live'
      : realtimeStatus === 'connecting'
        ? 'Connecting…'
        : 'Reconnecting…';

  const breadcrumb = (
    <nav
      aria-label="Breadcrumb"
      className="flex min-w-0 items-center gap-1.5 font-body text-body-sm text-subtle"
    >
      <Link
        to="/"
        className="rounded-button transition-colors duration-state-change hover:text-ink focus-ring"
      >
        Monitors
      </Link>
      <span aria-hidden="true">/</span>
      <span className="truncate text-ink">{detail?.monitor.name ?? 'Monitor'}</span>
    </nav>
  );

  if (loading && !detail) {
    return (
      <div className="flex flex-col">
        <header className="border-b border-hairline bg-surface px-4 py-4 sm:px-6 lg:px-8">
          {breadcrumb}
          <Skeleton className="mt-2 h-7 w-56" />
        </header>
        <div className="mx-auto w-full max-w-6xl p-4 sm:p-6 lg:p-8">
          <DetailSkeleton />
        </div>
      </div>
    );
  }

  if (notFound) {
    return (
      <div className="flex flex-col">
        <header className="border-b border-hairline bg-surface px-4 py-4 sm:px-6 lg:px-8">
          {breadcrumb}
          <h1 className="mt-1 font-headline text-headline-lg text-ink">Monitor not found</h1>
        </header>
        <div className="mx-auto w-full max-w-6xl p-4 sm:p-6 lg:p-8">
          <EmptyState
            icon={<SearchIcon className="h-4 w-4" />}
            title="We couldn't find that monitor"
            description="It may have been deleted, or it belongs to another account."
            action={
              <Link to="/" className={buttonSecondary}>
                Back to monitors
              </Link>
            }
          />
        </div>
      </div>
    );
  }

  if (!detail) {
    return (
      <div className="flex flex-col">
        <header className="border-b border-hairline bg-surface px-4 py-4 sm:px-6 lg:px-8">
          {breadcrumb}
          <h1 className="mt-1 font-headline text-headline-lg text-ink">Monitor</h1>
        </header>
        <div className="mx-auto w-full max-w-6xl p-4 sm:p-6 lg:p-8">
          <ErrorBanner
            message={error ?? 'Unable to load this monitor.'}
            onRetry={() => void load('initial')}
          />
          <div className="mt-4">
            <Link to="/" className={`${buttonSecondary} focus-ring`}>
              Back to monitors
            </Link>
          </div>
        </div>
      </div>
    );
  }

  const { monitor, stats, series, logs, incidents } = detail;
  const certificate = certificateSummary(monitor.url, stats.certificateExpiresAt);

  const metrics: { label: string; value: ReactNode; detail: string }[] = [
    {
      label: 'Current status',
      value: (
        <span className="flex items-center gap-2">
          <StatusDot status={monitor.status} />
          <span className="font-metric text-metric-md text-ink tabular-nums">{monitor.status}</span>
        </span>
      ),
      detail: stats.lastCheckedAt
        ? `Last checked ${formatRelativeTime(stats.lastCheckedAt)}`
        : 'Awaiting first check',
    },
    {
      label: `Avg latency (${stats.hours}h)`,
      value: (
        <span className="font-metric text-metric-md text-ink tabular-nums">
          {formatMs(stats.avgLatencyMs)}
        </span>
      ),
      detail:
        stats.avgDnsMs !== null
          ? `Avg DNS ${formatMs(stats.avgDnsMs)}`
          : `Last ${stats.hours} hours`,
    },
    {
      label: 'SSL certificate',
      value: <span className="font-metric text-metric-md text-ink">{certificate.value}</span>,
      detail: certificate.detail,
    },
    {
      label: `Uptime (${stats.hours}h)`,
      value: (
        <span className="font-metric text-metric-md text-ink tabular-nums">
          {formatPercent(stats.uptimePercent)}
        </span>
      ),
      detail: `${stats.successCount} of ${stats.checkCount} checks passed`,
    },
  ];

  return (
    <div className="flex flex-col">
      <header className="border-b border-hairline bg-surface px-4 py-4 sm:px-6 lg:px-8">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div className="flex min-w-0 flex-col gap-1">
            {breadcrumb}
            <div className="flex min-w-0 items-center gap-2.5">
              <StatusDot status={monitor.status} />
              <h1 className="truncate font-headline text-headline-lg text-ink">{monitor.name}</h1>
            </div>
            <p className="truncate font-body text-body-sm text-subtle">{monitor.url}</p>
          </div>

          <div className="flex flex-wrap items-center gap-2">
            <span
              role="status"
              aria-live="polite"
              className="whitespace-nowrap font-body text-body-sm text-subtle"
            >
              {realtimeLabel}
            </span>
            <IconButton
              label="Refresh monitor"
              onClick={() => void load('refresh')}
              disabled={refreshing}
            >
              <RefreshIcon className={refreshing ? 'h-4 w-4 animate-spin' : 'h-4 w-4'} />
            </IconButton>
            <button type="button" onClick={() => setEditing(true)} className={buttonSecondary}>
              <EditIcon />
              <span>Edit</span>
            </button>
            <button type="button" onClick={() => setDeleting(true)} className={buttonSecondary}>
              <TrashIcon />
              <span>Delete</span>
            </button>
          </div>
        </div>
      </header>

      <div className="mx-auto w-full max-w-6xl p-4 sm:p-6 lg:p-8">
        <div className="flex flex-col gap-6">
          {error && <ErrorBanner message={error} onRetry={() => void load('refresh')} />}

          <section
            aria-label="Key metrics"
            className="grid grid-cols-1 gap-px overflow-hidden rounded-card border border-hairline bg-hairline sm:grid-cols-2 xl:grid-cols-4"
          >
            {metrics.map((metric) => (
              <div key={metric.label} className="flex flex-col gap-1.5 bg-card p-5">
                <span className="font-label text-label-sm text-subtle">{metric.label}</span>
                {metric.value}
                <span className="font-body text-body-sm text-subtle tabular-nums">
                  {metric.detail}
                </span>
              </div>
            ))}
          </section>

          <LatencyChart series={series} thresholdMs={stats.slowThresholdMs} hours={stats.hours} />

          <section aria-label="Recent check logs" className="flex flex-col gap-3">
            <div className="flex flex-wrap items-baseline justify-between gap-2">
              <h2 className="font-headline text-headline-sm text-ink">Recent check logs</h2>
              <span className="font-body text-body-sm text-subtle tabular-nums">
                {logs.length} of {stats.checkCount} checks in the last {stats.hours}h
              </span>
            </div>

            {logs.length === 0 ? (
              <EmptyState
                icon={<ClockIcon className="h-4 w-4" />}
                title="No checks recorded yet"
                description="Results will appear here once the monitoring engine completes a check."
              />
            ) : (
              <div className="w-full overflow-x-auto rounded-card border border-hairline bg-surface">
                <table className="w-full min-w-[640px] border-collapse text-left">
                  <caption className="sr-only">Recent check logs for {monitor.name}</caption>
                  <thead>
                    <tr className="border-b border-hairline bg-card">
                      <th
                        scope="col"
                        className="whitespace-nowrap px-4 py-3 font-label text-label-sm text-subtle"
                      >
                        Timestamp (UTC)
                      </th>
                      <th
                        scope="col"
                        className="whitespace-nowrap px-4 py-3 font-label text-label-sm text-subtle"
                      >
                        Result
                      </th>
                      <th
                        scope="col"
                        className="whitespace-nowrap px-4 py-3 text-right font-label text-label-sm text-subtle"
                      >
                        Latency
                      </th>
                      <th
                        scope="col"
                        className="whitespace-nowrap px-4 py-3 text-right font-label text-label-sm text-subtle"
                      >
                        DNS
                      </th>
                      <th
                        scope="col"
                        className="whitespace-nowrap px-4 py-3 font-label text-label-sm text-subtle"
                      >
                        Check
                      </th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-hairline">
                    {logs.map((log) => (
                      <tr
                        key={log.id}
                        className="transition-colors duration-state-change hover:bg-card"
                      >
                        <td
                          className="whitespace-nowrap px-4 py-3 font-body text-body-sm text-ink tabular-nums"
                          title={formatDateTime(log.timestamp)}
                        >
                          {formatUtcTimestamp(log.timestamp)}
                        </td>
                        <td className="whitespace-nowrap px-4 py-3 font-body text-body-sm text-ink">
                          <span className="inline-flex items-center gap-2">
                            <StatusDot status={log.success ? 'Operational' : 'Down'} />
                            <span className="tabular-nums">
                              {resultLabel(log.success, log.statusCode)}
                            </span>
                          </span>
                        </td>
                        <td className="whitespace-nowrap px-4 py-3 text-right font-metric text-metric-sm text-ink tabular-nums">
                          {formatMs(log.latencyMs)}
                        </td>
                        <td className="whitespace-nowrap px-4 py-3 text-right font-body text-body-sm text-subtle tabular-nums">
                          {log.dnsMs !== null ? formatMs(log.dnsMs) : '—'}
                        </td>
                        <td
                          className="max-w-[240px] truncate px-4 py-3 font-body text-body-sm text-subtle"
                          title={log.error ?? checkTypeLabel(monitor.url)}
                        >
                          {log.success ? checkTypeLabel(monitor.url) : log.error ?? 'Check failed'}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>

          <section aria-label="Incidents" className="flex flex-col gap-3">
            <div className="flex flex-wrap items-baseline justify-between gap-2">
              <h2 className="font-headline text-headline-sm text-ink">Incidents</h2>
              <span className="font-body text-body-sm text-subtle tabular-nums">
                {incidents.length} shown
                {stats.openIncidentCount > 0 ? ` • ${stats.openIncidentCount} open` : ''}
              </span>
            </div>

            {incidents.length === 0 ? (
              <EmptyState
                icon={<AlertCircleIcon className="h-4 w-4" />}
                title="No incidents recorded"
                description="An incident opens automatically after 3 consecutive failed checks, and closes on the first successful check."
              />
            ) : (
              <div className="divide-y divide-hairline rounded-card border border-hairline bg-card">
                {incidents.map((incident) => {
                  const open = incident.endedAt === null;
                  return (
                    <div
                      key={incident.id}
                      className="flex flex-col gap-2 px-4 py-4 sm:flex-row sm:items-start sm:justify-between sm:gap-4 sm:px-6"
                    >
                      <div className="flex min-w-0 items-start gap-3">
                        <span className="mt-[5px]">
                          <StatusDot status={open ? 'Down' : 'Operational'} />
                        </span>
                        <div className="min-w-0">
                          <p className="font-label text-label-md text-ink">
                            {incident.reason || 'Incident'}
                          </p>
                          <p className="mt-0.5 font-body text-body-sm text-subtle tabular-nums">
                            Started {formatShortDateTime(incident.startedAt)}
                            {incident.endedAt
                              ? ` • Ended ${formatShortDateTime(incident.endedAt)}`
                              : ''}
                          </p>
                        </div>
                      </div>
                      <div className="flex shrink-0 items-center gap-3 pl-[18px] sm:flex-col sm:items-end sm:gap-0.5 sm:pl-0">
                        <span className="font-label text-label-sm text-ink">
                          {open ? 'Ongoing' : 'Resolved'}
                        </span>
                        <span className="font-metric text-metric-sm text-subtle tabular-nums">
                          {formatDuration(incident.durationSeconds)}
                        </span>
                      </div>
                    </div>
                  );
                })}
              </div>
            )}
          </section>
        </div>
      </div>

      {editing && (
        <MonitorFormModal
          key={monitor.id}
          monitor={monitor}
          onClose={() => setEditing(false)}
          onSaved={() => {
            setEditing(false);
            void load('refresh');
          }}
        />
      )}

      {deleting && (
        <DeleteMonitorDialog
          monitor={monitor}
          onClose={() => setDeleting(false)}
          onDeleted={() => navigate('/', { replace: true })}
        />
      )}
    </div>
  );
}
