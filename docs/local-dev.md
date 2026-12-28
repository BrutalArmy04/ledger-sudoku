# Local Backend & Full-Stack Development Guide

This guide covers running the complete Ledger Sudoku stack locally (SQL Server LocalDB, Azurite, ASP.NET Core `.NET 10` API, Azure Functions `.NET 10` isolated worker, and the React/Vite or Electron client) without Docker.

---

## 1. Prerequisites

| Tool | Required Version / Setup | Notes |
| --- | --- | --- |
| **.NET SDK** | `10.0.405+` (`global.json`, `rollForward: latestPatch`) | Builds `LedgerSudoku.slnx` (`api`, `functions`, `shared`, `tests`) |
| **`dotnet-ef`** | Local tool (`10.0.16`, `.config/dotnet-tools.json`) | Run via `dotnet tool restore` then `dotnet tool run dotnet-ef ...` |
| **SQL Server LocalDB** | Instance `MSSQLLocalDB` | Integrated Windows auth; auto-stops when idle |
| **Azurite** | Global npm (`npm install -g azurite`) | Not in client `package.json`; data stored outside repo at `%LOCALAPPDATA%\ledger-sudoku-azurite` |
| **Azure Functions Core Tools** | `v4` (`4.17+`) | Runs timer triggers & admin invoke endpoints on port `7071` |
| **Node.js & npm** | Node 20+ (CI pins Node 20) | Client dev (`vite`, `electron`, `vitest`, `oxlint`) |

### First-time local config files (git-ignored)

1. **Client `.env.development.local`** (copy from `.env.example`):
   ```powershell
   Copy-Item .env.example .env.development.local
   ```
   Defaults:
   ```dotenv
   VITE_API_URL=http://localhost:5100
   VITE_DEV_AUTH=true
   ```
   Use `.env.development.local` (not `.env.local`) because Vite loads `.env.local` in production builds too, whereas `.env.development.local` is read only by the dev server so local release builds (`npm run build`, `npm run dist:win`, `npm run electron:build`) never bake `localhost:5100` or `VITE_DEV_AUTH=true` into `dist/`.
2. **Functions `functions/local.settings.json`** (auto-copied by `scripts/dev-local.ps1` if missing, or copy manually):
   ```powershell
   Copy-Item functions\local.settings.example.json functions\local.settings.json
   ```
   `dev-local.ps1` never overwrites an existing `functions/local.settings.json`; if keys are missing or `DailyPuzzleSchedule` differs from `functions/local.settings.example.json`, it prints a warning listing the difference.
3. **Optional — persistent HMAC signing key (`dotnet user-secrets`):**
   `api/LedgerSudoku.Api.csproj` already defines a `<UserSecretsId>`. Without a configured key in `Development`, `HmacKeyResolver` generates an ephemeral 32-byte key on every API restart (invalidating in-flight Daily start tokens across restarts) and logs a warning. To persist a dev key outside the repo (`%APPDATA%\Microsoft\UserSecrets`):
   ```powershell
   $bytes = New-Object byte[] 32
   [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
   $key = [Convert]::ToBase64String($bytes)
   dotnet user-secrets set "Hmac:SigningKey" $key --project api
   ```
   Verify with `dotnet user-secrets list --project api`. Outside `Development`, `Hmac:SigningKey` is mandatory (startup fails fast if missing or < 32 decoded bytes).

---

## 2. Quick Start (Recommended)

### Start, inspect, smoke-test, and stop

```powershell
# Start LocalDB, apply EF migrations, build once, start Azurite + API (:5100) + Functions (:7071),
# conditionally seed the puzzle bank & today's Daily puzzle, and print health status:
.\scripts\dev-local.ps1

# Check live status, PIDs, ports, health, bank tiers, Daily metadata, and free RAM:
.\scripts\dev-local.ps1 -Action Status

# Run the end-to-end API smoke test (exits 0 iff all 25 assertions pass):
.\scripts\smoke-test.ps1

# Stop ONLY the processes spawned by dev-local.ps1 (validates PID + StartTime; leaves LocalDB untouched):
.\scripts\dev-local.ps1 -Action Stop
```

Flags on `scripts/dev-local.ps1`:
- `-SkipMigrations` — skip `dotnet-ef database update`
- `-SkipSeed` — skip conditional bank / Daily seeding
- `-Force` — override the `< 0.8 GB` free-RAM safety abort (warns below `1.5 GB`)

