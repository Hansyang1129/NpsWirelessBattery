using System.Runtime.InteropServices;

namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// 北通 2.4G 接收器驱动（VID 20BC）。
/// 本机实测 BTP-PG01A（PID 5162）在厂商接口 FF80:0001 上：
///   发 [reportId=02, 0x15] 补零到 outLen → 回 02 15 &lt;percent&gt; ...，明文，不加密。
/// 这是官方客户端自己的「状态查询」命令（cmd=5 / subcmd=1），只读，不写配置、不改灯效。
/// 手柄休眠时无响应属预期，下一次轮询自动恢复。
/// </summary>
internal static class BetopSource
{
    private const ushort Vid = 0x20BC;
    private const ushort Page = 0xFF80;
    private const ushort Usage = 0x0001;
    private const byte CmdStatus = 0x15;

    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareReadWrite = 0x01 | 0x02;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;
    private const uint WaitObject0 = 0;
    private const uint ErrorIoPending = 997;

    [StructLayout(LayoutKind.Sequential)]
    private struct Overlapped
    {
        public IntPtr Internal, InternalHigh;
        public uint Offset, OffsetHigh;
        public IntPtr EventHandle;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateEvent(IntPtr attrs, bool manual, bool initial, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(IntPtr h, byte[] buf, uint len, out uint written, ref Overlapped ov);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(IntPtr h, byte[] buf, uint len, out uint read, ref Overlapped ov);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(IntPtr h, ref Overlapped ov, out uint transferred, bool wait);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIo(IntPtr h);

    internal static List<BatteryDevice> Poll()
    {
        var result = new List<BatteryDevice>();
        Guid guid = Native.GuidHidClass;
        IntPtr di = Native.SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero,
            Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
        if (di == IntPtr.Zero || di == new IntPtr(-1)) return result;

        try
        {
            var ifd = new Native.SpDeviceInterfaceData { cbSize = (uint)Marshal.SizeOf<Native.SpDeviceInterfaceData>() };
            for (uint i = 0; Native.SetupDiEnumDeviceInterfaces(di, IntPtr.Zero, ref guid, i, ref ifd); i++)
            {
                Native.SetupDiGetDeviceInterfaceDetail(di, ref ifd, IntPtr.Zero, 0, out uint need, IntPtr.Zero);
                if (need == 0 || need > 4096) continue;
                IntPtr detail = Marshal.AllocHGlobal((int)need);
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!Native.SetupDiGetDeviceInterfaceDetail(di, ref ifd, detail, need, out _, IntPtr.Zero)) continue;
                    string path = Marshal.PtrToStringUni(detail + 4) ?? "";
                    if (path.Length == 0) continue;

                    IntPtr h = Native.CreateFile(path, GenericRead | GenericWrite, FileShareReadWrite,
                        IntPtr.Zero, OpenExisting, FileFlagOverlapped, IntPtr.Zero);
                    if (h == IntPtr.Zero || h == new IntPtr(-1)) continue;
                    try
                    {
                        var attr = new Native.HiddAttributes { Size = (uint)Marshal.SizeOf<Native.HiddAttributes>() };
                        if (!Native.HidD_GetAttributes(h, ref attr) || attr.VendorID != Vid) continue;
                        if (!Native.HidD_GetPreparsedData(h, out IntPtr pp) || pp == IntPtr.Zero) continue;
                        try
                        {
                            if (Native.HidP_GetCaps(pp, out var caps) != Native.HidP_StatusSuccess) continue;
                            if (caps.UsagePage != Page || caps.Usage != Usage) continue;
                            if (caps.InputReportByteLength < 5 || caps.OutputReportByteLength < 3) continue;

                            byte rid = ReadReportId(caps, pp, Native.HidP_Input);
                            byte[]? reply = Exchange(h, caps, rid, new byte[] { rid, CmdStatus }, 900);
                            if (reply is null || reply.Length < 5) continue;
                            if (reply[0] != rid || reply[1] != CmdStatus) continue;

                            int pct = reply[2];
                            if (pct <= 0 || pct > 100) continue;
                            bool charging = (reply[4] & 0x0F) != 0;

                            string product = "";
                            var sb = new System.Text.StringBuilder(256);
                            if (Native.HidD_GetProductString(h, sb, (uint)sb.Capacity * 2)) product = sb.ToString().Trim();

                            result.Add(new BatteryDevice
                            {
                                Key = $"beitong:{attr.ProductID:X4}",
                                Name = string.IsNullOrEmpty(product) ? "北通手柄" : product,
                                Via = "2.4 GHz 接收器",
                                Kind = BatteryKind.Gamepad,
                                Percent = pct,
                                Charging = charging,
                                Detail = "北通官方状态查询（只读）",
                                Connected = true,
                                Source = "北通私有协议",
                            });
                        }
                        finally { Native.HidD_FreePreparsedData(pp); }
                    }
                    finally { Native.CloseHandle(h); }
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(di); }
        return result;
    }

    private static byte[]? Exchange(IntPtr h, Native.HidpCaps caps, byte rid, byte[] cmd, int timeoutMs)
    {
        IntPtr evRead = CreateEvent(IntPtr.Zero, true, false, null);
        if (evRead == IntPtr.Zero) return null;
        var inBuf = new byte[caps.InputReportByteLength];
        var ovRead = new Overlapped { EventHandle = evRead };
        bool started = ReadFile(h, inBuf, (uint)inBuf.Length, out _, ref ovRead);
        if (!started && Marshal.GetLastWin32Error() != ErrorIoPending) { CloseHandle(evRead); return null; }

        var outBuf = new byte[caps.OutputReportByteLength];
        Array.Copy(cmd, outBuf, Math.Min(cmd.Length, outBuf.Length));
        IntPtr evWrite = CreateEvent(IntPtr.Zero, true, false, null);
        var ovWrite = new Overlapped { EventHandle = evWrite };
        bool wrote = WriteFile(h, outBuf, (uint)outBuf.Length, out _, ref ovWrite);
        if (!wrote && Marshal.GetLastWin32Error() == ErrorIoPending)
            wrote = WaitForSingleObject(evWrite, 500) == WaitObject0;
        if (!wrote)
        {
            CancelIo(h);
            CloseHandle(evRead);
            if (evWrite != IntPtr.Zero) CloseHandle(evWrite);
            return null;
        }

        bool got = WaitForSingleObject(evRead, (uint)timeoutMs) == WaitObject0;
        uint read = 0;
        if (got) GetOverlappedResult(h, ref ovRead, out read, false);
        CancelIo(h);
        CloseHandle(evRead);
        if (evWrite != IntPtr.Zero) CloseHandle(evWrite);
        return got && read > 0 ? inBuf[..(int)read] : null;
    }

    private static byte ReadReportId(Native.HidpCaps caps, IntPtr pp, int type)
    {
        int size = Marshal.SizeOf<Native.HidpValueCaps>();
        ushort count = type == Native.HidP_Input ? caps.NumberInputValueCaps : caps.NumberFeatureValueCaps;
        if (count == 0) return 0;
        IntPtr buf = Marshal.AllocHGlobal(size * (int)count);
        try
        {
            ushort got = count;
            if (Native.HidP_GetValueCaps(type, buf, ref got, pp) != Native.HidP_StatusSuccess) return 0;
            for (ushort i = 0; i < got; i++)
            {
                var vc = Marshal.PtrToStructure<Native.HidpValueCaps>(buf + i * size);
                if (vc.ReportID != 0) return vc.ReportID;
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return 0;
    }
}
