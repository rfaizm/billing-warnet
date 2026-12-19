> Salinan lama. PRD/TRD utama ada di project knowledge (PRD v1.7, 19 Des 2026). Jangan diedit di sini.

# PRD — Internet Café (Warnet) Billing System
 
| | |
|---|---|
| **Document status** | Draft v1.5 — F&B order from the customer PC, QRIS only (§8.9.1). v1.4: real C3NeT packages (Regular / Premium / VIP), per-purchase expiry, optional member feature, starting data (old package hours + old monthly income) |
| **Date** | 2026-12-19 |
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
- G2. Members keep unused hours, per PC class; every purchase has its own expiry date (per the package).
- G3. Guests keep today's ticket workflow (printed ticket with code + PIN).
- G8. The system sells **exactly the packages the warnet already sells today** (C3NeT price list, §7.1), and admin can change them later.
- G9. The warnet is already running: the system can take in **starting data** — customers' remaining package hours and old monthly income totals (§8.12). Income only; no expenses.
- G4. Operators can monitor and remotely control every customer PC.
- G5. F&B sales with photo menu, stock tracking, and cost price.
- G6. Every income transaction **and every non-sale cash movement** (owner withdrawal / top-up) is recorded immutably and reconcilable per shift.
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
| **Member** | Registered customer with a username/password and hour balances. **Optional feature** (owner has no member program today); admin can switch it on/off (§7). | Log in at PCs, buy packages from lock screen, keep balance until each package expires. |
| **Guest** | Walk-in customer without an account. | Use printed ticket (code + PIN); validity follows the package bought (§7.1); can extend hours from the PC. Cannot buy member-only packages (100 h). |
| **Owner** | Business owner. | In the pilot, uses an Operator account. Has a separate **owner PIN** that is required to record a cash withdrawal or cash top-up (§8.10.1). |
 
> **Decision:** personal operator logins are the pilot default (the developer will present the reasoning during the demo). A shared-account mode may be added later if the owner insists. Role separation (Operator vs Admin) must be structurally ready for a later phase.
 
## 5. Glossary
 
| Term | Meaning |
|---|---|
| **PC class** | Pricing tier of a PC (room): **Regular, Premium, VIP**. |
| **Package** | A sellable bundle of hours for a PC class at a price, with a validity period (e.g., 10 h Regular = Rp65.000, valid 48 h). |
| **Hour batch (paket aktif)** | The hours from **one** purchase: class, hours left, and its own expiry time. A member or ticket can hold several batches. |
| **Hour balance** | Total hours left for one PC class = sum of that owner's active batches of that class. |
| **Pindahan (carried-over package)** | Hours a customer bought **before** the system started, entered by admin as a batch. Rp0, not income today. |
| **Pemasukan lama (old income)** | Monthly income totals from before the system started, typed in by admin for report comparison only. |
| **Go-live date** | The first day the warnet uses this system. |
| **Session** | Period a PC is in use by a member or guest. |
| **Ticket** | Guest credential: 6-digit code + 4-digit PIN. |
| **Pending order** | A cash purchase started from a PC, waiting for operator confirmation. |
| **Shift** | Working period of one operator, closed with a cash count. |
| **Void** | Cancelling a transaction while keeping the original record. |
| **Cash drawer (laci kasir)** | The box of physical cash at the operator counter. |
| **Tarik Kas (cash withdrawal)** | Owner takes cash out of the drawer mid-shift (e.g., to keep or deposit to bank). Not an expense. |
| **Tambah Kas (cash top-up)** | Owner puts cash into the drawer mid-shift (e.g., small notes for change). Not income. |
| **Owner PIN** | 6-digit secret number known only to the owner; authorises Tarik Kas / Tambah Kas and their voids. |
| **Expected cash** | Cash that should be in the drawer at shift close: opening cash + cash income + Tambah Kas − Tarik Kas. |
 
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
| 1 | **Backend** | Headless service | Operator PC | Single source of truth: database, hour batch & expiry rules, sessions, finance ledger, QRIS gateway calls, commands to agents. |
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
| PC classes & normal hourly rate | Regular Rp8.000, Premium Rp10.000, VIP Rp14.000 | Add/edit/remove classes. Normal rate = price of the 1 h package |
| Packages per class | C3NeT price list (§7.1) | Hours, price, validity, member-only, allowed for registration, active |
| Member feature | **On** | Turn off to hide member login/register and member-only packages. Cannot be turned off while any member still has active hours |
| Packages allowed for member registration | 10 h and 100 h | Must be bought in **one transaction**. After that, a member can buy any package |
| End of business day | 23:59 | Used by packages with validity "until end of day" (1 h) |
| Go-live date | Set in first-time setup | Old income can only be entered for months before/at this date |
| Time-out warnings | 10, 5, 1 min | |
| Grace period after time runs out | 2 min | Apps stay open while locked; extend to resume |
| Lock-screen promo banner | — | Image/text managed by admin |
| Operator accounts mode | Personal logins | Shared account possible in a later phase |
| Ticket printer | — | Connection (USB / LAN IP), paper width (58 mm / 80 mm) |
| Low-stock threshold | Per product | |

