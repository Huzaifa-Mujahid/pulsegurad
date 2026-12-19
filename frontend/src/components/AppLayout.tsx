import { useEffect, useState } from 'react';
import { Link, NavLink, Outlet, useLocation } from 'react-router-dom';
import { useAuth } from '../lib/auth';
import { useTheme } from '../lib/theme';
import { initialsFor } from '../lib/format';
import {
  BellIcon,
  LogoMark,
  LogoutIcon,
  MenuIcon,
  MoonIcon,
  PulseIcon,
  SunIcon,
  TagIcon,
  XIcon,
} from './icons';
import { IconButton } from './ui';

function SidebarBody({ onNavigate, onClose }: { onNavigate?: () => void; onClose?: () => void }) {
  const { user, logout } = useAuth();
  const { theme, toggleTheme } = useTheme();

  return (
    <>
      <div>
        <div className="flex h-14 items-center justify-between gap-2.5 border-b border-hairline px-4">
          <div className="flex items-center gap-2.5">
            <LogoMark className="h-5 w-5 shrink-0 text-ink" />
            <span className="font-headline text-headline-sm text-ink">PulseGuard</span>
          </div>
          {onClose && (
            <button
              type="button"
              onClick={onClose}
              aria-label="Close navigation"
              autoFocus
              className="-mr-1 inline-flex h-8 w-8 items-center justify-center rounded-button text-subtle transition-colors duration-state-change hover:bg-muted hover:text-ink focus-ring"
            >
              <XIcon />
            </button>
          )}
        </div>

        <nav aria-label="Main navigation" className="flex flex-col gap-1 p-2">
          <NavLink
            to="/"
            end
            onClick={onNavigate}
            className={({ isActive }) =>
              `flex items-center gap-2.5 rounded-button px-2.5 py-2 font-label text-label-md transition-colors duration-state-change focus-ring ${
                isActive ? 'bg-muted text-ink' : 'text-subtle hover:bg-card hover:text-ink'
              }`
            }
          >
            <PulseIcon className="h-4 w-4 shrink-0" />
            <span>Monitors</span>
          </NavLink>
          <NavLink
            to="/alerts"
            onClick={onNavigate}
            className={({ isActive }) =>
              `flex items-center gap-2.5 rounded-button px-2.5 py-2 font-label text-label-md transition-colors duration-state-change focus-ring ${
                isActive ? 'bg-muted text-ink' : 'text-subtle hover:bg-card hover:text-ink'
              }`
            }
          >
            <BellIcon className="h-4 w-4 shrink-0" />
            <span>Alerts</span>
          </NavLink>
          <NavLink
            to="/pricing"
            onClick={onNavigate}
            className={({ isActive }) =>
              `flex items-center gap-2.5 rounded-button px-2.5 py-2 font-label text-label-md transition-colors duration-state-change focus-ring ${
                isActive ? 'bg-muted text-ink' : 'text-subtle hover:bg-card hover:text-ink'
              }`
            }
          >
            <TagIcon className="h-4 w-4 shrink-0" />
            <span>Pricing</span>
          </NavLink>
        </nav>
      </div>

      <div className="flex flex-col gap-2 border-t border-hairline p-2">
        <button
          type="button"
          onClick={toggleTheme}
          aria-label={`Switch to ${theme === 'dark' ? 'light' : 'dark'} mode`}
          className="flex w-full items-center justify-between rounded-button px-2.5 py-2 font-label text-label-sm text-subtle transition-colors duration-state-change hover:bg-card hover:text-ink focus-ring"
        >
          <span className="flex items-center gap-2">
            {theme === 'dark' ? <SunIcon /> : <MoonIcon />}
            <span>{theme === 'dark' ? 'Light mode' : 'Dark mode'}</span>
          </span>
        </button>

        <div className="flex items-center gap-2.5 px-2.5 py-2">
          <div
            className="flex h-7 w-7 shrink-0 items-center justify-center rounded-full border border-hairline bg-card font-label text-label-sm text-ink"
            aria-hidden="true"
          >
            {initialsFor(user?.email)}
          </div>
          <div className="min-w-0 flex-1">
            <p className="truncate font-label text-label-sm text-ink" title={user?.email}>
              {user?.email ?? 'Account'}
            </p>
            <Link
              to="/pricing"
              onClick={onNavigate}
              className="truncate self-start rounded-button font-body text-body-sm text-subtle transition-colors duration-state-change hover:text-ink focus-ring"
            >
              {user?.plan ?? 'Free'} plan
            </Link>
          </div>
          <IconButton
            label="Sign out"
            onClick={() => {
              logout();
              onNavigate?.();
            }}
            className="h-7 w-7 shrink-0 border-transparent bg-transparent"
          >
            <LogoutIcon />
          </IconButton>
        </div>
      </div>
    </>
  );
}

export function AppLayout() {
  const [menuOpen, setMenuOpen] = useState(false);
  const { theme, toggleTheme } = useTheme();
  const location = useLocation();

  useEffect(() => {
    setMenuOpen(false);
  }, [location.pathname]);

  useEffect(() => {
    if (!menuOpen) return;
    const previousOverflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setMenuOpen(false);
    };
    document.addEventListener('keydown', handleKeyDown);
    return () => {
      document.removeEventListener('keydown', handleKeyDown);
      document.body.style.overflow = previousOverflow;
    };
  }, [menuOpen]);

  return (
    <div className="min-h-screen bg-surface text-ink lg:flex">
      {/* Slim left rail (desktop) */}
      <aside className="sticky top-0 hidden h-screen w-[220px] shrink-0 flex-col justify-between border-r border-hairline bg-surface lg:flex">
        <SidebarBody />
      </aside>

      <div className="flex min-w-0 flex-1 flex-col">
        {/* Mobile top bar */}
        <header className="sticky top-0 z-30 flex h-14 items-center justify-between gap-2 border-b border-hairline bg-surface px-4 lg:hidden">
          <div className="flex items-center gap-2.5">
            <LogoMark className="h-5 w-5 shrink-0 text-ink" />
            <span className="font-headline text-headline-sm text-ink">PulseGuard</span>
          </div>
          <div className="flex items-center gap-2">
            <IconButton
              label={`Switch to ${theme === 'dark' ? 'light' : 'dark'} mode`}
              onClick={toggleTheme}
            >
              {theme === 'dark' ? <SunIcon /> : <MoonIcon />}
            </IconButton>
            <IconButton label="Open navigation" onClick={() => setMenuOpen(true)}>
              <MenuIcon />
            </IconButton>
          </div>
        </header>

        <main className="min-w-0 flex-1">{<Outlet />}</main>
      </div>

      {/* Mobile navigation drawer */}
      {menuOpen && (
        <div className="fixed inset-0 z-50 lg:hidden">
          <div
            className="absolute inset-0 bg-black/50"
            aria-hidden="true"
            onClick={() => setMenuOpen(false)}
          />
          <aside
            role="dialog"
            aria-modal="true"
            aria-label="Navigation"
            className="absolute inset-y-0 left-0 flex w-[260px] max-w-[85vw] flex-col justify-between border-r border-hairline bg-surface"
          >
            <SidebarBody onNavigate={() => setMenuOpen(false)} onClose={() => setMenuOpen(false)} />
          </aside>
        </div>
      )}
    </div>
  );
}
