@echo off
setlocal
set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Could not find .NET Framework 4.x csc.exe at %CSC%
    exit /b 1
)
if not exist "dist" mkdir "dist"

"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /win32icon:"assets\app.ico" /out:"dist\MchoseBatteryTray.exe" /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll src\Program.cs src\HidBatteryReader.cs src\TrayIconRenderer.cs src\DashboardForm.cs src\TrayApplicationContext.cs
if errorlevel 1 exit /b 1

"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /win32icon:"assets\app.ico" /out:"dist\MchoseBatteryTray-Setup.exe" /resource:"dist\MchoseBatteryTray.exe",MchoseBatteryTray.exe /reference:System.dll /reference:System.Windows.Forms.dll src\SetupProgram.cs
if errorlevel 1 exit /b 1

echo Built dist\MchoseBatteryTray.exe and dist\MchoseBatteryTray-Setup.exe successfully.
