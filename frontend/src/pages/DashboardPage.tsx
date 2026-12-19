import { useCallback, useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { DeleteMonitorDialog } from '../components/DeleteMonitorDialog';
import { MonitorFormModal } from '../components/MonitorFormModal';
import {
  EditIcon,
  ExternalLinkIcon,
  KebabIcon,
  PlusIcon,
  PulseIcon,
  RefreshIcon,
  SearchIcon,
  TrashIcon,
} from '../components/icons';
import {
  EmptyState,
  ErrorBanner,
  IconButton,
  Skeleton,
  Spinner,
  StatusDot,
  buttonPrimary,
  buttonSecondary,
} from '../components/ui';
import { ApiError, api, getErrorMessage } from '../lib/api';
import {
  formatClockTime,
  formatMs,
  formatPercent,
  formatRelativeTime,
  monitorHost,
  monitorSubtitle,
} from '../lib/format';
import { useMonitorRealtime } from '../lib/realtime';
import type {
  Monitor,
  MonitorCheckedEvent,
  MonitorOverview,
  MonitorOverviewItem,
  MonitorStatus,
  UptimeBucket,
} from '../types';

type FilterKey = 'All' | MonitorStatus;

const FILTERS: { key: FilterKey; label: string }[] = [
  { key: 'All', label: 'All' },
  { key: 'Operational', label: 'Operational' },
  { key: 'Degraded', label: 'Degraded' },
  { key: 'Down', label: 'Down' },
  { key: 'Pending', label: 'Pending' },
];

function bucketBarClass(bucket: UptimeBucket): string {
  if (bucket.checkCount === 0 || bucket.uptimePercent === null) return 'bg-hairline';
  if (bucket.uptimePercent >= 99.5) return 'bg-operational';
  if (bucket.uptimePercent >= 50) return 'bg-degraded';
  return 'bg-down';
}

function toMonitor(item: MonitorOverviewItem): Monitor {
  return {
    id: item.id,
    name: item.name,
    url: item.url,
    intervalSeconds: item.intervalSeconds,
    status: item.status,
    isPublic: item.isPublic,
    createdAt: '',
    slug: item.slug,
  };
}

function MonitorRow({
  item,
  onEdit,
  onDelete,
}: {
  item: MonitorOverviewItem;
  onEdit: () => void;
  onDelete: () => void;
}) {
  const [menuOpen, setMenuOpen] = useState(false);
  const menuContainerRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!menuOpen) return;
    const handlePointerDown = (event: PointerEvent) => {
      if (!menuContainerRef.current?.contains(event.target as Node)) setMenuOpen(false);
    };
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setMenuOpen(false);
    };
    document.addEventListener('pointerdown', handlePointerDown);
    document.addEventListener('keydown', handleKeyDown);
    return () => {
      document.removeEventListener('pointerdown', handlePointerDown);
      document.removeEventListener('keydown', handleKeyDown);
    };
  }, [menuOpen]);

  return (
    <div className="relative flex items-center gap-2 px-4 py-4 transition-colors duration-state-change hover:bg-surface sm:gap-4 sm:px-6">
      <Link
        to={`/monitors/${item.id}`}
        className="flex min-w-0 flex-1 items-center gap-3 rounded-card focus-ring sm:gap-4"
        aria-label={`View details for ${item.name}`}
      >
        <div className="flex min-w-0 flex-1 items-center gap-3">
          <StatusDot status={item.status} />
          <div className="flex min-w-0 flex-col gap-0.5">
            <span className="truncate font-headline text-headline-sm text-ink">{item.name}</span>
            <span className="truncate font-body text-body-sm text-subtle">
              {monitorSubtitle(item)}
            </span>
          </div>
        </div>

        <div
          className="hidden items-center gap-[3px] md:flex"
          role="img"
          aria-label={`30-interval uptime history for ${item.name}`}
        >
          {item.buckets.map((bucket) => (
            <span
              key={bucket.startUtc}
              title={
                bucket.checkCount === 0
                  ? `${formatClockTime(bucket.startUtc)} – no checks`
                  : `${formatClockTime(bucket.startUtc)} • ${formatPercent(bucket.uptimePercent)} uptime • ${bucket.checkCount} checks`
              }
              className={`h-4 w-[2px] rounded-full ${bucketBarClass(bucket)}`}
            />
          ))}
        </div>

        <span
          className="hidden w-14 shrink-0 text-right font-metric text-metric-sm text-subtle tabular-nums sm:block"
          title={item.lastLatencyMs !== null ? 'Last latency' : undefined}
        >
          {formatMs(item.lastLatencyMs)}
        </span>

        <span className="w-16 shrink-0 text-right font-metric text-metric-sm text-ink tabular-nums">
          {formatPercent(item.uptimePercent)}
        </span>
      </Link>

      <div ref={menuContainerRef} className="relative shrink-0">
        <IconButton
          label={`Options for ${item.name}`}
          aria-haspopup="menu"
          aria-expanded={menuOpen}
          onClick={() => setMenuOpen((open) => !open)}
          className="border-transparent bg-transparent"
        >
          <KebabIcon />
        </IconButton>
        {menuOpen && (
          <div
            role="menu"
            aria-label={`Monitor actions for ${item.name}`}
            className="absolute right-0 top-9 z-20 w-44 rounded-card border border-hairline bg-surface p-1"
          >
            <button
              type="button"
              role="menuitem"
              onClick={() => {
                setMenuOpen(false);
                onEdit();
              }}
              className="flex w-full items-center gap-2 rounded-button px-2.5 py-2 text-left font-label text-label-sm text-ink transition-colors duration-state-change hover:bg-muted focus-ring"
            >
              <EditIcon />
              Edit monitor
            </button>
            {item.isPublic && item.slug && (
              <a
                role="menuitem"
                href={`/status/${encodeURIComponent(item.slug)}`}
                target="_blank"
                rel="noreferrer"
                onClick={() => setMenuOpen(false)}
                className="flex w-full items-center gap-2 rounded-button px-2.5 py-2 text-left font-label text-label-sm text-ink transition-colors duration-state-change hover:bg-muted focus-ring"
              >
                <ExternalLinkIcon />
                View status page
              </a>
            )}
            <button
              type="button"
              role="menuitem"
              onClick={() => {
                setMenuOpen(false);
                onDelete();
              }}
              className="flex w-full items-center gap-2 rounded-button px-2.5 py-2 text-left font-label text-label-sm text-ink transition-colors duration-state-change hover:bg-muted focus-ring"
            >
              <TrashIcon />
              Delete monitor
            </button>
          </div>
        )}
      </div>
    </div>
  );
}

