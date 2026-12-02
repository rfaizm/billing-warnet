# PRD — Internet Café (Warnet) Billing System
 
| | |
|---|---|
| **Document status** | Draft v1.2 — all design-interview decisions confirmed; no open questions left for the pilot |
| **Date** | 2026-11-30 |
| **Product stage** | Pilot prototype, demoed to a warnet owner; becomes a real project if the owner agrees |
| **Primary language of UI** | Bahasa Indonesia (UI copy), English (code & docs) |
 
---
 
## 1. Background & Problem
 
Conventional warnets in Indonesia still depend on an operator for every billing action:
 
1. The customer walks to the counter and chooses a package (number of hours).
2. The operator either:
   - **(a)** prints a ticket containing price, username and password, valid for 1 day, which the customer uses to log in at a PC, or
   - **(b)** starts billing on the customer's PC directly from the operator PC.
Problems:
- Customers queue at the counter just to start or extend playtime.
- Payment is cash-only or manual QRIS (static), which is hard to reconcile.
- Remaining time cannot be kept by loyal customers across visits in a structured way.
- Food & beverage (F&B) sales, stock, and cash are tracked loosely or on paper.
- The owner has weak visibility into who handled which money.
## 2. Product Vision
 
A self-service billing system where customers top up playtime themselves via **dynamic QRIS on the PC lock screen**, members keep their hour balance, operators keep full control over every PC, and **every rupiah of income is recorded**.
 
## 3. Goals & Non-Goals
 
### 3.1 Goals (Pilot)
- G1. Customers (members) can buy hours and unlock a PC without going to the counter.
- G2. Members keep unused hours, per PC class, with configurable expiry.
- G3. Guests keep today's ticket workflow (printed ticket with code + PIN).
- G4. Operators can monitor and remotely control every customer PC.
- G5. F&B sales with photo menu, stock tracking, and cost price.
- G6. Every income transaction is recorded immutably and reconcilable per shift.
- G7. The system keeps working on the LAN without internet (except QRIS).
### 3.2 Non-Goals (Pilot)
- Cloud dashboard / owner mobile app.
- Real-money QRIS (pilot uses payment gateway **sandbox**).
- Customer-facing Android app (top up from home, remote waiting list).
- Expense tracking (only demoed as an offer to the owner).
- Recipe / raw-material stock deduction.
- Pop-up message from operator to PC.
- Multi-branch support.
## 4. Users & Roles
 
| Role | Description | Pilot permissions |
|---|---|---|
| **Operator** | Staff at the counter. Each operator has a **personal login** (e.g., Budi – morning shift, Andi – night shift). **Confirmed for the pilot.** | Full access (equivalent to admin) for now. All actions are logged under the operator's name. |
| **Member** | Registered customer with a username/password and hour wallets. | Log in at PCs, buy hours from lock screen, keep balance. |
| **Guest** | Walk-in customer without an account. | Use printed ticket (code + PIN) valid until end of day; can extend hours from the PC. |
| **Owner** | Business owner. | In the pilot, uses an Operator account. |
 
> **Decision:** personal operator logins are the pilot default (the developer will present the reasoning during the demo). A shared-account mode may be added later if the owner insists. Role separation (Operator vs Admin) must be structurally ready for a later phase.
 
## 5. Glossary
 
| Term | Meaning |
|---|---|
| **PC class** | Pricing tier of a PC, e.g., Reguler, VIP. |
| **Hour wallet** | A member's hour balance for **one** PC class. |
| **Package** | A sellable bundle of hours for a PC class at a price (e.g., 10 h Reguler = Rp45.000). |
| **Session** | Period a PC is in use by a member or guest. |
| **Ticket** | Guest credential: 6-digit code + 4-digit PIN. |
| **Pending order** | A cash purchase started from a PC, waiting for operator confirmation. |
| **Shift** | Working period of one operator, closed with a cash count. |
| **Void** | Cancelling a transaction while keeping the original record. |
 
---
 
## 6. System Architecture
 
### 6.1 Overview
 
