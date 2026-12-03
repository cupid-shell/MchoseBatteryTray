# MchoseBatteryTray

Lightweight native Windows system tray battery indicator for the **MCHOSE G3 V2 Pro** (and G3 V2) wireless gaming mouse — no M HUB background client required.

## Features

- **Tiny bar + percentage tray icon**: Crisp, DPI-aware taskbar icon showing the exact battery percentage above a color-coded battery bar (adapts automatically to Windows light/dark taskbar themes).
- **2.4GHz & Wired support**: Reads battery status directly via Windows native HID APIs (`hid.dll` / `setupapi.dll`) over the vendor configuration interface (`VID 0x3837`, `PID 0x4245` wireless / `0x418C` wired, Usage Page `0xFF01`, Usage `0x0010`).
- **Low RAM footprint**: Compiled to a standalone native WinForms `.exe` (~15–20 KB) with zero Electron/Chromium runtime overhead.
- **Smart sleep & wake handling**: Preserves the last known battery percentage while the mouse is idle/asleep instead of resetting to `0%`, and refreshes immediately on USB plug/unplug or Windows wake from sleep.
- **Tray menu**:
  - Live status line (e.g. `MCHOSE G3 V2 Pro: 85% (2.4GHz)`)
  - Left-click tray icon or click **Refresh Now** for an immediate update
  - Configurable **Poll Interval** (`15s`, `30s`, `60s`, `2m`)
  - **Low Battery Alert (15%)** toast notification toggle
  - **Start with Windows** toggle (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`)

## Build

No external SDKs are required — Windows includes the .NET Framework 4.x C# compiler (`csc.exe`):

```cmd
build.cmd
```

Output binary: `dist\MchoseBatteryTray.exe`
