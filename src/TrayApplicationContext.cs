using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MchoseBatteryTray
{
    internal sealed class TrayApplicationContext : ApplicationContext
    {
        private const string AppName = "MchoseBatteryTray";
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const int LowBatteryThreshold = 15;

        private readonly HidBatteryReader _reader = new HidBatteryReader();
        private readonly NotifyIcon _notifyIcon;
        private readonly System.Windows.Forms.Timer _pollTimer;
        private readonly SystemEventsListener _eventWindow;
        private readonly EventWaitHandle _quitEvent;
        private readonly RegisteredWaitHandle _quitWaitHandle;
        private readonly SynchronizationContext _uiContext;

        private readonly ToolStripMenuItem _statusMenuItem;
        private readonly ToolStripMenuItem _smoothingMenuItem;
        private readonly ToolStripMenuItem _lowAlertMenuItem;
        private readonly ToolStripMenuItem _startupMenuItem;
        private readonly ToolStripMenuItem _interval15Item;
        private readonly ToolStripMenuItem _interval30Item;
        private readonly ToolStripMenuItem _interval60Item;
        private readonly ToolStripMenuItem _interval120Item;

        private BatteryReading _lastReading;
        private int? _lastKnownPercent;
        private int? _smoothedDischargePercent;
        private Icon _currentIcon;
        private bool _lowAlertShownForCurrentDischarge;
        private int _pollIntervalSeconds = 60;
        private bool _lowBatteryAlertEnabled = true;
        private bool _dischargeSmoothingEnabled = true;
        private int _isRefreshing;

        public TrayApplicationContext()
        {
            LoadSettings();

            _statusMenuItem = new ToolStripMenuItem("Checking mouse...") { Enabled = false };
            var refreshItem = new ToolStripMenuItem("Refresh Now", null, (s, e) => TriggerRefresh());

            _interval15Item = new ToolStripMenuItem("15 seconds", null, (s, e) => SetPollInterval(15));
            _interval30Item = new ToolStripMenuItem("30 seconds", null, (s, e) => SetPollInterval(30));
            _interval60Item = new ToolStripMenuItem("60 seconds", null, (s, e) => SetPollInterval(60));
            _interval120Item = new ToolStripMenuItem("2 minutes", null, (s, e) => SetPollInterval(120));

            var intervalMenu = new ToolStripMenuItem("Poll Interval");
            intervalMenu.DropDownItems.AddRange(new ToolStripItem[]
            {
                _interval15Item, _interval30Item, _interval60Item, _interval120Item
            });

            _smoothingMenuItem = new ToolStripMenuItem("Smooth Discharge Readings", null, ToggleDischargeSmoothing)
            {
                Checked = _dischargeSmoothingEnabled
            };

            _lowAlertMenuItem = new ToolStripMenuItem("Low Battery Alert (15%)", null, ToggleLowBatteryAlert)
            {
                Checked = _lowBatteryAlertEnabled
            };

            _startupMenuItem = new ToolStripMenuItem("Start with Windows", null, ToggleStartup)
            {
                Checked = IsStartupEnabled()
            };

            var exitItem = new ToolStripMenuItem("Exit", null, (s, e) => ExitApplication());

            var menu = new ContextMenuStrip();
            menu.Items.AddRange(new ToolStripItem[]
            {
                _statusMenuItem,
                new ToolStripSeparator(),
                refreshItem,
                intervalMenu,
                _smoothingMenuItem,
                _lowAlertMenuItem,
                _startupMenuItem,
                new ToolStripSeparator(),
                exitItem
            });

            _notifyIcon = new NotifyIcon
            {
                Visible = true,
                ContextMenuStrip = menu,
                Text = "MCHOSE G3 V2 Pro: Checking..."
            };
            _notifyIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    TriggerRefresh();
                }
            };

            UpdateIntervalChecks();

            _pollTimer = new System.Windows.Forms.Timer
            {
                Interval = _pollIntervalSeconds * 1000
            };
            _pollTimer.Tick += (s, e) => TriggerRefresh();
            _pollTimer.Start();

            _eventWindow = new SystemEventsListener(TriggerRefreshDelayed);
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            _uiContext = SynchronizationContext.Current;
            _quitEvent = new EventWaitHandle(false, EventResetMode.ManualReset, Program.QuitEventName);
            _quitWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                _quitEvent,
                (state, timedOut) =>
                {
                    if (_uiContext != null)
                    {
                        _uiContext.Post(_ => ExitApplication(), null);
                    }
                    else
                    {
                        ExitApplication();
                    }
                },
                null,
                Timeout.Infinite,
                true);

            // Render initial placeholder icon immediately, then fetch live state asynchronously.
            ApplyReading(new BatteryReading
            {
                State = MouseConnectionState.Sleeping,
                ProductName = "MCHOSE G3 V2 Pro",
                Timestamp = DateTime.Now
            });
            TriggerRefresh();
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (_lastReading != null && (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color))
            {
                UpdateIconAndTooltip(_lastReading);
            }
        }

        private void TriggerRefreshDelayed()
        {
            Task.Delay(1200).ContinueWith(_ =>
            {
                if (_notifyIcon.Visible)
                {
                    TriggerRefresh();
                }
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        private void TriggerRefresh()
        {
            if (Interlocked.CompareExchange(ref _isRefreshing, 1, 0) != 0)
            {
                return;
            }

            SynchronizationContext uiContext = SynchronizationContext.Current;
            Task.Run(() =>
            {
                try
                {
                    return _reader.ReadBattery();
                }
                catch
                {
                    return new BatteryReading
                    {
                        State = MouseConnectionState.Disconnected,
                        ProductName = "MCHOSE G3 V2 Pro",
                        Timestamp = DateTime.Now
                    };
                }
            }).ContinueWith(t =>
            {
                Interlocked.Exchange(ref _isRefreshing, 0);
                if (t.Status == TaskStatus.RanToCompletion && t.Result != null)
                {
                    if (uiContext != null)
                    {
                        uiContext.Post(_ => ApplyReading(t.Result), null);
                    }
                    else
                    {
                        ApplyReading(t.Result);
                    }
                }
            });
        }

        private void ApplyReading(BatteryReading reading)
        {
            if (reading.Percent.HasValue)
            {
                int raw = reading.Percent.Value;
                if (reading.IsCharging || reading.State == MouseConnectionState.ConnectedWired || !_dischargeSmoothingEnabled)
                {
                    _smoothedDischargePercent = raw;
                }
                else if (reading.State == MouseConnectionState.Connected24G)
                {
                    // Clamp small (<= 8%) upward ADC voltage rebounds while discharging on battery,
                    // while still allowing large increases if charged externally off-PC.
                    if (!_smoothedDischargePercent.HasValue ||
                        raw <= _smoothedDischargePercent.Value ||
                        (raw - _smoothedDischargePercent.Value) > 8)
                    {
                        _smoothedDischargePercent = raw;
                    }
                    reading.Percent = _smoothedDischargePercent.Value;
                }

                _lastKnownPercent = reading.Percent.Value;
            }

            _lastReading = reading;
            UpdateIconAndTooltip(reading);

            if (reading.IsCharging)
            {
                _lowAlertShownForCurrentDischarge = false;
            }
            else if (_lowBatteryAlertEnabled &&
                     reading.Percent.HasValue &&
                     reading.Percent.Value <= LowBatteryThreshold &&
                     !_lowAlertShownForCurrentDischarge &&
                     (reading.State == MouseConnectionState.Connected24G || reading.State == MouseConnectionState.ConnectedWired))
            {
                _lowAlertShownForCurrentDischarge = true;
                _notifyIcon.ShowBalloonTip(
                    5000,
                    reading.ProductName + " Low Battery",
                    string.Format("Battery is at {0}%.", reading.Percent.Value),
                    ToolTipIcon.Warning);
            }
            else if (reading.Percent.HasValue && reading.Percent.Value > LowBatteryThreshold + 5)
            {
                _lowAlertShownForCurrentDischarge = false;
            }
        }

        private void UpdateIconAndTooltip(BatteryReading reading)
        {
            Icon nextIcon = TrayIconRenderer.CreateBatteryIcon(reading, _lastKnownPercent);
            Icon prevIcon = _currentIcon;
            _currentIcon = nextIcon;
            _notifyIcon.Icon = nextIcon;
            if (prevIcon != null)
            {
                prevIcon.Dispose();
            }

            string statusText = FormatStatusText(reading);
            _statusMenuItem.Text = statusText;
            _notifyIcon.Text = statusText.Length > 63 ? statusText.Substring(0, 63) : statusText;
        }

        private string FormatStatusText(BatteryReading reading)
        {
            string name = string.IsNullOrEmpty(reading.ProductName) ? "MCHOSE G3 V2 Pro" : reading.ProductName;
            switch (reading.State)
            {
                case MouseConnectionState.ConnectedWired:
                    return string.Format("{0}: {1}% ({2})", name, reading.Percent ?? 0, reading.IsCharging ? "Wired, Charging" : "Wired");
                case MouseConnectionState.Connected24G:
                    return string.Format("{0}: {1}% ({2})", name, reading.Percent ?? 0, reading.IsCharging ? "2.4GHz, Charging" : "2.4GHz");
                case MouseConnectionState.Sleeping:
                    return _lastKnownPercent.HasValue
                        ? string.Format("{0}: Sleeping (Last {1}%)", name, _lastKnownPercent.Value)
                        : string.Format("{0}: Sleeping / Idle", name);
                default:
                    return string.Format("{0}: Disconnected", name);
            }
        }

        private void SetPollInterval(int seconds)
        {
            _pollIntervalSeconds = seconds;
            _pollTimer.Interval = seconds * 1000;
            UpdateIntervalChecks();
            SaveSettings();
            TriggerRefresh();
        }

        private void UpdateIntervalChecks()
        {
            _interval15Item.Checked = _pollIntervalSeconds == 15;
            _interval30Item.Checked = _pollIntervalSeconds == 30;
            _interval60Item.Checked = _pollIntervalSeconds == 60;
            _interval120Item.Checked = _pollIntervalSeconds == 120;
        }

        private void ToggleDischargeSmoothing(object sender, EventArgs e)
        {
            _dischargeSmoothingEnabled = !_dischargeSmoothingEnabled;
            _smoothingMenuItem.Checked = _dischargeSmoothingEnabled;
            _smoothedDischargePercent = null;
            SaveSettings();
            TriggerRefresh();
        }

        private void ToggleLowBatteryAlert(object sender, EventArgs e)
        {
            _lowBatteryAlertEnabled = !_lowBatteryAlertEnabled;
            _lowAlertMenuItem.Checked = _lowBatteryAlertEnabled;
            SaveSettings();
        }

        private void ToggleStartup(object sender, EventArgs e)
        {
            bool enable = !IsStartupEnabled();
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key != null)
                    {
                        if (enable)
                        {
                            key.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
                        }
                        else
                        {
                            key.DeleteValue(AppName, false);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not update startup setting: " + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            _startupMenuItem.Checked = IsStartupEnabled();
        }

        private static bool IsStartupEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        private static string GetSettingsPath()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);
            return Path.Combine(dir, "settings.ini");
        }

        private void LoadSettings()
        {
            try
            {
                string path = GetSettingsPath();
                if (!File.Exists(path)) return;
                foreach (string line in File.ReadAllLines(path))
                {
                    string[] parts = line.Split(new[] { '=' }, 2);
                    if (parts.Length != 2) continue;
                    string key = parts[0].Trim();
                    string val = parts[1].Trim();
                    int interval;
                    bool alert;
                    if (key == "PollIntervalSeconds" && int.TryParse(val, out interval))
                    {
                        if (interval == 15 || interval == 30 || interval == 60 || interval == 120)
                        {
                            _pollIntervalSeconds = interval;
                        }
                    }
                    else if (key == "LowBatteryAlert" && bool.TryParse(val, out alert))
                    {
                        _lowBatteryAlertEnabled = alert;
                    }
                    else if (key == "DischargeSmoothing" && bool.TryParse(val, out alert))
                    {
                        _dischargeSmoothingEnabled = alert;
                    }
                }
            }
            catch
            {
                // Ignore malformed settings and use defaults.
            }
        }

        private void SaveSettings()
        {
            try
            {
                string path = GetSettingsPath();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllLines(path, new[]
                {
                    "PollIntervalSeconds=" + _pollIntervalSeconds,
                    "LowBatteryAlert=" + _lowBatteryAlertEnabled,
                    "DischargeSmoothing=" + _dischargeSmoothingEnabled
                });
            }
            catch
            {
                // Non-fatal.
            }
        }

        private void ExitApplication()
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            if (_quitWaitHandle != null)
            {
                _quitWaitHandle.Unregister(null);
            }
            if (_quitEvent != null)
            {
                _quitEvent.Dispose();
            }
            _pollTimer.Stop();
            _pollTimer.Dispose();
            _eventWindow.DestroyHandle();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            if (_currentIcon != null)
            {
                _currentIcon.Dispose();
                _currentIcon = null;
            }
            ExitThread();
        }

        private sealed class SystemEventsListener : NativeWindow
        {
            private const int WM_POWERBROADCAST = 0x0218;
            private const int PBT_APMRESUMESUSPEND = 0x0007;
            private const int PBT_APMRESUMEAUTOMATIC = 0x0012;
            private const int WM_DEVICECHANGE = 0x0219;
            private const int DBT_DEVICEARRIVAL = 0x8000;
            private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
            private const int DBT_DEVNODES_CHANGED = 0x0007;

            private readonly Action _onEvent;

            public SystemEventsListener(Action onEvent)
            {
                _onEvent = onEvent;
                CreateHandle(new CreateParams());
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_POWERBROADCAST)
                {
                    int w = m.WParam.ToInt32();
                    if (w == PBT_APMRESUMEAUTOMATIC || w == PBT_APMRESUMESUSPEND)
                    {
                        _onEvent();
                    }
                }
                else if (m.Msg == WM_DEVICECHANGE)
                {
                    int w = m.WParam.ToInt32();
                    if (w == DBT_DEVICEARRIVAL || w == DBT_DEVICEREMOVECOMPLETE || w == DBT_DEVNODES_CHANGED)
                    {
                        _onEvent();
                    }
                }
                base.WndProc(ref m);
            }
        }
    }
}