```
                    INTERNET
                       │
              ┌────────┴────────┐
              │ Payment Gateway │  (Midtrans — sandbox in pilot)
              │   Dynamic QRIS  │
              └────────┬────────┘
                       │ HTTPS API (create QRIS, poll status)
═══════════════════════╪═════════════ WARNET LAN ═════════
                       │
        ┌──────────────┴──────────────┐
        │        OPERATOR PC          │
        │  Backend (Windows Service)  │  ASP.NET Core + SQLite
        │  Operator App (desktop)     │  Blazor in WPF BlazorWebView
        └──────────────┬──────────────┘
                       │ LAN (HTTP + real-time channel, e.g. SignalR)
          ┌────────────┼────────────┐
     ┌────┴────┐  ┌────┴────┐  ┌────┴────┐
     │ PC #1   │  │ PC #2   │  │ PC #n   │
     │ Agent   │  │ Agent   │  │ Agent   │  Windows Service + WPF lock screen
     └─────────┘  └─────────┘  └─────────┘
```
 
### 6.2 Components
 
| # | Component | Type | Runs on | Responsibility |
|---|---|---|---|---|
| 1 | **Backend** | Headless service | Operator PC | Single source of truth: database, wallet & expiry rules, sessions, finance ledger, QRIS gateway calls, commands to agents. |
| 2 | **Operator App** | Desktop frontend | Operator PC | PC dashboard, remote control, package sales, ticket printing, F&B POS, stock, waiting list, shift close, reports. |
| 3 | **Client Agent** | Windows Service + full-screen UI | Every customer PC | Lock screen, login, countdown, warnings, executing remote commands (shutdown, app block, etc.), reporting active apps. |
| 4 | **Payment Gateway** | External (Midtrans) | Internet | Generates dynamic QRIS and reports payment status. |
| 5 | **Ticket Printer** | Hardware | Operator PC (USB) or LAN | Prints guest tickets and receipts. |
 
### 6.3 Key architectural rules
- **No custom OS.** Standard Windows 10/11 plus the agent and Windows policies.
- **No rented server** in the pilot. The backend runs locally on the operator PC.
- **QRIS status via polling** (e.g., every 3 s while a QR is displayed). No webhook, no public IP required.
- **Gateway API keys live only on the backend.** Never on customer PCs.
- **Agent connection loss → PC locks** until the backend is reachable again (see §8.6). Consequence: operator PC is a single point of failure → **UPS on operator PC is required**.
---
 
## 7. Configurable Settings (Admin)
 
| Setting | Default | Notes |
|---|---|---|
| PC classes & hourly rates | Reguler, VIP | Add/edit/remove classes |
| Packages per class | — | Hours + price |
| Minimum hours to register as member | 10 h | Must be bought in **one transaction** |
| Minimum top-up for existing members | 3 h | Configurable |
| Member wallet expiry | 30 days | Counted per wallet from its last top-up |
| Guest ticket validity | Until end of business day | |
| Time-out warnings | 10, 5, 1 min | |
| Grace period after time runs out | 2 min | Apps stay open while locked; extend to resume |
| Lock-screen promo banner | — | Image/text managed by admin |
| Operator accounts mode | Personal logins | Shared account possible in a later phase |
| Ticket printer | — | Connection (USB / LAN IP), paper width (58 mm / 80 mm) |
| Low-stock threshold | Per product | |
 
---
 
## 8. Functional Requirements
 
### 8.1 Member Accounts & Hour Wallets
 
- **FR-M1.** A member account has a username, password, and **one hour wallet per PC class**.
- **FR-M2.** Hours in a wallet can only be used on PCs of that class. **No conversion** between classes.
- **FR-M3.** Registration requires buying at least the configured minimum (default 10 h) **in one transaction**.
- **FR-M4.** Subsequent top-ups must meet the configured minimum top-up (default 3 h).
- **FR-M5. Expiry:** each wallet expires **N days (default 30) after its last top-up**. Any top-up to that wallet resets its expiry date. Top-ups to one wallet do **not** renew other wallets.
- **FR-M6.** Expired hours are set to zero and recorded as an expiry event (not as income).
- **FR-M7.** One member can have **only one active session** at a time.
- **FR-M8.** Hours are deducted **per minute** of active session time, with no rounding up to full hours (applies to guests too).
- **FR-M9.** A member can log out at any time; remaining hours stay in the wallet.
- **FR-M10.** The member sees remaining hours and wallet expiry date on the PC.
### 8.2 Guest Sessions
 
