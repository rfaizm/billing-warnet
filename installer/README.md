# Setup files (Alur 11 part 2)

Two setup files, built on the laptop, used on the warnet PCs:

| File | Where | What it does |
|---|---|---|
| `WarnetOperatorSetup.exe` | the cashier PC | program to `C:\Program Files\Warnet`, data in `C:\ProgramData\Warnet`, firewall TCP 5000 (Private only), opens at Windows login, shows this PC's LAN address at the end |
| `WarnetAgentSetup.exe` | every customer PC | account "Pelanggan" + auto-login, lock-down for Pelanggan only, Windows service + lock screen, real restart / shut down from the cashier app |

**Never run them on the developer laptop.** Try them in Windows Sandbox (below) or a VM.

## Build (laptop)

```
powershell -ExecutionPolicy Bypass -File tools\installer\build-installer.ps1
```

Result: `artifacts\installer\` (not in git). The version is only in `Directory.Build.props` (`<Version>`).
The script stops when development things (database, user-secrets, demo accounts, dev PIN / token) would go into a setup.
Inno Setup comes from the NuGet package `Tools.InnoSetup` 7.1.1 (build only, nothing installed in Windows).

## Try in Windows Sandbox (laptop stays unchanged)

Cashier setup (click through it yourself):

```
powershell -ExecutionPolicy Bypass -File tools\sandbox\try-setup.ps1 -Setup Operator
```

Customer-PC setup:

```
powershell -ExecutionPolicy Bypass -File tools\sandbox\try-setup.ps1 -Setup Agent
```

Automatic test (install, upgrade over itself, uninstall, all values back): add `-SelfTest`.
Result: `artifacts\sandbox-setup\logs\selftest-operator.log` / `selftest-agent.log`.

By hand: at the end answer **Tidak, restart nanti**, then double-click `Desktop\scripts\1-alamat-kasir.cmd` (the address to type)
and `Desktop\scripts\2-lihat-layar-pc.cmd` (opens the lock screen with the 6-digit code; close the Sandbox window to stop).

PC pairing test: start the cashier app on the laptop with `$env:WARNET_URLS="http://0.0.0.0:5000"`, open Pengaturan -> PC, then
`try-setup.ps1 -Setup Agent -SelfTest -Pair`. The code appears in `artifacts\sandbox-setup\logs\pc11-kode.png`.

**What the Sandbox cannot show** (Windows 10 Sandbox): after a restart it does not come back, so "restart -> Windows logs in to
Pelanggan by itself -> lock screen / PC BELUM TERDAFTAR" needs a VM or a spare PC.

## On a real customer PC

1. First make sure the PC has an **admin account with a password** (the setup refuses when there is no other admin).
2. Run `WarnetAgentSetup.exe`, tick "Ya, ini PC PELANGGAN", type the cashier address, click **Tes sambungan**.
3. At the end: **Restart sekarang**. Windows logs in to "Pelanggan" and shows **PC BELUM TERDAFTAR** with a code.
4. Cashier app: Pengaturan -> PC -> type the code, number and class.

Many PCs at once (no questions):

```
WarnetAgentSetup.exe /VERYSILENT /SERVER=192.168.1.10 /PCPELANGGAN=ya
```

Without `/PCPELANGGAN=ya` it refuses.

## Maintenance: getting to the admin account on a locked PC

1. In the cashier app: click the PC -> **RESTART** (or restart the PC with its power button).
2. On the PC, **hold the Shift key** while Windows starts, until the normal sign-in screen appears.
3. Choose the admin account and type its password. There is no lock screen and no app blocking in that account.
4. When done: restart again (Windows logs in to Pelanggan by itself).

## What the PC setup changes

Only for the Pelanggan account: Task Manager, Control Panel / Settings, Registry editor, Command Prompt
(`DisableCMD = 2`: the window is blocked but `.bat` game launchers still run), Run, Windows-key shortcuts, taskbar menu,
Lock / Change password / Sign out in Ctrl+Alt+Del.

For the whole PC (Windows has no per-user setting for these; old values are saved and put back on uninstall):
- `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon`: `AutoAdminLogon`, `DefaultUserName`, `DefaultDomainName`;
  `DefaultPassword` and `AutoLogonCount` are removed if present. The password itself is an LSA secret (like Sysinternals Autologon).
- `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System\HideFastUserSwitching = 1` ("Switch user" hidden).

Every old value is written to `C:\ProgramData\Warnet\agent-undo.json` (administrators only) **before** it is changed.
Uninstall puts back exactly those values, removes the service, auto-login and policies, and asks before deleting the
Pelanggan account (default: keep). A failed install puts everything back by itself.
