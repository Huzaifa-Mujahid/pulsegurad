import {
  useEffect,
  useRef,
  type ButtonHTMLAttributes,
  type ReactNode,
} from 'react';
import type { MonitorStatus } from '../types';
import { AlertCircleIcon, XIcon } from './icons';

export const buttonPrimary =
  'inline-flex items-center justify-center gap-1.5 rounded-button bg-primary px-3.5 py-2 font-label text-label-md text-on-primary transition-opacity duration-state-change hover:opacity-90 active:opacity-80 disabled:cursor-not-allowed disabled:opacity-50 focus-ring';

export const buttonSecondary =
  'inline-flex items-center justify-center gap-1.5 rounded-button border border-hairline bg-surface px-3.5 py-2 font-label text-label-md text-ink transition-colors duration-state-change hover:bg-muted disabled:cursor-not-allowed disabled:opacity-50 focus-ring';

export const iconButton =
  'inline-flex h-8 w-8 items-center justify-center rounded-button border border-hairline bg-surface text-subtle transition-colors duration-state-change hover:bg-muted hover:text-ink disabled:cursor-not-allowed disabled:opacity-50 focus-ring';

export const inputClass =
  'w-full rounded-input border border-hairline bg-surface px-3 py-2 font-body text-body-md text-ink placeholder:text-subtle transition-colors duration-state-change focus:border-ink focus:outline-none focus-visible:ring-1 focus-visible:ring-ink disabled:cursor-not-allowed disabled:opacity-60';

export const STATUS_DOT_CLASS: Record<MonitorStatus, string> = {
  Operational: 'bg-operational',
  Degraded: 'bg-degraded',
  Down: 'bg-down',
  Pending: 'bg-subtle',
};

export function StatusDot({ status, className = '' }: { status: MonitorStatus; className?: string }) {
  return (
    <span
      role="img"
      aria-label={status}
      className={`inline-block h-1.5 w-1.5 shrink-0 rounded-full ${STATUS_DOT_CLASS[status]} ${className}`}
    />
  );
}

export function Spinner({ className = 'h-4 w-4' }: { className?: string }) {
  return (
    <svg className={`animate-spin ${className}`} viewBox="0 0 16 16" fill="none" aria-hidden="true">
      <circle cx="8" cy="8" r="6" stroke="currentColor" strokeOpacity="0.25" strokeWidth="1.5" />
      <path d="M8 2a6 6 0 0 1 6 6" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" />
    </svg>
  );
}

export function FullPageLoader({ label = 'Loading…' }: { label?: string }) {
  return (
    <div className="flex min-h-screen flex-col items-center justify-center gap-3 bg-surface text-ink" role="status" aria-live="polite">
      <Spinner className="h-5 w-5" />
      <span className="font-body text-body-sm text-subtle">{label}</span>
    </div>
  );
}

export function ErrorBanner({
  message,
  onRetry,
  retryLabel = 'Retry',
}: {
  message: string;
  onRetry?: () => void;
  retryLabel?: string;
}) {
  return (
    <div
      role="alert"
      className="flex flex-col items-start gap-3 rounded-card border border-hairline bg-card px-4 py-3 sm:flex-row sm:items-center sm:justify-between"
    >
      <div className="flex items-start gap-2.5">
        <AlertCircleIcon className="mt-0.5 h-4 w-4 shrink-0 text-ink" />
        <span className="font-body text-body-sm text-ink">{message}</span>
      </div>
      {onRetry && (
        <button type="button" onClick={onRetry} className={`${buttonSecondary} shrink-0 px-2.5 py-1 text-label-sm`}>
          {retryLabel}
        </button>
      )}
    </div>
  );
}