function OverviewCount({ status, count }: { status: MonitorStatus; count: number }) {
  return (
    <div className="flex items-center justify-between py-4">
      <span className="flex items-center gap-2 font-body text-body-sm text-subtle">
        <StatusDot status={status} />
        {status}
      </span>
      <span className="font-metric text-metric-md text-ink tabular-nums">{count}</span>
    </div>
  );
}

function OverviewPanel({ overview }: { overview: MonitorOverview }) {
  return (
    <div className="flex flex-col">
      <h2 className="mb-4 font-label text-label-sm text-subtle">Overview</h2>
      <div className="flex flex-col divide-y divide-hairline border-y border-hairline">
        <OverviewCount status="Operational" count={overview.operationalCount} />
        <OverviewCount status="Degraded" count={overview.degradedCount} />
        <OverviewCount status="Down" count={overview.downCount} />
        <OverviewCount status="Pending" count={overview.pendingCount} />

        <div className="flex flex-col gap-1 py-4">
          <span className="font-body text-body-sm text-subtle">Uptime (24h)</span>
          <span className="font-metric text-metric-lg text-ink tabular-nums">
            {formatPercent(overview.uptimePercent)}
          </span>
        </div>

        <div className="flex flex-col gap-1 py-4">
          <span className="font-body text-body-sm text-subtle">Avg response</span>
          <span className="font-metric text-metric-lg text-ink tabular-nums">
            {formatMs(overview.avgLatencyMs)}
          </span>
        </div>

        <div className="flex flex-col gap-1 py-4">
          <span className="font-body text-body-sm text-subtle">Monitors</span>
          <span className="font-metric text-metric-lg text-ink tabular-nums">
            {overview.totalMonitors}
          </span>
        </div>
      </div>
      <p className="mt-3 font-body text-body-sm text-subtle tabular-nums">
        Last check {formatRelativeTime(overview.lastCheckedAt)}
      </p>
    </div>
  );
}

