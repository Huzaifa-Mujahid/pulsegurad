import { Link } from 'react-router-dom';
import { LogoMark } from '../components/icons';
import { buttonPrimary } from '../components/ui';

export function NotFoundPage() {
  return (
    <main className="flex min-h-screen flex-col items-center justify-center gap-3 bg-surface p-6 text-center text-ink">
      <LogoMark className="h-6 w-6 text-ink" />
      <p className="mt-2 font-metric text-metric-lg text-subtle tabular-nums">404</p>
      <h1 className="font-headline text-headline-lg text-ink">Page not found</h1>
      <p className="max-w-sm font-body text-body-sm text-subtle">
        The page you are looking for does not exist or has moved.
      </p>
      <Link to="/" className={`${buttonPrimary} mt-2`}>
        Back to monitors
      </Link>
    </main>
  );
}
