param(
    [switch]$Silent,
    [switch]$KeepSettings
)

$ErrorActionPreference = 'Stop'

$AppName = 'MchoseBatteryTray'
$DisplayName = 'MCHOSE Battery Tray'
$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\$AppName"
$InstalledExe = Join-Path $InstallDir "$AppName.exe"
$SettingsDir = Join-Path $env:LOCALAPPDATA $AppName
$StartMenuShortcut = Join-Path ([Environment]::GetFolderPath('Programs')) "$AppName.lnk"
$UninstallRegPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$AppName"
$RunRegPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

if (-not $Silent) {
    Add-Type -AssemblyName System.Windows.Forms
    $result = [System.Windows.Forms.MessageBox]::Show(
        "Uninstall $DisplayName?`n`nThis will stop the tray icon and remove the application, Start Menu shortcut, and Windows startup entry.",
        "Uninstall $DisplayName",
        [System.Windows.Forms.MessageBoxButtons]::YesNo,
        [System.Windows.Forms.MessageBoxIcon]::Question
    )
    if ($result -ne [System.Windows.Forms.DialogResult]::Yes) {
        exit 0
    }
}

# Stop running tray instance gracefully first.
$running = Get-Process -Name $AppName -ErrorAction SilentlyContinue
if ($running) {
    $runningPath = $running | Select-Object -First 1 -ExpandProperty Path -ErrorAction SilentlyContinue
    if ($runningPath -and (Test-Path $runningPath)) {
        try { & $runningPath --quit } catch {}
    } elseif (Test-Path $InstalledExe) {
        try { & $InstalledExe --quit } catch {}
    }

    $deadline = (Get-Date).AddSeconds(3)
    while ((Get-Process -Name $AppName -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 150
    }

    Get-Process -Name $AppName -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 250
}

# Remove Windows Startup entry.
if (Test-Path $RunRegPath) {
    Remove-ItemProperty -Path $RunRegPath -Name $AppName -ErrorAction SilentlyContinue
}

# Remove Start Menu shortcut.
if (Test-Path $StartMenuShortcut) {
    Remove-Item -Path $StartMenuShortcut -Force -ErrorAction SilentlyContinue
}

# Remove Installed Apps registry key.
if (Test-Path $UninstallRegPath) {
    Remove-Item -Path $UninstallRegPath -Recurse -Force -ErrorAction SilentlyContinue
}

# Remove saved user settings unless requested to keep.
if (-not $KeepSettings -and (Test-Path $SettingsDir)) {
    Remove-Item -Path $SettingsDir -Recurse -Force -ErrorAction SilentlyContinue
}

# Remove installed application directory (handle self-deletion when run from inside $InstallDir).
if (Test-Path $InstallDir) {
    $scriptPath = $MyInvocation.MyCommand.Path
    $runningInsideInstallDir = $scriptPath -and ($scriptPath.StartsWith($InstallDir, [System.StringComparison]::OrdinalIgnoreCase))

    if (Test-Path $InstalledExe) {
        Remove-Item -Path $InstalledExe -Force -ErrorAction SilentlyContinue
    }

    if ($runningInsideInstallDir) {
        $cleanupCmd = "ping 127.0.0.1 -n 2 >nul & rmdir /s /q `"$InstallDir`""
        Start-Process -FilePath 'cmd.exe' -ArgumentList '/c', $cleanupCmd -WindowStyle Hidden
    } else {
        Remove-Item -Path $InstallDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "Uninstalled $DisplayName cleanly."

if (-not $Silent) {
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show(
        "$DisplayName has been completely uninstalled.",
        "Uninstall Complete",
        [System.Windows.Forms.MessageBoxButtons]::OK,
        [System.Windows.Forms.MessageBoxIcon]::Information
    ) | Out-Null
}