### 7.1 Package price list (C3NeT, default data)

Taken from the two official C3NeT posters ("Harga Paket" and "Paket 100 Jam"). These are the **default packages** loaded at first setup. Admin can edit them later (G8).

| Class | 1 h | 5 h | 10 h | 100 h |
|---|---|---|---|---|
| **Regular** (Affordable Competitive Gaming) | Rp8.000 | Rp35.000 | Rp65.000 | Rp600.000 |
| **Premium** (Competitive Gaming Room) | Rp10.000 | Rp45.000 | Rp85.000 | Rp800.000 |
| **VIP** (Ultimate Competitive Room) | Rp14.000 | Rp65.000 | Rp125.000 | Rp1.200.000 |

| Package | Validity (from time of purchase) | Who can buy | Can be used to register as member |
|---|---|---|---|
| 1 h | Until end of business day | Guest and member | No |
| 5 h | **24 hours** | Guest and member | No |
| 10 h | **48 hours** | Guest and member | Yes |
| 100 h | **30 days** (30 × 24 h) | **Member only** (buying it creates a member account) | Yes |

> Example: 5 h bought Monday 20:00 expires Tuesday 20:00. 100 h bought 7 Dec 15:00 expires 6 Jan 15:00.

**Package rules (from the poster "Syarat & Ketentuan", apply to all packages):**
- **PK-1.** A package works only on PCs of the class it was bought for (Regular / Premium / VIP).
- **PK-2.** Validity counts from the purchase time of **that** package. Buying a new package does **not** extend older ones.
- **PK-3.** Hours can be used over many visits while still valid.
- **PK-4.** A package can only be used by the buyer; it cannot be moved to another person or account.
- **PK-5.** Leftover hours cannot be refunded or exchanged for money.
- **PK-6.** Package prices are fixed; no other promo or discount is applied on top of a package.
- **PK-7.** A package cannot be upgraded or switched to another class after purchase.
- **PK-8.** When validity ends, the leftover hours of that package are lost (expired).
- **PK-9.** Use depends on PC availability (the system does not reserve PCs for package owners; waiting list §8.8 still applies).
- **PK-10.** Only packages are sold. There is no per-minute or custom-amount purchase. Time is still **used** per minute (FR-M8).

---

## 8. Functional Requirements
 
### 8.1 Member Accounts & Hour Batches
 
