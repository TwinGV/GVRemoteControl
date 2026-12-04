# GVRemoteControl

[![.NET](https://img.shields.io/badge/.NET-11.0%20(net11.0--windows)-512BD4)](#tech-stack)
[![WPF-UI](https://img.shields.io/badge/UI-WPF--UI%20Fluent-0078D4)](#features)
[![Platform](https://img.shields.io/badge/Platform-Windows%20x64-0078D4)](#build--publish)

**[English](README.md)** | **[Русский](README.ru.md)**

**GVRemoteControl** is a fast, keyboard-friendly Windows desktop remote administration console built with WPF, WPF-UI (Fluent Dark/Light themes), SQLite, and Active Directory integration. Designed for IT support and system administrators to find workstations in seconds, inspect active user sessions, unlock AD accounts, and launch remote control sessions in one click.

---

## Table of Contents

- [Features](#features)
- [Architecture & Tech Stack](#architecture--tech-stack)
- [Quick Start](#quick-start)
- [Quick Usage Examples](#quick-usage-examples)
- [Keyboard Shortcuts](#keyboard-shortcuts)
- [Settings Reference](#settings-reference)
- [Required Network Ports](#required-network-ports)
- [Data Storage & Security](#data-storage--security)
- [Command-Line Arguments](#command-line-arguments)
- [Build & Publish](#build--publish)
- [Troubleshooting & Logs](#troubleshooting--logs)

---

## Features

### Active Directory Integration & User Linking
- **One-click AD sync** loads enabled computers (`(objectClass=computer)`) and user accounts (`(objectClass=user)`): `sAMAccountName`, `displayName`, `department`, `company`, `title`, `mail`, `telephoneNumber`, OU path, and account lockout flags (`lockoutTime` / `msDS-User-Account-Control-Computed`).
- **Domain login normalization** (`Helpers/LoginNormalizer.cs`): automatically trims spaces, strips `DOMAIN\` prefixes and `@domain.tld` UPN suffixes, and matches logins case-insensitively against cached `AdUsers`.
- **One-click AD account unlock**: highlights locked-out user accounts directly in the table and lets admins unlock them via the Inspector Drawer or row context menu.
- **Preserves custom per-PC metadata** (pinned user, TeamViewer ID, encrypted passwords, favorite flag, preferred method, notes) across AD re-syncs.

### Multi-Threaded Network Scanner & 3-Tier Session Detection
- Configurable parallel scanning (`1–128` threads) with live progress, cancellation (`Ctrl+F5`), single-PC refresh (`F5`), and optional background auto-scan interval.
- Resolves IPv4 via DNS, checks ICMP Ping, probes TCP ports (`5938` TeamViewer, `5900` VNC, `3389` RDP), resolves MAC addresses via `SendARP`, and reads TeamViewer `ClientID` from remote registry when missing.
- **3-tier active user lookup** when a workstation is online:
  1. **WTS (`WTSEnumerateSessions` / `WTSQuerySessionInformation`)** — detects `Active` or `Disconnected` sessions.
  2. **WMI fallback (`Win32_ComputerSystem`)** — queries `SELECT UserName FROM Win32_ComputerSystem` on `\\<Host>\root\cimv2` with a strict 2-second timeout if WTS returns no active user or denies access.
  3. **Remote Registry fallback** — reads `LastLoggedOnUser` from `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI`.
- Tracks session history in SQLite to auto-assign the most frequent user on a workstation when no user is manually pinned.

### Smart Remote Connections & Fallback Chain
- **TeamViewer (`TV`)**: connects in priority order:
  1. `Hostname` (with port `5938` check)
  2. `IpAddress` (with port `5938` check)
  3. `TeamViewer ID` (optional, controlled by `AllowTeamViewerIdConnection`)
  4. Waits up to `TeamViewerWaitSeconds` (default **10s**) for a TeamViewer session window, then optionally falls back to **TightVNC** (`EnableTvToVncFallback`).
- **TightVNC (`VNC` / `VNCViewOnly`)**: resolves `Hostname` → `IpAddress` (port `5900`), writes a temporary `.vnc` options file with VNC DES-encrypted password, launches `tvnviewer.exe -optionsfile=...`, and deletes the temp file after 10 seconds (never leaks passwords in CLI arguments).
- **RDP (`RDP`)**: launches `mstsc.exe /v:<HostName|IpAddress>`.
- **Administrative Share (`Share`)**: opens `\\<HostName|IpAddress>\c$` in Windows Explorer.
- **Wake-on-LAN (`WakeOnLan`)**: sends a UDP magic packet (port `9`) to the workstation's MAC address.
- **Per-row connection state & protocol badge**: the SplitButton displays the effective protocol badge (`TV`, `VNC`, `VNC RO`, `RDP`, `C$`), disables duplicate clicks on that specific row with a `ProgressRing` (`Подключение...`) while connecting, and allows parallel connections to other workstations.

### Fast Search, Inspector Drawer & Productivity UX
- **Instant search with EN ↔ RU keyboard layout correction**: typing `ghbdtn` or `gtnjd` matches Cyrillic names/notes and vice versa across hostname, IP, full name, login, department, OU, and notes.
- **Quick filters**: `All`, `Online`, `Favorites` chips + OU/Department dropdown (last selected OU is saved per workstation).
- **Non-intrusive Inspector Drawer**:
  - Single-click on a row body (with a 230 ms debounce) opens the Inspector; double-clicking a row connects immediately without flashing the drawer.
  - Clicking **Connect**, **Favorite**, **Copy IP**, or **Context Menu** actions triggers immediately without opening the Inspector.
  - Includes live AD user search (by Full Name, login, or department with EN↔RU support) to pin an owner (`IsUserPinned`), «Reset pin», AD user details (`Company`, `Title`, `Department`, `TelephoneNumber`), per-PC TeamViewer ID, preferred method, encrypted passwords, and notes.
- **Row Context Menu**: Connect (Default, TeamViewer, TightVNC, TightVNC View-Only, RDP, `\\PC\c$`, Wake-on-LAN), Copy Hostname / IP / MAC, Refresh PC, and conditional Unlock AD Account.
- **CSV Export**: exports the currently filtered workstation list to UTF-8 BOM semicolon-delimited `.csv` (ready for Russian Excel).
- **System Tray & Window Persistence**: single-instance lock, minimize-to-tray on close, `--minimized` startup support, and automatic window size/position persistence with multi-monitor bounds validation.

---

## Architecture & Tech Stack

- **Target Framework:** `.NET 11` (`net11.0-windows`), C# 13, WPF + WinForms (`NotifyIcon` tray)
- **UI Framework:** `WPF-UI` (`4.3.0`) — `FluentWindow`, Dark & Light themes, Mica backdrop
- **Architecture:** Strict MVVM via `CommunityToolkit.Mvvm` (`8.4.2`)
- **Database:** `Microsoft.Data.Sqlite` (`11.0.0`) with parameterized raw SQL (no EF Core)
- **Active Directory & WMI:** `System.DirectoryServices.AccountManagement` (`11.0.0`), `System.Management` (`11.0.0`)
- **Encryption:** Windows DPAPI (`System.Security.Cryptography.ProtectedData`, `DataProtectionScope.CurrentUser`)

```text
GVRemoteControl/
├── App.xaml(.cs)                 # Startup, --minimized handling, tray, single-instance, crash.log
├── Data/
│   ├── DatabaseInitializer.cs    # Schema, migrations, local/network PRAGMA setup & fallback
│   └── ComputerRepository.cs     # Parameterized SQLite repository
├── Helpers/
│   ├── Converters.cs             # XAML value converters
│   └── LoginNormalizer.cs        # Strips DOMAIN\ and @domain.tld, trims whitespace
├── Models/                       # ComputerItem, AdUserItem, AppSettings, ScanAndConnectHistoryItem
├── Services/                     # AD sync, network scanner, WMI/WTS, launcher, DPAPI, local config, tray, hotkeys
├── ViewModels/                   # MainViewModel, SettingsViewModel
└── Views/                        # MainWindow, InspectorDrawer, SettingsDialog
```

---

## Quick Start

1. **Prerequisites**
   - Windows 10 / 11 (x64)
   - [.NET 11 SDK](https://dotnet.microsoft.com/) (only needed if building from source; published `.exe` is self-contained)
   - Optional remote clients installed on the admin PC:
     - TightVNC Viewer (`C:\Program Files\TightVNC\tvnviewer.exe`)
     - TeamViewer (`C:\Program Files\TeamViewer\TeamViewer.exe`)
2. **First Launch**
   - Run `GVRemoteControl.exe` (on first launch with an empty DB, 5 demo workstations are seeded automatically so you can test the UI immediately).
   - Open **Settings**, configure your AD domain / Search Base DN (or leave blank to auto-detect from `RootDSE`), paths to VNC/TeamViewer, and default passwords.
   - Click **Синхронизировать AD** (Sync AD) — demo workstations are automatically replaced with your real domain computers and users.
   - Click **Сканировать сеть** (Scan Network) to check online status, open ports, MAC addresses, and active users.

---

## Quick Usage Examples

### 1. Keyboard-Driven Daily Support Workflow
1. Press **`Ctrl + Alt + R`** from any application to bring `GVRemoteControl` to the front with the search bar focused.
2. Type a partial surname, username, IP, or PC name (even in the wrong keyboard layout, e.g. `ghbdtn` or `rpey`!).
3. Press **`Down`** to jump into the filtered table, then press **`Enter`** to connect using the default method (or **`Ctrl+1`** / **`Ctrl+2`** / **`Ctrl+3`** / **`Ctrl+4`** for TV / VNC / VNC View-Only / RDP).
4. Press **`Escape`** to close the Inspector / clear search / hide back to the system tray.

### 2. Silent Autostart with Windows (`--minimized`)
Add a shortcut in `shell:startup` (or a Scheduled Task at logon) pointing to:
```bat
"C:\Tools\GVRemoteControl\GVRemoteControl.exe" --minimized
```
The app starts silently in the system tray without flashing on screen or taskbar, and **`Ctrl + Alt + R`** is immediately active.

### 3. Sharing One Database Across Multiple Admins (SMB Share)
1. Open **Settings** → **База данных и локальные файлы** → **Изменить путь к БД...**.
2. Point to a shared UNC path (e.g., `\\fileserver\IT\GVRemoteControl\remote_admin.db`) or mapped network drive.
3. Confirm copying your existing database if creating a new shared file, then restart when prompted.
4. `GVRemoteControl` automatically switches SQLite from `WAL` to `journal_mode=DELETE`, `synchronous=NORMAL`, and `busy_timeout=10000` to prevent WAL corruption over SMB.
> **Note on DPAPI passwords in shared DBs:** Passwords encrypted via Windows DPAPI (`CurrentUser`) on one admin's PC cannot be decrypted on another PC. `DpapiCryptoService` silently ignores decryption errors (`CryptographicException`) instead of crashing, so each admin can configure their own default credentials in Settings.

---

## Keyboard Shortcuts

| Shortcut | Scope | Action |
| :--- | :--- | :--- |
| **`Ctrl + Alt + R`** | Global (OS-wide) | Restore window from tray, bring to front, and focus search |
| **`Ctrl + F`** | Main window | Focus search box and select all text |
| **`Down`** | Search box | Move focus to the computers grid |
| **`Enter`** | Computers grid | Connect to selected PC using its default/effective method |
| **`Double-Click`** | Table row (body) | Connect to clicked PC using its default/effective method |
| **`Single-Click`** | Table row (body) | Open Inspector Drawer for the clicked PC (230 ms debounce) |
| **`Ctrl + 1`** (or `NumPad1`) | Main window | Connect to selected PC via **TeamViewer** |
| **`Ctrl + 2`** (or `NumPad2`) | Main window | Connect to selected PC via **TightVNC (Control)** |
| **`Ctrl + 3`** (or `NumPad3`) | Main window | Connect to selected PC via **TightVNC (View-Only)** |
| **`Ctrl + 4`** (or `NumPad4`) | Main window | Connect to selected PC via **RDP** |
| **`F5`** | Main window | Refresh selected computer (IP, MAC, ports, active user) |
| **`Ctrl + F5`** | Main window | Start or cancel full network scan |
| **`Escape`** | Main window | Step-by-step: Close Inspector → Clear search → Hide to tray |

---

## Settings Reference

### Shared Settings (stored in SQLite `AppSettings`)

| Setting | Default | Description |
| :--- | :--- | :--- |
| **Theme** | `Dark` | UI theme (`Dark` or `Light` Fluent theme). |
| **DefaultConnectMethod** | `VNC` | Global 1-click method (`VNC`, `VNCViewOnly`, `TV`, `RDP`, `Share`). Includes **Apply to all PCs** button to reset individual overrides. |
| **AllowTeamViewerIdConnection** | `false` | Allows falling back to TeamViewer ID (step 3) if hostname and IP are unreachable on port 5938. |
| **EnableTvToVncFallback** | `true` | Automatically falls back to TightVNC if TeamViewer fails to establish a session window within the wait timeout. |
| **TeamViewerWaitSeconds** | `10` | Seconds (`2–60`) to wait for a TeamViewer session window before falling back to VNC. Out-of-range values normalize to `10`. |
| **MinimizeToTrayOnClose** | `true` | Closing the window (`X`) minimizes to the system tray instead of exiting. |
| **VncViewerPath** | `C:\Program Files\TightVNC\tvnviewer.exe` | Path to TightVNC Viewer executable. |
| **TeamViewerPath** | `C:\Program Files\TeamViewer\TeamViewer.exe` | Path to TeamViewer executable. |
| **DefaultTvPassword** | *(empty)* | Global TeamViewer password (encrypted with DPAPI `CurrentUser`). |
| **DefaultVncPassword** | *(empty)* | Global VNC password (encrypted with DPAPI `CurrentUser`). |
| **SubnetCidr** | `192.168.10.0/24` | Subnet CIDR reference field. |
| **AdDomain** | `corp.local` (empty = auto) | Active Directory domain name; leave blank to use current Windows domain. |
| **AdSearchBaseDn** | `DC=corp,DC=local` (empty = auto) | LDAP Search Base DN; leave blank to auto-resolve via `LDAP://RootDSE`. |
| **PingTimeoutMs** | `400` | ICMP ping & DNS lookup timeout in ms (`100–3000`). |
| **PortCheckTimeoutMs** | `350` | TCP port probe timeout in ms (`100–3000`) for ports 5938, 5900, and 3389. |
| **ScanConcurrencyLimit** | `32` | Maximum parallel scan tasks (`1–128`). |
| **AutoScanIntervalSeconds** | `300` | Background auto-scan interval in seconds (`0` disables; active range `10–86400`). |

### Workstation-Local Settings (stored in `local_config.json`)

| Setting | Default | Description |
| :--- | :--- | :--- |
| **CustomDatabasePath** | `null` | Custom local or network (`\\server\share\...`) SQLite file path. When `null`, uses `%LocalAppData%\GVRemoteControl\remote_admin.db`. |
| **Open Data Folder** | — | Opens Explorer highlighting the active `.db` file (`/select`) and local config folder. |
| **WindowLeft / Top / Width / Height / WindowState** | Auto / `CenterScreen` | Saved automatically on close/hide; validated against `VirtualScreen` bounds on startup so windows never open off-screen when monitors change. |
| **LastSelectedOuFilter** | `All` | Restores the last selected OU/Department filter on startup. |

---

## Required Network Ports

To use all scanning, session detection, and remote control features, ensure the following ports are allowed from the admin workstation:

### Target Workstations (Inbound on managed PCs)

| Protocol / Port | Purpose | Used By |
| :--- | :--- | :--- |
| **ICMP (Echo Request / Reply)** | Online status ping check | Network scanner |
| **TCP `5938`** | TeamViewer LAN / direct connection & port availability check | Network scanner, TeamViewer |
| **TCP `5900`** | TightVNC / VNC server connection & port availability check | Network scanner, TightVNC |
| **TCP `3389`** | Remote Desktop Protocol (`mstsc.exe`) & port availability check | Network scanner, RDP |
| **TCP `445`** | Administrative SMB share (`\\<Host>\c$`), Remote Registry over named pipes | Share launcher, Remote Registry |
| **TCP `135` + Dynamic RPC (`49152–65535`)** | WTS session enumeration (`WTSEnumerateSessions`), WMI fallback (`Win32_ComputerSystem`), Remote Registry (`LastLoggedOnUser`, TeamViewer `ClientID`) | Network scanner |
| **UDP `9`** *(outbound broadcast)* | Wake-on-LAN magic packet broadcast (`255.255.255.255:9`) | Wake-on-LAN |

### Infrastructure / Domain Controllers (Outbound from admin PC)

| Protocol / Port | Purpose |
| :--- | :--- |
| **UDP / TCP `53`** | DNS hostname → IPv4 resolution |
| **TCP `389` / `636`** *(LDAP / LDAPS)* | Active Directory computers & users sync (`DirectorySearcher`) and account unlock |
| **TCP / UDP `88`** *(Kerberos)* | Domain authentication for AD sync, WTS, WMI, and SMB |
| **TCP `445`** *(SMB to file server)* | Required only if storing a shared `remote_admin.db` on a UNC share (`\\server\share\...`) |

---

## Data Storage & Security

- **Local Data Directory:** `%LocalAppData%\GVRemoteControl\`
  - `remote_admin.db` — default SQLite database (`WAL` mode, `busy_timeout=5000`).
  - `local_config.json` — workstation-specific config (custom DB path, window geometry, last OU filter).
  - `crash.log` — thread-safe global crash log (`DispatcherUnhandledException`, `AppDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException`).
- **Password Protection:**
  - All stored TV/VNC passwords are encrypted with Windows DPAPI (`ProtectedData.Protect`, `DataProtectionScope.CurrentUser`).
  - TightVNC passwords are never passed on the command line — a temporary `.vnc` options file is written to `%TEMP%` and deleted 10 seconds after launch.

---

## Command-Line Arguments

| Argument | Description |
| :--- | :--- |
| `--minimized` / `/minimized` | Starts the app hidden in the system tray with global hotkeys (`Ctrl+Alt+R`) registered and zero window flicker. |

---

## Build & Publish

### Debug Build
```powershell
dotnet build .\GVRemoteControl.csproj
```

### Single-File Self-Contained Release (`win-x64`)
Run the included publish script:
```powershell
.\publish.ps1
```
This cleans `ReleaseBuild\`, publishes a self-contained single-file executable (`win-x64`, `IncludeAllContentForSelfExtract=true`, `PublishTrimmed=false`), and outputs `ReleaseBuild\GVRemoteControl.exe`.

---

## Troubleshooting & Logs

- **Application errors / unexpected exceptions:** Check `%LocalAppData%\GVRemoteControl\crash.log` for full timestamps, exception types, inner exceptions, and stack traces. Unhandled UI-thread errors also show an error dialog with the log path.
- **Network DB temporarily offline:** If the configured UNC/network database path is unreachable at startup, `GVRemoteControl` automatically falls back to `%LocalAppData%\GVRemoteControl\remote_admin.db` and shows a warning in the status bar and Settings dialog.
- **WMI / Remote Registry user detection fails:** Ensure Remote RPC / WMI (`root\cimv2`) and Remote Registry services are reachable with your admin credentials; `GVRemoteControl` silently falls through WTS → WMI → Remote Registry without failing the scan.