State and logs live outside the repo under `%LOCALAPPDATA%\ledger-sudoku-dev\` (`state.json` and `logs\`). Re-running `.\scripts\dev-local.ps1` when already running is idempotent (reuses healthy services, never spawns duplicates, never double-refills).

### Run the client (one client at a time to stay within RAM budget)

```powershell
npm run dev           # Web client at http://localhost:5173
# OR, separately:
npm run electron:dev  # Electron desktop window (uses IPC bridge; no CORS)
```

---

## 3. Manual Startup (Per Process)

If you prefer starting each process in its own terminal:

1. **LocalDB + EF Core migrations** (`Program.cs` never calls `Database.Migrate()` or `EnsureCreated()`):
   ```powershell
   sqllocaldb start MSSQLLocalDB
   dotnet tool run dotnet-ef database update --project shared/LedgerSudoku.Core --startup-project api
   ```
   `dotnet-ef` and migration bundles get their context from `AppDbContextFactory` in Core, so the API host does not start. The factory reads the `ConnectionStrings__DefaultConnection` environment variable, or uses LocalDB `LedgerSudokuDev` when it is not set. Outside Windows, where LocalDB does not exist, a missing value is an error. It does not read `appsettings*.json` or user secrets.

   To check for missing migrations, or to build a migration bundle:
   ```powershell
   dotnet tool run dotnet-ef migrations has-pending-model-changes --project shared/LedgerSudoku.Core --startup-project api
   dotnet tool run dotnet-ef migrations bundle --project shared/LedgerSudoku.Core --startup-project api --output "$env:TEMP\ledger-efbundle.exe"
   ```
   Always run a bundle with an explicit `--connection "<connection string>"`.
2. **Azurite** (ports `10000` Blob, `10001` Queue, `10002` Table):
   ```powershell
   azurite --location "$env:LOCALAPPDATA\ledger-sudoku-azurite" --silent
   ```
3. **REST API** (port `5100`, `http` launch profile, `ASPNETCORE_ENVIRONMENT=Development`, `DevStub` auth, `DevFake` messaging):
   ```powershell
   dotnet run --project api --launch-profile http
   ```
4. **Azure Functions host** (port `7071`):
   ```powershell
   cd functions
   dotnet run
   ```
   - **Why `cd functions; dotnet run` (and not `dotnet run --project functions` or `func start`)?**
     - Running `dotnet run --project functions` from the repo root fails immediately because `Microsoft.Azure.Functions.Worker.Sdk` sets a relative `RunWorkingDirectory` (`bin\Debug\net10.0\`).
     - Running `func start` directly in `functions/` works, but prints a Core Tools 4.17 warning and builds into a separate `functions\bin\output\` directory with a different Host ID.
     - `cd functions; dotnet run` builds into `functions\bin\Debug\net10.0\` and launches `func start` from there with zero warnings. (`scripts/dev-local.ps1` runs `dotnet build functions` once and starts `func start` directly inside `functions\bin\Debug\net10.0` to avoid extra wrapper processes while keeping the same Host ID.)
   - `ProcessGameResult` (`[ServiceBusTrigger("game-results")]`) is disabled locally via `AzureWebJobs.ProcessGameResult.Disabled = true` because `DevFake` executes `GameResultProcessor` in-process without a Service Bus broker.
5. **Manual seeding (only when empty / missing):**
   ```powershell
   Invoke-WebRequest -UseBasicParsing -Method Post -Uri http://localhost:7071/admin/functions/RefillPuzzleBank -ContentType application/json -Body '{}'
   Invoke-WebRequest -UseBasicParsing -Method Post -Uri http://localhost:7071/admin/functions/GenerateDailyPuzzle -ContentType application/json -Body '{}'
   ```
   *(In Windows PowerShell 5.1, always pass `-UseBasicParsing` on `Invoke-WebRequest` against empty `202 Accepted` admin responses.)*

---

## 4. Timers, Timezone & Rotation Grace

### Daily puzzle timer (`GenerateDailyPuzzle`)
- **Local schedule (`functions/local.settings.example.json`):** `"DailyPuzzleSchedule": "0 5 * * * *"` (hourly at `:05`).
  - **Why hourly locally?** Azure Functions Core Tools on Windows evaluates CRON expressions in the host OS local timezone (`TimeZoneInfo.Local`) and **ignores `WEBSITE_TIME_ZONE=UTC`**. A `"0 0 0 * * *"` schedule on a UTC+2 machine fires at `22:00 UTC` (two hours before UTC midnight). Running hourly at `:05` guarantees the new UTC day's puzzle is generated at `00:05 UTC` regardless of host timezone.
  - **Azure schedule:** Keep `"0 0 0 * * *"` in Azure (Flex Consumption on Linux runs natively in UTC, and an hourly timer would wake an auto-paused serverless SQL database 24 times a day, burning free vCore-seconds).
  - **Idempotency & archive blob behavior:** `DailyPuzzleService.EnsureForDateAsync` checks SQL (`DailyPuzzles.PuzzleDate`) first — if today's row already exists, no puzzle is generated and no SQL insert occurs (~130–180 ms). After the SQL check, each run **re-uploads the identical archive blob** (`daily-archive/{yyyy}/{MM}/{yyyy-MM-dd}.json`, overwrite by default) by design so reruns self-heal a missing archive without duplicating SQL.

### Puzzle bank timer (`RefillPuzzleBank`) & two-phase rotation grace
- Schedule: `"PuzzleBankSchedule": "0 */30 * * * *"` (every 30 minutes), `RunOnStartup = false`, `UseMonitor = true`.
- **Two-phase deletion invariant:** Run `N` moves rotated blobs out of `manifest.blobs` into `manifest.retired`; Run `N+1` deletes `prev.retired`. The interval between runs must exceed `PuzzleBankOptions.CacheTtl` (**3 minutes**) so API-cached manifests never reference deleted blobs.
- **`IsPastDue` on warm restarts:** With `UseMonitor = true`, a fresh Azurite directory does not run timers on startup, **but** an existing Azurite directory whose timer status blob is past due (`Next < now`) fires `RefillPuzzleBank` immediately with `IsPastDue = true` even though `RunOnStartup = false`. `scripts/dev-local.ps1` prevents double refills within the 3-minute grace by probing `GET /api/puzzles/{tier}` across all 5 tiers first and checking this run's Functions log for an in-flight `"Executing 'Functions.RefillPuzzleBank'"` (without a later `"Executed 'Functions.RefillPuzzleBank'"`) before ever issuing a manual trigger.

---

## 5. Smoke Test Behavior

`.\scripts\smoke-test.ps1` (default `-ApiBaseUrl http://localhost:5100`) checks all 25 assertions across health, readiness, all 5 puzzle bank tiers + invalid cases, classic games (auth, idempotency, conflict, cross-user isolation, `GET /{id}`, list, stats), Daily metadata + idempotent start + HMAC token rejection, and leaderboard. It exits `0` iff all assertions pass and `1` on any failure.

