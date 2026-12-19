# PulseGuard Frontend

React 18 + React Router 6 + Vite 6 + TypeScript (strict) + Tailwind CSS 3.4 app for PulseGuard,
following the Stitch exports and `pulseguard_design_system.md` in `../docs/design/`.

## Setup

```powershell
Copy-Item .env.example .env    # optional - VITE_API_URL defaults to http://localhost:5080; add VITE_SUPABASE_URL and VITE_SUPABASE_ANON_KEY for Supabase sign-in
npm install
npm run dev                    # http://localhost:5173
```

| Script | What it does |
|---|---|
| `npm run dev` | Vite dev server on port `5173` |
| `npm run build` | `tsc --noEmit && vite build` → `dist/` |
| `npm run preview` | Serves the production build on port `4173` |
| `npm run typecheck` | `tsc --noEmit` only |

### Environment

| Variable | Default | Purpose |
|---|---|---|
| `VITE_API_URL` | `http://localhost:5080` | Base URL of the C# backend (trailing slash stripped) |
| `VITE_SUPABASE_URL` | — | Supabase project URL (required for sign-in) |
| `VITE_SUPABASE_ANON_KEY` / `VITE_SUPABASE_PUBLISHABLE_KEY` | — | Supabase anon or publishable key (required for sign-in) |

The backend must allow the frontend origin via CORS: `Cors:AllowedOrigins` in
`backend-csharp/appsettings.json` defaults to `http://localhost:5173` and `http://localhost:4173`
(override with `Cors__AllowedOrigins__0`, etc.). See `../docs/API.md` for all endpoints and shapes.

## Pages and behaviour

- **`/register`** — create an account (email, password 8–128 chars, confirm password); signs in
  through Supabase Auth when email confirmation is disabled, otherwise shows a confirmation notice.
- **`/login`** — email + password; signs in via Supabase Auth. After sign-in returns to the
  protected page you came from. Shows inline field errors and friendly errors from Supabase.
- **`/` (dashboard)** — overview metrics (status counts, 24h uptime, average response), status
  filter tabs with live counts, debounced server prefix search (`GET /api/monitors/search`, with
  local substring fallback while loading/on error), monitor rows with 6px status dot, 30
  uptime bars, uptime %, kebab menu (Edit / View status page when public / Delete), Add Monitor
  modal (optional custom status slug when public). Loading skeleton, empty
  state, "no matches" state and error banner with Retry.
- **`/monitors/:id`** — status, 24h average latency (+ average DNS), SSL certificate summary,
  24h uptime, SVG response-time chart (dashed baseline at `slowThresholdMs`, gaps for failed/empty
  buckets, pointer tooltip, axis ticks in UTC), recent check logs table, incidents list with
  open/resolved state and duration, Edit/Delete actions. Missing or foreign monitors show a 404
  state; network errors show a banner with Retry while keeping existing data visible.
- **`/alerts`** — alert settings: email alerts toggle (shows the account email and a hint when the
  server has no Gmail SMTP configured), Discord and Slack webhook URL fields (validated client-side
  with `aria-invalid` + inline `role="alert"` errors; only official `discord.com` /
  `hooks.slack.com` hosts accepted), Save changes, and Send test alert (disabled while unsaved
  changes exist) showing per-channel Sent/Failed results. Linked from the Alerts sidebar nav item.
- **`/status/:slug` (public, no auth)** — public status page matching the Stitch export: centered
  760px column, brand + theme toggle, status banner (current monitor status + last check),
  service card with 30-day uptime percentage, 30 daily uptime bars (tooltips with date/uptime/check
  count) and average response/check count, incident history (newest first, resolved/ongoing with
  duration), "Powered by PulseGuard" / UTC footer. Loading skeleton, 404 state for unknown or
  private slugs, error banner with Retry; refreshes every 60 seconds while the tab is visible.
  Fetches `GET /api/status/{slug}` without sending the auth token.
- **`/pricing`** — protected plan page: current plan summary with monitor usage (`X / max` from
  `GET /api/monitors/overview`) and minimum interval, side-by-side Free/Pro comparison cards
  (monitors, minimum interval, anomaly alerts, incident alerts, public status pages, weekly
  reports) with the current plan highlighted, plan-specific notes, and a plain explanation that
  Pro is assigned manually — no checkout, payment flow or prices. Linked from the Pricing sidebar
  item and the plan label in the sidebar footer. The monitor form's interval options and minimum
  follow the user's plan (Free: 5m/15m/30m/Custom, min 300s; Pro: 30s/1m/5m/Custom, min 30s).
- **`*`** — 404 page.

Other behaviour:

- **Auth:** Supabase Auth (email/password). Sessions are stored by `supabase-js`
  (`src/lib/supabase.ts`). A saved Supabase session is validated with `GET /api/auth/me` on
  startup; a `401` from any call signs the user out and returns to `/login`.
