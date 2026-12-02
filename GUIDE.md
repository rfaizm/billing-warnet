# Step-by-step guide: build Warnet Billing with Claude Code
 
How to use this guide:
- Do **one step at a time**. Tick the box when done.
- Each milestone has: **Prompt** (copy-paste into Claude Code) → **Check yourself** (what you try by hand).
- If something fails: copy the red error text and paste it to Claude Code. Say "this fails, fix it, explain simply".
---
 
## STEP 0 — Setup (about 30 minutes, do once)
 
### 0.1 Check your tools (5 min)
Open **PowerShell** and run each line:
```powershell
dotnet --version     # should show 10.0.115 (or 10.0.x)
git --version        # should show a version
code --version       # VS Code
claude --version     # Claude Code
```
- [ ] All 4 show a version. If one fails → install that tool first.
### 0.2 Keep NuGet off drive C (2 min)
```powershell
setx NUGET_PACKAGES "E:\nuget"
```
Close PowerShell and open it again. Check:
```powershell
echo $env:NUGET_PACKAGES     # should show E:\nuget
```
- [ ] Shows `E:\nuget`
### 0.3 Put the files in place (5 min)
In `E:\Project\warnet-billing`:
```
warnet-billing\
├─ CLAUDE.md          <- the file Claude gave you
└─ docs\
   ├─ PRD.md
   ├─ TRD.md
   └─ GUIDE.md        <- this file
```
- [ ] Files are in place
### 0.4 Start git (3 min)
```powershell
cd E:\Project\warnet-billing
git init
git add .
git commit -m "docs: add PRD, TRD, CLAUDE.md, guide"
```
- [ ] `git log` shows 1 commit
### 0.5 Start Claude Code (2 min)
```powershell
cd E:\Project\warnet-billing
claude
```
First prompt to test it read CLAUDE.md:
```
Read CLAUDE.md, docs/PRD.md and docs/TRD.md. Tell me in 5 simple bullets what this project is and what milestone we start with. Do not write code yet.
```
- [ ] Claude answers in simple English and says "M0"
---
 
## M0 — Empty project skeleton (about 1–2 hours)
 
**Prompt:**
```
Start M0 from CLAUDE.md. Create Warnet.sln and all empty projects from TRD §4 with the right references, .gitignore (TRD §17), nuget.config, README saying "All rights reserved", and .github/workflows/ci.yml. Add one dummy test that passes. Explain each file in one simple sentence. Then give me "How to check".
```
 
**Check yourself:**
1. `dotnet build` → ends with `Build succeeded` and `0 Error(s)`
2. `dotnet test` → `Passed! - Failed: 0`
3. Open VS Code (`code .`) → left side shows `src` and `tests` folders
4. Push to GitHub → open repo → **Actions** tab shows a green ✅
- [ ] All 4 OK → tell Claude: `M0 done. Update CLAUDE.md status and commit.`
---
 
## M1 — Business rules + tests (about 1.5 weeks)
 
Break it into small prompts. Do them in this order:
 
**Prompt 1 (wallets & per-minute):**
```
M1 part 1: In Warnet.Core, make HourWallet with per-minute deduction, member minimum 10h in one transaction, minimum top-up 3h, expiry 30 days per wallet from last top-up. Use TimeProvider. Write xUnit tests with FakeTimeProvider. Explain the code like I'm a beginner.
```
**Prompt 2 (guest tickets):**
```
M1 part 2: Guest ticket rules: expires end of day, operator-started guest keeps no remaining hours. Tests too.
```
**Prompt 3 (ledger & shift):**
```
M1 part 3: Ledger entry (money as long), void creates a new counter entry with reason, shift close cash difference. Tests too.
```
 
**Check yourself:**
1. `dotnet test` → all green, no `Failed`
2. Open one test file. Ask Claude: `Explain this test line by line in simple English.` → you understand what it checks
3. Break it on purpose: change `30` days to `31` in the code → `dotnet test` → a test turns red. Change it back.
- [ ] Tests green + you saw a test catch a bug → `M1 done, update status, commit.`
---
 
## M2 — Operator app + fake PCs (about 2 weeks)
 
**Prompts (one by one):**
```
M2 part 1: Warnet.Operator: WPF window with BlazorWebView and MudBlazor. Show a page that says "Halo Operator". Nothing else.
```
```
M2 part 2: Add EF Core + SQLite (TRD §10) and the first migration. First-run wizard to create the first operator account, then login page.
```
```
M2 part 3: Embed the ASP.NET Core server (port 5000) with SignalR hub /hubs/agent and /api/health.
```
```
M2 part 4: Make Warnet.FakeAgent and the pairing flow (TRD §7.1). Dashboard shows PC cards with live status.
```
 
**Check yourself:**
1. `dotnet run --project src/Warnet.Operator` → a window opens
2. First time → wizard asks to make an operator → make `budi` → log in works
3. Open browser: `http://localhost:5000/api/health` → shows OK
4. Second PowerShell: `dotnet run --project src/Warnet.FakeAgent -- --count 10 --server http://localhost:5000` → pair them → **10 PC cards** on dashboard
5. Stop FakeAgent (Ctrl+C) → within ~15 seconds cards turn **offline**
6. Open `C:\ProgramData\Warnet\warnet.db` in **DB Browser for SQLite** → see `Pc` table with rows
- [ ] All OK → `M2 done, update status, commit.`
---
 
## M3 — Real lock screen on a VM (about 2.5 weeks, hardest part)
 