function MobileStats({ overview }: { overview: MonitorOverview }) {
  const cells: { label: string; value: string; dot?: MonitorStatus }[] = [
    { label: 'Operational', value: String(overview.operationalCount), dot: 'Operational' },
    { label: 'Degraded', value: String(overview.degradedCount), dot: 'Degraded' },
    { label: 'Down', value: String(overview.downCount), dot: 'Down' },
    { label: 'Pending', value: String(overview.pendingCount), dot: 'Pending' },
    { label: 'Uptime (24h)', value: formatPercent(overview.uptimePercent) },
    { label: 'Avg response', value: formatMs(overview.avgLatencyMs) },
  ];

  return (
    <section
      aria-label="Overview metrics"
      className="grid grid-cols-2 gap-px overflow-hidden rounded-card border border-hairline bg-hairline sm:grid-cols-3 xl:hidden"
    >
      {cells.map((cell) => (
        <div key={cell.label} className="flex flex-col gap-1 bg-card p-4">
          <span className="flex items-center gap-1.5 font-body text-body-sm text-subtle">
            {cell.dot && <StatusDot status={cell.dot} />}
            {cell.label}
          </span>
          <span className="font-metric text-metric-md text-ink tabular-nums">{cell.value}</span>
        </div>
      ))}
    </section>
  );
}

function ListSkeleton() {
  return (
    <div
      role="status"
      aria-label="Loading monitors"
      className="divide-y divide-hairline rounded-card border border-hairline bg-card"
    >
      {[0, 1, 2, 3].map((row) => (
        <div key={row} className="flex items-center gap-3 px-4 py-4 sm:gap-4 sm:px-6">
          <Skeleton className="h-1.5 w-1.5 shrink-0 rounded-full" />
          <div className="flex min-w-0 flex-1 flex-col gap-2">
            <Skeleton className="h-3.5 w-40 max-w-[60%]" />
            <Skeleton className="h-3 w-48 max-w-[75%]" />
          </div>
          <Skeleton className="hidden h-4 w-24 md:block" />
          <Skeleton className="h-3.5 w-14 shrink-0" />
        </div>
      ))}
    </div>
  );
}

function AsideSkeleton() {
  return (
    <div aria-hidden="true" className="flex flex-col gap-4">
      <Skeleton className="h-3 w-16" />
      {[0, 1, 2, 3].map((row) => (
        <div key={row} className="flex items-center justify-between border-b border-hairline pb-4">
          <Skeleton className="h-3 w-24" />
          <Skeleton className="h-4 w-8" />
        </div>
      ))}
      <Skeleton className="h-7 w-24" />
      <Skeleton className="h-7 w-20" />
    </div>
  );
}

