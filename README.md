# MchoseBatteryTray

Lightweight native Windows taskbar battery indicator for the **MCHOSE G3 V2 Pro** (and G3 V2) wireless gaming mouse — no M HUB background client required.

## Features

- **Tiny bar + percentage tray icon**: Crisp, DPI-aware taskbar icon showing the exact battery percentage above a color-coded battery bar (adapts automatically to Windows light/dark taskbar themes).
- **2.4GHz & Wired support**: Reads battery status directly via Windows native HID APIs (`hid.dll` / `setupapi.dll`) without keeping M HUB running.
- **Low RAM footprint**: Tiny native Windows binary (~30 KB) with zero Electron/Chromium runtime overhead.
- **Smart sleep & wake handling**: Preserves the last known battery percentage while the mouse is idle/asleep instead of resetting to `0%`, and refreshes immediately on USB plug/unplug or Windows wake from sleep.
- **Tray menu**:
  - Live status line (e.g. `MCHOSE G3 V2 Pro: 85% (2.4GHz)`)
  - Left-click tray icon or click **Refresh Now** for an immediate update
  - Configurable **Poll Interval** (`15s`, `30s`, `60s`, `2m`)
  - **Smooth Discharge Readings** toggle (prevents 1–2% voltage-sag bouncing while unplugged)
  - **Low Battery Alert (15%)** toast notification toggle
  - **Start with Windows** toggle

## Install / Update

1. Download **`MchoseBatteryTray-Setup.exe`** from the [**Releases**](https://github.com/cupid-shell/MchoseBatteryTray/releases/latest) page.
2. Double-click **`MchoseBatteryTray-Setup.exe`** to install or update in place (no uninstall needed, no administrator rights required).
   - Installs to `%LocalAppData%\Programs\MchoseBatteryTray\MchoseBatteryTray.exe`
   - Adds a **Start Menu** shortcut (`MchoseBatteryTray`)
   - Registers **MCHOSE Battery Tray** in **Windows Settings -> Apps -> Installed apps**
   - Optionally enables **Start with Windows** and launches the tray icon immediately

*(Silent install flags for scripting: `MchoseBatteryTray-Setup.exe --silent --autostart`)*

## Uninstall

1. Open **Windows Settings -> Apps -> Installed apps**.
2. Search for **MCHOSE Battery Tray** and click **Uninstall**.

*(This gracefully closes the tray icon and removes the application, Start Menu shortcut, startup entry, and saved settings.)*