**Two ways to start a guest session, both at the operator:**
 
| Mode | How | After logout |
|---|---|---|
| **Printed ticket** (default) | Guest pays at operator (cash or QRIS shown on operator screen) → ticket printed | Can log in again with code + PIN until end of day; remaining hours kept until then |
| **Operator-started** (printer broken) | Operator starts session directly on a PC | Session ends; **no remaining hours kept** |
 
- **FR-G1.** Guests **cannot start** a session from the PC lock screen. A guest session starts only via a printed ticket or by the operator setting it directly from the operator PC.
- **FR-G2. Ticket content:** 6-digit code, 4-digit PIN, PC class, duration, price, "valid until [time] today", operator name, warnet name.
- **FR-G3.** A logged-in guest **can extend hours from the PC** (QRIS or pay-cash pending order). Validity stays the same (end of day).
- **FR-G4.** An operator-started guest session can also be extended from the PC while still logged in.
- **FR-G5.** Unused guest hours at expiry are recorded as an expiry event.
- **FR-G6.** Ticket can be reprinted by an operator (logged).
- **FR-G7. Printer support:** the model is not yet known, so the system must support **both** common thermal paper widths (**58 mm and 80 mm**) and **both** connections (**USB** and **LAN/network**), using the standard **ESC/POS** command set. Ticket layout adapts to the configured paper width. A "Print test page" button is available in settings.
### 8.3 Payments
 
#### 8.3.1 Dynamic QRIS
- **FR-P1.** QRIS is generated per transaction with the exact amount.
- **FR-P2.** Displayed on: PC lock screen (members, guest extension) and operator app (guest tickets, F&B, manual sales).
- **FR-P3.** Backend polls the gateway for payment status; on "paid" the purchase is fulfilled automatically.
- **FR-P4.** QR expires after a configurable time (e.g., 10 min); expired/cancelled QRIS is logged, no income recorded.
- **FR-P5.** Pilot uses **Midtrans sandbox**; real project uses a Midtrans merchant account **in the owner's name** (money goes directly to the owner).
#### 8.3.2 Cash
Two cash flows, both available:
 
1. **At the operator** — operator selects package/product → receives cash → confirms → ticket printed / hours added / order completed.
2. **Pay-cash from the PC (pending order)**
   1. Customer chooses a package on the lock screen → taps **"Bayar Tunai"**.
   2. PC shows a **4-digit order code**; the order appears as *pending* in the operator app.
   3. Customer pays cash at the counter and mentions the code.
   4. Operator taps **"Terima"** → hours added, PC unlocks/extends.
   5. Pending orders expire after a configurable time if not confirmed.
- **FR-P6.** Every cash receipt is recorded under the **operator who confirmed it** and the current shift.
### 8.4 PC Lock Screen (Client Agent UI)
 
When a PC is free, the lock screen shows:
1. PC number, class, and rate (e.g., "PC 07 · Reguler · Rp5.000/jam")
2. **Member login** (username + password)
3. **Ticket login** (code + PIN)
4. **Buy package** (members only) → QRIS or "Bayar Tunai"
5. **Register as member** (minimum hours, pay immediately via QRIS or cash pending order)
6. Promo banner (admin-managed)
During a session, a small overlay/tray shows remaining time and an **"Add time"** button.
 
### 8.5 Session Lifecycle & Time-out
 
- **FR-S1.** Warnings at 10, 5 and 1 minute(s) remaining.
- **FR-S2.** At zero: PC **locks** but applications stay open for the grace period (default 2 min). Lock screen offers "Add time" (QRIS / cash). If extended within grace → resume; otherwise → force logout and close apps.
- **FR-S3.** Session events (start, extend, pause, move, end) are logged with timestamps and PC number.
### 8.6 Connection Loss
 
- **FR-C1.** If the agent loses connection to the backend, the PC **locks** and shows "Menghubungkan ke server…".
- **FR-C2.** Session time is **not deducted** while locked due to connection loss.
- **FR-C3.** On reconnect, the session resumes for the same user without re-login (if within a configurable window).
### 8.7 Operator Remote Control
 
