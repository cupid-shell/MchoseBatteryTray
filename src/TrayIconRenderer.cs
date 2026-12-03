using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MchoseBatteryTray
{
    /// <summary>
    /// Renders a crisp DPI-aware taskbar tray icon showing a compact percentage number
    /// above a tiny color-coded battery bar.
    /// </summary>
    internal static class TrayIconRenderer
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static Icon CreateBatteryIcon(BatteryReading reading, int? lastKnownPercent)
        {
            int size = Math.Max(32, SystemInformation.SmallIconSize.Width);
            // Render at 32x32 or 48x48 for sharp scaling in the Windows tray.
            if (size < 32) size = 32;

            bool lightTaskbar = IsLightTaskbar();
            int? displayPercent = reading.Percent ?? lastKnownPercent;
            bool isSleeping = reading.State == MouseConnectionState.Sleeping;
            bool isDisconnected = reading.State == MouseConnectionState.Disconnected;
            bool isCharging = reading.IsCharging && reading.State != MouseConnectionState.Disconnected && reading.State != MouseConnectionState.Sleeping;

            Color textColor;
            Color barFillColor;
            Color barOutlineColor;

            if (isDisconnected)
            {
                textColor = lightTaskbar ? Color.FromArgb(110, 110, 118) : Color.FromArgb(160, 160, 170);
                barFillColor = Color.Transparent;
                barOutlineColor = lightTaskbar ? Color.FromArgb(120, 120, 128) : Color.FromArgb(145, 145, 155);
            }
            else if (isSleeping)
            {
                textColor = lightTaskbar ? Color.FromArgb(95, 95, 105) : Color.FromArgb(175, 175, 185);
                barFillColor = Color.FromArgb(135, 140, 150);
                barOutlineColor = lightTaskbar ? Color.FromArgb(110, 110, 120) : Color.FromArgb(150, 150, 160);
            }
            else if (isCharging)
            {
                textColor = lightTaskbar ? Color.FromArgb(2, 132, 199) : Color.FromArgb(56, 189, 248);
                barFillColor = Color.FromArgb(34, 197, 94);
                barOutlineColor = lightTaskbar ? Color.FromArgb(30, 41, 59) : Color.FromArgb(226, 232, 240);
            }
            else
            {
                int pct = displayPercent ?? 0;
                if (pct <= 15)
                {
                    textColor = lightTaskbar ? Color.FromArgb(220, 38, 38) : Color.FromArgb(248, 113, 113);
                    barFillColor = Color.FromArgb(239, 68, 68);
                }
                else if (pct <= 30)
                {
                    textColor = lightTaskbar ? Color.FromArgb(180, 83, 9) : Color.FromArgb(251, 191, 36);
                    barFillColor = Color.FromArgb(245, 158, 11);
                }
                else
                {
                    textColor = lightTaskbar ? Color.FromArgb(20, 20, 24) : Color.FromArgb(248, 250, 252);
                    barFillColor = Color.FromArgb(34, 197, 94);
                }

                barOutlineColor = lightTaskbar ? Color.FromArgb(55, 65, 81) : Color.FromArgb(203, 213, 225);
            }

            string label = (isDisconnected || !displayPercent.HasValue)
                ? "--"
                : displayPercent.Value.ToString();

            using (var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                // Top area: bold percentage number
                float fontSize = label.Length >= 3 ? size * 0.42f : size * 0.56f;
                var textRect = new RectangleF(-1f, -size * 0.04f, size + 2f, size * 0.68f);

                using (var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var textBrush = new SolidBrush(textColor))
                using (var sf = new StringFormat
                {
                    Alignment = StringAlignment.Center,
                    LineAlignment = StringAlignment.Center,
                    FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip
                })
                {
                    g.DrawString(label, font, textBrush, textRect, sf);
                }

                // Bottom area: tiny battery bar with right-side terminal nub
                float padX = Math.Max(1f, size * 0.06f);
                float nubWidth = Math.Max(2f, size * 0.07f);
                float barY = size * 0.70f;
                float barHeight = Math.Max(6f, size * 0.25f);
                float barWidth = size - (padX * 2f) - nubWidth - 1f;
                float stroke = Math.Max(1.5f, size * 0.055f);

                var bodyRect = new RectangleF(padX, barY, barWidth, barHeight);

                // Subtle backdrop inside battery bar for contrast
                using (var bgBrush = new SolidBrush(Color.FromArgb(lightTaskbar ? 32 : 55, lightTaskbar ? Color.Black : Color.White)))
                {
                    g.FillRectangle(bgBrush, bodyRect);
                }

                // Proportional fill inside battery body
                if (displayPercent.HasValue && !isDisconnected)
                {
                    float innerPad = stroke * 0.85f;
                    float maxFillW = Math.Max(0f, barWidth - innerPad * 2f);
                    float fillW = maxFillW * Math.Max(0f, Math.Min(100, displayPercent.Value)) / 100f;
                    if (fillW > 0.5f)
                    {
                        var fillRect = new RectangleF(
                            bodyRect.X + innerPad,
                            bodyRect.Y + innerPad,
                            Math.Max(1.5f, fillW),
                            Math.Max(2f, barHeight - innerPad * 2f));
                        using (var fillBrush = new SolidBrush(barFillColor))
                        {
                            g.FillRectangle(fillBrush, fillRect);
                        }
                    }
                }

                // Battery outline & terminal nub
                using (var outlinePen = new Pen(barOutlineColor, stroke))
                {
                    g.DrawRectangle(outlinePen, bodyRect.X, bodyRect.Y, bodyRect.Width, bodyRect.Height);
                }

                float nubHeight = barHeight * 0.52f;
                var nubRect = new RectangleF(
                    bodyRect.Right + 0.5f,
                    bodyRect.Y + (barHeight - nubHeight) / 2f,
                    nubWidth,
                    nubHeight);
                using (var nubBrush = new SolidBrush(barOutlineColor))
                {
                    g.FillRectangle(nubBrush, nubRect);
                }

                // Tiny charging dot/accent on top-right when charging
                if (isCharging)
                {
                    float dotSize = Math.Max(4f, size * 0.16f);
                    using (var boltBrush = new SolidBrush(Color.FromArgb(56, 189, 248)))
                    {
                        g.FillEllipse(boltBrush, size - dotSize - 1f, 1f, dotSize, dotSize);
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        private static bool IsLightTaskbar()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("SystemUsesLightTheme");
                        if (val is int)
                        {
                            return (int)val == 1;
                        }
                    }
                }
            }
            catch
            {
                // Default to dark taskbar assumptions on error.
            }
            return false;
        }
    }
}