export function DashboardPage() {
  const [overview, setOverview] = useState<MonitorOverview | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [filter, setFilter] = useState<FilterKey>('All');
  const [search, setSearch] = useState('');
  const [serverMatches, setServerMatches] = useState<string[] | null>(null);
  const [searching, setSearching] = useState(false);
  const [formState, setFormState] = useState<
    { mode: 'closed' } | { mode: 'open'; monitor: Monitor | null }
  >({ mode: 'closed' });
  const [deleting, setDeleting] = useState<Monitor | null>(null);
  const requestIdRef = useRef(0);
  const syncTimerRef = useRef<number | null>(null);

  const load = useCallback(async (mode: 'initial' | 'refresh' | 'silent') => {
    const requestId = ++requestIdRef.current;
    if (mode === 'initial') setLoading(true);
    if (mode === 'refresh') setRefreshing(true);
    try {
      const data = await api.overview({ hours: 24, buckets: 30 });
      if (requestId !== requestIdRef.current) return;
      setOverview(data);
      setError(null);
    } catch (caught) {
      if (requestId !== requestIdRef.current) return;
      if (caught instanceof ApiError && caught.status === 401) return;
      if (caught instanceof DOMException && caught.name === 'AbortError') return;
      setError(getErrorMessage(caught));
    } finally {
      if (requestId === requestIdRef.current) {
        setLoading(false);
        setRefreshing(false);
      }
    }
  }, []);

  useEffect(() => {
    void load('initial');
  }, [load]);

  // Coalesce bursts of live check events into one silent REST refresh so rollups and charts catch up.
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
      setOverview((current) => {
        if (!current) return current;
        let found = false;
        const monitors = current.monitors.map((item) => {
          if (item.id !== event.monitorId) return item;
          found = true;
          return {
            ...item,
            status: event.status,
            lastCheckedAt: event.checkedAt,
            lastLatencyMs: event.latencyMs,
            lastSuccess: event.success,
          };
        });
        if (!found) return current;

        let operationalCount = 0;
        let degradedCount = 0;
        let downCount = 0;
        let pendingCount = 0;
        for (const item of monitors) {
          if (item.status === 'Operational') operationalCount += 1;
          else if (item.status === 'Degraded') degradedCount += 1;
          else if (item.status === 'Down') downCount += 1;
          else pendingCount += 1;
        }

        return {
          ...current,
          monitors,
          operationalCount,
          degradedCount,
          downCount,
          pendingCount,
          lastCheckedAt: event.checkedAt,
        };
      });
      scheduleResync();
    },
    [scheduleResync],
  );

  const realtimeStatus = useMonitorRealtime(handleChecked, scheduleResync);

  // Prefix search goes through the backend DomainTrie (debounced, user-scoped); during the
  // debounce/request and on failure the local substring filter keeps the list responsive.
  useEffect(() => {
    const query = search.trim();
    if (!query) {
      setServerMatches(null);
      setSearching(false);
      return;
    }

    setSearching(true);
    setServerMatches(null);
    const controller = new AbortController();
    const timer = window.setTimeout(async () => {
      try {
        const results = await api.searchMonitors(query, controller.signal);
        if (controller.signal.aborted) return;
        setServerMatches(results.map((monitor) => monitor.id));
      } catch (caught) {
        if (controller.signal.aborted) return;
        if (caught instanceof DOMException && caught.name === 'AbortError') return;
        if (caught instanceof ApiError && caught.status === 401) return;
        setServerMatches(null);
      } finally {
        if (!controller.signal.aborted) setSearching(false);
      }
    }, 250);

    return () => {
      controller.abort();
      window.clearTimeout(timer);
    };
  }, [search]);

  // Polling is a fallback only while the SignalR connection is not live.
  useEffect(() => {
    if (realtimeStatus === 'live') return;
    const interval = window.setInterval(() => {
      if (document.visibilityState === 'visible') void load('silent');
    }, 15_000);
    return () => window.clearInterval(interval);
  }, [load, realtimeStatus]);

  const realtimeLabel =
    realtimeStatus === 'live'
      ? 'Live'
      : realtimeStatus === 'connecting'
        ? 'Connecting…'
        : 'Reconnecting…';

  const monitors = overview?.monitors ?? [];
  const normalizedQuery = search.trim().toLowerCase();
  const serverMatchSet = serverMatches ? new Set(serverMatches) : null;
  const matchesLocally = (item: MonitorOverviewItem) =>
    item.name.toLowerCase().includes(normalizedQuery) ||
    item.url.toLowerCase().includes(normalizedQuery) ||
    monitorHost(item.url).toLowerCase().includes(normalizedQuery);
  const visible = monitors.filter((item) => {
    if (filter !== 'All' && item.status !== filter) return false;
    if (!normalizedQuery) return true;
    if (serverMatchSet) return serverMatchSet.has(item.id);
    return matchesLocally(item);
  });

  const countFor = (key: FilterKey): number => {
    if (!overview) return 0;
    if (key === 'All') return overview.totalMonitors;
    if (key === 'Operational') return overview.operationalCount;
    if (key === 'Degraded') return overview.degradedCount;
    if (key === 'Down') return overview.downCount;
    return overview.pendingCount;
  };

  return (
    <div className="flex min-h-full flex-col">
      <header className="border-b border-hairline bg-surface px-4 py-4 sm:px-6 lg:px-8">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="flex min-w-0 flex-wrap items-center gap-x-5 gap-y-2">
            <h1 className="font-headline text-headline-lg text-ink">Monitors</h1>
            <div
              role="tablist"
              aria-label="Filter monitors by status"
              className="scrollbar-none flex items-center gap-1 overflow-x-auto"
            >
              {FILTERS.map((option) => {
                const selected = filter === option.key;
                return (
                  <button
                    key={option.key}
                    type="button"
                    role="tab"
                    aria-selected={selected}
                    onClick={() => setFilter(option.key)}
                    className={`shrink-0 rounded-button px-2.5 py-1 font-label text-label-sm transition-colors duration-state-change focus-ring ${
                      selected
                        ? 'bg-muted text-ink'
                        : 'text-subtle hover:text-ink'
                    }`}
                  >
                    <span className="inline-flex items-center gap-1.5">
                      {option.key !== 'All' && <StatusDot status={option.key} />}
                      <span>{option.label}</span>
                      {overview && (
                        <span className="tabular-nums text-subtle">{countFor(option.key)}</span>
                      )}
                    </span>
                  </button>
                );
              })}
            </div>
          </div>

          <div className="flex flex-1 flex-wrap items-center justify-end gap-2 sm:flex-none">
            <span
              role="status"
              aria-live="polite"
              className="whitespace-nowrap font-body text-body-sm text-subtle"
            >
              {realtimeLabel}
            </span>
            <label className="relative flex w-full min-w-[150px] items-center sm:w-56">
              <span className="sr-only">Search monitors</span>
              <span
                className="pointer-events-none absolute left-3 text-subtle"
                aria-hidden="true"
              >
                <SearchIcon className="h-3.5 w-3.5" />
              </span>
              <input
                type="search"
                value={search}
                onChange={(event) => setSearch(event.target.value)}
                placeholder="Search monitors..."
                aria-busy={searching}
                className="w-full rounded-input border border-hairline bg-surface py-1.5 pl-8 pr-8 font-body text-body-sm text-ink placeholder:text-subtle transition-colors duration-state-change focus:border-ink focus:outline-none focus-visible:ring-1 focus-visible:ring-ink"
              />
              {searching && (
                <span className="pointer-events-none absolute right-3 text-subtle" aria-hidden="true">
                  <Spinner className="h-3.5 w-3.5" />
                </span>
              )}
            </label>

            <IconButton
              label="Refresh monitors"
              onClick={() => void load('refresh')}
              disabled={loading || refreshing}
            >
              <RefreshIcon className={refreshing ? 'h-4 w-4 animate-spin' : 'h-4 w-4'} />
            </IconButton>

            <button
              type="button"
              onClick={() => setFormState({ mode: 'open', monitor: null })}
              className={`${buttonPrimary} py-1.5`}
            >
              <PlusIcon className="h-3.5 w-3.5" />
              <span>Add Monitor</span>
            </button>
          </div>
        </div>
      </header>

      <div className="flex min-w-0 flex-1">
        <div className="min-w-0 flex-1 p-4 sm:p-6 lg:p-8">
          <div className="flex flex-col gap-4">
            {overview && <MobileStats overview={overview} />}

            {error && overview && (
              <ErrorBanner message={error} onRetry={() => void load('refresh')} />
            )}

            {loading && !overview ? (
              <ListSkeleton />
            ) : error && !overview ? (
              <ErrorBanner message={error} onRetry={() => void load('initial')} />
            ) : overview && overview.totalMonitors === 0 ? (
              <EmptyState
                icon={<PulseIcon className="h-4 w-4" />}
                title="No monitors yet"
                description="Add your first endpoint to start tracking uptime, latency and incidents."
                action={
                  <button
                    type="button"
                    onClick={() => setFormState({ mode: 'open', monitor: null })}
                    className={buttonPrimary}
                  >
                    <PlusIcon className="h-3.5 w-3.5" />
                    <span>Add Monitor</span>
                  </button>
                }
              />
            ) : visible.length === 0 ? (
              <EmptyState
                icon={<SearchIcon className="h-4 w-4" />}
                title="No monitors match"
                description="Try a different search term or clear the status filter."
                action={
                  <button
                    type="button"
                    onClick={() => {
                      setSearch('');
                      setFilter('All');
                    }}
                    className={buttonSecondary}
                  >
                    Clear filters
                  </button>
                }
              />
            ) : (
              <section aria-label="Monitors">
                <div className="divide-y divide-hairline rounded-card border border-hairline bg-card">
                  {visible.map((item) => (
                    <MonitorRow
                      key={item.id}
                      item={item}
                      onEdit={() => setFormState({ mode: 'open', monitor: toMonitor(item) })}
                      onDelete={() => setDeleting(toMonitor(item))}
                    />
                  ))}
                </div>
                <p className="mt-3 font-body text-body-sm text-subtle tabular-nums">
                  Showing {visible.length} of {overview?.totalMonitors ?? 0} monitors
                </p>
              </section>
            )}
          </div>
        </div>

        <aside
          aria-label="Overview metrics"
          className="hidden w-[280px] shrink-0 border-l border-hairline bg-surface p-6 xl:block"
        >
          {loading && !overview ? (
            <AsideSkeleton />
          ) : overview ? (
            <OverviewPanel overview={overview} />
          ) : null}
        </aside>
      </div>

      {formState.mode === 'open' && (
        <MonitorFormModal
          key={formState.monitor?.id ?? 'new'}
          monitor={formState.monitor}
          onClose={() => setFormState({ mode: 'closed' })}
          onSaved={() => {
            setFormState({ mode: 'closed' });
            void load('refresh');
          }}
        />
      )}

      {deleting && (
        <DeleteMonitorDialog
          monitor={deleting}
          onClose={() => setDeleting(null)}
          onDeleted={() => {
            setDeleting(null);
            void load('refresh');
          }}
        />
      )}
    </div>
  );
}