| # | Capability | Pilot |
|---|---|---|
| 1 | Live status of all PCs: free / in use / locked / offline, user name, remaining time | ✅ |
| 2 | See active applications/games on each PC | ✅ |
| 3 | Shutdown, restart, lock, force logout | ✅ |
| 4 | Pop-up message to PC | ❌ (excluded) |
| 5 | Add / subtract session time (reason required) | ✅ |
| 6 | Move session to another PC (e.g., PC broken) | ✅ |
| 7 | Screenshot of PC screen | ❌ (excluded — not needed) |
| 8 | Application blocklist | ✅ |
 
- **FR-R1.** All remote actions are logged (operator, PC, action, time, reason where applicable).
- **FR-R2.** Adding time without payment (compensation) is recorded as a **Rp0 income entry with reason** (see §8.10).
### 8.8 Waiting List
 
- **FR-W1.** Operator adds entries manually: name, phone (optional), PC class, source (walk-in / WhatsApp).
- **FR-W2.** Separate queue per PC class.
- **FR-W3.** When a PC of that class becomes free, the first person in queue is highlighted and the PC is **held** for a configurable time (default 5 min).
- **FR-W4.** If not claimed in time → next person; entry marked "missed".
- **FR-W5.** Queue view can be shown on a second monitor/TV at the counter.
- *Phase 2:* customer self-registration via QR scan from phone (served by the local backend over warnet WiFi, no internet needed) or Android app.
### 8.9 Food & Beverage (F&B)
 
- **FR-F1.** Orders are made **only via the operator POS** (not from customer PCs).
- **FR-F2.** POS shows a **photo menu** grouped by category; tap to add, quantity +/−.
- **FR-F3.** Payment **upfront**: dynamic QRIS or cash. No open bills.
- **FR-F4.** Order can be tagged with a PC number for delivery to seat.
- **FR-F5. Product management:** add, edit, deactivate products; name, photo, category, selling price, **cost price**.
- **FR-F6. Stock:** stock decreases automatically on sale; "Stock In" form (quantity, cost, date, operator); stock adjustment with reason; low-stock alert; out-of-stock products hidden/disabled in POS.
- **FR-F7.** Reports show F&B gross profit (selling price − cost price) per product and period.
### 8.10 Finance & Bookkeeping
 
**Core rule: every income event is recorded, and records are never deleted.**
 
- **FR-K1. Immutable ledger.** Transactions cannot be edited or deleted; mistakes are **voided** with a mandatory reason. The original and the void both remain visible.
- **FR-K2. Income sources are separated:**
  - Billing – QRIS
  - Billing – Cash
  - F&B – QRIS
  - F&B – Cash
- **FR-K3. Every entry stores:** timestamp, operator, shift, source, amount, payment method, gateway reference (QRIS), related PC/member/ticket/order.
- **FR-K4. Free hours** (compensation, promo) are recorded as Rp0 entries with reason and hours given.
- **FR-K5. Shift close:**
  1. Operator counts physical cash in the drawer and enters the amount.
  2. System compares with recorded cash for that shift.
  3. Difference (over/short) is stored under the operator's name.
  4. Shift report is generated; the next operator opens a new shift with an opening cash amount.
- **FR-K6. Reports:** daily, per shift, monthly; per income source; per operator; F&B gross profit; hours sold vs hours used vs hours expired. Export to Excel (.xlsx).
- **FR-K7.** Expense tracking is **out of scope** for the pilot; shown to the owner as a planned option.
### 8.11 Audit Log
- **FR-A1.** Every operator action (login, sale, void, remote command, time adjustment, settings change, stock change) is written to an append-only audit log.
---
 
## 9. Key User Flows
 
