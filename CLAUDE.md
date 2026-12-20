# PulseGuard — Shared Rules (CLAUDE.md)

PulseGuard is a website uptime monitoring platform. Users add URLs; the system checks them on a
schedule, records results, opens incidents, sends alerts, and shows a live dashboard and optional
public status pages. The target architecture lives in `docs/architecture.md`.

## Team workflow

1. Branch from `main` for each task (`task-<number>-<short-name>`).
2. Do only your task; keep changes focused.
3. Write or update tests for new logic and run them before committing.
4. Update `docs/HANDOFF.md` at the end of every task (what changed, how to run/test, what is next).
5. Keep `docs/API.md`, `docs/architecture.md`, and other docs in sync with the code.
6. Push your branch and open a pull request; a teammate reviews and merges.
7. Never commit secrets (passwords, JWT secrets, email app passwords, `.env` files).

## Stack (pinned decisions)

- **Backend:** C# / .NET 10 Web API, EF Core, PostgreSQL (Npgsql), SignalR.
- **Frontend:** React + Vite + TypeScript + Tailwind CSS.
- **ML service:** Python 3 + FastAPI, Pandas, NumPy, Matplotlib (weekly PDF/PNG reports only).
- **Database:** Supabase PostgreSQL (hosted); EF Core with Npgsql.
- **Database access:** EF Core only; every schema change is an EF Core migration under
  `backend-csharp/Migrations`.
- Auth (email/password sign-in) uses Supabase Auth; access tokens are verified by the backend against
  the Supabase JWKS (or optional legacy HS256 secret via `Supabase__JwtSecret`). Local register/login/
  password storage was removed (migration drops the `Users.PasswordHash` column).

## Conventions

- All REST routes live under `/api` (e.g. `/api/monitors`, `/api/alerts`).
- All timestamps are stored and returned in **UTC** (ISO-8601, e.g. `2026-12-16T10:15:30Z`).
- Secrets come only from environment variables (see `.env.example`). Never hard-code or commit them.
- Controllers stay thin: validate input, call services, return DTOs (never EF entities directly).
- Every query for user-owned data is scoped to the authenticated user. A user must not be able to
  read or change another user's data — return `404` for resources they do not own.
- JSON uses camelCase. Errors use the shape `{ "error": "human readable message" }`.
- Do not break the design system in `docs/design/` (see `pulseguard_design_system.md`).
- New logic needs automated tests. Run `dotnet test backend-csharp` (backend) before pushing.

## Data structures rule

From Task 2 onward, `CustomMinHeap`, `CircularBuffer` and `DomainTrie` in
`backend-csharp/DataStructures` are written from scratch — no `System.Collections.Generic.PriorityQueue`,
`SortedSet`, `SortedDictionary` or similar built-ins for their core logic.

## Folder map

| Path | Purpose |
|---|---|
| `backend-csharp/` | .NET 10 Web API, EF Core entities/migrations, services, tests |
| `frontend/` | React + Vite + TypeScript + Tailwind app (Task 4+) |
| `ml-python/` | FastAPI weekly PDF/PNG reports (Task 8) |
| `docs/` | API, handoff, architecture, design exports, DSA/ML/deployment/viva notes |
| `docker-compose.yml` | Optional local PostgreSQL (or use the Supabase project instead) |

## Plans

- No plan-based restrictions are enforced: every authenticated user can create unlimited monitors
  and use any check interval from 30 seconds to 24 hours.
- `User.Plan` (`Free`/`Pro`) remains in the schema and user API for compatibility and is assigned
  manually; nothing in the app is gated by it. The former `/pricing` page was removed.
