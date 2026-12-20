import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { SendIcon } from '../components/icons';
import {
  ErrorBanner,
  Skeleton,
  Spinner,
  StatusDot,
  buttonPrimary,
  buttonSecondary,
} from '../components/ui';
import { ApiError, api, getErrorMessage } from '../lib/api';
import type { AlertChannelResult, AlertSettings } from '../types';

function channelLabel(channel: string): string {
  return channel === 'email' ? 'Email' : channel;
}

function SettingsSkeleton() {
  return (
    <div role="status" aria-label="Loading alert settings" className="flex flex-col gap-6">
      <div className="flex flex-col gap-4 rounded-card border border-hairline bg-card p-5 sm:p-6">
        <Skeleton className="h-4 w-28" />
        <Skeleton className="h-3 w-64 max-w-full" />
        <Skeleton className="h-10 w-full" />
      </div>
    </div>
  );
}

export function AlertSettingsPage() {
  const [settings, setSettings] = useState<AlertSettings | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);

  const [emailEnabled, setEmailEnabled] = useState(false);

  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [testing, setTesting] = useState(false);
  const [savedNotice, setSavedNotice] = useState<string | null>(null);
  const [testResults, setTestResults] = useState<AlertChannelResult[] | null>(null);

  const applySettings = useCallback((data: AlertSettings) => {
    setSettings(data);
    setEmailEnabled(data.emailEnabled);
  }, []);

  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setLoadError(null);
      try {
        const data = await api.alertSettings(signal);
        if (signal?.aborted) return;
        applySettings(data);
        setError(null);
        setSavedNotice(null);
        setTestResults(null);
      } catch (caught) {
        if (caught instanceof DOMException && caught.name === 'AbortError') return;
        if (caught instanceof ApiError && caught.status === 401) return;
        setLoadError(getErrorMessage(caught));
      } finally {
        if (!signal?.aborted) setLoading(false);
      }
    },
    [applySettings],
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  const dirty = settings ? emailEnabled !== settings.emailEnabled : false;

  function handleEmailChange(checked: boolean) {
    setEmailEnabled(checked);
    setSavedNotice(null);
    setTestResults(null);
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError(null);
    setSavedNotice(null);

    setSaving(true);
    try {
      const updated = await api.updateAlertSettings({ emailEnabled });
      applySettings(updated);
      setTestResults(null);
      setSavedNotice('Alert settings saved.');
    } catch (caught) {
      if (caught instanceof ApiError && caught.status === 401) return;
      setError(getErrorMessage(caught));
    } finally {
      setSaving(false);
    }
  }

  async function handleTest() {
    setError(null);
    setSavedNotice(null);
    setTesting(true);
    setTestResults(null);
    try {
      const response = await api.testAlerts();
      setTestResults(response.results);
    } catch (caught) {
      if (caught instanceof ApiError && caught.status === 401) return;
      setError(getErrorMessage(caught));
    } finally {
      setTesting(false);
    }
  }

  const testDisabled = !settings || dirty || saving || testing;

  return (
    <div className="flex min-h-full flex-col">
      <header className="border-b border-hairline bg-surface px-4 py-4 sm:px-6 lg:px-8">
        <h1 className="font-headline text-headline-lg text-ink">Alerts</h1>
        <p className="mt-1 max-w-2xl font-body text-body-sm text-subtle">
          Choose how PulseGuard notifies you when an incident opens and when it resolves.
        </p>
      </header>

      <div className="mx-auto w-full max-w-3xl p-4 sm:p-6 lg:p-8">
        {loading && !settings ? (
          <SettingsSkeleton />
        ) : loadError && !settings ? (
          <ErrorBanner message={loadError} onRetry={() => void load()} />
        ) : settings ? (
          <form onSubmit={handleSubmit} noValidate aria-label="Alert settings" className="flex flex-col gap-6">
            {error && <ErrorBanner message={error} />}

            <section
              aria-labelledby="alerts-email-heading"
              className="flex flex-col gap-4 rounded-card border border-hairline bg-card p-5 sm:p-6"
            >
              <div className="flex flex-col gap-1">
                <h2 id="alerts-email-heading" className="font-headline text-headline-sm text-ink">
                  Email
                </h2>
                <p className="font-body text-body-sm text-subtle">
                  One email when an incident opens and one when it resolves. Each alert is sent once.
                </p>
              </div>

              <label htmlFor="alerts-email-enabled" className="flex cursor-pointer items-start gap-3">
                <input
                  id="alerts-email-enabled"
                  type="checkbox"
                  checked={emailEnabled}
                  onChange={(event) => handleEmailChange(event.target.checked)}
                  aria-describedby="alerts-email-address"
                  className="mt-0.5 h-4 w-4 shrink-0 cursor-pointer rounded border-hairline bg-surface accent-primary focus-ring"
                />
                <span className="flex min-w-0 flex-col gap-0.5">
                  <span className="font-label text-label-md text-ink">Email alerts</span>
                  <span id="alerts-email-address" className="break-words font-body text-body-sm text-subtle">
                    Sent to {settings.accountEmail}
                  </span>
                </span>
              </label>

              {!settings.smtpConfigured && (
                <p className="rounded-card border border-hairline bg-surface px-3.5 py-3 font-body text-body-sm text-subtle">
                  Gmail SMTP is not configured on the server. Email alerts stay skipped until{' '}
                  <code className="font-metric text-metric-sm text-ink">Gmail__Email</code> and{' '}
                  <code className="font-metric text-metric-sm text-ink">Gmail__AppPassword</code> are set.
                </p>
              )}
            </section>

            <div className="flex flex-col gap-3 border-t border-hairline pt-5 sm:flex-row sm:items-center sm:justify-between">
              <div className="flex flex-wrap items-center gap-2">
                <button type="submit" disabled={saving} className={buttonPrimary}>
                  {saving ? (
                    <>
                      <Spinner />
                      <span>Saving…</span>
                    </>
                  ) : (
                    <span>Save changes</span>
                  )}
                </button>
                <button
                  type="button"
                  onClick={() => void handleTest()}
                  disabled={testDisabled}
                  className={buttonSecondary}
                >
                  {testing ? (
                    <>
                      <Spinner />
                      <span>Sending test…</span>
                    </>
                  ) : (
                    <>
                      <SendIcon />
                      <span>Send test alert</span>
                    </>
                  )}
                </button>
              </div>
              <p className="font-body text-body-sm text-subtle">
                {dirty
                  ? 'Save your changes to run a test.'
                  : 'Sends one test email to your account.'}
              </p>
            </div>

            <p role="status" aria-live="polite" className="font-body text-body-sm text-subtle">
              {savedNotice ?? ''}
            </p>

            {testResults && (
              <section aria-labelledby="alerts-results-heading" className="flex flex-col gap-3">
                <h2 id="alerts-results-heading" className="font-headline text-headline-sm text-ink">
                  Test results
                </h2>
                <div
                  role="status"
                  aria-live="polite"
                  className="divide-y divide-hairline rounded-card border border-hairline bg-card"
                >
                  {testResults.map((result) => (
                    <div
                      key={result.channel}
                      className="flex items-start gap-3 px-4 py-3.5 sm:px-5"
                    >
                      <span className="mt-[6px]">
                        <StatusDot status={result.sent ? 'Operational' : 'Down'} />
                      </span>
                      <div className="flex min-w-0 flex-1 flex-col gap-0.5">
                        <div className="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-1">
                          <span className="font-label text-label-md text-ink">
                            {channelLabel(result.channel)}
                          </span>
                          <span className="font-body text-body-sm text-subtle">
                            {result.sent ? 'Sent' : 'Failed'}
                          </span>
                        </div>
                        <p className="break-words font-body text-body-sm text-subtle">
                          {result.sent
                            ? result.detail ?? 'Test message accepted.'
                            : result.error ?? 'The test message could not be sent.'}
                        </p>
                      </div>
                    </div>
                  ))}
                </div>
              </section>
            )}
          </form>
        ) : null}
      </div>
    </div>
  );
}