export function EmptyState({
  icon,
  title,
  description,
  action,
}: {
  icon?: ReactNode;
  title: string;
  description: string;
  action?: ReactNode;
}) {
  return (
    <div className="flex flex-col items-center justify-center gap-2 rounded-card border border-hairline bg-card px-6 py-12 text-center">
      {icon && (
        <div className="mb-1 flex h-10 w-10 items-center justify-center rounded-card border border-hairline bg-surface text-subtle">
          {icon}
        </div>
      )}
      <h3 className="font-headline text-headline-sm text-ink">{title}</h3>
      <p className="max-w-sm font-body text-body-sm text-subtle">{description}</p>
      {action && <div className="mt-3">{action}</div>}
    </div>
  );
}

export function Skeleton({ className = '' }: { className?: string }) {
  return <div aria-hidden="true" className={`animate-pulse rounded-button bg-muted ${className}`} />;
}

/** Accessible centered modal shell: Escape closes, focus is trapped, background scroll is locked. */
export function ModalShell({
  titleId,
  descriptionId,
  onClose,
  children,
  className = '',
}: {
  titleId: string;
  descriptionId?: string;
  onClose: () => void;
  children: ReactNode;
  className?: string;
}) {
  const dialogRef = useRef<HTMLDivElement>(null);
  const onCloseRef = useRef(onClose);
  onCloseRef.current = onClose;

  useEffect(() => {
    const previouslyFocused = document.activeElement as HTMLElement | null;
    const previousOverflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';

    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        event.preventDefault();
        onCloseRef.current();
        return;
      }
      if (event.key !== 'Tab') return;

      const dialog = dialogRef.current;
      if (!dialog) return;
      const focusable = Array.from(
        dialog.querySelectorAll<HTMLElement>(
          'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])',
        ),
      ).filter((element) => element.offsetParent !== null);
      if (focusable.length === 0) {
        event.preventDefault();
        dialog.focus();
        return;
      }
      const first = focusable[0];
      const last = focusable[focusable.length - 1];
      if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
        last.focus();
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault();
        first.focus();
      }
    };

    document.addEventListener('keydown', handleKeyDown);
    const focusTimer = window.setTimeout(() => {
      const dialog = dialogRef.current;
      if (!dialog) return;
      const preferred = dialog.querySelector<HTMLElement>('[data-autofocus]');
      (preferred ?? dialog).focus();
    }, 0);

    return () => {
      document.removeEventListener('keydown', handleKeyDown);
      document.body.style.overflow = previousOverflow;
      window.clearTimeout(focusTimer);
      previouslyFocused?.focus?.();
    };
  }, []);

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center overflow-y-auto bg-black/50 p-4"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onCloseRef.current();
      }}
    >
      <div
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        aria-describedby={descriptionId}
        tabIndex={-1}
        className={`my-auto w-full max-w-[480px] rounded-card border border-hairline bg-surface text-ink focus:outline-none ${className}`}
      >
        {children}
      </div>
    </div>
  );
}

export function ModalHeader({
  titleId,
  descriptionId,
  title,
  description,
  onClose,
  closeDisabled = false,
}: {
  titleId: string;
  descriptionId?: string;
  title: string;
  description?: string;
  onClose: () => void;
  closeDisabled?: boolean;
}) {
  return (
    <header className="flex items-start justify-between gap-4 border-b border-hairline p-6">
      <div>
        <h2 id={titleId} className="font-headline text-headline-md text-ink">
          {title}
        </h2>
        {description && (
          <p id={descriptionId} className="mt-1 font-body text-body-sm text-subtle">
            {description}
          </p>
        )}
      </div>
      <button
        type="button"
        onClick={onClose}
        disabled={closeDisabled}
        aria-label="Close dialog"
        className="-mr-1 -mt-1 inline-flex h-8 w-8 shrink-0 items-center justify-center rounded-button text-subtle transition-colors duration-state-change hover:bg-muted hover:text-ink disabled:opacity-50 focus-ring"
      >
        <XIcon />
      </button>
    </header>
  );
}

export function IconButton({
  label,
  children,
  className = '',
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement> & { label: string }) {
  return (
    <button type="button" aria-label={label} title={label} className={`${iconButton} ${className}`} {...props}>
      {children}
    </button>
  );
}
