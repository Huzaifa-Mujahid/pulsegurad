import { useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { AuthShell } from '../components/AuthShell';
import { ErrorBanner, Spinner, buttonPrimary, inputClass } from '../components/ui';
import { useAuth } from '../lib/auth';
import { ApiError, getErrorMessage } from '../lib/api';

interface LocationState {
  from?: { pathname?: string };
}

export function LoginPage() {
  const { login } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const redirectTo = (location.state as LocationState | null)?.from?.pathname ?? '/';

  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [fieldErrors, setFieldErrors] = useState<{ email?: string; password?: string }>({});
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError(null);

    const nextErrors: { email?: string; password?: string } = {};
    const trimmedEmail = email.trim();
    if (!trimmedEmail) nextErrors.email = 'Email is required.';
    else if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(trimmedEmail)) nextErrors.email = 'Enter a valid email address.';
    if (!password) nextErrors.password = 'Password is required.';
    setFieldErrors(nextErrors);
    if (Object.keys(nextErrors).length > 0) return;

    setSubmitting(true);
    try {
      await login(trimmedEmail, password);
      navigate(redirectTo, { replace: true });
    } catch (caught) {
      if (caught instanceof ApiError && caught.status === 401) {
        setError('Invalid email or password.');
      } else {
        setError(getErrorMessage(caught));
      }
      setSubmitting(false);
    }
  }

  return (
    <AuthShell
      title="Sign in to your account"
      description="Monitor uptime and latency from one calm dashboard."
      footer={
        <>
          Don&apos;t have an account?{' '}
          <Link to="/register" className="font-label text-label-sm text-ink underline decoration-hairline underline-offset-4 transition-colors hover:decoration-ink focus-ring rounded-button">
            Create one
          </Link>
        </>
      }
    >
      <form onSubmit={handleSubmit} noValidate className="flex flex-col gap-4">
        {error && <ErrorBanner message={error} />}

        <div className="flex flex-col gap-1.5">
          <label htmlFor="login-email" className="font-label text-label-md text-ink">
            Email
          </label>
          <input
            id="login-email"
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
            aria-describedby={fieldErrors.email ? 'login-email-error' : undefined}
            className={inputClass}
          />
          {fieldErrors.email && (
            <p id="login-email-error" role="alert" className="font-body text-body-sm text-subtle">
              {fieldErrors.email}
            </p>
          )}
        </div>

        <div className="flex flex-col gap-1.5">
          <label htmlFor="login-password" className="font-label text-label-md text-ink">
            Password
          </label>
          <input
            id="login-password"
            type="password"
            autoComplete="current-password"
            value={password}
            onChange={(event) => {
              setPassword(event.target.value);
              if (fieldErrors.password) setFieldErrors((previous) => ({ ...previous, password: undefined }));
            }}
            placeholder="••••••••••••"
            aria-invalid={Boolean(fieldErrors.password)}
            aria-describedby={fieldErrors.password ? 'login-password-error' : undefined}
            className={inputClass}
          />
          {fieldErrors.password && (
            <p id="login-password-error" role="alert" className="font-body text-body-sm text-subtle">
              {fieldErrors.password}
            </p>
          )}
        </div>

        <button type="submit" disabled={submitting} className={`${buttonPrimary} mt-1 w-full py-2.5`}>
          {submitting ? (
            <>
              <Spinner />
              <span>Signing in…</span>
            </>
          ) : (
            <span>Continue</span>
          )}
        </button>
      </form>
    </AuthShell>
  );
}
