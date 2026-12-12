using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MchoseBatteryTray
{
    internal enum MouseConnectionState
    {
        Connected24G,
        ConnectedWired,
        Sleeping,
        Disconnected
    }

    internal sealed class BatteryReading
    {
        public MouseConnectionState State { get; set; }
        public int? Percent { get; set; }
        public bool IsCharging { get; set; }
        public string ProductName { get; set; }
        public DateTime Timestamp { get; set; }
    }

    /// <summary>
    /// Reads live battery and connection status from MCHOSE G3 V2 / G3 V2 Pro mice
    /// over their vendor-defined HID interface (VID 0x3837, Usage Page 0xFF01, Usage 0x0010).
    /// </summary>
    internal sealed class HidBatteryReader
    {
        private const ushort VendorIdMchose = 0x3837;
        private const ushort PidG3V2Wired = 0x418C;
        private const ushort PidG3V2Wireless = 0x4245;
        private const ushort UsagePageConfig = 0xFF01;
        private const ushort UsageConfig = 0x0010;

        private const byte FrameHeaderResponse = 0xAA;
        private const byte CmdOnlineStatus = 0xED;
        private const byte CmdBatteryStatus = 0x30;

        private const uint DIGCF_PRESENT = 0x02;
        private const uint DIGCF_DEVICEINTERFACE = 0x10;
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x01;
        private const uint FILE_SHARE_WRITE = 0x02;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_OVERLAPPED = 0x40000000;

        private static readonly byte[] CmdOnlinePayload = { 0x55, CmdOnlineStatus };
        private static readonly byte[] CmdBatteryPayload = { 0x55, CmdBatteryStatus, 0xA5, 0x0B, 0x2E, 0x01, 0x01, 0x01, 0x00, 0x00 };

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct SP_DEVICE_INTERFACE_DETAIL_DATA
        {
            public int cbSize;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 512)]
            public string DevicePath;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        private sealed class HidCandidate
        {
            public string Path { get; set; }
            public ushort ProductId { get; set; }
            public ushort InputLen { get; set; }
            public ushort OutputLen { get; set; }
            public string ProductName { get; set; }
            public bool IsWired { get; set; }
        }

        [DllImport("hid.dll")]
        private static extern void HidD_GetHidGuid(out Guid hidGuid);

        [DllImport("hid.dll")]
        private static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);

        [DllImport("hid.dll")]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);

        [DllImport("hid.dll")]
        private static extern bool HidD_FreePreparsedData(IntPtr p);

        [DllImport("hid.dll")]
        private static extern int HidP_GetCaps(IntPtr p, out HIDP_CAPS c);

        [DllImport("hid.dll")]
        private static extern bool HidD_GetProductString(SafeFileHandle h, byte[] buf, int len);

        [DllImport("hid.dll")]
        private static extern bool HidD_FlushQueue(SafeFileHandle h);

        [DllImport("setupapi.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr hw, uint flags);

        [DllImport("setupapi.dll", CharSet = CharSet.Auto)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr info, IntPtr d, ref Guid g, uint idx, ref SP_DEVICE_INTERFACE_DATA data);

        [DllImport("setupapi.dll", CharSet = CharSet.Auto)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr info, ref SP_DEVICE_INTERFACE_DATA data, ref SP_DEVICE_INTERFACE_DETAIL_DATA detail, int size, out int req, IntPtr devInfo);

        [DllImport("setupapi.dll")]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr info);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CancelIoEx(SafeFileHandle hFile, IntPtr lpOverlapped);

        public BatteryReading ReadBattery()
        {
            List<HidCandidate> candidates = FindCandidates();
            if (candidates.Count == 0)
            {
                return new BatteryReading
                {
                    State = MouseConnectionState.Disconnected,
                    ProductName = "MCHOSE G3 V2 Pro",
                    Timestamp = DateTime.Now
                };
            }

            foreach (HidCandidate candidate in candidates)
            {
                BatteryReading reading = TryQueryCandidate(candidate);
                if (reading != null)
                {
                    return reading;
                }
            }

            return new BatteryReading
            {
                State = MouseConnectionState.Sleeping,
                ProductName = candidates[0].ProductName,
                Timestamp = DateTime.Now
            };
        }

        private static List<HidCandidate> FindCandidates()
        {
            var list = new List<HidCandidate>();
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);

            IntPtr info = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (info == IntPtr.Zero || info == new IntPtr(-1))
            {
                return list;
            }

            try
            {
                var ifData = new SP_DEVICE_INTERFACE_DATA();
                ifData.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));

                for (uint i = 0; SetupDiEnumDeviceInterfaces(info, IntPtr.Zero, ref hidGuid, i, ref ifData); i++)
                {
                    var detail = new SP_DEVICE_INTERFACE_DETAIL_DATA();
                    detail.cbSize = (IntPtr.Size == 8) ? 8 : 6;
                    int req;
                    if (!SetupDiGetDeviceInterfaceDetail(info, ref ifData, ref detail, Marshal.SizeOf(detail), out req, IntPtr.Zero))
                    {
                        continue;
                    }

                    string path = detail.DevicePath;
                    if (string.IsNullOrEmpty(path) || path.IndexOf("vid_3837", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    using (SafeFileHandle probe = CreateFile(path, 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
                    {
                        if (probe.IsInvalid) continue;

                        var attr = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES)) };
                        if (!HidD_GetAttributes(probe, ref attr) || attr.VendorID != VendorIdMchose)
                        {
                            continue;
                        }

                        IntPtr preparsed;
                        if (!HidD_GetPreparsedData(probe, out preparsed)) continue;
                        HIDP_CAPS caps;
                        try
                        {
                            HidP_GetCaps(preparsed, out caps);
                        }
                        finally
                        {
                            HidD_FreePreparsedData(preparsed);
                        }

                        if (caps.UsagePage != UsagePageConfig || caps.Usage != UsageConfig ||
                            caps.InputReportByteLength < 65 || caps.OutputReportByteLength < 65)
                        {
                            continue;
                        }

                        byte[] prodBuf = new byte[256];
                        string prodName = HidD_GetProductString(probe, prodBuf, prodBuf.Length)
                            ? System.Text.Encoding.Unicode.GetString(prodBuf).TrimEnd('\0').Trim()
                            : "MCHOSE G3 V2 Pro";
                        if (string.IsNullOrEmpty(prodName)) prodName = "MCHOSE G3 V2 Pro";

                        list.Add(new HidCandidate
                        {
                            Path = path,
                            ProductId = attr.ProductID,
                            InputLen = caps.InputReportByteLength,
                            OutputLen = caps.OutputReportByteLength,
                            ProductName = prodName,
                            IsWired = attr.ProductID != PidG3V2Wireless
                        });
                    }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(info);
            }

            // Prefer wired connection first (e.g. while charging alongside 2.4G dongle), then 2.4G wireless.
            list.Sort((a, b) =>
            {
                int scoreA = a.ProductId == PidG3V2Wired ? 0 : (a.ProductId != PidG3V2Wireless ? 1 : 2);
                int scoreB = b.ProductId == PidG3V2Wired ? 0 : (b.ProductId != PidG3V2Wireless ? 1 : 2);
                return scoreA.CompareTo(scoreB);
            });

            return list;
        }

        private static BatteryReading TryQueryCandidate(HidCandidate candidate)
        {
            using (SafeFileHandle handle = CreateFile(
                candidate.Path,
                GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_OVERLAPPED,
                IntPtr.Zero))
            {
                if (handle.IsInvalid)
                {
                    return null;
                }

                using (var fs = new FileStream(handle, FileAccess.ReadWrite, 1, true))
                {
                    if (!candidate.IsWired)
                    {
                        byte[] onlineResp = SendAndReceive(handle, fs, candidate.InputLen, candidate.OutputLen, CmdOnlinePayload, CmdOnlineStatus, 250);
                        if (onlineResp == null || onlineResp[8] == 0)
                        {
                            return new BatteryReading
                            {
                                State = MouseConnectionState.Sleeping,
                                ProductName = candidate.ProductName,
                                Timestamp = DateTime.Now
                            };
                        }
                    }

                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (attempt > 0) Thread.Sleep(40);
                        byte[] batResp = SendAndReceive(handle, fs, candidate.InputLen, candidate.OutputLen, CmdBatteryPayload, CmdBatteryStatus, 250);
                        if (batResp == null) continue;

                        int percent = batResp[8];
                        if (percent >= 1 && percent <= 100)
                        {
                            bool charging = batResp[9] != 0;
                            return new BatteryReading
                            {
                                State = candidate.IsWired ? MouseConnectionState.ConnectedWired : MouseConnectionState.Connected24G,
                                Percent = percent,
                                IsCharging = charging,
                                ProductName = candidate.ProductName,
                                Timestamp = DateTime.Now
                            };
                        }
                    }

                    return new BatteryReading
                    {
                        State = MouseConnectionState.Sleeping,
                        ProductName = candidate.ProductName,
                        Timestamp = DateTime.Now
                    };
                }
            }
        }

        private static byte[] SendAndReceive(
            SafeFileHandle handle,
            FileStream fs,
            int inputLen,
            int outputLen,
            byte[] payload,
            byte expectedCmd,
            int timeoutMs)
        {
            HidD_FlushQueue(handle);

            byte[] outBuf = new byte[outputLen];
            outBuf[0] = 0x00; // Report ID 0
            Array.Copy(payload, 0, outBuf, 1, Math.Min(payload.Length, outputLen - 1));

            IAsyncResult writeRes = fs.BeginWrite(outBuf, 0, outputLen, null, null);
            if (!writeRes.AsyncWaitHandle.WaitOne(timeoutMs))
            {
                CancelIoEx(handle, IntPtr.Zero);
                return null;
            }
            fs.EndWrite(writeRes);

            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            byte[] inBuf = new byte[inputLen];

            while (DateTime.UtcNow < deadline)
            {
                int remaining = Math.Max(1, (int)(deadline - DateTime.UtcNow).TotalMilliseconds);
                IAsyncResult readRes = fs.BeginRead(inBuf, 0, inputLen, null, null);
                if (!readRes.AsyncWaitHandle.WaitOne(remaining))
                {
                    CancelIoEx(handle, IntPtr.Zero);
                    return null;
                }

                int bytesRead = fs.EndRead(readRes);
                if (bytesRead <= 2) continue;

                int offset = (inBuf[0] == FrameHeaderResponse) ? 0 : (inBuf[1] == FrameHeaderResponse ? 1 : -1);
                if (offset >= 0 && offset + 3 < bytesRead &&
                    inBuf[offset + 1] == expectedCmd &&
                    (expectedCmd != CmdBatteryStatus || (inBuf[offset + 2] == 0xA5 && inBuf[offset + 3] == 0x0B)))
                {
                    byte[] pkt = new byte[64];
                    Array.Copy(inBuf, offset, pkt, 0, Math.Min(64, bytesRead - offset));
                    return pkt;
                }
            }

            return null;
        }
    }
}