- **Dedicated ephemeral identities:** Each run generates fresh `smoke-<8hex>-a` (`SmokeTestA`) and `smoke-<8hex>-b` (`SmokeTestB`) oids so the fixed UI personas (`dev-alice`, `dev-bob`, `dev-charlie`) never accumulate stray `DailyAttempts` or `DailyScores`.
- **Database rows by design:** Running `smoke-test.ps1` intentionally leaves `Users`, `Games`, and `DailyAttempts` rows for `smoke-*` oids in `LedgerSudokuDev` (by design; it does not write `DailyScores`, so `GET /api/leaderboard` stays clean for manual testing).

---

## 6. API Endpoint Reference

Base URL (local): `http://localhost:5100`. All timestamps are UTC ISO-8601; grids are 81-character row-major strings (`'0'` = empty, `'1'`–`'9'` = digit).

| Endpoint | Auth | Cache-Control | Status Codes | Notes / Response Shape |
| --- | --- | --- | --- | --- |
| `GET /api/health` | Anonymous | default | `200` | DB-free liveness (never wakes serverless SQL): `{ status, version, commit, environment }` (note: field is `commit`, not `gitCommit`). |
| `GET /api/health/ready` | Anonymous | default | `200`, `503`, `404` | Exists only when `Health:ExposeReadiness` is `true` (on in Development, off elsewhere); otherwise `404` without touching SQL. SQL readiness probe (`SELECT 1`, 3 s timeout): `{ status: "ready"\|"unhealthy", checks: { sql: "ok"\|"unavailable" } }`. |
| `GET /api/me` | Bearer | `no-store` | `200`, `401` | The caller's public name, as other players see it: `{ displayName }`. Read from the token, so it never touches SQL. |
| `POST /api/games` | Bearer | default | `201`, `200`, `400`, `401`, `409` | Sync a finished classic (`Won` or `Abandoned`) game. Idempotent on client GUID `id` (`201 created` + `Location: /api/games/{id}`; `200 duplicate` on identical replay; `409` on different payload or different user). Rejects non-null `dailyPuzzleId` (`400`). |
| `GET /api/games` | Bearer | default | `200`, `400`, `401` | Caller's paged game history (`?limit=50&offset=0`; `limit` `1..100`, `offset >= 0`): `{ items: GameDto[], total, limit, offset }`. Includes both classic and verified Daily games. |
| `GET /api/games/{id:guid}` | Bearer | default | `200`, `401`, `404` | Caller's single `GameDto`; returns `404` if missing or owned by another user. |
| `GET /api/games/stats` | Bearer | default | `200`, `401` | Classic games only (`DailyPuzzleId IS NULL`): `{ gamesPlayed, gamesWon, currentStreak, bestStreak, bestTimes, completions }` (`totalTimes` omitted). |
| `GET /api/puzzles/{difficulty}` | Anonymous | `no-store` | `200`, `400`, `503` | Exact Ordinal casing (`Easy\|Medium\|Hard\|Expert\|Master`; lowercase returns `400`): `{ puzzleId, difficulty, clueCount, clues, solution }`. `503` when bank is empty (client falls back to local generator). |
| `GET /api/daily` | Anonymous | `no-store` | `200`, `404` | Today's UTC daily metadata only: `{ dailyPuzzleId, date, difficulty, clueCount }` (no `clues`, `solution`, or `token`). Cached on the server, see below. |
| `POST /api/daily/start` | Bearer | `no-store` | `200`, `401`, `404` | Idempotent on `(DailyPuzzleId, UserOid)`: `{ dailyPuzzleId, date, difficulty, clueCount, clues, startedAtUtc, expiresAtUtc, token, completed }`. Never returns `solution`; repeat calls for the same puzzle return the identical `startedAtUtc` and `token`. |
| `POST /api/daily/submit` | Bearer | `no-store` | `202`, `400`, `401`, `409` | Verifies HMAC token + stored `DailyAttempts.StartedAtUtc`, computes `serverElapsedSeconds`, publishes via `IResultPublisher`: `{ gameId, dailyPuzzleId, status: "queued", serverElapsedSeconds }`. `409` if caller already has a verified score for that puzzle. |
| `GET /api/daily/status/{gameId:guid}` | Bearer | `no-store` | `200`, `401`, `404` | `{ gameId, dailyPuzzleId, status: "verified"\|"pending"\|"rejected", serverElapsedSeconds?, verifiedAtUtc? }`. |
| `GET /api/leaderboard` | Anonymous | `no-store` | `200`, `400`, `404` | `?date=YYYY-MM-DD&limit=50` (default today UTC; `limit` `1..100`): `{ date, dailyPuzzleId, difficulty, totalEntries, entries: [{ rank, displayName, elapsedSeconds, submittedAtUtc }] }`. Ranked by `ServerElapsedSeconds ASC, SubmittedAtUtc ASC, Id ASC`; never exposes `oid`; `404` if no puzzle exists for `date`; future dates return `404` without touching SQL. Cached on the server, see below. |

