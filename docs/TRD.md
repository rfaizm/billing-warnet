> Salinan lama. PRD/TRD utama ada di project knowledge (PRD v1.7, 19 Des 2026). Jangan diedit di sini.

# TRD — Internet Café (Warnet) Billing System
 
| | |
|---|---|
| **Document status** | v1.2 — hour batches with per-purchase expiry (TD-20), C3NeT package seed data (TD-21), starting data import (TD-22) |
| **Date** | 2026-12-07 |
| **Based on** | `PRD.md` v1.4 |
| **Audience** | Developer (solo), future contributors, AI coding agents |
| **Language** | English (code, docs, commits); UI copy in Bahasa Indonesia |
 
---
 
## 1. Purpose & Scope
 
This document defines **how** the pilot described in `PRD.md` is built: processes, projects, protocols, data storage, integrations, security, testing, packaging, and milestones. Product behaviour (what the system does) is owned by the PRD; when this TRD and the PRD disagree on behaviour, the PRD wins.
 
---
 
## 2. Technical Decision Log
 
| ID | Decision | Rationale |
|---|---|---|
| TD-01 | **Monorepo**, one `.sln`, hosted on **GitHub (public)** | Shared contracts and domain rules; portfolio visibility |
| TD-02 | License: **All rights reserved** (no open-source license) | Keep commercial rights while code is publicly visible |
| TD-03 | Secrets: **`dotnet user-secrets`** in dev; **DPAPI-encrypted** config in `C:\ProgramData\Warnet\` when installed | Public repo — no secret may ever be committed |
| TD-04 | Client agent = **2 processes**: Windows Service + WPF lock-screen UI, connected by **named pipe** | A Windows Service runs in Session 0 and cannot show UI; service survives UI kills and relaunches it |
| TD-05 | Agent finds server via **static IP in config**; agent identity via **6-digit pairing code → token** | Simple to debug; broadcast is unreliable on VM bridged networks; blocks rogue PCs |
| TD-06 | **Server-authoritative time**; heartbeat every 5 s; PC offline after 15 s | Balances cannot be manipulated from the client; matches PRD "lock on disconnect" |
| TD-07 | **Midtrans Core API, `payment_type: qris`**, status via **polling** | QR must render inside our full-screen lock UI; no public IP/webhook needed |
| TD-08 | **Server and Operator App in one process** (WPF shell + Blazor Hybrid + embedded ASP.NET Core/Kestrel) | One thing to install and run on the operator PC |
| TD-09 | Operator login: username + password, session **12 h**, **idle lock after 10 min**, auto-logout on shift close | Personal accountability per PRD |
| TD-10 | **SQLite + EF Core** with migrations | Zero-admin local DB; easy path to PostgreSQL later |
| TD-11 | Ledger immutability enforced **in application code** (no DB triggers) | Developer decision; see §9.4 for the enforcement mechanism |
| TD-12 | Backup on every **shift close** + daily **04:00**, keep **30 days** | Protect financial data against disk failure |
| TD-13 | Printing via `ITicketPrinter` with **USB, LAN, Preview** implementations; buy a 58 mm USB thermal printer for the demo | Printer model unknown; physical print is more convincing |
| TD-14 | UI libraries: **MudBlazor** (operator), **WPF-UI** (lock screen) | Ready-made components, professional look fast |
| TD-15 | Packaging: **Inno Setup** installers from the start | Single `.exe` per role |
| TD-16 | Customer VM: **Windows 11 Enterprise Evaluation** (90 days), created close to demo date | Free, legal, has Group Policy |
| TD-17 | Testing: **xUnit + `TimeProvider`**, **fake agent** console, manual checklist | Money/time logic must be provably correct; develop without VM |
| TD-18 | Runtime: **.NET 10 LTS** (SDK 10.0.115 installed) | Supported until Nov 2028 |
| TD-19 | Cash movements stored in a **separate `CashMovement` table** (not `LedgerEntry`), authorised by an **owner PIN** (hashed in `Setting`), no lockout, failed attempts audited | Withdrawals/top-ups are not income; owner can act without logging the operator out (PRD §8.10.1) |
| TD-20 | Hours stored as **`HourBatch` rows** (one per purchase / pindahan / compensation), each with its own `ExpiresAt`; balance = sum of active batches; deduction takes the **soonest-expiring** batch first. Replaces `HourWallet` | Poster rule: validity counts from each purchase and does not stack (PRD §7.1 PK-2) |
| TD-21 | Default classes and packages are **seed data** (EF Core `HasData` / first-run seeder), editable in Settings, never hard-coded in logic | Owner's real price list must work on day 1, but prices change |
| TD-22 | Starting data: carried-over packages create `HourBatch(Source = Pindahan)` with **no** `LedgerEntry`; old monthly income in a separate **`HistoricalIncome`** table; Excel import via **ClosedXML** with preview-then-commit | Old money must never mix with today's cash/shift numbers (PRD §8.12) |
 
---
 
## 3. Process Architecture
 
### 3.1 Runtime view
 
```
┌──────────────────────────── OPERATOR PC ────────────────────────────┐
│  Warnet.Operator.exe  (single process, runs in operator's session)  │
│  ┌───────────────────────────────────────────────────────────────┐  │
│  │ WPF shell + tray icon                                         │  │
│  │  └─ BlazorWebView (Blazor Hybrid, MudBlazor UI)               │  │
│  │       └─ injects application services directly (in-process)   │  │
│  ├───────────────────────────────────────────────────────────────┤  │
│  │ Embedded ASP.NET Core host (Kestrel, http://0.0.0.0:5000)     │  │
│  │  ├─ REST: /api/pairing/*  /api/health                         │  │
│  │  ├─ SignalR hub: /hubs/agent                                  │  │
│  │  ├─ Background services: SessionTicker, HeartbeatMonitor,     │  │
│  │  │   PaymentPoller, ExpiryJob, BackupJob                      │  │
│  │  └─ EF Core → SQLite  C:\ProgramData\Warnet\warnet.db         │  │
│  └───────────────────────────────────────────────────────────────┘  │
└──────────────┬──────────────────────────────────────────────────────┘
               │ LAN — SignalR over HTTP (port 5000)
┌──────────────┴──────────────── CUSTOMER PC ─────────────────────────┐
│  Warnet.Agent.Service.exe  (Windows Service, LocalSystem)           │
│   ├─ SignalR client → server; heartbeat; executes commands          │
│   ├─ Launches & watches UI in the active user session               │
│   └─ Named pipe server  \\.\pipe\warnet-agent                       │
│                     ▲                                               │
│                     │ named pipe (JSON messages)                    │
│  Warnet.Agent.UI.exe  (WPF + WPF-UI, runs as Windows user           │
│   "Pelanggan", full-screen, topmost)                                │
│   └─ Lock screen, login, QR display, countdown overlay, warnings    │
└─────────────────────────────────────────────────────────────────────┘
               │
               │ HTTPS (operator PC only)
        ┌──────┴──────┐
        │  Midtrans   │  api.sandbox.midtrans.com (pilot)
        └─────────────┘
```
 
### 3.2 Operator process lifecycle (consequence of TD-08)
 
Because the server lives inside the operator app, **closing the app stops the server and locks every customer PC**. Mandatory safeguards:
 
1. Window close (✕) **minimizes to tray**; it never exits.
2. Real exit only via tray/menu **"Keluar"**, requiring the operator password and a warning: *"Semua PC akan terkunci."*
3. App auto-starts when Windows logs in on the operator PC (installer registers a Run key / scheduled task).
4. Single-instance guard (named mutex) prevents two servers on one PC.
5. Unhandled exceptions are logged; the app attempts a self-restart via a scheduled task watchdog.
### 3.3 Agent process lifecycle (TD-04)
 
| Step | Behaviour |
|---|---|
| Boot | Service starts automatically (Startup type: Automatic, recovery: restart on failure). |
| User logon | Windows auto-logs in user **"Pelanggan"** (configured by installer via Sysinternals Autologon or Winlogon registry). |
| Launch UI | Service detects the active console session (`WTSGetActiveConsoleSessionId`), obtains the user token (`WTSQueryUserToken`), starts `Warnet.Agent.UI.exe` with `CreateProcessAsUser`. |
| Watchdog | If the UI process exits unexpectedly, the service relaunches it within 2 s. |
| Commands | Shutdown / restart / log off are executed by the **service** (has privileges). Process listing and app blocking are executed by the service against the user session. UI-only actions (show lock, warnings, QR) go over the pipe. |
| Server unreachable | Service tells UI to show the lock screen "Menghubungkan ke server…". |
 
---
 
## 4. Solution Structure
 
```
warnet-billing/
├─ Warnet.sln
├─ src/
│  ├─ Warnet.Core/            # Domain: entities, rules (hour batches, expiry, ledger, shifts). No I/O.
│  ├─ Warnet.Contracts/       # DTOs & message records shared by server and agent
│  ├─ Warnet.Infrastructure/  # EF Core DbContext, migrations, Midtrans client, printers, backup
│  ├─ Warnet.Server/          # ASP.NET Core composition: hubs, endpoints, background services
│  ├─ Warnet.Operator/        # WPF shell + BlazorWebView + MudBlazor pages; hosts Warnet.Server
│  ├─ Warnet.Agent.Service/   # Windows Service (Worker), SignalR client, pipe server, commands
│  ├─ Warnet.Agent.UI/        # WPF + WPF-UI lock screen, pipe client
│  └─ Warnet.FakeAgent/       # Console app simulating N PCs for development
├─ tests/
│  ├─ Warnet.Core.Tests/
│  └─ Warnet.Infrastructure.Tests/
├─ installer/
│  ├─ operator.iss            # Inno Setup script — operator PC
│  ├─ agent.iss               # Inno Setup script — customer PC
│  └─ scripts/                # PowerShell: firewall, service, user, policies
├─ docs/
│  ├─ PRD.md
│  ├─ TRD.md
│  └─ demo-checklist.md
├─ .github/workflows/ci.yml
├─ .gitignore
├─ nuget.config              # Pins nuget.org as the only package source
└─ README.md                  # States "All rights reserved"
```
 
**Dependency rules**
 
| Project | May reference |
|---|---|
| Core | — (nothing) |
| Contracts | — |
| Infrastructure | Core, Contracts |
| Server | Core, Contracts, Infrastructure |
| Operator | Server (and transitively the rest) |
| Agent.Service | Contracts |
| Agent.UI | Contracts |
| FakeAgent | Contracts |
 
---
 
## 5. Key Packages
 
| Purpose | Package |
|---|---|
| Blazor in WPF | `Microsoft.AspNetCore.Components.WebView.Wpf` |
| Operator UI components | `MudBlazor` |
| Lock-screen UI | `WPF-UI` (wpfui) |
| Database | `Microsoft.EntityFrameworkCore.Sqlite`, `Microsoft.EntityFrameworkCore.Design` |
| Real-time | `Microsoft.AspNetCore.SignalR` (server), `Microsoft.AspNetCore.SignalR.Client` (agent) |
| Windows Service host | `Microsoft.Extensions.Hosting.WindowsServices` |
| QR rendering | `QRCoder` |
| Excel export + import (pindahan template) | `ClosedXML` |
| Logging | `Serilog.Extensions.Hosting`, `Serilog.Sinks.File` |
| Password hashing | `Microsoft.AspNetCore.Identity` `PasswordHasher<T>` (PBKDF2) |
| Testing | `xunit`, `Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`) |
 
Midtrans has no official .NET SDK → a thin typed `HttpClient` wrapper in Infrastructure.
 
---
 
## 6. Networking
 
| Item | Value |
|---|---|
| Server bind | `http://0.0.0.0:5000` (configurable) |
| Operator PC IP | **Static** on the LAN (e.g., `192.168.1.10`) |
| Firewall | Installer adds inbound rule TCP 5000, **Private** profile only |
| Agent config | `C:\ProgramData\Warnet\agent.json` → `{ "serverUrl": "http://192.168.1.10:5000" }` |
| Transport security (pilot) | Plain HTTP on the closed LAN; every agent call carries its pairing token. HTTPS with a self-signed cert is a Phase 2 item. |
| Internet | Only the operator process needs it, only for Midtrans. |
 
---
 
## 7. Pairing & Authentication
 
### 7.1 Agent pairing (TD-05)
1. Fresh agent has no token → UI shows **"Belum terdaftar · Kode: 482913"** (random 6 digits, valid 10 min).
2. Agent calls `POST /api/pairing/request { code, machineName, macAddress }`.
3. Operator opens **Pengaturan → Tambah PC**, enters the code, assigns PC number + class.
4. Server creates `Pc` record, generates a 32-byte random token, stores **only its SHA-256 hash**.
5. Agent polls `GET /api/pairing/status?code=…` → receives the token once.
6. Agent stores the token encrypted with **DPAPI (LocalMachine scope)** in `agent.json`.
7. SignalR connection uses `?access_token=<token>`; server validates hash → maps to `PcId`.
8. Operator can **revoke** a PC (token hash deleted → agent returns to pairing screen).
### 7.2 Operator authentication (TD-09)
- In-process (Blazor Hybrid), so no JWT: an `OperatorSession` service holds the logged-in operator.
- Password hashed with `PasswordHasher<T>`.
- Session expires after 12 h; idle timer (10 min without input) shows a lock overlay requiring the password.
- Closing a shift logs the operator out.
- First run: setup wizard creates the first operator account **and the 6-digit owner PIN**.
### 7.2.1 Owner PIN (TD-19)
- Stored as `Setting["owner_pin_hash"]` using `PasswordHasher<T>` (never plain text).
- `IOwnerPinVerifier.Verify(pin, witnessOperatorId)` is called for: create cash movement, void cash movement, change PIN.
- Change PIN requires the current PIN.
- **No lockout / cooldown** (product decision). Every failure writes `AuditLog(action = "OwnerPinFailed")` and increments `Shift.FailedPinAttempts` on the open shift; ≥ 5 → warning on shift close and shift report.
- Forgotten PIN: documented manual reset by the developer (delete `owner_pin_hash` → setup wizard asks for a new PIN on next start).
### 7.3 Member & guest credentials
- Member password: `PasswordHasher<T>`.
- Guest ticket: 6-digit code (unique per day) + 4-digit PIN (stored hashed). Rate-limit: 5 failed attempts per PC → 1 min cooldown.
---
 
## 8. Agent ↔ Server Protocol
 
All messages are C# `record` types in `Warnet.Contracts`, serialized as JSON by SignalR.
 
### 8.1 Agent → Server (hub methods)
 
| Message | When | Payload |
|---|---|---|
| `Heartbeat` | Every 5 s | `pcId`, `uiAlive`, `agentVersion` |
| `ReportActiveApps` | Every 10 s and on change | list of `{ processName, windowTitle }` |
| `LoginMember` | User submits form | `username`, `password` |
| `LoginTicket` | User submits form | `code`, `pin` |
| `RequestPurchase` | Buy package / extend / register | `packageId`, `method (qris/cash)`, `newMember?` — server rejects member-only packages for tickets, and non-registration packages for `newMember` |
| `ChangePassword` | First login after pindahan (`mustChangePassword`) | `oldPassword`, `newPassword` |
| `CancelPurchase` | User closes QR/pending dialog | `purchaseId` |
| `Logout` | User taps logout | — |
| `CommandResult` | After executing a command | `commandId`, `success`, `error?` |
 
### 8.2 Server → Agent (client methods)
 
| Message | Purpose |
|---|---|
| `SessionStarted` | Unlock; payload: user display name, remaining minutes for this class, nearest expiry, list of active batches `{ packageName, minutesLeft, expiresAt }`, `mustChangePassword` |
| `SessionTick` | Every 60 s (and on change): remaining minutes |
| `ShowWarning` | 10 / 5 / 1 min warnings |
| `LockForGrace` | Time is zero; show lock with "Tambah waktu"; grace seconds |
| `SessionEnded` | Force logout / close apps; reason |
| `ShowQris` | `purchaseId`, `qrString`, `amount`, `expiresAt` |
| `ShowCashCode` | `purchaseId`, 4-digit code, `amount`, `expiresAt` |
| `PurchaseCompleted` / `PurchaseFailed` | Close dialog, update balance |
| `ExecuteCommand` | `commandId`, `type` (Shutdown, Restart, Lock, Logoff, KillProcess), args |
| `UpdateBlocklist` | Full list of blocked process names |
| `BatchExpired` | A batch expired during the session: minutes lost, new remaining minutes |
| `UpdateLockScreenConfig` | PC number/class/rate text, promo banner, packages for this class (name, hours, price, validity text, memberOnly, allowedForRegistration), `memberFeatureEnabled` |
 
### 8.3 Service ↔ UI (named pipe)
- Pipe `\\.\pipe\warnet-agent`, ACL: SYSTEM + the "Pelanggan" user only.
- Newline-delimited JSON; same `Contracts` records reused.
- UI sends form submissions; service forwards to server and pushes server events back to UI.
---
 
## 9. Session & Time Engine (server)
 
### 9.1 Rules
- **Unit:** integer minutes. Balances stored as `MinutesBalance` (int).
- **Authority:** server only (TD-06). Agent displays what the server sends.
- **Ticker:** `SessionTicker` (`PeriodicTimer`, 1 s resolution) tracks each active session's `LastChargedAt`. Every full 60 s of *online* time deducts 1 minute from the owner's active batch of the PC's class with the **earliest `ExpiresAt`** (ties → earliest `PurchasedAt`), inside a DB transaction.
- **Heartbeat:** `HeartbeatMonitor` marks a PC **offline** when no heartbeat for 15 s → session state `PausedOffline`, no deduction. On reconnect within the configurable window (default 10 min) → resume; beyond window → end session, remaining hours stay in their batches (operator-started guest sessions end with no remainder per PRD).
- **Warnings:** emitted when remaining minutes cross 10, 5, 1.
- **Grace:** at 0 → `LockForGrace` (default 120 s). Purchase within grace → resume. Else → `SessionEnded` + `KillUserApps`.
- **One active session per member** (DB unique filtered index on active sessions by member).
- **Time source:** all logic uses injected `TimeProvider`; stored in **UTC**, displayed in **Asia/Jakarta**.
### 9.2 Expiry job
- `ExpiresAt` is computed **once**, at batch creation, by a pure function in Core: `PackageValidity.ExpiresAt(package, purchasedAt, endOfBusinessDay)`:
  - `EndOfDay` → today's end of business day (Asia/Jakarta) — 1 h packages.
  - `Hours` → `purchasedAt + ValidityHours` — 5 h = 24, 10 h = 48, 100 h = 720.
  - Pindahan → `originalPurchaseDate + ValidityHours` unless admin overrides.
  - Compensation (operator add time) → same `ExpiresAt` as the owner's latest active batch of that class; if none → end of business day.
- `ExpiryJob` runs **every 1 min** (cheap query on indexed `ExpiresAt`): batches with `ExpiresAt ≤ now` and `MinutesBalance > 0` → balance set to 0, `BatchExpired` audit + stats event (not income). If the owner is in a session, push `BatchExpired` to the agent; if no minutes remain → normal grace flow (§9.1).
- New purchases **never** change `ExpiresAt` of existing batches.
- `GuestTicket.ValidUntil` = max `ExpiresAt` of its batches (updated on each purchase); login refused after that.
### 9.3 Session state machine
 
```
Idle ──login──▶ Active ──0 min──▶ Grace ──timeout──▶ Ended
                  │  ▲              │
                  │  └──purchase────┘
                  ├──heartbeat lost──▶ PausedOffline ──reconnect──▶ Active
                  │                          └──window passed──▶ Ended
                  └──logout / operator──▶ Ended
```
 
### 9.4 Ledger immutability (TD-11, application-level)
- `LedgerEntry` and `AuditLog` entities have **no public setters** after construction.
- Repository exposes only `Add` and `Void(entryId, reason, operatorId)` (void = new entry referencing the original).
- An EF Core **`SaveChangesInterceptor`** throws if any `LedgerEntry`/`AuditLog` is in state `Modified` or `Deleted`.
- Unit tests assert the interceptor blocks updates and deletes.
- Money is stored as **`long` rupiah** (no decimals, no floating point).
### 9.5 Cash movements (TD-19)
- `CashMovement` follows the same immutability rules as `LedgerEntry`: no public setters, covered by the same `SaveChangesInterceptor`. The only allowed change is the one-time void (sets `VoidedAt`, `VoidReason`, `VoidWitnessOperatorId`) through `CashMovementService.Void(...)`, which the interceptor whitelists for those three columns only when they were previously null.
- `Type`: `Withdraw` or `TopUp`. `Amount` > 0 (`long` rupiah). Withdraw amount ≤ current expected cash of the open shift.
- `ReasonCode`: `SetorOwner`, `SetorBank`, `UangKembalian`, `Lainnya` (`Note` required for `Lainnya`).
- Expected cash (in `Warnet.Core`, pure function): `OpeningCash + Σ cash LedgerEntry (non-voided) + Σ TopUp (non-voided) − Σ Withdraw (non-voided)`.
- On shift close, `Shift.CashWithdrawnTotal` and `Shift.CashTopUpTotal` are snapshotted.
- Cash movements are **excluded** from income reports and F&B gross profit; Excel export adds a "Pergerakan Kas" sheet.
### 9.6 Packages & seed data (TD-21)
- `Package` fields: `ClassId`, `Name`, `Hours`, `Price` (`long`), `ValidityMode` (`EndOfDay` / `Hours`), `ValidityHours`, `MemberOnly`, `AllowedForRegistration`, `Active`, `SortOrder`.
- Seed on first run (only if the table is empty):

| Class (rate) | 1 h | 5 h | 10 h | 100 h |
|---|---|---|---|---|
| Regular (8.000) | 8.000 | 35.000 | 65.000 | 600.000 |
| Premium (10.000) | 10.000 | 45.000 | 85.000 | 800.000 |
| VIP (14.000) | 14.000 | 65.000 | 125.000 | 1.200.000 |

  Validity: 1 h `EndOfDay`; 5 h `Hours=24`; 10 h `Hours=48`; 100 h `Hours=720`, `MemberOnly=true`. `AllowedForRegistration`: 10 h and 100 h.
- `PurchaseService` checks: package active; class matches PC (lock screen) or chosen class (operator); `MemberOnly` → buyer must be a member (operator flow can create the member in the same transaction); `newMember` → package must be `AllowedForRegistration`; member feature off → reject member flows.
- Price is taken from the `Package` row **at purchase time** and copied into `Payment`/`LedgerEntry` (later price edits don't change history). No discounts on packages (PK-6).
- Setting `MemberFeatureEnabled`: switching off is refused while any member has a batch with `MinutesBalance > 0`.

### 9.7 Starting data (TD-22)
- **Carried-over packages:** `StartingDataService.AddPindahan(dto, ownerPin)` → verifies owner PIN → creates `Member` (temporary password: random 6 digits, `MustChangePassword = true`) + `HourBatch(Source = Pindahan, LedgerEntryId = null)` + `AuditLog`. Rejects if computed `ExpiresAt ≤ now`.
- Pindahan batches follow the same immutability as `CashMovement`: no edit; one-time void (`VoidedAt`, `VoidReason`) whitelisted in the interceptor; void sets balance to 0.
- **Excel import** (`ClosedXML`): template columns `nama, username, no_hp, kelas, paket, sisa_jam, tanggal_beli`. Parse → validate every row in memory (class exists, package exists, `sisa_jam` format `H:MM` or decimal and ≤ package hours, date `dd/MM/yyyy`, not expired, username unique in file and DB) → return preview DTO. Commit (after owner PIN) writes only OK rows in **one DB transaction**, creates an `ImportBatch` row, and returns a printable list of usernames + temporary passwords (shown once, never stored plain).
- **Old income:** `HistoricalIncome(Month "yyyy-MM", Source Billing|Fnb|Other, Amount long, Note)`. Upsert per (Month, Source), owner PIN, audit log stores old → new value. Month must be ≤ go-live month (`Setting go_live_date`).
- Reports: daily/shift/operator queries read only `LedgerEntry`. Monthly report and trend union `LedgerEntry` monthly sums with `HistoricalIncome` rows flagged `IsHistorical = true`. Hours report adds "Pindahan" (sum of `minutes_initial` of pindahan batches).
---
 
## 10. Data Storage
 
| Item | Value |
|---|---|
| Engine | SQLite via EF Core, **WAL** journal mode |
| File | `C:\ProgramData\Warnet\warnet.db` |
| Schema changes | EF Core migrations; applied automatically at startup after a pre-migration backup |
| Entities | As listed in PRD §10 (`PcClass`, `Pc`, `Package`, `Member`, `HourBatch`, `GuestTicket`, `Session`, `Payment`, `PendingOrder`, `LedgerEntry`, `Product`, `StockMovement`, `FnbOrder`, `FnbOrderItem`, `WaitingEntry`, `Operator`, `Shift`, `AuditLog`, `Setting`, `CashMovement`, `HistoricalIncome`, `ImportBatch`) + `PairingRequest`, `BlockedApp` |
| Indexes | `HourBatch (OwnerType, OwnerId, ClassId, ExpiresAt)` for deduction; `HourBatch (ExpiresAt) WHERE MinutesBalance > 0` for the expiry job; `HistoricalIncome (Month, Source)` unique |
| Concurrency | `HourBatch` balance updates use a row version column; conflicts retried |
| Product photos | Files in `C:\ProgramData\Warnet\media\products\`, DB stores relative path; resized to max 512 px on upload |
 
### 10.1 Backup (TD-12)
- `BackupJob` runs on **every shift close** and **daily at 04:00**.
- Method: `VACUUM INTO '<backupDir>\warnet-YYYYMMDD-HHmm.db'` (consistent online copy).
- `backupDir` configurable; default on a **different drive** than the DB (e.g., `E:\WarnetBackup`). Media folder copied alongside.
- Retention: delete backups older than **30 days**.
- Operator UI: "Backup sekarang" button + last-backup status; warning banner if last backup > 26 h old.
- Restore: documented manual procedure (stop app → replace DB file → start).
---
 
## 11. Payments — Midtrans (TD-07)
 
### 11.1 Configuration keys
 
| Key | Dev storage | Installed storage |
|---|---|---|
| `Midtrans:ServerKey` | user-secrets | DPAPI-encrypted `secrets.dat` |
| `Midtrans:ClientKey` | user-secrets | DPAPI-encrypted |
| `Midtrans:SignatureSecretKey` | user-secrets | DPAPI-encrypted |
| `Midtrans:IsProduction` | `appsettings.Development.json` (`false`) | config |
| `Midtrans:QrisExpiryMinutes` | `10` | config |
 
> The developer already holds the sandbox **Server Key, Client Key, and Signature Secret Key**. They must only be entered via `dotnet user-secrets set` — never in any tracked file.
 
### 11.2 Flow
1. `PaymentService.CreateQris(purchase)` → creates `Payment` (status `Pending`, unique `order_id` = `WRN-{yyyyMMdd}-{paymentId}`).
2. `POST {base}/v2/charge` with Basic auth (`ServerKey:`), body `payment_type: "qris"`, `transaction_details { order_id, gross_amount }`, custom expiry.
3. Response `qr_string` → sent to agent/operator UI → rendered locally with **QRCoder**.
4. `PaymentPoller` polls `GET {base}/v2/{order_id}/status` every **3 s** while pending (max until expiry + 1 min).
5. Status mapping: `settlement` → **Paid** (fulfil + ledger entry); `pending` → keep polling; `expire` / `cancel` / `deny` / `failure` → **Failed** (log, no income).
6. Verify the response `signature_key` per current Midtrans documentation before marking Paid.
7. Fulfilment is **idempotent**: a payment can transition to Paid once; duplicate polls are ignored.
8. If internet is down: QRIS buttons are disabled with message "QRIS tidak tersedia, bayar tunai di operator".
### 11.3 Sandbox testing
Paste the QR image URL / QR into the Midtrans **QRIS sandbox simulator** and pay; poller detects `settlement`.
 
### 11.4 Cash pending orders
- `PendingOrder` with unique 4-digit code among active orders; default expiry 15 min.
- Operator "Terima" → `Payment(method=cash, status=Paid)` + ledger entry with operator + shift.
---
 
## 12. Printing (TD-13)
 
```csharp
public interface ITicketPrinter
{
    Task PrintAsync(TicketDocument doc, CancellationToken ct);
    Task PrintTestPageAsync(CancellationToken ct);
}
```
 
| Implementation | Mechanism |
|---|---|
| `UsbPrinter` | ESC/POS bytes sent **raw** to a Windows printer queue (winspool `OpenPrinter` / `StartDocPrinter` / `WritePrinter`) |
| `NetworkPrinter` | ESC/POS bytes over **TCP port 9100** to configured IP |
| `PreviewPrinter` | Renders the same layout as an image in a dialog (dev + fallback) |
 
- `EscPosBuilder` produces bytes from a `TicketDocument` model.
- Line width: **58 mm = 32 chars**, **80 mm = 48 chars** (Font A); configurable.
- Ticket includes a QR of the ticket code (optional, ESC/POS `GS ( k`).
- Settings page: printer type, queue name / IP, paper width, "Print test page".
---
 
## 13. Client Agent Details
 
| Feature | Implementation |
|---|---|
| Lock screen | WPF window: `WindowStyle=None`, `Topmost=True`, maximized on all monitors, re-asserts focus every 500 ms while locked |
| Key blocking (while locked) | Low-level keyboard hook (`SetWindowsHookEx WH_KEYBOARD_LL`) blocks Win key, Alt+Tab, Alt+F4, Ctrl+Esc. Ctrl+Alt+Del cannot be hooked → handled by Group Policy |
| Countdown overlay | Small always-on-top, click-through window during sessions; "Tambah waktu" button |
| Active apps | Service enumerates processes in the user session with a visible main window |
| App blocklist | Service checks every 2 s; kills matching process names; reports kill events |
| Shutdown / restart / log off | Service executes via `shutdown.exe /s /t 5`, `/r`, or `ExitWindowsEx` equivalent |
| Kill user apps on session end | Service terminates all user-session processes except an allowlist (explorer, agent UI, system) |
 
### 13.1 Windows hardening (applied by `agent.iss` scripts)
 
| Setting | How |
|---|---|
| Account "Pelanggan" | Standard (non-admin) local user |
| Auto-login | Sysinternals **Autologon** (stores password encrypted) |
| Disable Task Manager | `HKCU\...\Policies\System\DisableTaskMgr = 1` (for Pelanggan) |
| Disable Control Panel / Settings | `NoControlPanel = 1` |
| Ctrl+Alt+Del screen | Hide Lock, Change password, Switch user, Task Manager options |
| Disable registry tools / cmd | `DisableRegistryTools = 1`, `DisableCMD = 1` |
| Service recovery | `sc failure` → restart on 1st/2nd/subsequent failures |
| Admin escape hatch | Local admin account kept with a strong password for maintenance |
 
> Settings are applied via registry for the specific user hive so they also work on editions without `gpedit.msc`; Enterprise Evaluation is still used for the demo VM.
 
---
 
## 14. Operator App Details
 
- **Shell:** WPF window hosting `BlazorWebView`; tray icon (minimize/exit behaviour per §3.2).
- **Pages (MudBlazor):** Dashboard PC (grid of PC cards with live status), Penjualan (packages + tickets), POS F&B (photo grid), Stok, Antrean, Member, Transaksi, Tutup Shift, Laporan, Data Awal (Pindahan Paket, Pemasukan Lama), Pengaturan (PC, kelas, paket, member & waktu, printer, banner, operator, backup, PIN owner). Member page is hidden when the member feature is off. "Tarik / Tambah Kas" dialog opens from Transaksi and Tutup Shift.
- **Real-time UI updates:** in-process event bus (`IObservable`/`Channel`) from server services to Blazor components → `StateHasChanged`.
- **Second screen:** Antrean page can open in a separate borderless WPF window for a TV/monitor.
- **Formatting:** culture `id-ID`, currency `Rp65.000`, timezone Asia/Jakarta.
---
 
## 15. Logging & Diagnostics
 
- Serilog rolling files: `C:\ProgramData\Warnet\logs\{operator|agent-service|agent-ui}-.log`, keep **14 days**.
- Never log passwords, PINs, tokens, or Midtrans keys.
- Operator app: "Tentang/Diagnostik" page shows version, DB path, last backup, connected PCs, internet/Midtrans reachability.
---
 
## 16. Testing Strategy (TD-17)
 
| Layer | Tooling | Must cover |
|---|---|---|
| Unit — `Warnet.Core` | xUnit + `FakeTimeProvider` | per-minute deduction; validity per package (1 h end of day, 5 h +24 h, 10 h +48 h, 100 h +720 h); new purchase does **not** extend older batches; deduction uses soonest-expiring batch first; batch expiring mid-session; registration only with 10 h/100 h; 100 h rejected for guest tickets; ticket valid until last batch; pindahan expiry from original date + rejected when already expired; pindahan creates no ledger entry; old income excluded from shift/daily totals but included in monthly; operator-started guest no remainder; void creates counter entry; shift cash difference; expected cash with Tarik/Tambah Kas (voided excluded); withdraw > expected cash rejected; failed-PIN counter ≥ 5 raises warning |
| Unit — Infrastructure | xUnit + SQLite in-memory | ledger interceptor blocks update/delete (incl. `CashMovement` and pindahan `HourBatch`, except one-time void); Excel import preview flags bad rows and commits only OK rows in one transaction; seed data loads C3NeT packages once; owner PIN hashed, never stored plain; Midtrans status mapping; idempotent fulfilment; ESC/POS width formatting |
| Integration | `WebApplicationFactory` + SignalR client | pairing flow; heartbeat → offline after 15 s; session tick messages |
| Dev simulation | `Warnet.FakeAgent` (`--count 10 --server http://localhost:5000`) | dashboard with many PCs; commands round-trip |
| Manual | `docs/demo-checklist.md` on the VM | PRD demo scenarios 1–8 |
 
**CI (`.github/workflows/ci.yml`):** on push/PR → `windows-latest` → `dotnet restore`, `dotnet build -c Release`, `dotnet test`. No secrets required; Midtrans calls are mocked in tests.
 
---
 
## 17. Security Checklist
 
- [ ] `.gitignore` excludes `appsettings.*.local.json`, `secrets.dat`, `*.db`, `bin/`, `obj/`, `publish/`.
- [ ] Midtrans keys only via user-secrets / DPAPI.
- [ ] Optional: enable GitHub **secret scanning push protection** on the repo.
- [ ] Agent tokens stored hashed on server, DPAPI-encrypted on agent.
- [ ] Passwords and PINs hashed (incl. owner PIN); login rate limiting.
- [ ] Failed owner PIN attempts audited (no lockout by design).
- [ ] Firewall rule limited to Private profile.
- [ ] Named pipe ACL restricted to SYSTEM + Pelanggan.
---
 
## 18. Packaging & Installation (TD-15)
 
| Installer | Contents | Actions |
|---|---|---|
| `WarnetOperatorSetup.exe` | `Warnet.Operator` published **self-contained win-x64** | Install to `C:\Program Files\Warnet`; create `C:\ProgramData\Warnet`; firewall rule TCP 5000; auto-start entry; first-run wizard (operator account, Midtrans keys → DPAPI, backup folder) |
| `WarnetAgentSetup.exe` | `Warnet.Agent.Service` + `Warnet.Agent.UI` self-contained | Ask server IP; register + start service; create "Pelanggan" user; configure Autologon; apply hardening; reboot |
 
- Uninstaller reverts hardening and removes the service.
- Versioning: SemVer; agent reports version in heartbeat; operator dashboard flags mismatched agents.
---
 
## 19. Development Environment
 
| Item | Status |
|---|---|
| GitHub account | ✅ |
| .NET 10 SDK 10.0.115 | ✅ |
| Git for Windows | ✅ |
| VS Code + C# Dev Kit | ✅ |
| DB Browser for SQLite | ✅ |
| Midtrans sandbox keys (Server, Client, Signature Secret) | ✅ |
| VirtualBox 7 | ⏳ before M3 |
| Windows 11 Enterprise Evaluation ISO (~6 GB) | ⏳ before M3 — download to **drive B**, delete after VM install |
| 58 mm USB thermal printer | ⏳ around week 6 / M9 |
| UPS | ⏳ at warnet installation |
| Inno Setup | ⏳ before M3 (first installer = agent) |
 
Storage plan: project at `E:\warnet-billing`, NuGet cache `NUGET_PACKAGES=E:\nuget`, VM on `E:\VM`, backups during dev on `B:\WarnetBackup`.
 
---
 
## 20. Milestones (≈20 h/week → ≈12.5–14.5 weeks)
 
| # | Milestone | Done when | Est. |
|---|---|---|---|
| M0 | Repo, solution skeleton, `.gitignore`, README (All rights reserved), CI green | CI passes on GitHub | 0.5 wk |
| M1 | `Warnet.Core` domain (incl. hour batches & package validity) + unit tests | All §16 Core tests pass | 1.5 wk |
| M2 | Operator shell + embedded server + EF Core + login + PC dashboard + FakeAgent + pairing | 10 fake PCs live on dashboard | 2 wk |
| M3 | Agent Service + UI + pipe + lock screen + hardening script + agent installer; VM created | VM boots locked and pairs | 2.5 wk |
| M4 | Sessions: tickets, members, cash at operator, cash pending code, time engine | Demo scenario 1 | 1.5 wk |
| M5 | Midtrans QRIS sandbox (lock screen + operator) | Demo scenario 2 | 1 wk |
| M6 | Remote control, blocklist, warnings, grace, offline lock | Demo scenarios 3 & 4 | 1 wk |
| M7 | F&B POS, products with photos, stock | Demo scenario 6 | 1 wk |
| M8 | Ledger views, void, Tarik/Tambah Kas + owner PIN, shift close, reports, Excel export, backup | Demo scenario 7 | 1 wk |
| M8b | Starting data: pindahan (manual + Excel import), old monthly income, monthly report with "Data lama" | Demo scenario 8 | 0.5 wk |
| M9 | Waiting list, physical printer, operator installer, demo rehearsal | Demo scenario 5; full run-through < 15 min | 1 wk |
 
Riskiest work (agent, M3) is scheduled early so problems surface before features pile up.
 
---
 
## 21. Risks & Mitigations
 
| Risk | Impact | Mitigation |
|---|---|---|
| Session 0 / `CreateProcessAsUser` complexity | M3 slips | Spike in week 1 of M3; fallback to scheduled-task launcher if blocked > 3 days |
| Operator app closed or crashes → all PCs lock | Business stops | Tray-only close, password exit, auto-start, watchdog, UPS |
| Customer escapes lock screen | Free playtime | Hardening checklist, keyboard hook, focus re-assert, manual pen-test on VM |
| Secret committed to public repo | Key abuse | user-secrets, `.gitignore`, push protection; rotate key immediately if leaked |
| Disk E space (VM + ISO) | Can't create VM | ISO on drive B, dynamic VM disk, delete ISO after install |
| Windows eval expires (90 d) | Demo VM stops | Create VM ≤ 3 weeks before demo |
| SQLite file corruption / disk failure | Financial data loss | WAL, backups to another drive, pre-migration backup |
| Midtrans API changes (e.g., new key types) | QRIS fails | Thin client, sandbox smoke test before demo, follow current docs |
 
---
 
## 22. Open Technical Items
 
| # | Item | Owner / when |
|---|---|---|
| 1 | Exact printer model → confirm ESC/POS compatibility & char width | At purchase (M9) |
| 2 | HTTPS on LAN with self-signed cert | Phase 2 |
| 3 | Migration path SQLite → PostgreSQL | When project goes real |
| 4 | Code signing for installers (avoid SmartScreen warnings) | Phase 2 |
| 5 | 1 h package validity (assumed end of business day) and real end-of-day time if the warnet is open 24 h | Ask owner at demo |
 