### 9.1 Guest — cash, printed ticket
1. Guest pays cash at operator; operator selects class + package.
2. Operator confirms → income recorded (Billing – Cash) → ticket printed.
3. Guest enters code + PIN on a PC of that class → session starts.
4. Guest may log out and log in again until end of day.
### 9.2 Member — register via QRIS on lock screen
1. Customer taps "Register as member" → fills username/password → chooses package ≥ minimum hours.
2. QRIS appears; customer pays via phone.
3. Backend detects "paid" → account + wallet created → income recorded (Billing – QRIS) → PC unlocks.
### 9.3 Member — buy hours, pay cash from PC
1. Member logs in → wallet empty → "Buy package" → "Bayar Tunai".
2. PC shows code `4821`; pending order appears on operator app.
3. Member pays at counter; operator taps "Terima" → hours added → PC unlocks.
### 9.4 Time runs out
1. Warnings at 10/5/1 min.
2. At 0 → PC locks, apps stay open for 2 min.
3. Customer taps "Add time" → pays → session resumes. Otherwise → force logout.
### 9.5 F&B order
1. Customer orders at counter; operator taps photo menu items.
2. Customer pays (QRIS on operator screen / cash).
3. Stock decreases; income recorded (F&B – QRIS / Cash); order tagged with PC number.
### 9.6 Shift close
1. Operator taps "Close shift" → enters counted cash.
2. System shows expected cash and difference → operator confirms.
3. Shift report saved and exportable.
---
 
## 10. Data Model (high level)
 
| Entity | Key fields |
|---|---|
| `PcClass` | id, name, hourly_rate |
| `Pc` | id, number, class_id, status, last_seen, ip |
| `Package` | id, class_id, hours, price, active |
| `Member` | id, username, password_hash, created_at, status |
| `HourWallet` | id, member_id, class_id, minutes_balance, last_topup_at, expires_at |
| `GuestTicket` | id, code, pin_hash, class_id, minutes_balance, valid_until, mode (ticket/operator) |
| `Session` | id, pc_id, member_id / ticket_id, started_at, ended_at, minutes_used, end_reason |
| `Payment` | id, method (qris/cash), amount, status, gateway_ref, created_at, paid_at |
| `PendingOrder` | id, code, pc_id, items, amount, status, expires_at |
| `LedgerEntry` | id, source, amount, payment_id, operator_id, shift_id, ref_type, ref_id, voided_by, void_reason |
| `Product` | id, name, photo, category, price, cost_price, stock, low_stock_threshold, active |
| `StockMovement` | id, product_id, qty, type (in/sale/adjust), cost, operator_id, reason |
| `FnbOrder` / `FnbOrderItem` | id, pc_id, items, total, payment_id |
| `WaitingEntry` | id, name, phone, class_id, source, status, held_pc_id, hold_until |
| `Operator` | id, name, username, password_hash, role |
| `Shift` | id, operator_id, opened_at, closed_at, opening_cash, counted_cash, expected_cash, difference |
| `AuditLog` | id, operator_id, action, target, payload, created_at |
| `Setting` | key, value |
 
---
 
## 11. Non-Functional Requirements
 
| Area | Requirement |
|---|---|
| **Offline operation** | All features except QRIS work with internet down (LAN only). |
| **Lock-screen hardening** | Agent runs as a Windows Service (auto-start, auto-restart); customers use a non-admin Windows account; Group Policy disables Task Manager, Control Panel and Ctrl+Alt+Del menu options; lock UI is full-screen and topmost. Compatible with Deep Freeze. |
| **Real-time** | PC status on dashboard updates within ~2 s. |
| **Reliability** | UPS on operator PC. Database backed up daily to a second disk. |
| **Security** | Passwords hashed; gateway keys only on backend; LAN API authenticated per agent; ledger append-only. |
| **Privacy** | No screen capture. Operators only see the list of active application names. |
| **Hardware** | Thermal ticket printer: 58 mm and 80 mm, USB and LAN, ESC/POS. |
| **Performance** | Target ≥ 30 PCs per operator PC in the pilot design. |
| **Localization** | UI in Bahasa Indonesia; currency IDR; timezone Asia/Jakarta. |
 
---
 
## 12. Technology Stack
 