- **Theme:** dark (default, canvas `#09090B`) and light (`#FFFFFF`), saved in
  `pulseguard.theme` and applied before first paint (no flash). Toggle in the sidebar, mobile top
  bar and auth pages.
- **Real-time updates:** `src/lib/realtime.ts` connects to SignalR at
  `${VITE_API_URL}/hubs/monitors` with the current Supabase access token (`accessTokenFactory`, `withCredentials: false`
  because auth is a bearer token, not cookies). `monitorChecked` events apply status/latency
  optimistically on the dashboard and detail page, followed by a debounced silent REST reload of
  the rollup/detail endpoint. Jittered exponential auto-reconnect (6 attempts, then a fresh manual
  restart loop) plus restart on `online` / tab becoming visible, with a REST resync after every
  (re)connect. The header shows a subtle `Live` / `Connecting…` / `Reconnecting…` status. While the
  hub is not live the dashboard/detail still fall back to 15-second REST polling (visible tab only)
  and manual Refresh buttons. The dashboard also shows a `Last latency` column.
- **Layout:** 220px left sidebar on `lg+`; on smaller screens a top bar with a slide-in navigation
  drawer (Escape closes, body scroll locked, close button focused).
- **Accessibility:** labelled inputs, `aria-invalid` + `role="alert"` errors, focus-trapped modals
  with Escape/backdrop close and focus restore, arrow-key interval radio group, visible focus rings,
  `prefers-reduced-motion` respected.
- **Times:** all timestamps are displayed in **UTC**, matching the API and design exports.

## Design tokens

Defined in `tailwind.config.js` and `src/index.css`:

- Font: **Inter** (Google Fonts in `index.html`), `tabular-nums` for metrics.
- Dark: surface `#09090B`, card `#121215`, muted `#18181B`, ink `#FAFAFA`, subtle `#A1A1AA`,
  hairline `#27272A`. Light: surface `#FFFFFF`, card `#FAFAFA`, muted `#F4F4F5`, ink `#09090B`,
  subtle `#71717A`, hairline `#E4E4E7`.
- Status colors — `#10B981` operational, `#F59E0B` degraded, `#EF4444` down — are used only on
  status dots and uptime/latency bars.
- 1px hairline borders, 8px card/input radii, 6px buttons, inline 1.5px-stroke SVG icons, no pills,
  badges or gradients.

## Structure

```
frontend/
  index.html                 pre-paint theme script, Inter font
  src/
    main.tsx, App.tsx        providers + routes + protected/public route guards
    index.css                Tailwind layers + light/dark CSS variables
    types.ts                 API types (monitors, alerts, realtime event)
    lib/
      api.ts                 fetch wrapper, env base URL, token retrieval, error mapping, alerts API
      supabase.ts            Supabase client (sign-in) + access token retrieval
      realtime.ts            SignalR hook (auto-reconnect, resync, visibility/online restart)
      webhookValidation.ts   Discord/Slack official webhook URL validation (mirrors backend)
      auth.tsx               AuthProvider (Supabase sign-in/sign-out, profile sync)
      theme.tsx              ThemeProvider (dark/light, persisted)
      format.ts              latency/uptime/duration/UTC date formatting, cert summary
    components/
      AppLayout.tsx          sidebar (Monitors, Alerts, Pricing), mobile top bar, navigation drawer
      AuthShell.tsx          centered auth card with theme toggle
      ui.tsx                 buttons, inputs, StatusDot, ErrorBanner, EmptyState, modal shell
      icons.tsx              inline 1.5px SVG icon set (incl. bell, send, external link, tag) + brand mark
      LatencyChart.tsx       measured SVG latency chart with tooltip
      MonitorFormModal.tsx   create/edit monitor modal (plan-aware interval options + optional status slug)
      DeleteMonitorDialog.tsx delete confirmation
    pages/
      LoginPage.tsx, RegisterPage.tsx, DashboardPage.tsx,
      MonitorDetailPage.tsx, AlertSettingsPage.tsx, PricingPage.tsx, PublicStatusPage.tsx, NotFoundPage.tsx
```

## Verification notes

- `npm run build` passes (TypeScript strict + Vite production build) with `@microsoft/signalr` 10.x.
- Checked in the in-app browser against a temporary mock API (removed afterwards): auth flows,
  dashboard empty/populated/filter/search states, add/edit/delete monitor, monitor detail (chart,
  tooltip, logs, incidents, 404), theme persistence, mobile navigation drawer, error banner + retry,
  `/alerts` validation/save/test results, live-status header labels, `Last latency` column.
- Task 6 public status page/search UI and Task 9 pricing/plan-aware monitor form verified with
  `npm run build`; not yet exercised in a live browser against a running API + Supabase project
  on this machine.
- Not yet exercised against a live Supabase project (database, Auth sign-in, real SignalR hub,
  SMTP or webhooks) on this machine; backend endpoints/hub/alerts are covered by
  `dotnet test backend-csharp`.
