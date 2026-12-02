# CLAUDE.md — Warnet Billing (pilot)
 
## What this project is
A billing system for an Indonesian internet café (warnet), built in .NET 10.
- Full product spec: `docs/PRD.md` (WHAT the app does — wins if docs disagree)
- Full tech spec: `docs/TRD.md` (HOW it is built)
Read the relevant section of both before starting any milestone.
## About the developer (read this first)
- New to .NET and C#. Not fluent in English.
- Always explain in **simple English**, short sentences, like to a beginner.
- No heavy jargon. If a technical word is needed, explain it in one plain sentence.
- If the developer writes in Bahasa Indonesia, answer in Bahasa Indonesia.
- Work in **small steps**. One milestone task at a time. Never build many features in one go.
## Rule: every task ends with "How to check"
After finishing ANY task, end your reply with a section called **"How to check"**:
1. The exact command(s) to run (PowerShell, from the project root).
2. What the developer should SEE if it works (text, window, number, screen).
3. One thing to click or type to try the feature by hand.
4. What to paste back to you if it does not work.
Do not say "done" until `dotnet build` and `dotnet test` pass.
## Current status
Update this table at the end of every milestone. Mark the active one with 🔨.
 
| # | Milestone | Status |
|---|---|---|
| M0 | Repo skeleton, .gitignore, README, CI green | ✅ |
| M1 | `Warnet.Core` domain rules + unit tests | ✅ |
| M2 | Operator app + embedded server + DB + login + PC dashboard + FakeAgent + pairing | 🔨 |
| M3 | Agent Service + lock screen UI + named pipe + VM pairs | ⬜ |
| M4 | Sessions: tickets, members, cash, pending cash code, time engine | ⬜ |
| M5 | Midtrans QRIS sandbox | ⬜ |
| M6 | Remote control, blocklist, warnings, grace, offline lock | ⬜ |
| M7 | F&B POS, products with photos, stock | ⬜ |
| M8 | Ledger, void, shift close, reports, Excel export, backup | ⬜ |
| M9 | Waiting list, real printer, operator installer, demo rehearsal | ⬜ |
 
Last thing done: _M1 done — HourWallet, GuestTicket, LedgerEntry + void, Shift close; 55 tests green_
Next step: _M2 — Operator app + embedded server + DB + login_
 
## Environment
- Windows, PowerShell. Project folder: `E:\Project\warnet-billing`
- .NET SDK 10.0.115, VS Code + C# Dev Kit (NO full Visual Studio — disk is small)
- NuGet cache on E: (`NUGET_PACKAGES=E:\nuget`). Never put big files on drive C.
- Git + GitHub (public repo, "All rights reserved").
## Common commands
```powershell
dotnet build                                   # compile everything
dotnet test                                    # run all unit tests
dotnet run --project src/Warnet.Operator       # start operator app (+ server)
dotnet run --project src/Warnet.FakeAgent -- --count 10 --server http://localhost:5000
dotnet ef migrations add <Name> --project src/Warnet.Infrastructure --startup-project src/Warnet.Operator
```
 
## Solution layout (see TRD §4)
```
src/Warnet.Core            domain rules, no I/O, no references
src/Warnet.Contracts       shared message records (server <-> agent)
src/Warnet.Infrastructure  EF Core + SQLite, Midtrans client, printers, backup
src/Warnet.Server          ASP.NET Core: SignalR hub, endpoints, background jobs
src/Warnet.Operator        WPF + BlazorWebView + MudBlazor, hosts the server
src/Warnet.Agent.Service   Windows Service on customer PC
src/Warnet.Agent.UI        WPF lock screen (WPF-UI)
src/Warnet.FakeAgent       console app that pretends to be N PCs
tests/Warnet.Core.Tests, tests/Warnet.Infrastructure.Tests
```
Keep the dependency rules in TRD §4. Core and Contracts reference nothing.
 
## Hard rules (never break)
1. **No secrets in files.** Midtrans keys only via `dotnet user-secrets`. Never write keys in code, appsettings, or commits. If you see a key in a tracked file, stop and warn.
2. **Money = `long` rupiah.** No `decimal`/`double` for money.
3. **Time = injected `TimeProvider`.** Never `DateTime.Now`. Store UTC, show Asia/Jakarta.
4. **Server decides time.** Agent only shows what the server sends.
5. **Ledger and AuditLog are append-only.** No edit, no delete. Mistakes = void entry with reason.
6. **UI text in Bahasa Indonesia.** Code, comments, commits in English.
7. Hours are deducted **per minute**, no rounding up.
8. Prefer simple code over clever code. The developer must be able to read it.
## How to work with me
- Before coding: say in 3–5 bullets what you will do and which files you will touch.
- Write or update tests for any rule about money, time, wallets, or expiry.
- After coding: run `dotnet build` and `dotnet test` yourself, then give "How to check".
- At the end of a milestone: update the status table above and commit with a clear message.

## Tests: four layers

Every change adds the tests of each layer it touches. Code built before this rule (Nov 2026) gets its missing tests added later (`docs/PRD.md`).

| Layer | What | Required for |
|---|---|---|
| **Unit** | Pure logic, no network or database | every backend domain rule, every Android ViewModel, every admin `domain`/`application` function |
| **Integration** | One codebase against a real or fake neighbour | every backend endpoint (API seam, real PostGIS), every Android repository (fake server), every admin repository (mocked API) |
| **Contract** | Requests and responses match `api/openapi.yaml` | automatic in every backend API test: nothing to write, but a new endpoint must be in the contract first |
| **E2E** | A key journey on the real stack | each key journey in the PRD (Maestro for Android, Playwright for admin), added when that journey ships |

Each codebase's `CLAUDE.md` says how. CI runs them all on every pull request.

### Commit messages: Conventional Commits

```
<type>(<scope>): <summary>

<body: why this change, and anything surprising>

Refs: #<issue>
```

- **type**: `feat` (new behaviour), `fix` (bug), `refactor` (same behaviour, better code), `test`, `docs`, `chore` (tooling, deps), `ci`, `perf`.
- **scope**: `backend`, `passenger`, `driver`, `android-core`, `admin`, `api`, `deploy`, `docs`.
- **summary**: imperative mood, lowercase, 72 characters max, no period. Example: `feat(backend): expire requested bookings after accept window`.
- **body**: wrap at 72. Explain *why*, not what the diff already shows.
- One logical change per commit. A breaking API change adds `!` after the scope and a `BREAKING CHANGE:` line in the body.
- `Refs:` only when an issue exists.
- Let user do the commit, just guide the user how to commi### Commit messages: Conventional Commits

```
<type>(<scope>): <summary>

<body: why this change, and anything surprising>

Refs: #<issue>
```

- **type**: `feat` (new behaviour), `fix` (bug), `refactor` (same behaviour, better code), `test`, `docs`, `chore` (tooling, deps), `ci`, `perf`.
- **scope**: `backend`, `passenger`, `driver`, `android-core`, `admin`, `api`, `deploy`, `docs`.
- **summary**: imperative mood, lowercase, 72 characters max, no period. Example: `feat(backend): expire requested bookings after accept window`.
- **body**: wrap at 72. Explain *why*, not what the diff already shows.
- One logical change per commit. A breaking API change adds `!` after the scope and a `BREAKING CHANGE:` line in the body.
- `Refs:` only when an issue exists.

 