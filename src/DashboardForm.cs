using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace MchoseBatteryTray
{
    /// <summary>
    /// Lightweight on-demand dashboard showing live battery status, last check time (12h),
    /// last charged date/time, and elapsed days & hours since the mouse was last charged.
    /// </summary>
    internal sealed class DashboardForm : Form
    {
        private readonly Action _onRefreshRequested;
        private readonly Action _onMarkChargedRequested;

        private readonly Label _titleLabel;
        private readonly Label _statusBadgeLabel;
        private readonly Label _percentLabel;
        private readonly Panel _barPanel;
        private readonly Label _lastCheckedValueLabel;
        private readonly Label _lastChargedValueLabel;
        private readonly Label _elapsedValueLabel;
        private readonly Button _refreshButton;
        private readonly Button _markChargedButton;
        private readonly System.Windows.Forms.Timer _elapsedTicker;

        private BatteryReading _reading;
        private int? _lastKnownPercent;
        private DateTime? _lastUpdatedLocal;
        private DateTime? _lastChargedLocal;
        private int? _lastChargedPercent;

        public DashboardForm(Action onRefreshRequested, Action onMarkChargedRequested)
        {
            _onRefreshRequested = onRefreshRequested;
            _onMarkChargedRequested = onMarkChargedRequested;

            Text = "MCHOSE Battery Tray";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ShowIcon = false;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(380, 315);
            BackColor = Color.FromArgb(24, 24, 28);
            ForeColor = Color.FromArgb(244, 244, 245);
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.Dpi;

            _titleLabel = new Label
            {
                Text = "MCHOSE G3 V2 Pro",
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                ForeColor = Color.FromArgb(248, 250, 252),
                Location = new Point(20, 16),
                AutoSize = true
            };

            _statusBadgeLabel = new Label
            {
                Text = "Checking...",
                Font = new Font("Segoe UI", 9f, FontStyle.Regular),
                ForeColor = Color.FromArgb(161, 161, 170),
                Location = new Point(20, 42),
                AutoSize = true
            };

            _percentLabel = new Label
            {
                Text = "--%",
                Font = new Font("Segoe UI", 28f, FontStyle.Bold),
                ForeColor = Color.FromArgb(248, 250, 252),
                Location = new Point(18, 68),
                Size = new Size(344, 52)
            };

            _barPanel = new Panel
            {
                Location = new Point(20, 126),
                Size = new Size(340, 14),
                BackColor = Color.FromArgb(39, 39, 46)
            };
            _barPanel.Paint += PaintBatteryBar;

            var divider = new Panel
            {
                Location = new Point(20, 156),
                Size = new Size(340, 1),
                BackColor = Color.FromArgb(48, 48, 56)
            };

            Label lastCheckedTitle = CreateKeyLabel("Last Checked", 172);
            _lastCheckedValueLabel = CreateValueLabel("--", 172);

            Label lastChargedTitle = CreateKeyLabel("Last Charged", 202);
            _lastChargedValueLabel = CreateValueLabel("Not recorded yet", 202);

            Label elapsedTitle = CreateKeyLabel("Since Charged", 232);
            _elapsedValueLabel = CreateValueLabel("--", 232);

            _refreshButton = new Button
            {
                Text = "Refresh Now",
                Location = new Point(20, 268),
                Size = new Size(110, 30),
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
                Location = new Point(140, 268),
                Size = new Size(134, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(46, 46, 54),
                ForeColor = Color.FromArgb(228, 228, 231),
                Cursor = Cursors.Hand
            };
            _markChargedButton.FlatAppearance.BorderColor = Color.FromArgb(68, 68, 78);
            _markChargedButton.Click += (s, e) =>
            {
                if (_onMarkChargedRequested != null) _onMarkChargedRequested();
            };

            var closeButton = new Button
            {
                Text = "Close",
                Location = new Point(284, 268),
                Size = new Size(76, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(46, 46, 54),
                ForeColor = Color.FromArgb(228, 228, 231),
                Cursor = Cursors.Hand
            };
            closeButton.FlatAppearance.BorderColor = Color.FromArgb(68, 68, 78);
            closeButton.Click += (s, e) => Close();

            Controls.AddRange(new Control[]
            {
                _titleLabel,
                _statusBadgeLabel,
                _percentLabel,
                _barPanel,
                divider,
                lastCheckedTitle,
                _lastCheckedValueLabel,
                lastChargedTitle,
                _lastChargedValueLabel,
                elapsedTitle,
                _elapsedValueLabel,
                _refreshButton,
                _markChargedButton,
                closeButton
            });

            _elapsedTicker = new System.Windows.Forms.Timer { Interval = 60000 };
            _elapsedTicker.Tick += (s, e) => UpdateChargeTimingLabels();
            _elapsedTicker.Start();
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

            if (reading == null)
            {
                _statusBadgeLabel.Text = "Checking...";
                _statusBadgeLabel.ForeColor = Color.FromArgb(161, 161, 170);
            }
            else if (reading.IsCharging)
            {
                _statusBadgeLabel.Text = reading.State == MouseConnectionState.ConnectedWired
                    ? "Wired • Charging"
                    : "2.4GHz • Charging";
                _statusBadgeLabel.ForeColor = Color.FromArgb(56, 189, 248);
            }
            else if (reading.State == MouseConnectionState.ConnectedWired)
            {
                _statusBadgeLabel.Text = "Wired • Connected";
                _statusBadgeLabel.ForeColor = Color.FromArgb(74, 222, 128);
            }
            else if (reading.State == MouseConnectionState.Connected24G)
            {
                _statusBadgeLabel.Text = "2.4GHz Wireless • Active";
                _statusBadgeLabel.ForeColor = Color.FromArgb(74, 222, 128);
            }
            else if (reading.State == MouseConnectionState.Sleeping)
            {
                _statusBadgeLabel.Text = "Sleeping / Idle (cached reading)";
                _statusBadgeLabel.ForeColor = Color.FromArgb(161, 161, 170);
            }
            else
            {
                _statusBadgeLabel.Text = "Disconnected";
                _statusBadgeLabel.ForeColor = Color.FromArgb(248, 113, 113);
            }

            _lastCheckedValueLabel.Text = lastUpdatedLocal.HasValue
                ? lastUpdatedLocal.Value.ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture)
                : "--";

            UpdateChargeTimingLabels();
            _barPanel.Invalidate();
        }

        private void UpdateChargeTimingLabels()
        {
            if (_reading != null && _reading.IsCharging)
            {
                _lastChargedValueLabel.Text = _lastChargedLocal.HasValue
                    ? _lastChargedLocal.Value.ToString("MMM d, yyyy h:mm tt", CultureInfo.InvariantCulture)
                    : "Charging now";
                _elapsedValueLabel.Text = "Currently charging";
                _elapsedValueLabel.ForeColor = Color.FromArgb(56, 189, 248);
                return;
            }

            if (!_lastChargedLocal.HasValue)
            {
                _lastChargedValueLabel.Text = "Not recorded yet";
                _elapsedValueLabel.Text = "Plug in cable or click Mark Charged";
                _elapsedValueLabel.ForeColor = Color.FromArgb(161, 161, 170);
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
                string dayWord = days == 1 ? "day" : "days";
                string hourWord = hours == 1 ? "hour" : "hours";
                _elapsedValueLabel.Text = string.Format("{0} {1}, {2} {3} ago", days, dayWord, hours, hourWord);
            }
            _elapsedValueLabel.ForeColor = Color.FromArgb(248, 250, 252);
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
                fillColor = Color.FromArgb(82, 82, 91);
            }
            else if (isCharging)
            {
                fillColor = Color.FromArgb(56, 189, 248);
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

        private static Label CreateKeyLabel(string text, int top)
        {
            return new Label
            {
                Text = text,
                Font = new Font("Segoe UI", 9f, FontStyle.Regular),
                ForeColor = Color.FromArgb(161, 161, 170),
                Location = new Point(20, top),
                Size = new Size(105, 22)
            };
        }

        private static Label CreateValueLabel(string text, int top)
        {
            return new Label
            {
                Text = text,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(244, 244, 245),
                Location = new Point(128, top - 1),
                Size = new Size(234, 22),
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