Before: install VirtualBox, download Windows 11 Enterprise Evaluation ISO to drive B, create VM on `E:\VM` (bridged network, 4 GB RAM).
 
**Prompts:**
```
M3 part 1: Warnet.Agent.UI: full-screen WPF lock screen with WPF-UI. Run it on my laptop first. Add a hidden admin exit key for testing.
```
```
M3 part 2: Warnet.Agent.Service as a Windows Service + named pipe to the UI (TRD §3.3, §8.3).
```
```
M3 part 3: Inno Setup agent installer + hardening scripts (TRD §13.1). Explain each registry setting simply.
```
 
**Check yourself:**
1. Run Agent.UI on laptop → screen fully covered, Alt+Tab and Win key do nothing
2. Install agent on VM → reboot → VM boots straight to the lock screen
3. Lock screen shows `Belum terdaftar · Kode: xxxxxx` → enter code in operator app → VM card appears on dashboard
4. On VM try Ctrl+Alt+Del → Task Manager is missing
5. Log in to the VM as admin, end the `Warnet.Agent.UI` process → it comes back within 2 seconds
- [ ] VM boots locked and pairs → `M3 done, update status, commit.`
---
 
## M4 — Sessions & cash (about 1.5 weeks) → Demo scenario 1
 
**Prompt:**
```
M4: Guest ticket sale with cash at operator (with Preview printer), ticket login on PC, member login, pending cash order with 4-digit code, and the SessionTicker time engine (TRD §9). Small steps, one feature per reply.
```
**Check yourself:**
1. Operator: sell guest ticket 1 hour, cash → preview ticket shows code + PIN
2. On VM: type code + PIN → PC unlocks, overlay shows ~60 min
3. Wait 2 minutes → overlay shows ~58 min
4. Log out → log in again with same ticket → time is kept
5. Member: "Bayar Tunai" on VM → 4-digit code → operator taps **Terima** → PC unlocks
- [ ] All OK → commit.
---
 
## M5 — QRIS sandbox (about 1 week) → Demo scenario 2
 
First, put keys in (never in a file!):
```powershell
cd src\Warnet.Operator
dotnet user-secrets set "Midtrans:ServerKey" "YOUR_KEY"
dotnet user-secrets set "Midtrans:ClientKey" "YOUR_KEY"
dotnet user-secrets set "Midtrans:SignatureSecretKey" "YOUR_KEY"
```
**Prompt:**
```
M5: Midtrans QRIS sandbox (TRD §11). Register member from lock screen with QRIS. Poll every 3s. Never log keys.
```
**Check yourself:**
1. On VM: "Daftar member" → pick 10h → QR code shows
2. Pay it in the **Midtrans QRIS sandbox simulator** → within ~5 s PC unlocks
3. Let a QR expire → no income added
4. Run `git grep -i "serverkey"` → no real key shows up
- [ ] All OK → commit.
---
 
## M6 — Remote control & time-out (about 1 week) → Demo scenarios 3 & 4
 
**Prompt:**
```
M6: Active apps list, shutdown/restart/lock/logout from operator, app blocklist, 10/5/1 min warnings, 2 min grace, lock on connection loss.
```
**Check yourself:**
1. Open Notepad on VM → operator sees `notepad` in that PC's app list
2. Block `notepad` → Notepad closes on VM
3. Give a session 2 minutes → see the 1-minute warning → at 0 the PC locks, apps still open → add time → resume
4. Close operator app (Keluar) → VM shows `Menghubungkan ke server…` and time does not go down
- [ ] All OK → commit.
---
 
## M7 — F&B (about 1 week) → Demo scenario 6
**Prompt:** `M7: Products with photo, category, price, cost price, stock in, POS with photo grid, stock decreases on sale.`
 
**Check yourself:**
1. Add product "Indomie Goreng", stock 5, with photo
2. Sell 2 in POS → stock shows 3
3. Sell until 0 → product greys out in POS
- [ ] All OK → commit.
---
 
## M8 — Money & reports (about 1 week) → Demo scenario 7
**Prompt:** `M8: Transaction list, void with reason, shift close with cash count, reports per source and operator, Excel export, backup job.`
 
**Check yourself:**
1. Void one sale → original AND void both still visible
2. Close shift, type cash 10.000 less than expected → shows `-Rp10.000` under your name
3. Export report → `.xlsx` opens in Excel with correct totals
4. Click "Backup sekarang" → new file appears in `B:\WarnetBackup`
- [ ] All OK → commit.
---
 
## M9 — Queue, printer, installer, rehearsal (about 1 week)
**Prompt:** `M9: Waiting list with hold timer, real USB 58mm printer, operator installer, and docs/demo-checklist.md.`
 
**Check yourself:**
1. Add "Andi" to Reguler queue → free a Reguler PC → Andi highlighted, 5 min hold timer
2. Print test page → real paper comes out, text fits the width
3. Install operator app from the installer on a clean folder → it starts
4. Run full demo from `docs/demo-checklist.md` with a timer → under 15 minutes
- [ ] Ready to demo to the owner 🎉
---
 
## Useful prompts any time
| When | Paste this |
|---|---|
| You don't understand code | `Explain <file> like I'm new to C#. Short sentences.` |
| Something is broken | `This error happens: <paste>. Find the cause, fix it, explain simply.` |
| Lost track | `Read CLAUDE.md status. Where are we and what is the next small step?` |
| Before you stop for the day | `Update CLAUDE.md "Last thing done" and "Next step", then commit.` |
 