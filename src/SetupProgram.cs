using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MchoseBatteryTraySetup
{
    internal static class SetupProgram
    {
        private const string AppName = "MchoseBatteryTray";
        private const string DisplayName = "MCHOSE Battery Tray";
        private const string AppVersion = "1.0.1";
        private const string Publisher = "Avishek Adhikari";
        private const string QuitEventName = @"Local\MchoseBatteryTray_Quit";
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MchoseBatteryTray";

        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool silent = HasArg(args, "--silent") || HasArg(args, "/S");
            bool autoStartArg = HasArg(args, "--autostart");
            bool noLaunch = HasArg(args, "--nolaunch");

            string installDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Programs\" + AppName);
            string targetExe = Path.Combine(installDir, AppName + ".exe");
            bool isUpgrade = File.Exists(targetExe);

            bool enableAutoStart = autoStartArg;

            if (!silent)
            {
                string promptText = isUpgrade
                    ? "Update " + DisplayName + " to v" + AppVersion + "?\n\n" +
                      "Your existing settings and Windows startup preference will be preserved."
                    : "Install " + DisplayName + " v" + AppVersion + "?\n\n" +
                      "This installs a lightweight taskbar battery monitor for the MCHOSE G3 V2 Pro to your user profile (no admin rights required) and registers it in Windows Installed Apps for easy removal.";

                DialogResult installChoice = MessageBox.Show(
                    promptText,
                    (isUpgrade ? "Update " : "Install ") + DisplayName,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information);

                if (installChoice != DialogResult.Yes)
                {
                    return 0;
                }

                if (!autoStartArg && !isUpgrade)
                {
                    DialogResult startupChoice = MessageBox.Show(
                        "Start " + DisplayName + " automatically when you sign in to Windows?",
                        "Startup Option",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);
                    enableAutoStart = (startupChoice == DialogResult.Yes);
                }
            }

            try
            {
                string shortcutPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    AppName + ".lnk");

                StopRunningApp();

                Directory.CreateDirectory(installDir);
                ExtractEmbeddedApp(targetExe);
                CreateShortcut(shortcutPath, targetExe, installDir);
                RegisterUninstall(targetExe, installDir);

                if (enableAutoStart)
                {
                    using (RegistryKey runKey = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                    {
                        if (runKey != null)
                        {
                            runKey.SetValue(AppName, "\"" + targetExe + "\"");
                        }
                    }
                }

                if (!noLaunch)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = targetExe,
                        WorkingDirectory = installDir,
                        UseShellExecute = true
                    });
                }

                if (!silent)
                {
                    MessageBox.Show(
                        DisplayName + " v" + AppVersion + " is now " + (isUpgrade ? "updated" : "installed") + " and running in your taskbar notification area.\n\nYou can uninstall it anytime from Windows Settings > Apps > Installed apps.",
                        (isUpgrade ? "Update" : "Installation") + " Complete",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }

                return 0;
            }
            catch (Exception ex)
            {
                if (!silent)
                {
                    MessageBox.Show(
                        "Installation failed:\n\n" + ex.Message,
                        DisplayName + " Setup Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                return 1;
            }
        }

        private static bool HasArg(string[] args, string target)
        {
            if (args == null) return false;
            foreach (string arg in args)
            {
                if (string.Equals(arg, target, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static void StopRunningApp()
        {
            try
            {
                using (EventWaitHandle quitEvent = EventWaitHandle.OpenExisting(QuitEventName))
                {
                    quitEvent.Set();
                }
            }
            catch (WaitHandleCannotBeOpenedException)
            {
            }

            DateTime deadline = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < deadline && Process.GetProcessesByName(AppName).Length > 0)
            {
                Thread.Sleep(150);
            }

            foreach (Process proc in Process.GetProcessesByName(AppName))
            {
                try { proc.Kill(); } catch { }
            }
            Thread.Sleep(200);
        }

        private static void ExtractEmbeddedApp(string destinationPath)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream resource = asm.GetManifestResourceStream("MchoseBatteryTray.exe"))
            {
                if (resource == null)
                {
                    throw new InvalidOperationException("Embedded application payload not found.");
                }
                using (FileStream fs = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    resource.CopyTo(fs);
                }
            }
        }

        private static void CreateShortcut(string shortcutPath, string targetExe, string workingDir)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;

            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                null,
                shell,
                new object[] { shortcutPath });

            Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetExe });
            shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDir });
            shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "Lightweight battery percentage tray monitor for MCHOSE G3 V2 Pro" });
            shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }

        private static void RegisterUninstall(string targetExe, string installDir)
        {
            long fileBytes = new FileInfo(targetExe).Length;
            int sizeKb = Math.Max(32, (int)Math.Ceiling(fileBytes / 1024.0));

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath))
            {
                if (key == null) return;
                key.SetValue("DisplayName", DisplayName, RegistryValueKind.String);
                key.SetValue("DisplayVersion", AppVersion, RegistryValueKind.String);
                key.SetValue("Publisher", Publisher, RegistryValueKind.String);
                key.SetValue("DisplayIcon", targetExe, RegistryValueKind.String);
                key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
                key.SetValue("UninstallString", "\"" + targetExe + "\" --uninstall", RegistryValueKind.String);
                key.SetValue("QuietUninstallString", "\"" + targetExe + "\" --uninstall --silent", RegistryValueKind.String);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
            }
        }
    }
}