- **FR-M0.** The member feature is **optional** (setting "Member feature", default on). When off: no member login, no register, no member-only packages on the lock screen or operator app.
- **FR-M1.** A member account has a username, password, and a list of **hour batches**. The balance per PC class is the sum of active batches of that class.
- **FR-M2.** Hours can only be used on PCs of the batch's class. **No conversion** between classes (PK-7).
- **FR-M3.** Registration requires buying one package that is "allowed for registration" (default **10 h or 100 h**) **in one transaction**.
- **FR-M4.** After registration, a member can buy **any** package of any class (including 1 h).
- **FR-M5. Expiry per purchase:** each purchase creates a new batch with its own expiry (§7.1). A new purchase **never** extends older batches (PK-2).
- **FR-M5a. Which hours are used first:** during a session the system always uses the batch that **expires soonest** first.
- **FR-M5b. Buying 100 h at the counter:** if the buyer is not a member yet, the operator creates a member account in the same step (username + password chosen by the customer).
- **FR-M6.** When a batch expires, its leftover hours are set to zero and recorded as an expiry event (not as income). This also happens during an active session; the session continues with other batches if any, otherwise normal time-out applies (§8.5).
- **FR-M7.** One member can have **only one active session** at a time.
- **FR-M8.** Hours are deducted **per minute** of active session time, with no rounding up to full hours (applies to guests too).
- **FR-M9.** A member can log out at any time; remaining hours stay in their batches until each expires.
- **FR-M10.** The member sees remaining hours per class and the **nearest expiry** ("3 j 20 m hangus 08 Des 20:00"), with a list of all active batches.
### 8.2 Guest Sessions
 
**Two ways to start a guest session, both at the operator:**
 
| Mode | How | After logout |
|---|---|---|
| **Printed ticket** (default) | Guest pays at operator (cash or QRIS shown on operator screen) → ticket printed | Can log in again with code + PIN while hours are valid (1 h: end of day, 5 h: 24 h, 10 h: 48 h) |
| **Operator-started** (printer broken) | Operator starts session directly on a PC | Session ends; **no remaining hours kept** |
 
- **FR-G1.** Guests **cannot start** a session from the PC lock screen. A guest session starts only via a printed ticket or by the operator setting it directly from the operator PC.
- **FR-G2. Ticket content:** 6-digit code, 4-digit PIN, PC class, package, price, "valid until [date time]", operator name, warnet name.
- **FR-G2a.** Guests can buy 1 h, 5 h and 10 h packages only. 100 h is member-only (FR-M5b).
- **FR-G3.** A logged-in guest **can extend hours from the PC** (QRIS or pay-cash pending order) by buying a 1 h / 5 h / 10 h package. The new hours are a new batch on the same ticket with **their own** validity (FR-M5). The ticket stays usable until its last batch expires.
- **FR-G4.** An operator-started guest session can also be extended from the PC while still logged in.
- **FR-G5.** Unused guest hours at expiry are recorded as an expiry event.
- **FR-G6.** Ticket can be reprinted by an operator (logged).
- **FR-G7. Printer support:** the model is not yet known, so the system must support **both** common thermal paper widths (**58 mm and 80 mm**) and **both** connections (**USB** and **LAN/network**), using the standard **ESC/POS** command set. Ticket layout adapts to the configured paper width. A "Print test page" button is available in settings.
### 8.3 Payments
 
#### 8.3.1 Dynamic QRIS
- **FR-P1.** QRIS is generated per transaction with the exact amount.
- **FR-P2.** Displayed on: PC lock screen (members, guest extension), PC food order (§8.9.1), and operator app (guest tickets, F&B, manual sales).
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
1. PC number, class, and normal rate (e.g., "PC 07 · Regular · Rp8.000/jam")
2. **Member login** (username + password)
3. **Ticket login** (code + PIN)
4. **Buy package** (members only) → QRIS or "Bayar Tunai"
5. **Register as member** (buy 10 h or 100 h, pay immediately via QRIS or cash pending order)
   - Items 2, 4 and 5 are hidden when the member feature is off (FR-M0).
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
- **FR-R3. PC cards are clickable.** On the Dashboard PC, clicking a PC card opens a **side panel** for that PC (design OP-04) with all actions from the table above, plus the sales shortcuts below. The panel docks on the right (420 px) and pushes the grid instead of covering it: the grid reflows to fewer columns so every PC stays visible and clickable. Only one panel is open at a time. While the panel is open, the PC grid stays clickable: clicking another PC card switches the panel to that PC, and the selected card is highlighted. The panel closes with X or Esc.
  - Clicking the card of the PC that is already selected does nothing; the panel stays open.
  - If the operator has unfinished input in the panel (a reason being typed, a package chosen but not paid, a QRIS payment waiting) and clicks another PC card, the system asks "Batalkan perubahan untuk PC xx?" (Ya / Tidak). Ya discards the input and switches; Tidak keeps the current panel. With no unfinished input, the panel switches at once. A pending QRIS payment is never cancelled silently. The confirmation is a small modal dialog, designed together with the other panel dialogs (OP-05).