| Layer | Choice |
|---|---|
| Runtime | **.NET 10 (LTS, supported until Nov 2028)** |
| Backend | ASP.NET Core Web API + SignalR, hosted as a Windows Service |
| Database | SQLite (pilot) → PostgreSQL (real project) |
| Operator App | Blazor UI inside a WPF desktop shell (BlazorWebView, uses WebView2) |
| Client Agent | C# Windows Service + WPF full-screen lock UI |
| Payment | Midtrans dynamic QRIS (sandbox for pilot) |
| Printing | ESC/POS over USB (Windows printer / raw) and TCP port 9100 (LAN) |
| Reports export | .xlsx generation library |
| Dev tools | .NET 10 SDK + VS Code + C# Dev Kit (**not** full Visual Studio, due to disk limits) |
 
---
 
## 13. Environments & Installation
 
### 13.1 Development (developer laptop)
- .NET 10 SDK, VS Code + C# Dev Kit.
- `NUGET_PACKAGES=E:\nuget` to keep the package cache off drive C.
- Project folder on `E:\warnet-billing`.
- Available storage: C 11.5 GB free, B 12 GB, E 30 GB. Estimated use: C ~2–3 GB, E ~21–29 GB.
### 13.2 Demo
| Role | Where |
|---|---|
| Operator PC (backend + operator app) | Developer laptop (host) |
| Customer PC (agent) | **1 Windows VM** (VirtualBox, on drive E) |
 
VM spec: 4 GB RAM, 2 vCPU, dynamic disk (~18–25 GB used), **bridged** network so it shares the LAN with the host. Backend port opened in Windows Firewall. VM Windows may run unactivated for demo.
 
**Host RAM: 16 GB (confirmed)** — enough for host + VM (4 GB allocated to the VM).
 
### 13.3 Production (warnet, later)
- Operator PC: single installer (backend service + operator app), ~150–250 MB, no SDK required.
- Customer PCs: single agent installer, ~80–150 MB; can be baked into the Deep Freeze image.
---
 
## 14. Demo Plan (for the owner, ~15 min)
 
| # | Scenario | Shows |
|---|---|---|
| 1 | Guest pays cash → ticket printed → logs in on VM | Replaces current workflow |
| 2 | Member registers with QRIS (sandbox) on VM lock screen | Self-service top-up |
| 3 | Operator monitors PC, sees active app, blocks an app, remote shutdown | Control |
| 4 | Time runs out → warning → lock → add time | Session lifecycle |
| 5 | Waiting list: operator adds name → PC frees → hold timer | Queue |
| 6 | F&B POS with photo menu → stock decreases | F&B |
| 7 | Shift close → income report per source → offer expense feature | Finance |
 
**Priority if time is short:** 1 → 3 → 2 → 7 → 4 → 6 → 5.
 
**Estimated build time (1 developer):** 8–12 weeks if learning C# from basics; 5–7 weeks if already fluent.
 
---
 
## 15. Roadmap
 
| Phase | Scope |
|---|---|
| **Pilot (this PRD)** | Everything in §8, sandbox QRIS, local server, demo on host + VM |
| **Phase 2** | Real merchant QRIS in owner's name; customer waiting-list self-registration via QR/phone; Android app (top up from home, check queue); expense tracking; Operator vs Admin role split |
| **Phase 3** | Cloud sync for owner dashboard on phone; WhatsApp notifications (ticket code, queue turn); recipe-based stock; multi-branch |
 
---
 
## 16. Open Questions & Assumptions
 
| # | Item | Status |
|---|---|---|
| 1 | Guests start only via printed ticket or operator setup from the operator PC; they can only extend from the PC after logging in. | ✅ Confirmed (2026-11-30) |
| 2 | Operator-started guest sessions can be extended from the PC while still logged in. | ✅ Confirmed (2026-11-30) |
| 3 | Hours deducted per minute; no rounding up to full hours. | ✅ Confirmed (2026-11-30) |
| 4 | Host laptop: 16 GB RAM, 11.5 GB free on drive C. | ✅ Confirmed — sufficient |
| 5 | Payment gateway. | ✅ Midtrans (sandbox for pilot) |
| 6 | Screenshot feature. | ✅ Removed — not needed |
| 7 | Operator accounts. | ✅ Personal login per operator |
| 8 | Ticket printer model unknown. | ✅ Support both 58/80 mm and USB/LAN via ESC/POS |
 