### Server-side cache for the anonymous daily reads

`api/Daily/DailyReadCache.cs` caches `GET /api/daily` and `GET /api/leaderboard` in memory. Browsers still get `Cache-Control: no-store`. Nothing user-specific is cached; `/start`, `/submit` and `/status` always read SQL.

| Data | Kept for |
| --- | --- |
| Today's daily metadata | until the next UTC midnight |
| "Not generated yet" (today) | 5 s |
| Leaderboard for one date (top 100 and total) | 60 s |
| Unknown past date | 60 s |

- A newly verified score refreshes its leaderboard once, when its player polls `/api/daily/status/{gameId}`.
- At most 100 dates are kept; the oldest entry is dropped first.
- **The cache is per replica and is lost on restart and on scale to zero.** Another replica can show a leaderboard up to 60 s old, and the first request after a cold start reads SQL again. The cache absorbs bursts; it does not keep a serverless database asleep.
- If you delete or change today's puzzle in SQL by hand, restart the API to see it.

---

## 7. Configuration & Environment Variables

### Client & Electron env vars

| Variable | Where Used | Local Dev Value | Behavior When Unset |
| --- | --- | --- | --- |
| `VITE_API_URL` | Vite dev server (`.env.development.local`) or CI build env | `http://localhost:5100` | Browser client runs offline with no API calls (GitHub Pages default); production builds never read `.env.development.local`. |
| `VITE_DEV_AUTH` | Vite dev server (`.env.development.local`) | `true` | Hides the Dev persona switcher pill and sends no `Authorization` header. |
| `LEDGER_API_URL` | Electron main process (`electron/main.cjs`, passed via `cross-env` in `npm run electron:dev`) | `http://localhost:5100` | Unpackaged dev (`!app.isPackaged`) defaults to `http://localhost:5100`; packaged builds default to `null` (preload omits `window.ledgerApi`, no API calls). Inside Electron, `window.ledgerApi` takes precedence over `VITE_API_URL`. Must be an absolute `http`/`https` origin with no path, query, or fragment. |