- **FR-R4. Paid billing from the PC panel (shortcut).** The operator can sell directly from the PC panel, without going to the Penjualan page. It uses the same packages, rules (§7.1) and payment flow (cash / QRIS on operator screen), and income is recorded under the operator and shift like any sale.

  | PC state | Buttons in the panel | What happens |
  |---|---|---|
  | **In use** (guest or member) | **"Tambah Paket"** | Shows packages of this PC's class (guest: 1/5/10 h; member: all incl. 100 h) → pay → hours added as a new batch with its own expiry → countdown updates on the PC |
  | **Time up / grace** (locked) | **"Tambah Paket"** (highlighted) | Same as above; session resumes if paid within the grace period |
  | **Free** | **"Mulai Sesi Tamu"** | Choose package → pay → operator-started guest session on this PC (§8.2, no ticket, no remaining hours after logout) |
  | **Free** | **"Jual Tiket untuk PC ini"** | Same as the Penjualan page, class pre-filled → ticket printed |
  | **Free** (member feature on) | **"Member"** | Search member → sell a package to that member (or create member for 100 h). The member then logs in on the PC |

- **FR-R5.** Paid actions in the panel are **different** from "Tambah waktu" (free, Rp0 with reason). The panel shows them as two clearly separated sections: **"Jual Paket (bayar)"** and **"Atur Waktu (gratis, wajib alasan)"**.
### 8.8 Waiting List
 
- **FR-W1.** Operator adds entries manually: name, phone (optional), PC class, source (walk-in / WhatsApp).
- **FR-W2.** Separate queue per PC class.
- **FR-W3.** When a PC of that class becomes free, the first person in queue is highlighted and the PC is **held** for a configurable time (default 5 min).
- **FR-W4.** If not claimed in time → next person; entry marked "missed".
- **FR-W5.** Queue view can be shown on a second monitor/TV at the counter.
- *Phase 2:* customer self-registration via QR scan from phone (served by the local backend over warnet WiFi, no internet needed) or Android app.
### 8.9 Food & Beverage (F&B)
 
- **FR-F1.** Orders can be made in two places:
  1. **Operator POS** at the counter — paid with **QRIS or cash**.
  2. **Customer PC** ("Pesan Makanan", §8.9.1) — paid with **QRIS only**.
- **FR-F2.** POS shows a **photo menu** grouped by category; tap to add, quantity +/−.
- **FR-F3.** Payment **upfront**: dynamic QRIS or cash (cash only at the counter). No open bills.
- **FR-F4.** Order can be tagged with a PC number for delivery to seat.
- **FR-F5. Product management:** add, edit, deactivate products; name, photo, category, selling price, **cost price**.
- **FR-F6. Stock:** stock decreases automatically on sale; "Stock In" form (quantity, cost, date, operator); stock adjustment with reason; low-stock alert; out-of-stock products hidden/disabled in POS.
- **FR-F7.** Reports show F&B gross profit (selling price − cost price) per product and period.

#### 8.9.1 F&B order from the customer PC (QRIS only)

**Decision (2026-12-19):** customers can order food and drinks from their own PC, and **pay only with QRIS** on the PC screen. Cash for F&B is only accepted at the counter (operator POS).

