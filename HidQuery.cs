using System.Runtime.InteropServices;

namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// 通用 HID 只读查询器：打开 vendor collection → WriteFile 发只读请求 → 挂 overlapped 读响应。
/// 供各厂商协议族共用；只发协议文档里的读命令，不写配置。
/// </summary>
internal sealed class HidQuery : IDisposable
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint ShareReadWrite = 0x01 | 0x02;
    private const uint OpenExisting = 3;
    private const uint FlagOverlapped = 0x40000000;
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
    [DllImport("hid.dll")]
    private static extern bool HidD_SetFeature(IntPtr h, byte[] report, uint len);
    [DllImport("hid.dll")]
    private static extern bool HidD_GetFeature(IntPtr h, byte[] report, uint len);

    private readonly IntPtr _handle;
    private readonly int _inLen, _outLen;

    private HidQuery(IntPtr h, int inLen, int outLen)
    {
        _handle = h; _inLen = inLen; _outLen = outLen;
    }

    internal static HidQuery? Open(string path, ushort page, ushort usage, int minIn, int minOut)
    {
        IntPtr h = Native.CreateFile(path, GenericRead | GenericWrite, ShareReadWrite,
            IntPtr.Zero, OpenExisting, FlagOverlapped, IntPtr.Zero);
        if (h == IntPtr.Zero || h == new IntPtr(-1)) return null;
        if (!Native.HidD_GetPreparsedData(h, out IntPtr pp) || pp == IntPtr.Zero)
        { Native.CloseHandle(h); return null; }
        try
        {
            if (Native.HidP_GetCaps(pp, out var caps) != Native.HidP_StatusSuccess
                || caps.UsagePage != page || caps.Usage != usage
                || caps.InputReportByteLength < minIn || caps.OutputReportByteLength < minOut)
            { Native.CloseHandle(h); return null; }
            return new HidQuery(h, caps.InputReportByteLength, caps.OutputReportByteLength);
        }
        finally { Native.HidD_FreePreparsedData(pp); }
    }

    /// <summary>发一条请求并读一条响应；echo 相同帧会被忽略（避免读回自己写的请求）。</summary>
    internal byte[]? Exchange(byte[] request, int timeoutMs = 300)
    {
        IntPtr evRead = CreateEvent(IntPtr.Zero, true, false, null);
        IntPtr evWrite = CreateEvent(IntPtr.Zero, true, false, null);
        if (evRead == IntPtr.Zero || evWrite == IntPtr.Zero)
        { if (evRead != IntPtr.Zero) CloseHandle(evRead); if (evWrite != IntPtr.Zero) CloseHandle(evWrite); return null; }

        var inBuf = new byte[_inLen];
        var ovRead = new Overlapped { EventHandle = evRead };
        bool started = ReadFile(_handle, inBuf, (uint)inBuf.Length, out _, ref ovRead);
        if (!started && Marshal.GetLastWin32Error() != ErrorIoPending)
        { CloseHandle(evRead); CloseHandle(evWrite); return null; }

        var outBuf = new byte[_outLen];
        Array.Copy(request, outBuf, Math.Min(request.Length, outBuf.Length));
        var ovWrite = new Overlapped { EventHandle = evWrite };
        bool wrote = WriteFile(_handle, outBuf, (uint)outBuf.Length, out _, ref ovWrite);
        if (!wrote && Marshal.GetLastWin32Error() == ErrorIoPending)
            wrote = WaitForSingleObject(evWrite, 500) == WaitObject0;
        if (!wrote)
        { CancelIo(_handle); CloseHandle(evRead); CloseHandle(evWrite); return null; }

        byte[]? reply = null;
        if (WaitForSingleObject(evRead, (uint)timeoutMs) == WaitObject0
            && GetOverlappedResult(_handle, ref ovRead, out uint got, false) && got > 0)
        {
            var frame = inBuf[..(int)got];
            bool echo = frame.Length >= request.Length;
            if (echo) for (int i = 0; i < request.Length; i++) if (frame[i] != request[i]) { echo = false; break; }
            if (!echo) reply = frame;
        }
        CancelIo(_handle);
        CloseHandle(evRead);
        CloseHandle(evWrite);
        return reply;
    }

    /// <summary>feature report 往返：SetFeature 写只读查询命令 → GetFeature 读回。用于 Rongyuan 等族。</summary>
    internal byte[]? Feature(byte[] request, int delayMs = 20)
    {
        if (!HidD_SetFeature(_handle, request, (uint)request.Length)) return null;
        if (delayMs > 0) Thread.Sleep(delayMs);
        var buf = new byte[_inLen];
        if (!HidD_GetFeature(_handle, buf, (uint)buf.Length)) return null;
        bool echo = buf.Length >= request.Length;
        if (echo) for (int i = 0; i < request.Length; i++) if (buf[i] != request[i]) { echo = false; break; }
        return echo ? null : buf;
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero) Native.CloseHandle(_handle);
    }
}

/// <summary>遍历 HID 接口，挑 VID/PID/usage page 匹配且可读写的集合，回调里做协议查询。</summary>
internal static class HidWalk
{
    internal static void ForEach(ushort vid, ushort page, ushort usage, int minIn, int minOut,
        Action<ushort, string, Func<byte[], int, byte[]?>> action, bool featureOnly = false)
    {
        Guid guid = Native.GuidHidClass;
        IntPtr di = Native.SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero,
            Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
        if (di == IntPtr.Zero || di == new IntPtr(-1)) return;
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
                    var attr = new Native.HiddAttributes { Size = (uint)Marshal.SizeOf<Native.HiddAttributes>() };
                    var probe = Native.CreateFile(path, 0, 0x03, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    if (probe == IntPtr.Zero || probe == new IntPtr(-1)) continue;
                    bool ok = Native.HidD_GetAttributes(probe, ref attr);
                    string product = "";
                    var sb = new System.Text.StringBuilder(256);
                    if (ok && Native.HidD_GetProductString(probe, sb, (uint)sb.Capacity * 2)) product = sb.ToString().Trim();
                    Native.CloseHandle(probe);
                    if (!ok || attr.VendorID != vid) continue;

                    using var q = HidQuery.Open(path, page, usage, minIn, minOut);
                    if (q is null) continue;
                    action(attr.ProductID, product, (req, timeoutMs) => featureOnly ? q.Feature(req) : q.Exchange(req, timeoutMs));
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(di); }
    }
}
