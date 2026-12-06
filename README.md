# MchoseBatteryTray

Lightweight native Windows taskbar battery indicator for the **MCHOSE G3 V2 Pro** (and G3 V2) wireless gaming mouse — no M HUB background client required.

## Features

- **Tiny bar + percentage tray icon**: Crisp, DPI-aware taskbar icon showing the exact battery percentage above a color-coded battery bar (adapts automatically to Windows light/dark taskbar themes).
- **2.4GHz & Wired support**: Reads battery status directly via Windows native HID APIs (`hid.dll` / `setupapi.dll`) without keeping M HUB running.
- **Battery-friendly polling & idle guard**: Checks once at PC startup, skips polling whenever you're idle (`>= 45s`) so the mouse sleeps normally, and runs one refresh when you return from idle/sleep.
- **2-sample discharge smoothing**: Filters split-second 1–2% movement voltage dips while unplugged so the percentage counts down smoothly.
- **On-demand Dashboard window**: Double-click the tray icon (or click **Open Dashboard**) to view current charge, last checked time (12-hour format), when the mouse was **last charged**, **days and hours elapsed**, **estimated remaining battery life**, Windows Light/Dark theme sync, and a manual **Check for updates** link.
- **Tray menu**:
  - Live status line & last checked time (12-hour format, e.g. `4:55 PM`)
  - **Open Dashboard** & **Refresh Now** (single left-click also refreshes)
  - **Poll Interval**: `1m`, `3m`, `5m` (default), `10m`, `30m`, `1hr`, `3hr`, `6hr`, `12hr`, `24hr`
  - **Low Battery Alert**: `Off`, `10%`, `15%`, `20%`
  - **Full Charge Alert (100%)** toggle
  - **Smooth Discharge Readings** toggle
  - **Start with Windows** toggle
- **Remembers last known %**: Restores your last cached percentage across PC reboots until the mouse wakes up.

## Install / Update

1. Download **`MchoseBatteryTray-Setup.exe`** from the [**Releases**](https://github.com/cupid-shell/MchoseBatteryTray/releases/latest) page.
2. Double-click **`MchoseBatteryTray-Setup.exe`** to install or update in place (no uninstall needed, no administrator rights required).
   - Installs to `%LocalAppData%\Programs\MchoseBatteryTray\MchoseBatteryTray.exe`
   - Adds a **Start Menu** shortcut (`MchoseBatteryTray`)
   - Registers **MCHOSE Battery Tray** in **Windows Settings -> Apps -> Installed apps**
   - Preserves existing settings and startup preferences on updates

*(Silent install flags for scripting: `MchoseBatteryTray-Setup.exe --silent --autostart`)*

## Uninstall

1. Open **Windows Settings -> Apps -> Installed apps**.
2. Search for **MCHOSE Battery Tray** and click **Uninstall**.

*(This gracefully closes the tray icon and removes the application, Start Menu shortcut, startup entry, and saved settings.)*