> **Note:** Even when no API URL is configured, the client always loads the Google Fonts stylesheet (known; CSP / self-hosting is planned for the Azure stage).

### API CORS & Auth config (`api/appsettings.Development.json`)

- **CORS (`Cors:AllowedOrigins`):** Array of absolute `http`/`https` origins without path, trailing slash, query, or fragment (invalid origins fail fast at startup via `CorsRegistration.cs`).
  - Development default: `["http://localhost:5173"]`.
  - Empty or missing outside Development disables CORS middleware completely.
  - Policy `LedgerClient` allows `GET`, `POST` and headers `Authorization`, `Content-Type` (no credentials).
  - Electron avoids `origin: null` CORS entirely by routing requests through `window.ledgerApi.request` → `ipcMain` (`electron/apiBridge.cjs`) → Electron `net.fetch`, validating sender frame (`http://localhost:5173` in dev, `file://` packaged), `/api/` path (no traversal/scheme), `GET`/`POST`, `Authorization`/`Content-Type` headers, max 64 KB body, and 1–10 s timeout.
- **Dev auth (`Auth:Mode = "DevStub"`):**
  - Permitted **only** when both `Auth:Mode == "DevStub"` and `ASPNETCORE_ENVIRONMENT == "Development"` (startup fails fast in non-Development).
  - Header format: `Authorization: Bearer dev:<oid>:<displayName>` (`oid` <= 64 chars, no whitespace; `displayName` <= 100 chars).
  - Client fixed personas (`src/lib/devAuth.js`, persisted in `sudoku_dev_persona_v1`):
    - `dev-alice` → `Alice`
    - `dev-bob` → `Bob`
    - `dev-charlie` → `Charlie`
    - plus `Signed out` (disables classic sync & Daily play; anonymous Daily metadata, puzzle bank, and leaderboard still work).
- **First Daily date (`DailyPuzzle:FirstDate`):** Optional, API only. Format `yyyy-MM-dd`.
  - `GET /api/leaderboard` answers earlier dates with its usual `404`, without touching SQL.
  - Unset or empty means no minimum. An invalid value stops startup.

---

### HTTPS behind the Azure Container Apps ingress (outside Development)

TLS ends at the ingress, so the API receives plain HTTP. `api/Hosting/ProxyExtensions.cs` reads the original scheme from `X-Forwarded-Proto` before HSTS and HTTPS redirection run.

- **Only reachable through the ingress:** the API trusts this header from any caller, because the ingress has no fixed address to pin. This is safe only while the Container Apps ingress is the only way to reach the API. Do not expose the container directly.
- `X-Forwarded-For` and `X-Forwarded-Host` are ignored. Do not set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`: it adds a second middleware that also reads `X-Forwarded-For`.
- **Do not set an HTTPS port** (`ASPNETCORE_HTTPS_PORT` or `ASPNETCORE_HTTPS_PORTS`). Without one the API never redirects, so health probes over plain HTTP get `200`. The ingress redirects HTTP to HTTPS; keep `allowInsecure` off.
- In Development none of this runs.

### Container images (API and migrations)

`api/Dockerfile` builds two `linux/amd64` images. Always build from the repository root:

```powershell
docker build --platform linux/amd64 -f api/Dockerfile --target api --build-arg GIT_COMMIT=$(git rev-parse HEAD) -t ledger-sudoku-api .
docker build --platform linux/amd64 -f api/Dockerfile --target migrations -t ledger-sudoku-migrations .
```

- `GIT_COMMIT` is optional: without it `/api/health` shows `unknown`. A value that is not a full 40-character lowercase hash stops the build.
- Both images run as the non-root user `1654` and have no shell. The API listens on plain HTTP, port `8080`.
- `.dockerignore` is an allow-list. A new file that the build needs outside `api/` and `shared/` must be added there.
- `appsettings.Development.json` is not in the image, so setting `ASPNETCORE_ENVIRONMENT=Development` alone does not enable `DevStub` sign-in. Pass each setting as an environment variable.

Migrations: the image applies pending migrations once and exits with `0`, or with another code on failure. It reads the connection string only from the environment and stops if it is missing:

```powershell
$env:ConnectionStrings__DefaultConnection = "<connection string>"
docker run --rm -e ConnectionStrings__DefaultConnection ledger-sudoku-migrations
```

API in Development (`DevStub` sign-in, for local checks only):

```powershell
docker run --rm -p 8080:8080 -e ConnectionStrings__DefaultConnection `
  -e ASPNETCORE_ENVIRONMENT=Development -e Auth__Mode=DevStub -e Messaging__Provider=DevFake `
  -e BlobStorage__ConnectionString=UseDevelopmentStorage=true -e Health__ExposeReadiness=true ledger-sudoku-api
