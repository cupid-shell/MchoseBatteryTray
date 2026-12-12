using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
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
        internal const string AppVersion = "1.0.4";
        private const string AppName = "MchoseBatteryTray";
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const int IdleSkipThresholdMs = 45000;
        private const int DefaultPollIntervalSeconds = 300; // 5 minutes

        private static readonly int[] PollIntervalOptionsSeconds =
        {
            60,      // 1 min
            180,     // 3 min
            300,     // 5 min
            600,     // 10 min
            1800,    // 30 min
            3600,    // 1 hr
            10800,   // 3 hr
            21600,   // 6 hr
            43200,   // 12 hr
            86400    // 24 hr
        };

        private static readonly int[] LowBatteryThresholdOptions = { 0, 10, 15, 20 };

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        private readonly HidBatteryReader _reader = new HidBatteryReader();
        private readonly NotifyIcon _notifyIcon;
        private readonly System.Windows.Forms.Timer _pollTimer;
        private readonly System.Windows.Forms.Timer _idleReturnTimer;
        private readonly SystemEventsListener _eventWindow;
        private readonly EventWaitHandle _quitEvent;
        private readonly RegisteredWaitHandle _quitWaitHandle;
        private readonly SynchronizationContext _uiContext;

        private readonly ToolStripMenuItem _statusMenuItem;
        private readonly ToolStripMenuItem _lastCheckedMenuItem;
        private readonly ToolStripMenuItem _fullChargeAlertMenuItem;
        private readonly ToolStripMenuItem _smoothingMenuItem;
        private readonly ToolStripMenuItem _startupMenuItem;
        private readonly Dictionary<int, ToolStripMenuItem> _intervalItems = new Dictionary<int, ToolStripMenuItem>();
        private readonly Dictionary<int, ToolStripMenuItem> _thresholdItems = new Dictionary<int, ToolStripMenuItem>();

        private DashboardForm _dashboardForm;
        private BatteryReading _lastReading;
        private int? _lastKnownPercent;
        private int? _smoothedDischargePercent;
        private int? _pendingLowerRawPercent;
        private int? _pendingHigherRawPercent;
        private DateTime? _lastUpdatedLocal;
        private DateTime? _lastChargedLocal;
        private int? _lastChargedPercent;
        private Icon _currentIcon;
        private bool _lowAlertShownForCurrentDischarge;
        private bool _fullChargeAlertShownForCurrentCharge;
        private int _pollIntervalSeconds = DefaultPollIntervalSeconds;
        private int _lowBatteryThreshold = 15;
        private bool _fullChargeAlertEnabled = true;
        private bool _dischargeSmoothingEnabled = true;
        private bool _pendingReturnFromIdleRefresh;
        private int _isRefreshing;

        public TrayApplicationContext()
        {
            LoadSettings();

            _statusMenuItem = new ToolStripMenuItem("Checking mouse...") { Enabled = false };
            _lastCheckedMenuItem = new ToolStripMenuItem("Last checked: --") { Enabled = false };
            var openDashboardItem = new ToolStripMenuItem("Open Dashboard", null, (s, e) => ShowDashboard())
            {
                Font = new Font(SystemFonts.MenuFont, FontStyle.Bold)
            };
            var refreshItem = new ToolStripMenuItem("Refresh Now", null, (s, e) => TriggerRefresh());

            var intervalMenu = new ToolStripMenuItem("Poll Interval");
            foreach (int seconds in PollIntervalOptionsSeconds)
            {
                int captured = seconds;
                var item = new ToolStripMenuItem(FormatIntervalLabel(seconds), null, (s, e) => SetPollInterval(captured));
                _intervalItems[seconds] = item;
                intervalMenu.DropDownItems.Add(item);
            }

            var alertMenu = new ToolStripMenuItem("Low Battery Alert");
            foreach (int threshold in LowBatteryThresholdOptions)
            {
                int captured = threshold;
                string label = threshold == 0 ? "Off" : (threshold + "%");
                var item = new ToolStripMenuItem(label, null, (s, e) => SetLowBatteryThreshold(captured));
                _thresholdItems[threshold] = item;
                alertMenu.DropDownItems.Add(item);
            }

            _fullChargeAlertMenuItem = new ToolStripMenuItem("Full Charge Alert (100%)", null, ToggleFullChargeAlert)
            {
                Checked = _fullChargeAlertEnabled
            };

            _smoothingMenuItem = new ToolStripMenuItem("Smooth Discharge Readings", null, ToggleDischargeSmoothing)
            {
                Checked = _dischargeSmoothingEnabled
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
                _lastCheckedMenuItem,
                new ToolStripSeparator(),
                openDashboardItem,
                refreshItem,
                intervalMenu,
                alertMenu,
                _fullChargeAlertMenuItem,
                _smoothingMenuItem,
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
            _notifyIcon.MouseDoubleClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    ShowDashboard();
                }
            };

            UpdateIntervalChecks();
            UpdateThresholdChecks();

            _pollTimer = new System.Windows.Forms.Timer
            {
                Interval = _pollIntervalSeconds * 1000
            };
            _pollTimer.Tick += (s, e) => OnPollTimerTick();
            _pollTimer.Start();

            // Lightweight pure-OS idle check (no HID traffic) active only when a scheduled poll
            // was skipped due to user inactivity, so returning to the PC triggers one fresh read.
            _idleReturnTimer = new System.Windows.Forms.Timer { Interval = 10000 };
            _idleReturnTimer.Tick += (s, e) => OnIdleReturnCheckTick();

            _eventWindow = new SystemEventsListener(() => TriggerRefreshDelayed(1200));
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

            // Render cached state immediately, then perform one startup refresh after USB settles.
            _lastReading = new BatteryReading
            {
                State = MouseConnectionState.Sleeping,
                Percent = _lastKnownPercent,
                ProductName = "MCHOSE G3 V2 Pro",
                Timestamp = _lastUpdatedLocal ?? DateTime.Now
            };
            UpdateIconAndTooltip(_lastReading);
            TriggerRefreshDelayed(2500);
        }

        private void OnPollTimerTick()
        {
            if (GetUserIdleTimeMs() >= IdleSkipThresholdMs)
            {
                // User is idle: avoid waking the mouse or keeping its RF link busy.
                _pendingReturnFromIdleRefresh = true;
                if (!_idleReturnTimer.Enabled)
                {
                    _idleReturnTimer.Start();
                }
                return;
            }

            _pendingReturnFromIdleRefresh = false;
            _idleReturnTimer.Stop();
            TriggerRefresh();
        }

        private void OnIdleReturnCheckTick()
        {
            if (!_pendingReturnFromIdleRefresh)
            {
                _idleReturnTimer.Stop();
                return;
            }

            if (GetUserIdleTimeMs() < 15000)
            {
                _pendingReturnFromIdleRefresh = false;
                _idleReturnTimer.Stop();
                TriggerRefresh();
            }
        }

        private static uint GetUserIdleTimeMs()
        {
            var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            if (!GetLastInputInfo(ref lii))
            {
                return 0;
            }
            unchecked
            {
                return (uint)Environment.TickCount - lii.dwTime;
            }
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (_lastReading != null && (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color))
            {
                UpdateIconAndTooltip(_lastReading);
                if (_dashboardForm != null && !_dashboardForm.IsDisposed)
                {
                    _dashboardForm.ApplyTheme();
                }
            }
        }

        private void TriggerRefreshDelayed(int delayMs)
        {
            Task.Delay(delayMs).ContinueWith(_ =>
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

            SynchronizationContext uiContext = SynchronizationContext.Current ?? _uiContext;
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
            bool settingsChanged = false;

            if (reading.Percent.HasValue)
            {
                int raw = reading.Percent.Value;

                if (reading.IsCharging || reading.State == MouseConnectionState.ConnectedWired)
                {
                    _smoothedDischargePercent = raw;
                    _pendingLowerRawPercent = null;
                    _pendingHigherRawPercent = null;
                    if (reading.IsCharging)
                    {
                        _lastChargedLocal = DateTime.Now;
                        _lastChargedPercent = raw;
                        settingsChanged = true;
                    }
                }
                else if (reading.State == MouseConnectionState.Connected24G)
                {
                    if (_dischargeSmoothingEnabled)
                    {
                        if (!_smoothedDischargePercent.HasValue)
                        {
                            _smoothedDischargePercent = raw;
                            _pendingLowerRawPercent = null;
                            _pendingHigherRawPercent = null;
                        }
                        else if (raw - _smoothedDischargePercent.Value > 8)
                        {
                            // Require 2 consecutive readings to accept a large upward jump on 2.4GHz
                            // (filters out receiver boot/wake cached spikes such as 80%), and never
                            // overwrite LastCharged unless the hardware reports actual charging.
                            if (_pendingHigherRawPercent.HasValue &&
                                Math.Abs(raw - _pendingHigherRawPercent.Value) <= 5)
                            {
                                _smoothedDischargePercent = raw;
                                _pendingHigherRawPercent = null;
                                _pendingLowerRawPercent = null;
                            }
                            else
                            {
                                _pendingHigherRawPercent = raw;
                                TriggerRefreshDelayed(3000);
                            }
                        }
                        else if (raw < _smoothedDischargePercent.Value)
                        {
                            _pendingHigherRawPercent = null;
                            int drop = _smoothedDischargePercent.Value - raw;
                            if (drop >= 3)
                            {
                                _smoothedDischargePercent = raw;
                                _pendingLowerRawPercent = null;
                            }
                            else
                            {
                                if (_pendingLowerRawPercent.HasValue && _pendingLowerRawPercent.Value <= _smoothedDischargePercent.Value - 1)
                                {
                                    _smoothedDischargePercent = Math.Max(raw, _pendingLowerRawPercent.Value);
                                    _pendingLowerRawPercent = null;
                                }
                                else
                                {
                                    _pendingLowerRawPercent = raw;
                                }
                            }
                        }
                        else
                        {
                            _pendingLowerRawPercent = null;
                            _pendingHigherRawPercent = null;
                        }

                        reading.Percent = _smoothedDischargePercent.Value;
                    }
                    else
                    {
                        _smoothedDischargePercent = raw;
                        _pendingLowerRawPercent = null;
                        _pendingHigherRawPercent = null;
                    }
                }

                if (_lastKnownPercent != reading.Percent.Value)
                {
                    _lastKnownPercent = reading.Percent.Value;
                    settingsChanged = true;
                }
                _lastUpdatedLocal = DateTime.Now;
                settingsChanged = true;
            }
            else if (reading.State == MouseConnectionState.Sleeping)
            {
                _pendingReturnFromIdleRefresh = true;
                if (!_idleReturnTimer.Enabled)
                {
                    _idleReturnTimer.Start();
                }
            }

            if (settingsChanged)
            {
                SaveSettings();
            }

            _lastReading = reading;
            UpdateIconAndTooltip(reading);

            // Low battery alert
            if (reading.IsCharging)
            {
                _lowAlertShownForCurrentDischarge = false;
            }
            else if (_lowBatteryThreshold > 0 &&
                     reading.Percent.HasValue &&
                     reading.Percent.Value <= _lowBatteryThreshold &&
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
            else if (reading.Percent.HasValue && reading.Percent.Value > _lowBatteryThreshold + 5)
            {
                _lowAlertShownForCurrentDischarge = false;
            }

            // Full charge alert (100%)
            if (_fullChargeAlertEnabled &&
                reading.Percent.HasValue &&
                reading.Percent.Value >= 100 &&
                !_fullChargeAlertShownForCurrentCharge &&
                (reading.IsCharging || reading.State == MouseConnectionState.ConnectedWired))
            {
                _fullChargeAlertShownForCurrentCharge = true;
                _notifyIcon.ShowBalloonTip(
                    5000,
                    reading.ProductName + " Fully Charged",
                    "Battery has reached 100%. You can unplug the cable.",
                    ToolTipIcon.Info);
            }
            else if (reading.Percent.HasValue && reading.Percent.Value < 96 && !reading.IsCharging)
            {
                _fullChargeAlertShownForCurrentCharge = false;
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
            string timeText = _lastUpdatedLocal.HasValue
                ? _lastUpdatedLocal.Value.ToString("h:mm tt", CultureInfo.InvariantCulture)
                : "--";

            _statusMenuItem.Text = statusText;
            _lastCheckedMenuItem.Text = "Last checked: " + timeText;

            string tooltip = statusText + " • " + timeText;
            if (tooltip.Length > 63)
            {
                string shortName = "G3 V2 Pro";
                string shortStatus = statusText.Replace("MCHOSE G3 V2 Pro", shortName);
                tooltip = shortStatus + " • " + timeText;
                if (tooltip.Length > 63)
                {
                    tooltip = tooltip.Substring(0, 63);
                }
            }
            _notifyIcon.Text = tooltip;

            if (_dashboardForm != null && !_dashboardForm.IsDisposed)
            {
                _dashboardForm.UpdateState(
                    reading,
                    _lastKnownPercent,
                    _lastUpdatedLocal,
                    _lastChargedLocal,
                    _lastChargedPercent);
            }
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

        private static string FormatIntervalLabel(int seconds)
        {
            if (seconds < 3600)
            {
                int mins = seconds / 60;
                return mins == 1 ? "1 minute" : (mins + " minutes");
            }
            int hrs = seconds / 3600;
            return hrs == 1 ? "1 hour" : (hrs + " hours");
        }

        private void ShowDashboard()
        {
            if (_dashboardForm == null || _dashboardForm.IsDisposed)
            {
                _dashboardForm = new DashboardForm(AppVersion, TriggerRefresh, MarkChargedNow);
                _dashboardForm.FormClosed += (s, e) =>
                {
                    _dashboardForm = null;
                };
            }

            _dashboardForm.UpdateState(
                _lastReading,
                _lastKnownPercent,
                _lastUpdatedLocal,
                _lastChargedLocal,
                _lastChargedPercent);

            if (!_dashboardForm.Visible)
            {
                _dashboardForm.Show();
            }
            if (_dashboardForm.WindowState == FormWindowState.Minimized)
            {
                _dashboardForm.WindowState = FormWindowState.Normal;
            }
            _dashboardForm.Activate();
        }

        private void MarkChargedNow()
        {
            _lastChargedLocal = DateTime.Now;
            _lastChargedPercent = _lastKnownPercent;
            SaveSettings();
            if (_dashboardForm != null && !_dashboardForm.IsDisposed)
            {
                _dashboardForm.UpdateState(
                    _lastReading,
                    _lastKnownPercent,
                    _lastUpdatedLocal,
                    _lastChargedLocal,
                    _lastChargedPercent);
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
            foreach (KeyValuePair<int, ToolStripMenuItem> kv in _intervalItems)
            {
                kv.Value.Checked = (kv.Key == _pollIntervalSeconds);
            }
        }

        private void SetLowBatteryThreshold(int threshold)
        {
            _lowBatteryThreshold = threshold;
            _lowAlertShownForCurrentDischarge = false;
            UpdateThresholdChecks();
            SaveSettings();
        }

        private void UpdateThresholdChecks()
        {
            foreach (KeyValuePair<int, ToolStripMenuItem> kv in _thresholdItems)
            {
                kv.Value.Checked = (kv.Key == _lowBatteryThreshold);
            }
        }

        private void ToggleFullChargeAlert(object sender, EventArgs e)
        {
            _fullChargeAlertEnabled = !_fullChargeAlertEnabled;
            _fullChargeAlertMenuItem.Checked = _fullChargeAlertEnabled;
            SaveSettings();
        }

        private void ToggleDischargeSmoothing(object sender, EventArgs e)
        {
            _dischargeSmoothingEnabled = !_dischargeSmoothingEnabled;
            _smoothingMenuItem.Checked = _dischargeSmoothingEnabled;
            _smoothedDischargePercent = null;
            _pendingLowerRawPercent = null;
            _pendingHigherRawPercent = null;
            SaveSettings();
            TriggerRefresh();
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

                    int intVal;
                    bool boolVal;
                    DateTime dtVal;

                    if (key == "PollIntervalSeconds" && int.TryParse(val, out intVal))
                    {
                        if (Array.IndexOf(PollIntervalOptionsSeconds, intVal) >= 0)
                        {
                            _pollIntervalSeconds = intVal;
                        }
                    }
                    else if (key == "LowBatteryThreshold" && int.TryParse(val, out intVal))
                    {
                        if (Array.IndexOf(LowBatteryThresholdOptions, intVal) >= 0)
                        {
                            _lowBatteryThreshold = intVal;
                        }
                    }
                    else if (key == "LowBatteryAlert" && bool.TryParse(val, out boolVal))
                    {
                        _lowBatteryThreshold = boolVal ? 15 : 0;
                    }
                    else if (key == "FullChargeAlert" && bool.TryParse(val, out boolVal))
                    {
                        _fullChargeAlertEnabled = boolVal;
                    }
                    else if (key == "DischargeSmoothing" && bool.TryParse(val, out boolVal))
                    {
                        _dischargeSmoothingEnabled = boolVal;
                    }
                    else if (key == "LastKnownPercent" && int.TryParse(val, out intVal))
                    {
                        if (intVal >= 1 && intVal <= 100)
                        {
                            _lastKnownPercent = intVal;
                            _smoothedDischargePercent = intVal;
                        }
                    }
                    else if (key == "LastUpdatedUtc" && DateTime.TryParse(val, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dtVal))
                    {
                        _lastUpdatedLocal = dtVal.ToLocalTime();
                    }
                    else if (key == "LastChargedUtc" && DateTime.TryParse(val, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dtVal))
                    {
                        _lastChargedLocal = dtVal.ToLocalTime();
                    }
                    else if (key == "LastChargedPercent" && int.TryParse(val, out intVal))
                    {
                        if (intVal >= 1 && intVal <= 100)
                        {
                            _lastChargedPercent = intVal;
                        }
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
                var lines = new List<string>
                {
                    "PollIntervalSeconds=" + _pollIntervalSeconds,
                    "LowBatteryThreshold=" + _lowBatteryThreshold,
                    "FullChargeAlert=" + _fullChargeAlertEnabled,
                    "DischargeSmoothing=" + _dischargeSmoothingEnabled
                };
                if (_lastKnownPercent.HasValue)
                {
                    lines.Add("LastKnownPercent=" + _lastKnownPercent.Value);
                }
                if (_lastUpdatedLocal.HasValue)
                {
                    lines.Add("LastUpdatedUtc=" + _lastUpdatedLocal.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
                }
                if (_lastChargedLocal.HasValue)
                {
                    lines.Add("LastChargedUtc=" + _lastChargedLocal.Value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
                }
                if (_lastChargedPercent.HasValue)
                {
                    lines.Add("LastChargedPercent=" + _lastChargedPercent.Value);
                }
                File.WriteAllLines(path, lines.ToArray());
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
            if (_dashboardForm != null && !_dashboardForm.IsDisposed)
            {
                _dashboardForm.Close();
                _dashboardForm.Dispose();
            }
            _pollTimer.Stop();
            _pollTimer.Dispose();
            _idleReturnTimer.Stop();
            _idleReturnTimer.Dispose();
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
