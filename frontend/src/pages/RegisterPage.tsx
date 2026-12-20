import { useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { AuthShell } from '../components/AuthShell';
import { ErrorBanner, Spinner, buttonPrimary, inputClass } from '../components/ui';
import { useAuth } from '../lib/auth';
import { getErrorMessage } from '../lib/api';

interface FieldErrors {
  email?: string;
  password?: string;
  confirm?: string;
}

export function RegisterPage() {
  const { register } = useAuth();
  const navigate = useNavigate();

  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [confirm, setConfirm] = useState('');
  const [fieldErrors, setFieldErrors] = useState<FieldErrors>({});
  const [error, setError] = useState<string | null>(null);
  const [confirmationNotice, setConfirmationNotice] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError(null);

    const nextErrors: FieldErrors = {};
    const trimmedEmail = email.trim();
    if (!trimmedEmail) nextErrors.email = 'Email is required.';
    else if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(trimmedEmail)) nextErrors.email = 'Enter a valid email address.';
    if (!password) nextErrors.password = 'Password is required.';
    else if (password.length < 8) nextErrors.password = 'Password must be at least 8 characters.';
    else if (password.length > 128) nextErrors.password = 'Password must be 128 characters or fewer.';
    if (!confirm) nextErrors.confirm = 'Confirm your password.';
    else if (confirm !== password) nextErrors.confirm = 'Passwords do not match.';

    setFieldErrors(nextErrors);
    if (Object.keys(nextErrors).length > 0) return;

    setSubmitting(true);
    try {
      const outcome = await register(trimmedEmail, password);
      if (outcome.requiresEmailConfirmation) {
        setConfirmationNotice(
          'Check your email to confirm your account, then sign in. If you already tried, use the latest confirmation email.',
        );
        setSubmitting(false);
        return;
      }
      navigate('/', { replace: true });
    } catch (caught) {
      setError(getErrorMessage(caught));
      setSubmitting(false);
    }
  }

  return (
    <AuthShell
      title="Create your account"
      description="Start monitoring your endpoints in under a minute."
      footer={
        <>
          Already have an account?{' '}
          <Link to="/login" className="rounded-button font-label text-label-sm text-ink underline decoration-hairline underline-offset-4 transition-colors hover:decoration-ink focus-ring">
            Sign in
          </Link>
        </>
      }
    >
      <form onSubmit={handleSubmit} noValidate className="flex flex-col gap-4">
        {error && <ErrorBanner message={error} />}
        {confirmationNotice && (
          <p role="status" className="border border-hairline px-3 py-2 font-body text-body-sm text-subtle">
            {confirmationNotice}
          </p>
        )}

        <div className="flex flex-col gap-1.5">
          <label htmlFor="register-email" className="font-label text-label-md text-ink">
            Email
          </label>
          <input
            id="register-email"
            type="email"
            inputMode="email"
            autoComplete="email"
            autoFocus
            value={email}
            onChange={(event) => {
              setEmail(event.target.value);
              if (fieldErrors.email) setFieldErrors((previous) => ({ ...previous, email: undefined }));
            }}
            placeholder="you@example.com"
            aria-invalid={Boolean(fieldErrors.email)}
            aria-describedby={fieldErrors.email ? 'register-email-error' : undefined}
            className={inputClass}
          />
          {fieldErrors.email && (
            <p id="register-email-error" role="alert" className="font-body text-body-sm text-subtle">
              {fieldErrors.email}
            </p>
          )}
        </div>

        <div className="flex flex-col gap-1.5">
          <label htmlFor="register-password" className="font-label text-label-md text-ink">
            Password
          </label>
          <input
            id="register-password"
            type="password"
            autoComplete="new-password"
            value={password}
            onChange={(event) => {
              setPassword(event.target.value);
              if (fieldErrors.password || fieldErrors.confirm) {
                setFieldErrors((previous) => ({ ...previous, password: undefined, confirm: undefined }));
              }
            }}
            placeholder="At least 8 characters"
            aria-invalid={Boolean(fieldErrors.password)}
            aria-describedby={fieldErrors.password ? 'register-password-error' : 'register-password-hint'}
            className={inputClass}
          />
          {fieldErrors.password ? (
            <p id="register-password-error" role="alert" className="font-body text-body-sm text-subtle">
              {fieldErrors.password}
            </p>
          ) : (
            <p id="register-password-hint" className="font-body text-body-sm text-subtle">
              Use 8–128 characters.
            </p>
          )}
        </div>

        <div className="flex flex-col gap-1.5">
          <label htmlFor="register-confirm" className="font-label text-label-md text-ink">
            Confirm password
          </label>
          <input
            id="register-confirm"
            type="password"
            autoComplete="new-password"
            value={confirm}
            onChange={(event) => {
              setConfirm(event.target.value);
              if (fieldErrors.confirm) setFieldErrors((previous) => ({ ...previous, confirm: undefined }));
            }}
            placeholder="Re-enter your password"
            aria-invalid={Boolean(fieldErrors.confirm)}
            aria-describedby={fieldErrors.confirm ? 'register-confirm-error' : undefined}
            className={inputClass}
          />
          {fieldErrors.confirm && (
            <p id="register-confirm-error" role="alert" className="font-body text-body-sm text-subtle">
              {fieldErrors.confirm}
            </p>
          )}
        </div>

        <button type="submit" disabled={submitting} className={`${buttonPrimary} mt-1 w-full py-2.5`}>
          {submitting ? (
            <>
              <Spinner />
              <span>Creating account…</span>
            </>
          ) : (
            <span>Create account</span>
          )}
        </button>
      </form>
    </AuthShell>
  );
}