```

Inside a container `localhost` is the container itself, and LocalDB cannot be reached. Use a SQL Server that the container can reach over the network. In Production the API stops at startup until Entra sign-in is implemented.

The **Backend images** workflow (`.github/workflows/backend-images.yml`) builds both images on GitHub and runs `scripts/verify-images.sh` against a throwaway SQL Server. It pushes and deploys nothing. The results are in the job summary.

## 8. Client & Operational Notes (M6 Behavior)

- **`Seconds` vs `StartedAtUtc` semantics:**
  - **Classic games (`POST /api/games`):** `StartedAtUtc` is the client UTC timestamp when the first answer or hint is placed; `FinishedAtUtc` is when the game ends (or next-launch time for a crash/close abandon). `Seconds` is active play time (stops while paused), so `Seconds` can be less than `FinishedAtUtc - StartedAtUtc`, and crash-recovered abandons carry the last saved `seconds` snapshot rather than wall-clock time until relaunch. The API validates `0 <= Seconds <= 604800`, `FinishedAtUtc >= StartedAtUtc`, and `+5 min` clock skew.
  - **Daily games (`/api/daily/start` & `/submit`):** `StartedAtUtc` is recorded server-side on first `/start`, read immediately before the attempt is inserted (truncated to whole seconds), so earlier SQL waits such as a database waking up do not count as playing time. It is immutable in SQL `DailyAttempts`, and signed into the HMAC token (`iat`). Pause is hidden in Daily mode; the UI clock displays `floor((now - startedAtUtc) / 1000)`. Leaderboard ranking uses `ServerElapsedSeconds = floor((submitNowUtc - attempt.StartedAtUtc))` (capped by 24 h token expiry); `ClientSeconds` is stored for audit only.
  - **`/start` across UTC midnight:** the puzzle is chosen when the request arrives. If the attempt is inserted after midnight, it keeps that puzzle, `StartedAtUtc` falls on the next UTC day, and it can be submitted and verified for 24 h from `StartedAtUtc`; the score counts for the puzzle's date. A later `/start` returns the new day's puzzle, so only the first response carries the earlier puzzle's token.
- **Two-tab active-game limitation:**
  - Aggregate stats (`sudoku_stats_v1`) merge across tabs (`src/statsStorage.js`) and dev persona switches propagate via the `storage` event (with a synchronous owner re-check in `src/lib/syncQueue.js` before every `POST /api/games`).
  - However, `sudoku_active_game_v1` is a **single shared `localStorage` key**. Playing classic games simultaneously in two browser tabs shares that slot (the second tab reuses the existing snapshot and whichever tab finishes/reloads first clears it). Play in one tab at a time.
- **Electron hard-kill `localStorage` flush caveat:**
  - Chromium/Electron persists `localStorage` (LevelDB) asynchronously. `src/App.jsx` writes active progress on every answer/hint and on `visibilitychange: hidden`, and normal window closes flush cleanly, but a hard kill (`taskkill /F`, Task Manager End Task, or sudden power loss) can lose the most recent `localStorage` write(s).
- **Leaderboard highlight by display name:**
  - Because `GET /api/leaderboard` intentionally never exposes `oid`, `src/daily/LeaderboardScreen.jsx` highlights the current user's row (`(You)`) by exact match on `entry.displayName === currentDisplayName`. This is unambiguous across the three distinct DevStub personas (`Alice`, `Bob`, `Charlie`); with Entra External ID in production, two players sharing a display name would both highlight.
- **Running tests locally:**
  - Backend: `dotnet test LedgerSudoku.slnx` (runs against LocalDB `LedgerSudokuTest`; fixture refuses any DB name not ending in `Test`).
  - Client: `npm test` (Vitest), `npm run lint` (oxlint), `npm run build` (offline production bundle).