- **FR-F8. Entry point.** The time widget (shown while playing) has a button **"Pesan Makanan"** next to "+ Tambah Waktu" and "Keluar". It is shown only while a session is **active** (ticket, member, or operator-started guest). It is hidden on the lock screen and during grace.
- **FR-F9. Menu on the PC.** A window with the same **photo menu** as the POS: categories as tabs, product photo, name, price. Products that are **inactive or out of stock** are shown greyed out ("Habis") and cannot be added. Cart: quantity +/−, remove item, optional note per order (e.g. "es dikit"), total price. Maximum 20 items per order.
- **FR-F10. QRIS only.** "Bayar QRIS" is the only payment button. **No "Bayar Tunai" / 4-digit cash code for F&B.** The QRIS is created for the exact total (FR-P1), shown on the PC with a countdown (default 10 min), "Batalkan" button, and polled like other QRIS payments (TRD §11).
- **FR-F11. Stock is held while paying.** When the QRIS is created, the ordered quantities are **reserved** (other orders see the lower stock). If the QRIS expires or is cancelled, the reservation is released. If an item became unavailable before the QRIS is created, the PC shows "Stok [produk] tinggal N" and the cart is updated.
- **FR-F12. After payment.**
  1. Payment status **Paid** → stock decreases (reservation becomes a sale), income recorded as **F&B – QRIS** under the **operator of the open shift** (same rule as QRIS top-ups from the PC), order tagged with the **PC number**.
  2. The order appears on the operator app as a new **"Pesanan Makanan"** (sound + badge count in the top bar), showing PC number, items, note, time paid.
  3. The operator moves it through **Diproses → Diantar**. The PC widget shows the status line, e.g. "Pesanan makanan: sedang disiapkan" → "diantar".
- **FR-F13. Not served.** If a paid order cannot be served (e.g. item really out of stock), the operator taps **"Batalkan"** with a reason. The order is marked cancelled, stock is returned, and a **refund** is needed (see Open Question 16). The income entry is voided per FR-K1 (counter entry, never deleted).
- **FR-F14. Rules.**
  1. No open shift → "Pesan Makanan" is disabled with "Kasir belum buka".
  2. QRIS not configured / no internet → disabled with "QRIS tidak tersedia, pesan di kasir".
  3. Billing time keeps running while the customer orders (ordering does not pause the session, and does not pause grace).
  4. One unpaid F&B QRIS per PC at a time.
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
  2. System compares with **expected cash** for that shift: opening cash + cash income (Billing – Cash, F&B – Cash) + Tambah Kas − Tarik Kas (non-voided only).
  3. Difference (over/short) is stored under the operator's name.
  4. Shift report is generated; the next operator opens a new shift with an opening cash amount.
- **FR-K6. Reports:** daily, per shift, monthly; per income source; per operator; per package (count sold, income); F&B gross profit; hours sold vs hours used vs hours expired vs hours carried over (pindahan). Monthly view also shows old income months (§8.12.2). Export to Excel (.xlsx).
- **FR-K7.** Expense tracking is **out of scope** for the pilot; shown to the owner as a planned option.

#### 8.10.1 Cash movements — Tarik Kas / Tambah Kas

Problem solved: without a record, cash the owner takes out (or puts in) mid-shift shows up as a shortage (or overage) at shift close and is blamed on the operator.

- **FR-K8. Two movement types:** **Tarik Kas** (cash out of the drawer) and **Tambah Kas** (cash into the drawer). Cash only; QRIS is not affected.
- **FR-K9. Owner only, via owner PIN.** The "Tarik / Tambah Kas" button is visible to every logged-in operator, but saving requires the **owner PIN**. The operator on duty stays logged in; the shift is not interrupted.
- **FR-K10. Required fields:**
  1. Amount (required, > 0). For Tarik Kas, the amount cannot exceed the current expected cash in the drawer.
  2. Reason (required): Tarik Kas → "Setor ke owner", "Setor ke bank", "Lainnya" + note; Tambah Kas → "Uang kembalian", "Lainnya" + note. Note is required when "Lainnya" is chosen.
  3. Owner PIN (required).
  4. Recorded automatically: timestamp, shift, and the operator on duty (as **witness**).
