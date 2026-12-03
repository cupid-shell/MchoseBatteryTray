# MchoseBatteryTray

Lightweight native Windows system tray battery indicator for the **MCHOSE G3 V2 Pro** (and G3 V2) wireless gaming mouse — no M HUB background client required.

## Features

- **Tiny bar + percentage tray icon**: Crisp, DPI-aware taskbar icon showing the exact battery percentage above a color-coded battery bar (adapts automatically to Windows light/dark taskbar themes).
- **2.4GHz & Wired support**: Reads battery status directly via Windows native HID APIs (`hid.dll` / `setupapi.dll`) over the vendor configuration interface (`VID 0x3837`, `PID 0x4245` wireless / `0x418C` wired, Usage Page `0xFF01`, Usage `0x0010`).
- **Low RAM footprint**: Compiles to a tiny standalone native WinForms `.exe` (~26 KB on disk) with zero Electron/Chromium runtime overhead.
- **Smart sleep & wake handling**: Preserves the last known battery percentage while the mouse is idle/asleep instead of resetting to `0%`, and refreshes immediately on USB plug/unplug or Windows wake from sleep.
- **Tray menu**:
  - Live status line (e.g. `MCHOSE G3 V2 Pro: 85% (2.4GHz)`)
  - Left-click tray icon or click **Refresh Now** for an immediate update
  - Configurable **Poll Interval** (`15s`, `30s`, `60s`, `2m`)
  - **Low Battery Alert (15%)** toast notification toggle
  - **Start with Windows** toggle (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`)

## Install

No external SDKs or admin rights are required — Windows includes the .NET Framework 4.x C# compiler (`csc.exe`).

Run **`install.cmd`** (or PowerShell `.\install.ps1`):

```cmd
install.cmd
```

This will:
1. Build `dist\MchoseBatteryTray.exe` (if not already built).
2. Install it per-user to `%LocalAppData%\Programs\MchoseBatteryTray\`.
3. Add a **Start Menu** shortcut (`MchoseBatteryTray`).
4. Register **MCHOSE Battery Tray** in **Windows Settings -> Apps -> Installed apps**.
5. Prompt whether to enable **Start with Windows** (or pass `-AutoStart` / `-Silent`), then launch the tray app.

## Uninstall

You can uninstall safely in either of two ways:

- **Windows Settings:** Open **Settings -> Apps -> Installed apps**, search for **MCHOSE Battery Tray**, and click **Uninstall**.
- **Script:** Run **`uninstall.cmd`** (or `.\uninstall.ps1`).

Uninstalling gracefully closes the running tray icon (avoiding ghost tray icons) and removes the binary, Start Menu shortcut, startup registry entry, Installed Apps entry, and saved settings (`%LocalAppData%\MchoseBatteryTray`). Pass `-KeepSettings` to preserve your settings file.

## Build Only

```cmd
build.cmd
```

Output binary: `dist\MchoseBatteryTray.exe`
