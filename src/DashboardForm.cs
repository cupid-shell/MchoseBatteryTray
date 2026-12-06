using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MchoseBatteryTray
{
    /// <summary>
    /// Lightweight on-demand dashboard showing live battery status, last check time (12h),
    /// last charged date/time, elapsed time since last charge, estimated remaining time,
    /// Light/Dark theme sync, and a manual GitHub release update check.
    /// </summary>
    internal sealed class DashboardForm : Form
    {
        private const string LatestReleaseApiUrl = "https://api.github.com/repos/cupid-shell/MchoseBatteryTray/releases/latest";
        private const string ReleasesPageUrl = "https://github.com/cupid-shell/MchoseBatteryTray/releases/latest";

        private readonly string _appVersion;
        private readonly Action _onRefreshRequested;
        private readonly Action _onMarkChargedRequested;

        private readonly Label _titleLabel;
        private readonly Label _statusBadgeLabel;
        private readonly Label _percentLabel;
        private readonly Panel _barPanel;
        private readonly Panel _divider;
        private readonly Label _lastCheckedKeyLabel;
        private readonly Label _lastCheckedValueLabel;
        private readonly Label _lastChargedKeyLabel;
        private readonly Label _lastChargedValueLabel;
        private readonly Label _elapsedKeyLabel;
        private readonly Label _elapsedValueLabel;
        private readonly Label _estimateKeyLabel;
        private readonly Label _estimateValueLabel;
        private readonly Button _refreshButton;
        private readonly Button _markChargedButton;
        private readonly Button _closeButton;
        private readonly LinkLabel _updateLink;
        private readonly System.Windows.Forms.Timer _elapsedTicker;

        private BatteryReading _reading;
        private int? _lastKnownPercent;
        private DateTime? _lastUpdatedLocal;
        private DateTime? _lastChargedLocal;
        private int? _lastChargedPercent;
        private bool _isLightTheme;
        private bool _checkingUpdates;

        public DashboardForm(string appVersion, Action onRefreshRequested, Action onMarkChargedRequested)
        {
            _appVersion = string.IsNullOrEmpty(appVersion) ? "1.0.3" : appVersion;
            _onRefreshRequested = onRefreshRequested;
            _onMarkChargedRequested = onMarkChargedRequested;

            Text = "MCHOSE Battery Tray";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(390, 368);
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.Dpi;

            try
            {
                Icon exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null)
                {
                    Icon = exeIcon;
                    ShowIcon = true;
                }
            }
            catch
            {
                ShowIcon = false;
            }

            _titleLabel = new Label
            {
                Text = "MCHOSE G3 V2 Pro",
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                Location = new Point(20, 16),
                AutoSize = true
            };

            _statusBadgeLabel = new Label
            {
                Text = "Checking...",
                Font = new Font("Segoe UI", 9f, FontStyle.Regular),
                Location = new Point(20, 42),
                AutoSize = true
            };

            _percentLabel = new Label
            {
                Text = "--%",
                Font = new Font("Segoe UI", 28f, FontStyle.Bold),
                Location = new Point(18, 68),
                Size = new Size(354, 52)
            };

            _barPanel = new Panel
            {
                Location = new Point(20, 126),
                Size = new Size(350, 14)
            };
            _barPanel.Paint += PaintBatteryBar;

            _divider = new Panel
            {
                Location = new Point(20, 156),
                Size = new Size(350, 1)
            };

            _lastCheckedKeyLabel = CreateKeyLabel("Last Checked", 172);
            _lastCheckedValueLabel = CreateValueLabel("--", 172);

            _lastChargedKeyLabel = CreateKeyLabel("Last Charged", 202);
            _lastChargedValueLabel = CreateValueLabel("Not recorded yet", 202);

            _elapsedKeyLabel = CreateKeyLabel("Since Charged", 232);
            _elapsedValueLabel = CreateValueLabel("--", 232);

            _estimateKeyLabel = CreateKeyLabel("Estimated Left", 262);
            _estimateValueLabel = CreateValueLabel("--", 262);

            _refreshButton = new Button
            {
                Text = "Refresh Now",
                Location = new Point(20, 300),
                Size = new Size(112, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            _refreshButton.FlatAppearance.BorderSize = 0;
            _refreshButton.Click += (s, e) =>
            {
                if (_onRefreshRequested != null) _onRefreshRequested();
            };

            _markChargedButton = new Button
            {
                Text = "Mark Charged Now",
                Location = new Point(142, 300),
                Size = new Size(140, 30),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            _markChargedButton.Click += (s, e) =>
            {
                if (_onMarkChargedRequested != null) _onMarkChargedRequested();
            };

            _closeButton = new Button
            {
                Text = "Close",
                Location = new Point(292, 300),
                Size = new Size(78, 30),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            _closeButton.Click += (s, e) => Close();

            _updateLink = new LinkLabel
            {
                Text = "v" + _appVersion + " • Check for updates",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                Location = new Point(20, 340),
                Size = new Size(350, 18),
                TextAlign = ContentAlignment.MiddleRight,
                LinkBehavior = LinkBehavior.HoverUnderline
            };
            _updateLink.LinkClicked += (s, e) => CheckForUpdatesAsync();

            Controls.AddRange(new Control[]
            {
                _titleLabel,
                _statusBadgeLabel,
                _percentLabel,
                _barPanel,
                _divider,
                _lastCheckedKeyLabel,
                _lastCheckedValueLabel,
                _lastChargedKeyLabel,
                _lastChargedValueLabel,
                _elapsedKeyLabel,
                _elapsedValueLabel,
                _estimateKeyLabel,
                _estimateValueLabel,
                _refreshButton,
                _markChargedButton,
                _closeButton,
                _updateLink
            });

            _elapsedTicker = new System.Windows.Forms.Timer { Interval = 60000 };
            _elapsedTicker.Tick += (s, e) => UpdateChargeTimingLabels();
            _elapsedTicker.Start();

            ApplyTheme();
        }

        public void ApplyTheme()
        {
            _isLightTheme = IsLightAppsTheme();

            Color bg = _isLightTheme ? Color.FromArgb(248, 250, 252) : Color.FromArgb(24, 24, 28);
            Color titleFg = _isLightTheme ? Color.FromArgb(15, 23, 42) : Color.FromArgb(248, 250, 252);
            Color mutedFg = _isLightTheme ? Color.FromArgb(100, 116, 139) : Color.FromArgb(161, 161, 170);
            Color valFg = _isLightTheme ? Color.FromArgb(30, 41, 59) : Color.FromArgb(244, 244, 245);
            Color trackBg = _isLightTheme ? Color.FromArgb(226, 232, 240) : Color.FromArgb(39, 39, 46);
            Color dividerBg = _isLightTheme ? Color.FromArgb(226, 232, 240) : Color.FromArgb(48, 48, 56);
            Color secBtnBg = _isLightTheme ? Color.White : Color.FromArgb(46, 46, 54);
            Color secBtnFg = _isLightTheme ? Color.FromArgb(30, 41, 59) : Color.FromArgb(228, 228, 231);
            Color secBtnBorder = _isLightTheme ? Color.FromArgb(203, 213, 225) : Color.FromArgb(68, 68, 78);
            Color linkColor = _isLightTheme ? Color.FromArgb(37, 99, 235) : Color.FromArgb(96, 165, 250);

            BackColor = bg;
            ForeColor = valFg;
            _titleLabel.ForeColor = titleFg;
            _percentLabel.ForeColor = titleFg;
            _barPanel.BackColor = trackBg;
            _divider.BackColor = dividerBg;

            _lastCheckedKeyLabel.ForeColor = mutedFg;
            _lastChargedKeyLabel.ForeColor = mutedFg;
            _elapsedKeyLabel.ForeColor = mutedFg;
            _estimateKeyLabel.ForeColor = mutedFg;

            _lastCheckedValueLabel.ForeColor = valFg;
            _lastChargedValueLabel.ForeColor = valFg;

            _markChargedButton.BackColor = secBtnBg;
            _markChargedButton.ForeColor = secBtnFg;
            _markChargedButton.FlatAppearance.BorderColor = secBtnBorder;

            _closeButton.BackColor = secBtnBg;
            _closeButton.ForeColor = secBtnFg;
            _closeButton.FlatAppearance.BorderColor = secBtnBorder;

            _updateLink.LinkColor = linkColor;
            _updateLink.ActiveLinkColor = linkColor;
            _updateLink.VisitedLinkColor = linkColor;

            UpdateStatusBadgeColors();
            UpdateChargeTimingLabels();
            _barPanel.Invalidate();
        }

        public void UpdateState(
            BatteryReading reading,
            int? lastKnownPercent,
            DateTime? lastUpdatedLocal,
            DateTime? lastChargedLocal,
            int? lastChargedPercent)
        {
            _reading = reading;
            _lastKnownPercent = lastKnownPercent;
            _lastUpdatedLocal = lastUpdatedLocal;
            _lastChargedLocal = lastChargedLocal;
            _lastChargedPercent = lastChargedPercent;

            string name = (reading != null && !string.IsNullOrEmpty(reading.ProductName))
                ? reading.ProductName
                : "MCHOSE G3 V2 Pro";
            _titleLabel.Text = name;

            int? pct = (reading != null && reading.Percent.HasValue) ? reading.Percent : lastKnownPercent;
            bool isDisconnected = reading != null && reading.State == MouseConnectionState.Disconnected;
            _percentLabel.Text = (isDisconnected || !pct.HasValue) ? "--%" : (pct.Value + "%");

            UpdateStatusBadgeColors();

            _lastCheckedValueLabel.Text = lastUpdatedLocal.HasValue
                ? lastUpdatedLocal.Value.ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture)
                : "--";

            UpdateChargeTimingLabels();
            _barPanel.Invalidate();
        }

        private void UpdateStatusBadgeColors()
        {
            Color muted = _isLightTheme ? Color.FromArgb(100, 116, 139) : Color.FromArgb(161, 161, 170);
            Color good = _isLightTheme ? Color.FromArgb(22, 163, 74) : Color.FromArgb(74, 222, 128);
            Color charging = _isLightTheme ? Color.FromArgb(2, 132, 199) : Color.FromArgb(56, 189, 248);
            Color warn = _isLightTheme ? Color.FromArgb(220, 38, 38) : Color.FromArgb(248, 113, 113);

            if (_reading == null)
            {
                _statusBadgeLabel.Text = "Checking...";
                _statusBadgeLabel.ForeColor = muted;
            }
            else if (_reading.IsCharging)
            {
                _statusBadgeLabel.Text = _reading.State == MouseConnectionState.ConnectedWired
                    ? "Wired • Charging"
                    : "2.4GHz • Charging";
                _statusBadgeLabel.ForeColor = charging;
            }
            else if (_reading.State == MouseConnectionState.ConnectedWired)
            {
                _statusBadgeLabel.Text = "Wired • Connected";
                _statusBadgeLabel.ForeColor = good;
            }
            else if (_reading.State == MouseConnectionState.Connected24G)
            {
                _statusBadgeLabel.Text = "2.4GHz Wireless • Active";
                _statusBadgeLabel.ForeColor = good;
            }
            else if (_reading.State == MouseConnectionState.Sleeping)
            {
                _statusBadgeLabel.Text = "Sleeping / Idle (cached reading)";
                _statusBadgeLabel.ForeColor = muted;
            }
            else
            {
                _statusBadgeLabel.Text = "Disconnected";
                _statusBadgeLabel.ForeColor = warn;
            }
        }

        private void UpdateChargeTimingLabels()
        {
            Color normalFg = _isLightTheme ? Color.FromArgb(15, 23, 42) : Color.FromArgb(248, 250, 252);
            Color mutedFg = _isLightTheme ? Color.FromArgb(100, 116, 139) : Color.FromArgb(161, 161, 170);
            Color chargingFg = _isLightTheme ? Color.FromArgb(2, 132, 199) : Color.FromArgb(56, 189, 248);

            if (_reading != null && _reading.IsCharging)
            {
                _lastChargedValueLabel.Text = _lastChargedLocal.HasValue
                    ? _lastChargedLocal.Value.ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture)
                    : "Charging now";
                _elapsedValueLabel.Text = "Currently charging";
                _elapsedValueLabel.ForeColor = chargingFg;
                _estimateValueLabel.Text = "Charging...";
                _estimateValueLabel.ForeColor = chargingFg;
                return;
            }

            if (!_lastChargedLocal.HasValue)
            {
                _lastChargedValueLabel.Text = "Not recorded yet";
                _elapsedValueLabel.Text = "Plug in cable or click Mark Charged";
                _elapsedValueLabel.ForeColor = mutedFg;
                _estimateValueLabel.Text = "Needs 1 charge cycle";
                _estimateValueLabel.ForeColor = mutedFg;
                return;
            }

            string pctSuffix = _lastChargedPercent.HasValue ? (" (" + _lastChargedPercent.Value + "%)") : string.Empty;
            _lastChargedValueLabel.Text = _lastChargedLocal.Value.ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture) + pctSuffix;

            TimeSpan elapsed = DateTime.Now - _lastChargedLocal.Value;
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;

            int days = (int)elapsed.TotalDays;
            int hours = elapsed.Hours;
            int mins = elapsed.Minutes;

            if (days == 0 && hours == 0)
            {
                _elapsedValueLabel.Text = string.Format("0 days, 0 hours ({0} min ago)", mins);
            }
            else
            {
                _elapsedValueLabel.Text = string.Format(
                    "{0} {1}, {2} {3} ago",
                    days, days == 1 ? "day" : "days",
                    hours, hours == 1 ? "hour" : "hours");
            }
            _elapsedValueLabel.ForeColor = normalFg;

            int? currentPct = (_reading != null && _reading.Percent.HasValue) ? _reading.Percent : _lastKnownPercent;
            if (currentPct.HasValue && _lastChargedPercent.HasValue)
            {
                int used = _lastChargedPercent.Value - currentPct.Value;
                if (used >= 5 && elapsed.TotalHours >= 3.0)
                {
                    double hoursPerPercent = elapsed.TotalHours / used;
                    double remainingHours = Math.Max(0, currentPct.Value * hoursPerPercent);
                    int remDays = (int)(remainingHours / 24.0);
                    int remHours = (int)Math.Round(remainingHours % 24.0);
                    if (remHours == 24)
                    {
                        remDays++;
                        remHours = 0;
                    }

                    if (remDays > 0)
                    {
                        _estimateValueLabel.Text = string.Format(
                            "~{0} {1}, {2} {3}",
                            remDays, remDays == 1 ? "day" : "days",
                            remHours, remHours == 1 ? "hour" : "hours");
                    }
                    else
                    {
                        _estimateValueLabel.Text = string.Format("~{0} {1}", remHours, remHours == 1 ? "hour" : "hours");
                    }
                    _estimateValueLabel.ForeColor = normalFg;
                }
                else
                {
                    _estimateValueLabel.Text = "Calculating (need more use)";
                    _estimateValueLabel.ForeColor = mutedFg;
                }
            }
            else
            {
                _estimateValueLabel.Text = "--";
                _estimateValueLabel.ForeColor = mutedFg;
            }
        }

        private void CheckForUpdatesAsync()
        {
            if (_checkingUpdates) return;
            _checkingUpdates = true;
            _updateLink.Text = "Checking GitHub Releases...";
            _updateLink.Enabled = false;

            SynchronizationContext uiContext = SynchronizationContext.Current;
            Task.Run(() =>
            {
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    var req = (HttpWebRequest)WebRequest.Create(LatestReleaseApiUrl);
                    req.UserAgent = "MchoseBatteryTray/" + _appVersion;
                    req.Accept = "application/vnd.github+json";
                    req.Timeout = 8000;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream()))
                    {
                        string json = reader.ReadToEnd();
                        Match tagMatch = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
                        Match urlMatch = Regex.Match(json, "\"html_url\"\\s*:\\s*\"(https://github\\.com/[^\"]+/releases/tag/[^\"]+)\"");
                        if (!tagMatch.Success)
                        {
                            return new Tuple<bool, string, string>(false, null, "Could not parse latest release tag.");
                        }

                        string latestTag = tagMatch.Groups[1].Value.Trim();
                        string url = urlMatch.Success ? urlMatch.Groups[1].Value.Trim() : ReleasesPageUrl;
                        return new Tuple<bool, string, string>(true, latestTag, url);
                    }
                }
                catch (Exception ex)
                {
                    return new Tuple<bool, string, string>(false, null, ex.Message);
                }
            }).ContinueWith(t =>
            {
                if (IsDisposed) return;
                Action finish = () =>
                {
                    if (IsDisposed) return;
                    _checkingUpdates = false;
                    _updateLink.Text = "v" + _appVersion + " • Check for updates";
                    _updateLink.Enabled = true;

                    var result = t.Result;
                    if (!result.Item1)
                    {
                        MessageBox.Show(
                            "Could not check for updates:\n\n" + result.Item3,
                            "MCHOSE Battery Tray",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        return;
                    }

                    string latestTag = result.Item2;
                    string releaseUrl = result.Item3;
                    Version currentVer;
                    Version latestVer;
                    bool hasNewer = false;

                    if (Version.TryParse(_appVersion.TrimStart('v', 'V'), out currentVer) &&
                        Version.TryParse(latestTag.TrimStart('v', 'V'), out latestVer))
                    {
                        hasNewer = latestVer > currentVer;
                    }
                    else
                    {
                        hasNewer = !string.Equals(latestTag.TrimStart('v', 'V'), _appVersion.TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);
                    }

                    if (hasNewer)
                    {
                        DialogResult open = MessageBox.Show(
                            string.Format("A new version ({0}) is available! You are on v{1}.\n\nOpen the GitHub Releases page to download the update?", latestTag, _appVersion),
                            "Update Available",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Information);
                        if (open == DialogResult.Yes)
                        {
                            Process.Start(new ProcessStartInfo { FileName = releaseUrl, UseShellExecute = true });
                        }
                    }
                    else
                    {
                        MessageBox.Show(
                            string.Format("You are on the latest version (v{0}).", _appVersion),
                            "Up to Date",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                };

                if (uiContext != null) uiContext.Post(_ => finish(), null);
                else finish();
            });
        }

        private void PaintBatteryBar(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = _barPanel.Width;
            int h = _barPanel.Height;

            int? pct = (_reading != null && _reading.Percent.HasValue) ? _reading.Percent : _lastKnownPercent;
            bool isDisconnected = _reading != null && _reading.State == MouseConnectionState.Disconnected;
            bool isCharging = _reading != null && _reading.IsCharging;

            Color fillColor = Color.FromArgb(34, 197, 94);
            if (isDisconnected || !pct.HasValue)
            {
                fillColor = _isLightTheme ? Color.FromArgb(148, 163, 184) : Color.FromArgb(82, 82, 91);
            }
            else if (isCharging)
            {
                fillColor = _isLightTheme ? Color.FromArgb(2, 132, 199) : Color.FromArgb(56, 189, 248);
            }
            else if (pct.Value <= 15)
            {
                fillColor = Color.FromArgb(239, 68, 68);
            }
            else if (pct.Value <= 30)
            {
                fillColor = Color.FromArgb(245, 158, 11);
            }

            if (pct.HasValue && !isDisconnected)
            {
                int fillWidth = (int)Math.Round(w * Math.Max(0, Math.Min(100, pct.Value)) / 100.0);
                if (fillWidth > 0)
                {
                    using (var brush = new SolidBrush(fillColor))
                    {
                        g.FillRectangle(brush, 0, 0, fillWidth, h);
                    }
                }
            }
        }

        private static bool IsLightAppsTheme()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val is int)
                        {
                            return (int)val == 1;
                        }
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        private static Label CreateKeyLabel(string text, int top)
        {
            return new Label
            {
                Text = text,
                Font = new Font("Segoe UI", 9f, FontStyle.Regular),
                Location = new Point(20, top),
                Size = new Size(108, 22)
            };
        }

        private static Label CreateValueLabel(string text, int top)
        {
            return new Label
            {
                Text = text,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Location = new Point(130, top - 1),
                Size = new Size(240, 22),
                TextAlign = ContentAlignment.TopRight
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _elapsedTicker.Stop();
                _elapsedTicker.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
