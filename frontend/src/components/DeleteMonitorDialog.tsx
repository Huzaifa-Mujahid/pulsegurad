import { useId, useState } from 'react';
import { ApiError, api, getErrorMessage } from '../lib/api';
import type { Monitor } from '../types';
import { ErrorBanner, ModalHeader, ModalShell, Spinner, buttonPrimary, buttonSecondary } from './ui';

interface Props {
  monitor: Monitor;
  onClose: () => void;
  onDeleted: () => void;
}

export function DeleteMonitorDialog({ monitor, onClose, onDeleted }: Props) {
  const baseId = useId().replace(/:/g, '');
  const titleId = `${baseId}-title`;
  const descriptionId = `${baseId}-description`;
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  function requestClose() {
    if (!busy) onClose();
  }

  async function handleDelete() {
    setBusy(true);
    setError(null);
    try {
      await api.deleteMonitor(monitor.id);
      onDeleted();
    } catch (caught) {
      if (caught instanceof ApiError && caught.status === 401) return;
      setError(getErrorMessage(caught));
      setBusy(false);
    }
  }

  return (
    <ModalShell
      titleId={titleId}
      descriptionId={descriptionId}
      onClose={requestClose}
      className="max-w-[420px]"
    >
      <ModalHeader
        titleId={titleId}
        descriptionId={descriptionId}
        title="Delete monitor"
        description="This action cannot be undone."
        onClose={requestClose}
        closeDisabled={busy}
      />
      <div className="flex flex-col gap-4 p-6">
        {error && <ErrorBanner message={error} />}
        <p className="font-body text-body-md text-ink">
          Delete <span className="font-label text-label-md">{monitor.name}</span>? Its check history
          and incidents will be removed as well.
        </p>
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <button type="button" onClick={requestClose} disabled={busy} data-autofocus className={buttonSecondary}>
            Cancel
          </button>
          <button
            type="button"
            onClick={handleDelete}
            disabled={busy}
            className={buttonPrimary}
          >
            {busy ? (
              <>
                <Spinner />
                <span>Deleting…</span>
              </>
            ) : (
              <span>Delete monitor</span>
            )}
          </button>
        </div>
      </div>
    </ModalShell>
  );
}