- **FR-K11. Not income, not expense.** Cash movements are stored separately from income ledger entries. They are excluded from income totals, income-per-source reports and F&B gross profit; they only affect expected cash (FR-K5) and appear in their own report section.
- **FR-K12. Immutable, voidable.** Cash movements cannot be edited or deleted. A mistake is **voided** with a mandatory reason **and the owner PIN again**; the original stays visible marked "Dibatalkan", and the correct amount is entered as a new movement.
- **FR-K13. Shift close & reports.** The shift close screen and shift report show Tarik Kas and Tambah Kas as **separate lines**, plus a detail list (time, type, amount, reason, witness operator, void status). Daily/monthly reports and the Excel export include a "Pergerakan Kas" sheet/section.
- **FR-K14. Owner PIN rules:**
  1. PIN is **6 digits**, created during first-time setup of the app.
  2. PIN can be changed in Settings only after entering the **current PIN**.
  3. PIN is stored **hashed** (never the plain number).
  4. Every failed PIN attempt is written to the audit log.
  5. **No lockout.** If there are **5 or more failed PIN attempts** within one shift, the shift close screen and shift report show a warning: "Ada N percobaan PIN owner yang salah di shift ini."
  6. Forgotten PIN: reset by the developer during the pilot (documented manual procedure).
### 8.11 Audit Log
- **FR-A1.** Every operator action (login, sale, void, remote command, time adjustment, settings change, stock change, cash movement, owner PIN change, failed owner PIN attempt, carried-over package entry, old income entry/change) is written to an append-only audit log.

### 8.12 Starting Data (warnet already running)

The warnet already has customers and income before this system starts. The system does **not** copy the old bookkeeping. It only takes in two things, both **income side only** (no expenses, FR-K7):

| What | Why | Counts as income today? |
|---|---|---|
| **Carried-over packages** (pindahan) | Customers who already paid for a package (mostly 100 h) and still have hours left | **No** — money was received before go-live |
| **Old monthly income totals** | Owner can compare months before and after the system | **No** — shown only as "Data lama" in monthly reports |

The owner currently has no member program and it is not known how buyers of packages are recorded today. So both manual entry and Excel upload are supported.

#### 8.12.1 Carried-over packages (Pindahan paket lama)
- **FR-D1.** Admin can add a carried-over package: customer name, username (optional, auto-made if empty), phone (optional), PC class, package (default 100 h), **remaining hours** (hours + minutes), **original purchase date**.
- **FR-D2.** Expiry = original purchase date + the package validity (100 h → 30 days). Admin may type a different expiry if the customer has proof. A row whose expiry is already past is rejected.
- **FR-D3.** Saving creates a **member account** (FR-M5b rule: packages cannot be transferred, so the owner must be known) and one batch with source **"Pindahan"**. The system shows/prints a slip with username and a **temporary password**; the member must change it at first login.
- **FR-D4.** Saving requires the **owner PIN** (it gives hours without payment today).
- **FR-D5.** Carried-over batches are **not** income: no ledger entry, not in shift cash, not in income reports. They appear in the hours report as "Pindahan" and in a separate list (who, class, hours, expiry, entered by, time).
- **FR-D6. Excel upload:** admin downloads a template (.xlsx) with columns `nama`, `username`, `no_hp`, `kelas`, `paket`, `sisa_jam` (e.g., `63:30`), `tanggal_beli` (dd/mm/yyyy). After upload the system shows a **preview** with each row marked OK or error (unknown class, expired, duplicate username, bad number). Only OK rows are saved, after owner PIN. A result slip/list with temporary passwords can be printed.
- **FR-D7.** A carried-over batch cannot be edited. A mistake is fixed by voiding it (reason + owner PIN) and entering it again; the original stays visible.
- **FR-D8.** Carried-over packages can be entered any time (e.g., a customer comes back a week after go-live with an old receipt), always with owner PIN and audit.

#### 8.12.2 Old monthly income (Pemasukan lama per bulan)
- **FR-D9.** Admin can enter one total per **month** and **source**: Billing, F&B, Lainnya (optional note). Example: "Oktober 2026 · Billing · Rp15.000.000".
- **FR-D10.** Only months **before or equal to** the go-live month. For the go-live month, the number means income from the days **before** go-live.
- **FR-D11.** Saving or changing requires the owner PIN. Changes are allowed (it is a manual summary, not a transaction) but every change is kept in the audit log with the old and new value.
- **FR-D12.** Old income is stored **separately** from the ledger. It does not affect shifts, expected cash, daily reports or per-operator reports.
- **FR-D13.** Monthly report and the trend chart show old months in a different color with label "Data lama (input manual)". Excel export adds a "Ringkasan Bulanan" sheet where these rows are marked "Data lama".
---
 
