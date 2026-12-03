using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MchoseBatteryTray
{
    internal static class Program
    {
        internal const string QuitEventName = @"Local\MchoseBatteryTray_Quit";
        private static readonly IntPtr DpiAwarenessContextPerMonitorAwareV2 = new IntPtr(-4);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main(string[] args)
        {
            if (args != null && args.Length > 0 &&
                string.Equals(args[0], "--quit", StringComparison.OrdinalIgnoreCase))
            {
                SignalQuit();
                return;
            }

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

        private static void SignalQuit()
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
    }
}
