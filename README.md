# Ledger Sudoku

A premium, ad-free Sudoku app with a clean paper-and-pencil aesthetic.
Classic 9×9 puzzles with pencil notes, hints, mistake tracking, undo, and
light/dark themes — plus a real difficulty grader that checks which solving
techniques a puzzle actually requires, not just how many clues are missing.

Built with React + Vite and packaged with Electron. Runs in the browser on
desktop **and phones**, and as a native app on Windows, Linux, and macOS.

**[▶ Play it in your browser](https://brutalarmy04.github.io/ledger-sudoku/)**
— nothing to install.

## Download

Every [release](https://github.com/BrutalArmy04/ledger-sudoku/releases/latest)
includes native builds:

| Platform | Files |
| --- | --- |
| **Windows** | `Setup` installer (Start Menu entry + shortcut), or a portable `.exe` — just double-click and play |
| **Linux** | `.AppImage` (portable) and `.deb` |
| **macOS** | `.dmg` |

The apps aren't code-signed, so first launch needs one extra click:

- **Windows** — on the SmartScreen prompt, click **More info → Run anyway**.
- **macOS** — Gatekeeper blocks it; right-click the app → **Open**.

## Run from source

```bash
npm install
npm run dev            # web version at http://localhost:5173
npm run electron:dev   # same app in its own desktop window
npm test               # puzzle-engine test suite (Vitest)
```

## Local backend & full stack

The web build and the packaged desktop app make no API calls unless `VITE_API_URL` / `LEDGER_API_URL` is set (`npm run electron:dev` uses `http://localhost:5100` by default). To run the full local backend — synced classic games & stats, pre-generated puzzle bank, Daily puzzle, and leaderboard — you need **.NET 10 SDK**, **SQL Server LocalDB** (`MSSQLLocalDB`), **Azurite** (global npm), and **Azure Functions Core Tools v4**:

```powershell
.\scripts\dev-local.ps1              # migrations + Azurite + API (:5100) + Functions (:7071) + seed
.\scripts\smoke-test.ps1             # end-to-end API smoke test (dedicated smoke-* dev identities)
npm run dev                          # web client at http://localhost:5173 (reads .env.development.local; prod builds ignore it)
# or, separately:
npm run electron:dev                 # desktop client over Electron IPC (no CORS)
.\scripts\dev-local.ps1 -Action Stop # stops only the processes started by dev-local.ps1
```

See **[docs/local-dev.md](docs/local-dev.md)** for full setup steps, manual startup commands, API endpoint reference, environment variables, dev personas, `dotnet user-secrets` HMAC key configuration, and local/client operational notes.

## Build it yourself

```bash
npm run build       # static web build in dist/
npm run dist:win    # Windows installer + portable exe (in release/)
npm run dist:linux  # AppImage + deb — must be run on Linux
npm run dist:mac    # dmg — must be run on macOS
```

The first packaging run downloads Electron's build tools — a few minutes,
once. Cross-platform releases are automated: pushing a tag `v*` runs the
test suite, then builds all three platforms on GitHub Actions and attaches
the artifacts to a Release.

## How it's built

The puzzle engine — generator, backtracking solver, human-style logical
solver, and difficulty grader — lives in `src/lib/sudoku.js` as pure
JavaScript with no framework dependencies. It's covered by property tests
in `src/lib/sudoku.test.js`; the key invariant is that **every generated
puzzle is verified to have exactly one solution** before either CI pipeline
(the Pages deploy or a release build) is allowed to proceed.

The React UI is in `src/App.jsx`, and the desktop entry point — window
setup, IPC API bridge, and per-platform menu handling — is in `electron/main.cjs`.
The optional local/Azure backend (ASP.NET Core `.NET 10` API, Azure Functions isolated worker,
and shared C# engine/data library) lives in `api/`, `functions/`, and `shared/LedgerSudoku.Core/`.

Design decisions and the bugs behind them (why the layout had to be
restructured to become responsive, how notes were unreachable on every
touch device, what breaks over `file://`, and how the engine is tested) are
written up in **[ENGINEERING.md](ENGINEERING.md)**.

## Notes

Stats (games played, win rate, streaks, best times) are saved locally and
survive restarts — in the browser's localStorage on the web, and in the
app's own storage on desktop. A game counts as played from its first
answer; leaving it unfinished resets the streak. The bookkeeping lives in
`src/stats.js`, covered by `src/stats.test.js`. When connected to the backend
with a signed-in user, finished classic games also sync idempotently through
an offline queue (`src/lib/syncQueue.js`).
