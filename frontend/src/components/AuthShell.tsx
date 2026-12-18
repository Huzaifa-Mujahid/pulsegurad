import type { ReactNode } from 'react';
import { useTheme } from '../lib/theme';
import { LogoMark, MoonIcon, SunIcon } from './icons';
import { IconButton } from './ui';

interface Props {
  title: string;
  description?: string;
  children: ReactNode;
  footer?: ReactNode;
}

export function AuthShell({ title, description, children, footer }: Props) {
  const { theme, toggleTheme } = useTheme();

  return (
    <main className="relative flex min-h-screen flex-col items-center justify-center bg-surface p-5 text-ink sm:p-6">
      <div className="absolute right-4 top-4 sm:right-6 sm:top-6">
        <IconButton
          label={`Switch to ${theme === 'dark' ? 'light' : 'dark'} mode`}
          onClick={toggleTheme}
        >
          {theme === 'dark' ? <SunIcon /> : <MoonIcon />}
        </IconButton>
      </div>

      <section className="flex w-full max-w-[380px] flex-col gap-6 py-12">
        <div className="flex flex-col items-center gap-3 text-center">
          <div className="flex items-center gap-2">
            <LogoMark className="h-6 w-6 text-ink" />
            <span className="font-headline text-headline-md text-ink">PulseGuard</span>
          </div>
          <div className="mt-1 flex flex-col gap-1.5">
            <h1 className="font-headline text-headline-lg text-ink">{title}</h1>
            {description && (
              <p className="font-body text-body-sm text-subtle">{description}</p>
            )}
          </div>
        </div>

        {children}

        {footer && (
          <div className="text-center font-body text-body-sm text-subtle">{footer}</div>
        )}
      </section>
    </main>
  );
}
