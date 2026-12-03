using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MchoseBatteryTray
{
    internal static class Program
    {
        internal const string QuitEventName = @"Local\MchoseBatteryTray_Quit";
        private const string AppName = "MchoseBatteryTray";
        private const string DisplayName = "MCHOSE Battery Tray";
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MchoseBatteryTray";

        private static readonly IntPtr DpiAwarenessContextPerMonitorAwareV2 = new IntPtr(-4);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main(string[] args)
        {
            if (HasArg(args, "--quit"))
            {
                SignalQuit();
                return;
            }

            if (HasArg(args, "--uninstall"))
            {
                bool silent = HasArg(args, "--silent") || HasArg(args, "/S");
                bool keepSettings = HasArg(args, "--keep-settings");
                RunUninstall(silent, keepSettings);
                return;
            }

            EnableDpiAwareness();

            bool createdNew;
            using (var mutex = new Mutex(true, @"Local\MchoseBatteryTray_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApplicationContext());
            }
        }

        private static void EnableDpiAwareness()
        {
            try
            {
                if (!SetProcessDpiAwarenessContext(DpiAwarenessContextPerMonitorAwareV2))
                {
                    SetProcessDPIAware();
                }
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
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

        internal static void SignalQuit()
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
                // Not currently running.
            }
        }

        private static void StopOtherInstances()
        {
            SignalQuit();

            int currentPid = Process.GetCurrentProcess().Id;
            DateTime deadline = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < deadline)
            {
                bool anyOther = false;
                foreach (Process proc in Process.GetProcessesByName(AppName))
                {
                    if (proc.Id != currentPid)
                    {
                        anyOther = true;
                        break;
                    }
                }
                if (!anyOther) break;
                Thread.Sleep(150);
            }

            foreach (Process proc in Process.GetProcessesByName(AppName))
            {
                if (proc.Id != currentPid)
                {
                    try { proc.Kill(); } catch { }
                }
            }
            Thread.Sleep(200);
        }

        private static void RunUninstall(bool silent, bool keepSettings)
        {
            if (!silent)
            {
                DialogResult confirm = MessageBox.Show(
                    "Uninstall " + DisplayName + "?\n\nThis will stop the tray icon and remove the application, Start Menu shortcut, and Windows startup entry.",
                    "Uninstall " + DisplayName,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (confirm != DialogResult.Yes)
                {
                    return;
                }
            }

            StopOtherInstances();

            try
            {
                using (RegistryKey runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (runKey != null) runKey.DeleteValue(AppName, false);
                }
            }
            catch { }

            try
            {
                string shortcut = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    AppName + ".lnk");
                if (File.Exists(shortcut)) File.Delete(shortcut);
            }
            catch { }

            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, false);
            }
            catch { }

            if (!keepSettings)
            {
                try
                {
                    string settingsDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        AppName);
                    if (Directory.Exists(settingsDir)) Directory.Delete(settingsDir, true);
                }
                catch { }
            }

            string installDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Programs\" + AppName);
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath) ?? string.Empty;

            if (Directory.Exists(installDir))
            {
                if (exeDir.StartsWith(installDir, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var psi = new ProcessStartInfo
                        {
                            FileName = "cmd.exe",
                            Arguments = "/c ping 127.0.0.1 -n 2 >nul & rmdir /s /q \"" + installDir + "\"",
                            CreateNoWindow = true,
                            UseShellExecute = false,
                            WindowStyle = ProcessWindowStyle.Hidden
                        };
                        Process.Start(psi);
                    }
                    catch { }
                }
                else
                {
                    try { Directory.Delete(installDir, true); } catch { }
                }
            }

            if (!silent)
            {
                MessageBox.Show(
                    DisplayName + " has been completely uninstalled.",
                    "Uninstall Complete",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }
    }
}