## 9. Key User Flows
 
### 9.1 Guest — cash, printed ticket
1. Guest pays cash at operator; operator selects class + package (e.g., Regular 5 h, Rp35.000).
2. Operator confirms → income recorded (Billing – Cash) → ticket printed ("Berlaku s/d 08-12-2026 20:00").
3. Guest enters code + PIN on a PC of that class → session starts.
4. Guest may log out and log in again until the hours expire (5 h → 24 h after purchase).
### 9.2 Member — register via QRIS on lock screen
1. Customer taps "Register as member" → fills username/password → chooses 10 h or 100 h package.
2. QRIS appears; customer pays via phone.
3. Backend detects "paid" → account + hour batch created → income recorded (Billing – QRIS) → PC unlocks.
### 9.3 Member — buy hours, pay cash from PC
1. Member logs in → no hours for this class → "Buy package" → "Bayar Tunai".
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
### 9.5b F&B order from the customer PC (QRIS only)
1. Customer is playing on PC 07 → taps **"Pesan Makanan"** in the time widget.
2. Picks items from the photo menu (e.g. 1× Indomie Goreng Telur, 2× Es Teh) → total Rp21.000 → **"Bayar QRIS"**.
3. QRIS appears on the PC; stock is held. Customer pays with the phone.
4. Paid → stock decreases, income **F&B – QRIS** recorded, operator app rings: "Pesanan Makanan · PC 07".
5. Operator taps **Diproses**, makes the food, brings it to PC 07, taps **Diantar**. The widget on PC 07 shows each status.
### 9.6 Shift close
1. Operator taps "Close shift" → enters counted cash.
2. System shows expected cash (including Tarik Kas / Tambah Kas lines), the difference, and a failed-PIN warning if any → operator confirms.
3. Shift report saved and exportable.
### 9.8 First day: enter starting data
1. During first-time setup admin sets the **go-live date** and owner PIN; default C3NeT packages (§7.1) are loaded.
2. Admin opens **Data Awal → Pindahan Paket** and either types each customer or uploads the Excel template → checks the preview → enters owner PIN.
3. Each customer gets a member account with their remaining hours and original expiry; a slip with username + temporary password is printed.
4. Admin opens **Data Awal → Pemasukan Lama** and types monthly totals (e.g., Sep–Nov 2026, Billing and F&B) → owner PIN.
5. Monthly report now shows old months (gray, "Data lama") next to new months.

### 9.7 Owner takes cash mid-shift (Tarik Kas)
1. Owner arrives; operator Budi stays logged in and taps "Tarik / Tambah Kas" → chooses **Tarik Kas**.
2. Enters amount (e.g., Rp500.000) and reason ("Setor ke owner").
3. Owner types the owner PIN → movement saved with Budi as witness → optional slip printed.
4. At shift close, expected cash is reduced by Rp500.000, so no false shortage appears.
5. Tambah Kas works the same way (e.g., owner adds Rp100.000 small notes for change).
---
 
## 10. Data Model (high level)
 
