# PulseGuard Frontend

React 18 + React Router 6 + Vite 6 + TypeScript (strict) + Tailwind CSS 3.4 app for PulseGuard,
following the Stitch exports and `pulseguard_design_system.md` in `../docs/design/`.

## Setup

```powershell
Copy-Item .env.example .env    # optional — VITE_API_URL defaults to http://localhost:5080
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

The backend must allow the frontend origin via CORS: `Cors:AllowedOrigins` in
`backend-csharp/appsettings.json` defaults to `http://localhost:5173` and `http://localhost:4173`
(override with `Cors__AllowedOrigins__0`, etc.). See `../docs/API.md` for all endpoints and shapes.

## Pages and behaviour

- **`/register`** — create an account (email, password 8–128 chars, confirm password); signs in
  automatically and lands on the dashboard.
- **`/login`** — email + password; after sign-in returns to the protected page you came from.
  Shows inline field errors and friendly server errors (e.g. "Invalid email or password.").
- **`/` (dashboard)** — overview metrics (status counts, 24h uptime, average response), status
  filter tabs with live counts, search by name/URL/host, monitor rows with 6px status dot, 30
  uptime bars, uptime %, kebab menu (Edit / Delete), Add Monitor modal. Loading skeleton, empty
  state, "no matches" state and error banner with Retry.
- **`/monitors/:id`** — status, 24h average latency (+ average DNS), SSL certificate summary,
  24h uptime, SVG response-time chart (dashed baseline at `slowThresholdMs`, gaps for failed/empty
  buckets, pointer tooltip, axis ticks in UTC), recent check logs table, incidents list with
  open/resolved state and duration, Edit/Delete actions. Missing or foreign monitors show a 404
  state; network errors show a banner with Retry while keeping existing data visible.
- **`*`** — 404 page.

Other behaviour:

- **Auth:** JWT + user cached in `localStorage` (`pulseguard.token`, `pulseguard.user`). A saved
  token is validated with `GET /api/auth/me` on startup; a `401` from any call signs the user out
  and returns to `/login`.
- **Theme:** dark (default, canvas `#09090B`) and light (`#FFFFFF`), saved in
  `pulseguard.theme` and applied before first paint (no flash). Toggle in the sidebar, mobile top
  bar and auth pages.
- **Polling:** the dashboard and detail page refresh every 15 seconds while the tab is visible
  (until SignalR arrives in Task 5) plus manual refresh buttons.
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
    types.ts                 API types
    lib/
      api.ts                 fetch wrapper, env base URL, token storage, error mapping
      auth.tsx               AuthProvider (register/login/logout/me)
      theme.tsx              ThemeProvider (dark/light, persisted)
      format.ts              latency/uptime/duration/UTC date formatting, cert summary
    components/
      AppLayout.tsx          sidebar, mobile top bar, navigation drawer
      AuthShell.tsx          centered auth card with theme toggle
      ui.tsx                 buttons, inputs, StatusDot, ErrorBanner, EmptyState, modal shell
      icons.tsx              inline 1.5px SVG icon set + brand mark
      LatencyChart.tsx       measured SVG latency chart with tooltip
      MonitorFormModal.tsx   create/edit monitor modal
      DeleteMonitorDialog.tsx delete confirmation
    pages/
      LoginPage.tsx, RegisterPage.tsx, DashboardPage.tsx,
      MonitorDetailPage.tsx, NotFoundPage.tsx
```

## Verification notes

- `npm run build` passes (TypeScript strict + Vite production build).
- Checked in the in-app browser against the documented API shapes: auth flows, dashboard
  empty/populated/filter/search states, add/edit/delete monitor, monitor detail (chart, tooltip,
  logs, incidents, 404), theme persistence, mobile navigation drawer, error banner + retry, and
  console cleanliness.
- Not yet exercised against a live PostgreSQL backend on this machine (Docker unavailable); backend
  endpoints are covered by `dotnet test backend-csharp`.
