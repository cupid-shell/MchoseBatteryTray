param(
    [switch]$AutoStart,
    [switch]$NoLaunch,
    [switch]$Silent
)

$ErrorActionPreference = 'Stop'

$AppName = 'MchoseBatteryTray'
$DisplayName = 'MCHOSE Battery Tray'
$AppVersion = '1.0.0'
$Publisher = 'Avishek Adhikari'

$RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$SourceExe = Join-Path $RepoRoot 'dist\MchoseBatteryTray.exe'
$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\$AppName"
$TargetExe = Join-Path $InstallDir "$AppName.exe"
$StartMenuShortcut = Join-Path ([Environment]::GetFolderPath('Programs')) "$AppName.lnk"
$UninstallRegPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$AppName"
$RunRegPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

if (-not (Test-Path $SourceExe)) {
    $BuildScript = Join-Path $RepoRoot 'build.cmd'
    if (-not (Test-Path $BuildScript)) {
        throw "Could not find $SourceExe or $BuildScript."
    }
    Write-Host 'Building MchoseBatteryTray.exe...'
    & cmd.exe /c "`"$BuildScript`""
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $SourceExe)) {
        throw 'Build failed.'
    }
}

# Stop any running instance gracefully so the tray icon disappears cleanly.
$running = Get-Process -Name $AppName -ErrorAction SilentlyContinue
if ($running) {
    $existingPath = $running | Select-Object -First 1 -ExpandProperty Path -ErrorAction SilentlyContinue
    if ($existingPath -and (Test-Path $existingPath)) {
        try { & $existingPath --quit } catch {}
    } elseif (Test-Path $SourceExe) {
        try { & $SourceExe --quit } catch {}
    }

    $deadline = (Get-Date).AddSeconds(3)
    while ((Get-Process -Name $AppName -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 150
    }

    Get-Process -Name $AppName -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 200
}

New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
Copy-Item -Path $SourceExe -Destination $TargetExe -Force

# Copy uninstaller files into the install directory for Add/Remove Programs.
Copy-Item -Path (Join-Path $RepoRoot 'uninstall.ps1') -Destination (Join-Path $InstallDir 'uninstall.ps1') -Force
Copy-Item -Path (Join-Path $RepoRoot 'uninstall.cmd') -Destination (Join-Path $InstallDir 'uninstall.cmd') -Force

# Create Start Menu shortcut.
$wsh = New-Object -ComObject WScript.Shell
$shortcut = $wsh.CreateShortcut($StartMenuShortcut)
$shortcut.TargetPath = $TargetExe
$shortcut.WorkingDirectory = $InstallDir
$shortcut.Description = 'Lightweight battery percentage tray monitor for MCHOSE G3 V2 Pro'
$shortcut.Save()

# Register in Windows Settings -> Apps -> Installed apps (per-user, no admin required).
$installedUninstallPs1 = Join-Path $InstallDir 'uninstall.ps1'
$uninstallCmdLine = "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$installedUninstallPs1`""
$quietUninstallCmdLine = "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$installedUninstallPs1`" -Silent"

New-Item -Path $UninstallRegPath -Force | Out-Null
New-ItemProperty -Path $UninstallRegPath -Name 'DisplayName' -Value $DisplayName -PropertyType String -Force | Out-Null
New-ItemProperty -Path $UninstallRegPath -Name 'DisplayVersion' -Value $AppVersion -PropertyType String -Force | Out-Null
New-ItemProperty -Path $UninstallRegPath -Name 'Publisher' -Value $Publisher -PropertyType String -Force | Out-Null
New-ItemProperty -Path $UninstallRegPath -Name 'DisplayIcon' -Value $TargetExe -PropertyType String -Force | Out-Null
New-ItemProperty -Path $UninstallRegPath -Name 'InstallLocation' -Value $InstallDir -PropertyType String -Force | Out-Null
New-ItemProperty -Path $UninstallRegPath -Name 'UninstallString' -Value $uninstallCmdLine -PropertyType String -Force | Out-Null
New-ItemProperty -Path $UninstallRegPath -Name 'QuietUninstallString' -Value $quietUninstallCmdLine -PropertyType String -Force | Out-Null
New-ItemProperty -Path $UninstallRegPath -Name 'NoModify' -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty -Path $UninstallRegPath -Name 'NoRepair' -Value 1 -PropertyType DWord -Force | Out-Null

$sizeKb = [int][Math]::Ceiling((Get-Item $TargetExe).Length / 1KB)
New-ItemProperty -Path $UninstallRegPath -Name 'EstimatedSize' -Value ([Math]::Max(32, $sizeKb)) -PropertyType DWord -Force | Out-Null

$enableAutoStart = $AutoStart.IsPresent
if (-not $AutoStart.IsPresent -and -not $Silent.IsPresent) {
    $reply = Read-Host 'Start MCHOSE Battery Tray automatically with Windows? [Y/n]'
    if ([string]::IsNullOrWhiteSpace($reply) -or $reply.Trim().ToLowerInvariant().StartsWith('y')) {
        $enableAutoStart = $true
    }
}

if ($enableAutoStart) {
    New-Item -Path $RunRegPath -Force | Out-Null
    New-ItemProperty -Path $RunRegPath -Name $AppName -Value "`"$TargetExe`"" -PropertyType String -Force | Out-Null
}

Write-Host "Installed $DisplayName to: $InstallDir"
Write-Host "Start Menu shortcut: $StartMenuShortcut"
Write-Host 'Registered in Windows Settings -> Apps -> Installed apps.'

if (-not $NoLaunch) {
    Start-Process -FilePath $TargetExe -WorkingDirectory $InstallDir
    Write-Host 'Launched MchoseBatteryTray.'
}
