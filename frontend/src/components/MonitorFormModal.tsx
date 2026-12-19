import { useId, useState, type FormEvent, type KeyboardEvent } from 'react';
import { Link } from 'react-router-dom';
import { ApiError, api, getErrorMessage } from '../lib/api';
import { useAuth } from '../lib/auth';
import type { Monitor } from '../types';
import { ExternalLinkIcon } from './icons';
import {
  ErrorBanner,
  ModalHeader,
  ModalShell,
  Spinner,
  buttonPrimary,
  inputClass,
} from './ui';

function previewSlugFromName(name: string): string {
  return name
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .slice(0, 128)
    .replace(/-+$/g, '');
}

function normalizeSlugInput(value: string): string {
  return value
    .toLowerCase()
    .replace(/[^a-z0-9-]+/g, '-')
    .replace(/-+/g, '-')
    .replace(/^-+/, '')
    .slice(0, 128);
}

type IntervalChoice = 30 | 60 | 300 | 900 | 1800 | 'custom';

const PRO_INTERVAL_OPTIONS: { value: IntervalChoice; label: string }[] = [
  { value: 30, label: '30s' },
  { value: 60, label: '1m' },
  { value: 300, label: '5m' },
  { value: 'custom', label: 'Custom' },
];

const FREE_INTERVAL_OPTIONS: { value: IntervalChoice; label: string }[] = [
  { value: 300, label: '5m' },
  { value: 900, label: '15m' },
  { value: 1800, label: '30m' },
  { value: 'custom', label: 'Custom' },
];

interface FieldErrors {
  name?: string;
  url?: string;
  interval?: string;
  slug?: string;
}

interface Props {
  monitor: Monitor | null;
  onClose: () => void;
  onSaved: (monitor: Monitor) => void;
}

