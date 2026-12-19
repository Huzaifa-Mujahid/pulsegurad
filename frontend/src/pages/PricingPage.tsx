import { useEffect, useState } from 'react';
import { ApiError, api } from '../lib/api';
import { useAuth } from '../lib/auth';
import { formatInterval } from '../lib/format';
import type { UserPlan } from '../types';

interface PlanLimits {
  name: UserPlan;
  tagline: string;
  maxMonitors: number;
  minIntervalSeconds: number;
  anomalyAlerts: string;
  anomalyIncluded: boolean;
}

const PLANS: PlanLimits[] = [
  {
    name: 'Free',
    tagline: 'For personal projects and a handful of endpoints.',
    maxMonitors: 5,
    minIntervalSeconds: 300,
    anomalyAlerts: 'Not included',
    anomalyIncluded: false,
  },
  {
    name: 'Pro',
    tagline: 'For teams monitoring more endpoints more often.',
    maxMonitors: 50,
    minIntervalSeconds: 30,
    anomalyAlerts: 'Included',
    anomalyIncluded: true,
  },
];

function planFeatures(plan: PlanLimits): { label: string; value: string; muted?: boolean }[] {
  return [
    { label: 'Monitors', value: String(plan.maxMonitors) },
    { label: 'Minimum check interval', value: formatInterval(plan.minIntervalSeconds) },
    { label: 'Latency anomaly alerts', value: plan.anomalyAlerts, muted: !plan.anomalyIncluded },
    { label: 'Incident alerts (email, Discord, Slack)', value: 'Included' },
    { label: 'Public status pages', value: 'Included' },
    { label: 'Weekly PDF/PNG reports', value: 'Included' },
  ];
}

export function PricingPage() {
  const { user } = useAuth();
  const currentPlan: UserPlan = user?.plan ?? 'Free';
  const currentLimits = PLANS.find((plan) => plan.name === currentPlan) ?? PLANS[0];
  const [monitorCount, setMonitorCount] = useState<number | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    api
      .overview({ hours: 24, buckets: 30 }, controller.signal)
      .then((data) => {
        if (!controller.signal.aborted) setMonitorCount(data.totalMonitors);
      })
      .catch((caught) => {
        if (caught instanceof DOMException && caught.name === 'AbortError') return;
        if (caught instanceof ApiError && caught.status === 401) return;
        // Usage is informational only; the plan comparison still renders without it.
      });
    return () => controller.abort();
  }, []);

  return (
    <div className="flex min-h-full flex-col">
      <header className="border-b border-hairline bg-surface px-4 py-5 sm:px-6 lg:px-8">
        <h1 className="font-headline text-headline-lg text-ink">Plan &amp; pricing</h1>
        <p className="mt-1 max-w-2xl font-body text-body-sm text-subtle">
          Compare the Free and Pro limits. Every limit is enforced by the API, not just the UI.
        </p>
      </header>

      <div className="mx-auto flex w-full max-w-5xl flex-col gap-6 p-4 sm:p-6 lg:p-8">
        <section
          aria-label="Current plan"
          className="flex flex-wrap items-end justify-between gap-6 rounded-card border border-hairline bg-card p-5 sm:p-6"
        >
          <div className="flex min-w-0 flex-col gap-1">
            <span className="font-label text-label-sm text-subtle">Current plan</span>
            <h2 className="font-headline text-headline-lg text-ink">{currentPlan}</h2>
            <p className="max-w-md font-body text-body-sm text-subtle">
              {currentPlan === 'Pro'
                ? 'Up to 50 monitors checked as often as every 30 seconds.'
                : 'Up to 5 monitors checked at least every 5 minutes.'}
            </p>
          </div>
          <dl className="flex flex-wrap gap-x-8 gap-y-3">
            <div className="flex flex-col gap-0.5">
              <dt className="font-label text-label-sm text-subtle">Monitors used</dt>
              <dd className="font-metric text-metric-lg text-ink tabular-nums">
                {monitorCount === null ? '—' : `${monitorCount} / ${currentLimits.maxMonitors}`}
              </dd>
            </div>
            <div className="flex flex-col gap-0.5">
              <dt className="font-label text-label-sm text-subtle">Minimum interval</dt>
              <dd className="font-metric text-metric-lg text-ink tabular-nums">
                {formatInterval(currentLimits.minIntervalSeconds)}
              </dd>
            </div>
          </dl>
        </section>

        <section aria-label="Available plans" className="grid gap-4 md:grid-cols-2">
          {PLANS.map((plan) => {
            const isCurrent = plan.name === currentPlan;
            return (
              <article
                key={plan.name}
                aria-label={`${plan.name} plan`}
                className={`flex flex-col gap-5 rounded-card border bg-surface p-5 sm:p-6 ${
                  isCurrent ? 'border-ink' : 'border-hairline'
                }`}
              >
                <div className="flex flex-col gap-1">
                  <div className="flex items-center justify-between gap-3">
                    <h2 className="font-headline text-headline-md text-ink">{plan.name}</h2>
                    {isCurrent && (
                      <span className="font-label text-label-sm text-ink">Current plan</span>
                    )}
                  </div>
                  <p className="font-body text-body-sm text-subtle">{plan.tagline}</p>
                </div>

                <dl className="flex flex-col divide-y divide-hairline border-y border-hairline">
                  {planFeatures(plan).map((feature) => (
                    <div
                      key={feature.label}
                      className="flex items-start justify-between gap-4 py-3"
                    >
                      <dt className="font-body text-body-sm text-subtle">{feature.label}</dt>
                      <dd
                        className={`shrink-0 text-right font-body text-body-sm tabular-nums ${
                          feature.muted ? 'text-subtle' : 'text-ink'
                        }`}
                      >
                        {feature.value}
                      </dd>
                    </div>
                  ))}
                </dl>

                <p className="mt-auto font-body text-body-sm text-subtle">
                  {isCurrent
                    ? plan.name === 'Pro'
                      ? 'Pro limits are active on your account.'
                      : 'You are on the Free plan. Lower limits apply to new and edited monitors.'
                    : plan.name === 'Pro'
                      ? 'Pro is assigned manually for now — there is no checkout yet.'
                      : 'Switching back to Free would apply the Free limits.'}
                </p>
              </article>
            );
          })}
        </section>

        <section
          aria-label="Enabling Pro"
          className="flex flex-col gap-1.5 rounded-card border border-hairline bg-card p-5 sm:p-6"
        >
          <h2 className="font-headline text-headline-sm text-ink">Enabling Pro</h2>
          <p className="max-w-2xl font-body text-body-sm text-subtle">
            Pro is assigned manually for now — there is no checkout or payment provider in the app
            yet. Once your account plan is switched to Pro, the higher limits apply immediately and
            the API enforces them.
          </p>
        </section>
      </div>
    </div>
  );
}