| Entity | Key fields |
|---|---|
| `PcClass` | id, name, description, hourly_rate (normal rate) |
| `Pc` | id, number, class_id, status, last_seen, ip |
| `Package` | id, class_id, name, hours, price, validity_mode (end_of_day / hours), validity_hours, member_only, allowed_for_registration, active, sort_order |
| `Member` | id, username, password_hash, display_name, phone, must_change_password, created_at, status |
| `HourBatch` | id, owner_type (member/ticket), member_id / ticket_id, class_id, package_id, source (purchase / pindahan / compensation), minutes_initial, minutes_balance, purchased_at, expires_at, ledger_entry_id (null for pindahan/compensation), created_by, voided_at, void_reason |
| `GuestTicket` | id, code, pin_hash, class_id, valid_until (= latest batch expiry), mode (ticket/operator) |
| `HistoricalIncome` | id, month (YYYY-MM), source (billing / fnb / other), amount, note, entered_by, updated_at |
| `ImportBatch` | id, file_name, rows_total, rows_ok, rows_failed, operator_id, created_at |
| `Session` | id, pc_id, member_id / ticket_id, started_at, ended_at, minutes_used, end_reason |
| `Payment` | id, method (qris/cash), amount, status, gateway_ref, created_at, paid_at |
| `PendingOrder` | id, code, pc_id, items, amount, status, expires_at |
| `LedgerEntry` | id, source, amount, payment_id, operator_id, shift_id, ref_type, ref_id, voided_by, void_reason |
| `CashMovement` | id, type (withdraw/top_up), amount, reason_code, note, shift_id, witness_operator_id, created_at, voided_at, void_reason, void_witness_operator_id |
| `Product` | id, name, photo, category, price, cost_price, stock, low_stock_threshold, active |
| `StockMovement` | id, product_id, qty, type (in/sale/adjust), cost, operator_id, reason |
| `FnbOrder` / `FnbOrderItem` | id, source (counter / pc), pc_id, session_id, note, total, status (awaiting_payment / paid / in_progress / delivered / cancelled), payment_id, operator_id, shift_id, created_at, paid_at, delivered_at, cancel_reason; items: product_id, qty, unit_price, unit_cost |
| `StockReservation` | id, fnb_order_id, product_id, qty, expires_at, released_at (holds stock while a PC QRIS is open, FR-F11) |
| `WaitingEntry` | id, name, phone, class_id, source, status, held_pc_id, hold_until |
| `Operator` | id, name, username, password_hash, role |
| `Shift` | id, operator_id, opened_at, closed_at, opening_cash, cash_withdrawn_total, cash_topup_total, counted_cash, expected_cash, difference, failed_pin_attempts |
| `AuditLog` | id, operator_id, action, target, payload, created_at |
| `Setting` | key, value (includes `owner_pin_hash`) |
 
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
| 3 | Operator clicks a PC card → side panel: sees active app, blocks an app, sells "Tambah Paket" from the panel, remote shutdown | Control |
| 4 | Time runs out → warning → lock → add time | Session lifecycle |
| 5 | Waiting list: operator adds name → PC frees → hold timer | Queue |
| 6 | F&B POS with photo menu → stock decreases; customer orders food from the PC with QRIS → operator gets "Pesanan Makanan · PC 07" | F&B |
| 7 | Owner does Tarik Kas with PIN → shift close shows no false shortage → income report per source → offer expense feature | Finance |
| 8 | Admin uploads Excel of old 100 h customers → one logs in on VM with remaining hours; monthly report shows old months | Starting data |
 
**Priority if time is short:** 1 → 3 → 2 → 7 → 8 → 4 → 6 → 5.
 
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
| 9 | Packages follow the official C3NeT price list (Regular / Premium / VIP; 1, 5, 10, 100 h). | ✅ Confirmed (2026-12-07) |
| 10 | Validity counts from purchase of each package (poster rule), not from last top-up. "1 day" = 24 h, "2 days" = 48 h. | ✅ Confirmed (2026-12-07) |
| 11 | 1 h package validity is not on the poster. | ⚠️ Assumed: until end of business day (like today's ticket). Confirm with owner |
| 12 | 1/5/10 h packages can be bought by guests and members. 100 h needs a member account. | ✅ Confirmed (2026-12-07) |
| 13 | Member registration: buy 10 h or 100 h; after that any package. Member feature is optional (owner has no member program today). | ✅ Confirmed (2026-12-07) |
| 14 | How the owner records 100 h buyers today, and how many still have hours. | ❓ Unknown — system supports manual entry and Excel upload (§8.12.1). Ask owner at demo |
| 15 | Old income: monthly totals per source only; no old expenses, no old transaction details. | ✅ Confirmed (2026-12-07) |
| 16 | Refund when a PC food order was paid by QRIS but cannot be served (FR-F13): refund through Midtrans, or give cash back at the counter? | ❓ Ask owner. Pilot assumption: operator gives **cash back** at the counter, recorded as a void of the F&B – QRIS entry + a cash movement |
| 17 | F&B ordering from the customer PC. | ✅ Confirmed (2026-12-19): allowed, **QRIS only** (§8.9.1) |
 