export function MonitorFormModal({ monitor, onClose, onSaved }: Props) {
  const isEdit = monitor !== null;
  const { user } = useAuth();
  const plan = user?.plan ?? 'Free';
  const minIntervalSeconds = plan === 'Pro' ? 30 : 300;
  const intervalOptions = plan === 'Pro' ? PRO_INTERVAL_OPTIONS : FREE_INTERVAL_OPTIONS;
  const baseId = useId().replace(/:/g, '');
  const titleId = `${baseId}-title`;
  const descriptionId = `${baseId}-description`;
  const nameId = `${baseId}-name`;
  const urlId = `${baseId}-url`;
  const slugId = `${baseId}-slug`;
  const customId = `${baseId}-custom-interval`;

  const initialInterval = monitor?.intervalSeconds ?? minIntervalSeconds;
  const initialChoice: IntervalChoice = intervalOptions.some(
    (option) => option.value === initialInterval,
  )
    ? (initialInterval as IntervalChoice)
    : 'custom';

  const [name, setName] = useState(monitor?.name ?? '');
  const [url, setUrl] = useState(monitor?.url ?? '');
  const [intervalChoice, setIntervalChoice] = useState<IntervalChoice>(initialChoice);
  const [customInterval, setCustomInterval] = useState(
    initialChoice === 'custom' ? String(initialInterval) : '',
  );
  const [isPublic, setIsPublic] = useState(monitor?.isPublic ?? false);
  const [slug, setSlug] = useState(monitor?.slug ?? '');
  const [errors, setErrors] = useState<FieldErrors>({});
  const [serverError, setServerError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  function requestClose() {
    if (!submitting) onClose();
  }

  function validate(): { errors: FieldErrors; intervalSeconds: number } {
    const next: FieldErrors = {};
    const trimmedName = name.trim();
    const trimmedUrl = url.trim();

    if (!trimmedName) {
      next.name = 'Name is required.';
    } else if (trimmedName.length > 120) {
      next.name = 'Name must be 120 characters or fewer.';
    }

    if (!trimmedUrl) {
      next.url = 'URL is required.';
    } else if (trimmedUrl.length > 2048) {
      next.url = 'URL must be 2048 characters or fewer.';
    } else {
      try {
        const parsed = new URL(trimmedUrl);
        if ((parsed.protocol !== 'http:' && parsed.protocol !== 'https:') || !parsed.hostname) {
          next.url = 'Enter a valid http:// or https:// URL.';
        }
      } catch {
        next.url = 'Enter a valid http:// or https:// URL, e.g. https://example.com/health.';
      }
    }

    let intervalSeconds = intervalChoice === 'custom' ? Number.NaN : intervalChoice;
    if (intervalChoice === 'custom') {
      const trimmed = customInterval.trim();
      if (!/^\d+$/.test(trimmed)) {
        next.interval = 'Enter a whole number of seconds.';
      } else {
        intervalSeconds = Number(trimmed);
      }
    }
    if (
      !next.interval &&
      (!Number.isInteger(intervalSeconds) ||
        intervalSeconds < minIntervalSeconds ||
        intervalSeconds > 86400)
    ) {
      next.interval =
        plan === 'Pro'
          ? 'Interval must be between 30 and 86400 seconds (30s to 24h).'
          : 'Free plan interval must be between 300 and 86400 seconds (5m to 24h).';
    }

    const trimmedSlug = slug.trim();
    if (trimmedSlug && !/^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(trimmedSlug)) {
      next.slug = 'Use lowercase letters, numbers and single hyphens.';
    }

    return { errors: next, intervalSeconds };
  }

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setServerError(null);
    const { errors: nextErrors, intervalSeconds } = validate();
    setErrors(nextErrors);
    if (Object.keys(nextErrors).length > 0) {
      const firstField = nextErrors.name
        ? nameId
        : nextErrors.url
          ? urlId
          : nextErrors.slug
            ? slugId
            : customId;
      document.getElementById(firstField)?.focus();
      return;
    }

    setSubmitting(true);
    try {
      const trimmedSlug = slug.trim();
      const payload = {
        name: name.trim(),
        url: url.trim(),
        intervalSeconds,
        isPublic,
        slug: trimmedSlug ? trimmedSlug : null,
      };
      const saved = isEdit
        ? await api.updateMonitor(monitor.id, payload)
        : await api.createMonitor(payload);
      onSaved(saved);
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) return;
      setServerError(getErrorMessage(error));
    } finally {
      setSubmitting(false);
    }
  }

  function handleIntervalKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    const keys = ['ArrowRight', 'ArrowDown', 'ArrowLeft', 'ArrowUp'];
    if (!keys.includes(event.key)) return;
    event.preventDefault();
    const currentIndex = intervalOptions.findIndex((option) => option.value === intervalChoice);
    const delta = event.key === 'ArrowRight' || event.key === 'ArrowDown' ? 1 : -1;
    const nextIndex = (currentIndex + delta + intervalOptions.length) % intervalOptions.length;
    const nextChoice = intervalOptions[nextIndex].value;
    setIntervalChoice(nextChoice);
    setErrors((previous) => ({ ...previous, interval: undefined }));
    const buttons = event.currentTarget.querySelectorAll<HTMLButtonElement>('[role="radio"]');
    buttons[nextIndex]?.focus();
  }

  return (
    <ModalShell titleId={titleId} descriptionId={descriptionId} onClose={requestClose}>
      <ModalHeader
        titleId={titleId}
        descriptionId={descriptionId}
        title={isEdit ? 'Edit Monitor' : 'Create Monitor'}
        description={
          isEdit
            ? 'Update the endpoint, check interval and visibility.'
            : 'Add an endpoint to check on a schedule.'
        }
        onClose={requestClose}
        closeDisabled={submitting}
      />

      <form noValidate onSubmit={handleSubmit} className="flex flex-col gap-4 p-6">
        {serverError && <ErrorBanner message={serverError} />}

        <div className="flex flex-col gap-1.5">
          <label htmlFor={nameId} className="font-label text-label-md text-ink">
            Display Name
          </label>
          <input
            id={nameId}
            data-autofocus
            type="text"
            value={name}
            onChange={(event) => {
              setName(event.target.value);
              if (errors.name) setErrors((previous) => ({ ...previous, name: undefined }));
            }}
            placeholder="e.g. Zoverex Production API"
            maxLength={120}
            autoComplete="off"
            aria-invalid={Boolean(errors.name)}
            aria-describedby={errors.name ? `${nameId}-error` : undefined}
            className={inputClass}
          />
          {errors.name && (
            <p id={`${nameId}-error`} role="alert" className="font-body text-body-sm text-subtle">
              {errors.name}
            </p>
          )}
        </div>

        <div className="flex flex-col gap-1.5">
          <label htmlFor={urlId} className="font-label text-label-md text-ink">
            Endpoint URL
          </label>
          <input
            id={urlId}
            type="url"
            inputMode="url"
            value={url}
            onChange={(event) => {
              setUrl(event.target.value);
              if (errors.url) setErrors((previous) => ({ ...previous, url: undefined }));
            }}
            placeholder="https://api.example.com/health"
            maxLength={2048}
            autoComplete="off"
            spellCheck={false}
            aria-invalid={Boolean(errors.url)}
            aria-describedby={errors.url ? `${urlId}-error` : undefined}
            className={inputClass}
          />
          {errors.url && (
            <p id={`${urlId}-error`} role="alert" className="font-body text-body-sm text-subtle">
              {errors.url}
            </p>
          )}
        </div>

        <div className="flex flex-col gap-1.5">
          <span id={`${baseId}-interval-label`} className="font-label text-label-md text-ink">
            Check Interval
          </span>
          <div
            role="radiogroup"
            aria-labelledby={`${baseId}-interval-label`}
            onKeyDown={handleIntervalKeyDown}
            className="grid grid-cols-4 gap-2"
          >
            {intervalOptions.map((option) => {
              const selected = intervalChoice === option.value;
              return (
                <button
                  key={String(option.value)}
                  type="button"
                  role="radio"
                  aria-checked={selected}
                  tabIndex={selected ? 0 : -1}
                  onClick={() => {
                    setIntervalChoice(option.value);
                    setErrors((previous) => ({ ...previous, interval: undefined }));
                  }}
                  className={`rounded-button border px-3 py-2 font-label text-label-sm tabular-nums transition-colors duration-state-change focus-ring ${
                    selected
                      ? 'border-ink bg-card text-ink'
                      : 'border-hairline bg-surface text-subtle hover:text-ink'
                  }`}
                >
                  {option.label}
                </button>
              );
            })}
          </div>

          {intervalChoice === 'custom' && (
            <div className="mt-1 flex flex-col gap-1.5">
              <label htmlFor={customId} className="font-label text-label-sm text-subtle">
                Custom interval (seconds)
              </label>
              <input
                id={customId}
                type="number"
                min={minIntervalSeconds}
                max={86400}
                step={1}
                value={customInterval}
                onChange={(event) => {
                  setCustomInterval(event.target.value);
                  if (errors.interval) setErrors((previous) => ({ ...previous, interval: undefined }));
                }}
                placeholder="e.g. 600"
                aria-invalid={Boolean(errors.interval)}
                aria-describedby={errors.interval ? `${customId}-error` : undefined}
                className={`${inputClass} tabular-nums`}
              />
            </div>
          )}

          {errors.interval && (
            <p id={`${customId}-error`} role="alert" className="font-body text-body-sm text-subtle">
              {errors.interval}
            </p>
          )}
          {!errors.interval && (
            <p className="font-body text-body-sm text-subtle">
              {plan === 'Pro'
                ? 'Pro plan: 30 seconds to 24 hours.'
                : 'Free plan: minimum 5 minutes (300 seconds), maximum 24 hours.'}
            </p>
          )}
        </div>

        <div className="flex flex-col gap-3 border-t border-hairline pt-4">
          <div className="flex items-center justify-between gap-4">
            <div className="flex flex-col">
              <span id={`${baseId}-public-label`} className="font-label text-label-md text-ink">
                Public monitor
              </span>
              <span id={`${baseId}-public-desc`} className="font-body text-body-sm text-subtle">
                Publish this monitor on a public status page at /status/{slug.trim() || previewSlugFromName(name) || '…'}.
              </span>
            </div>
            <button
              type="button"
              role="switch"
              aria-checked={isPublic}
              aria-labelledby={`${baseId}-public-label`}
              aria-describedby={`${baseId}-public-desc`}
              onClick={() => setIsPublic((value) => !value)}
              className={`relative inline-flex h-5 w-9 shrink-0 items-center rounded-full border transition-colors duration-state-change focus-ring ${
                isPublic ? 'border-primary bg-primary' : 'border-hairline bg-muted'
              }`}
            >
              <span
                className={`inline-block h-3.5 w-3.5 rounded-full transition-transform duration-state-change ${
                  isPublic ? 'translate-x-[18px] bg-on-primary' : 'translate-x-[3px] bg-subtle'
                }`}
              />
            </button>
          </div>

          {isPublic && (
            <div className="flex flex-col gap-1.5">
              <label htmlFor={slugId} className="font-label text-label-md text-ink">
                Status page slug
              </label>
              <input
                id={slugId}
                type="text"
                value={slug}
                onChange={(event) => {
                  setSlug(normalizeSlugInput(event.target.value));
                  if (errors.slug) setErrors((previous) => ({ ...previous, slug: undefined }));
                }}
                placeholder={previewSlugFromName(name) || 'auto-generated-from-name'}
                maxLength={128}
                autoComplete="off"
                spellCheck={false}
                aria-invalid={Boolean(errors.slug)}
                aria-describedby={errors.slug ? `${slugId}-error` : `${slugId}-hint`}
                className={`${inputClass} tabular-nums`}
              />
              <p id={`${slugId}-hint`} className="break-all font-body text-body-sm text-subtle">
                {`${window.location.origin}/status/${slug.trim() || previewSlugFromName(name) || '…'}`}
              </p>
              {errors.slug && (
                <p id={`${slugId}-error`} role="alert" className="font-body text-body-sm text-subtle">
                  {errors.slug}
                </p>
              )}
              {isEdit && monitor?.isPublic && monitor.slug && (
                <Link
                  to={`/status/${encodeURIComponent(monitor.slug)}`}
                  target="_blank"
                  rel="noreferrer"
                  className="inline-flex items-center gap-1.5 self-start font-label text-label-sm text-ink underline underline-offset-2 focus-ring"
                >
                  View current status page
                  <ExternalLinkIcon className="h-3.5 w-3.5" />
                </Link>
              )}
            </div>
          )}
        </div>

        <button type="submit" disabled={submitting} className={`${buttonPrimary} mt-1 w-full py-2.5`}>
          {submitting ? (
            <>
              <Spinner />
              <span>{isEdit ? 'Saving…' : 'Creating…'}</span>
            </>
          ) : (
            <span>{isEdit ? 'Save changes' : 'Create monitor'}</span>
          )}
        </button>
      </form>
    </ModalShell>
  );
}
