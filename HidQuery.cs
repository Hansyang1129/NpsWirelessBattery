using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// 通用 HID 只读查询器：打开 vendor collection → 挂 overlapped 读 → WriteFile 发只读请求。
/// 供各厂商协议族共用；只发协议文档里的读命令，不写配置。
/// </summary>
internal sealed class HidQuery : IDisposable
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint ShareReadWrite = 0x01 | 0x02;
    private const uint OpenExisting = 3;
    private const uint FlagOverlapped = 0x40000000;
    private const int ErrorIoPending = 997;
    private const int ErrorIoIncomplete = 996;
    // 在提交 I/O 前预留名额。旧加载上下文中的驱动请求也占用名额，直到实际完成。
    private const int MaxActivePaths = 16;
    private static readonly Dictionary<string, object?[]> Active = SharedOperations();

    private static Dictionary<string, object?[]> SharedOperations()
    {
        const string key = "nansai.nps.wirelessbattery.HidQuery.Active.v1";
        var domain = AppDomain.CurrentDomain;
        lock (domain)
        {
            if (domain.GetData(key) is Dictionary<string, object?[]> active) return active;
            var paths = new Dictionary<string, object?[]>(StringComparer.OrdinalIgnoreCase);
            domain.SetData(key, paths);
            return paths;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Overlapped
    {
        public IntPtr Internal, InternalHigh;
        public uint Offset, OffsetHigh;
        public IntPtr EventHandle;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(IntPtr h, IntPtr buf, uint len, IntPtr written, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(IntPtr h, IntPtr buf, uint len, IntPtr read, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(IntPtr h, IntPtr ov, out uint transferred, bool wait);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(IntPtr h, IntPtr ov);

    // 每次读写独占事件、固定地址的缓冲区和 OVERLAPPED。取消请求本身不表示 I/O 已结束。
    private sealed class Operation : IDisposable
    {
        private readonly SafeFileHandle _file;
        private readonly ManualResetEvent _done;
        private RegisteredWaitHandle? _wait;
        internal readonly string Path;
        private readonly Overlapped[] _ov = GC.AllocateArray<Overlapped>(1, pinned: true);
        internal readonly byte[] Buffer;
        private bool _pending;
        private int _disposed;
        private IntPtr Address => Marshal.UnsafeAddrOfPinnedArrayElement(_ov, 0);

        internal Operation(SafeFileHandle file, string path, int length)
        {
            _file = file;
            Path = path;
            Buffer = GC.AllocateArray<byte>(length, pinned: true);
            _done = new ManualResetEvent(false);
            bool added = false;
            try
            {
                file.DangerousAddRef(ref added);
                _ov[0].EventHandle = _done.SafeWaitHandle.DangerousGetHandle();
            }
            catch
            {
                if (added) file.DangerousRelease();
                _done.Dispose();
                throw;
            }
        }

        internal bool Start(bool read)
        {
            IntPtr buf = Marshal.UnsafeAddrOfPinnedArrayElement(Buffer, 0);
            IntPtr h = _file.DangerousGetHandle();
            bool ok = read
                ? ReadFile(h, buf, (uint)Buffer.Length, IntPtr.Zero, Address)
                : WriteFile(h, buf, (uint)Buffer.Length, IntPtr.Zero, Address);
            _pending = !ok && Marshal.GetLastPInvokeError() == ErrorIoPending;
            return ok || _pending;
        }

        internal bool Complete(int timeoutMs, out uint bytes)
        {
            bytes = 0;
            if (_pending && !_done.WaitOne(timeoutMs)) return false;
            // 同步返回和异步完成都要检查最终状态和字节数，事件置位不等于读写成功。
            bool ok = GetOverlappedResult(_file.DangerousGetHandle(), Address, out bytes, false);
            _pending = !ok && Marshal.GetLastPInvokeError() == ErrorIoIncomplete;
            return ok && bytes > 0 && bytes <= Buffer.Length;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            if (!_pending) { Release(); return; }

            // 取消可能与正常完成交错。只有专属事件置位才说明驱动已结束访问。
            try { CancelIoEx(_file.DangerousGetHandle(), Address); }
            finally
            {
                if (_done.WaitOne(25)) Release();
                else
                {
                    // 仅在驱动未及时完成取消时登记一次性等待，不占用采集线程。
                    lock (Active)
                    {
                        try
                        {
                            _wait = ThreadPool.UnsafeRegisterWaitForSingleObject(_done,
                                static (state, _) => ((Operation)state!).Release(), this, Timeout.Infinite, true);
                        }
                        catch (Exception ex) when (ex is not OutOfMemoryException)
                        {
                            _ = ReleaseWhenSignaledAsync();
                        }
                    }
                }
            }
        }

        // 等待注册失败也不能提前释放，退回低频异步检查，不阻塞卸载线程。
        private async Task ReleaseWhenSignaledAsync()
        {
            while (!_done.WaitOne(0)) await Task.Delay(1000).ConfigureAwait(false);
            Release();
        }

        private void Release()
        {
            lock (Active)
            {
                _wait?.Unregister(null);
                if (Active.TryGetValue(Path, out var pair))
                {
                    if (ReferenceEquals(pair[0], this)) pair[0] = null;
                    if (ReferenceEquals(pair[1], this)) pair[1] = null;
                    if (pair[0] == null && pair[1] == null) Active.Remove(Path);
                }
            }
            _done.Dispose();
            _file.DangerousRelease();
            GC.KeepAlive(_ov);
            GC.KeepAlive(Buffer);
        }
    }

    [DllImport("hid.dll")]
    internal static extern bool HidD_SetFeature(IntPtr h, byte[] report, uint len);
    [DllImport("hid.dll")]
    private static extern bool HidD_GetFeature(IntPtr h, byte[] report, uint len);

    private readonly SafeFileHandle _handle;
    private readonly string _path;
    private readonly int _inLen, _outLen;

    private HidQuery(SafeFileHandle h, string path, int inLen, int outLen)
    {
        _handle = h; _path = path; _inLen = inLen; _outLen = outLen;
    }

    internal static HidQuery? Open(string path, ushort page, ushort usage, int minIn, int minOut)
    {
        var file = new SafeFileHandle(Native.CreateFile(path, GenericRead | GenericWrite, ShareReadWrite,
            IntPtr.Zero, OpenExisting, FlagOverlapped, IntPtr.Zero), ownsHandle: true);
        bool owned = false;
        try
        {
            if (file.IsInvalid || !Native.HidD_GetPreparsedData(file.DangerousGetHandle(), out var pp)
                || pp == IntPtr.Zero) return null;
            Native.HidpCaps caps;
            try
            {
                if (Native.HidP_GetCaps(pp, out caps) != Native.HidP_StatusSuccess
                    || caps.UsagePage != page || caps.Usage != usage
                    || caps.InputReportByteLength < minIn || caps.OutputReportByteLength < minOut)
                    return null;
            }
            finally { Native.HidD_FreePreparsedData(pp); }
            var query = new HidQuery(file, path, caps.InputReportByteLength, caps.OutputReportByteLength);
            owned = true;
            return query;
        }
        finally { if (!owned) file.Dispose(); }
    }

    internal static byte[]? ExchangeReports(SafeFileHandle file, string path, int inLen, int outLen, byte[] request, int timeoutMs)
    {
        if (file.IsInvalid || file.IsClosed || inLen <= 0 || outLen <= 0 || timeoutMs < 0) return null;
        // 每个路径最多一对读写。异常驱动不完成取消时，跳过该路径，绝不回收仍在使用的内存。
        using var read = new Operation(file, path, inLen);
        using var write = new Operation(file, path, outLen);
        lock (Active)
        {
            if (Active.Count >= MaxActivePaths || Active.ContainsKey(path)) return null;
            Active.Add(path, new object?[] { read, write });
        }
        Array.Copy(request, write.Buffer, Math.Min(request.Length, outLen));
        if (!read.Start(true) || !write.Start(false)) return null;
        if (!write.Complete(500, out uint sent) || sent != outLen) return null;
        return read.Complete(timeoutMs, out uint got) ? read.Buffer[..(int)got] : null;
    }

    /// <summary>通用协议忽略回显；北通另行验证响应头。</summary>
    internal byte[]? Exchange(byte[] request, int timeoutMs = 300)
    {
        var frame = ExchangeReports(_handle, _path, _inLen, _outLen, request, timeoutMs);
        return frame is null || frame.AsSpan().StartsWith(request) ? null : frame;
    }

    /// <summary>feature report 往返：SetFeature 写只读查询命令 → GetFeature 读回。用于 Rongyuan 等族。</summary>
    internal byte[]? Feature(byte[] request, int delayMs = 20)
    {
        if (_handle.IsClosed) return null;
        bool added = false;
        try
        {
            _handle.DangerousAddRef(ref added);
            IntPtr h = _handle.DangerousGetHandle();
            if (!HidD_SetFeature(h, request, (uint)request.Length)) return null;
            if (delayMs > 0) Thread.Sleep(delayMs);
            var buf = new byte[_inLen];
            if (!HidD_GetFeature(h, buf, (uint)buf.Length)) return null;
            return buf.AsSpan().StartsWith(request) ? null : buf;
        }
        finally { if (added) _handle.DangerousRelease(); }
    }

    public void Dispose() => _handle.Dispose();
}

/// <summary>本轮共享的 HID 接口快照，只保存托管数据，不持有设备句柄。</summary>
internal sealed class HidWalk
{
    internal sealed class Device(uint index, string path, string container, ushort vid, ushort pid)
    {
        internal readonly uint Index = index;
        internal readonly string Path = path;
        internal readonly string Container = container;
        internal readonly ushort Vid = vid, Pid = pid;
        private string? _product;

        // 标准 HID 优先使用已打开的句柄，厂商协议按需补读未取过的名称。
        internal string Product(IntPtr handle = default)
        {
            if (_product != null) return _product;
            bool owns = handle == IntPtr.Zero;
            if (owns) handle = Native.CreateFile(Path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return "";
            try
            {
                var sb = new System.Text.StringBuilder(256);
                return _product = Native.HidD_GetProductString(handle, sb, (uint)sb.Capacity * 2)
                    ? sb.ToString().Trim() : "";
            }
            finally { if (owns) Native.CloseHandle(handle); }
        }
    }

    private readonly List<Device> _devices = new();
    internal IReadOnlyList<Device> Devices => _devices;

    internal static HidWalk Scan()
    {
        var snapshot = new HidWalk();
        try { snapshot.Enumerate(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { /* 保留已枚举项，其他通道继续 */ }
        return snapshot;
    }

    internal void ForEach(ushort vid, ushort page, ushort usage, int minIn, int minOut,
        Action<ushort, string, Func<byte[], int, byte[]?>> action, bool featureOnly = false)
    {
        foreach (var device in _devices)
        {
            if (device.Vid != vid) continue;
            try
            {
                using var q = HidQuery.Open(device.Path, page, usage, minIn, minOut);
                if (q is null) continue;
                action(device.Pid, device.Product(), (req, timeoutMs) => featureOnly ? q.Feature(req) : q.Exchange(req, timeoutMs));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { continue; }
        }
    }

    // 只按 VID 枚举，供需要自行打开控制接口的协议使用（Razer 等）。
    internal void ForEachInterface(ushort vid, Action<ushort, string, string> action)
    {
        foreach (var device in _devices)
        {
            if (device.Vid != vid) continue;
            try { action(device.Pid, device.Product(), device.Path); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { continue; }
        }
    }

    private void Enumerate()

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
                if (need < 8 || need > 4096 || (need & 1) != 0) continue;
                IntPtr detail = Marshal.AllocHGlobal((int)need);
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    var dd = new Native.SpDevInfoData { cbSize = (uint)Marshal.SizeOf<Native.SpDevInfoData>() };
                    if (!Native.SetupDiGetDeviceInterfaceDetailWithDev(di, ref ifd, detail, need, out _, ref dd)) continue;
                    string path = DevProp.InterfacePath(detail, need);
                    if (path.Length == 0) continue;
                    var attr = new Native.HiddAttributes { Size = (uint)Marshal.SizeOf<Native.HiddAttributes>() };
                    var probe = Native.CreateFile(path, 0, 0x03, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    if (probe == IntPtr.Zero || probe == new IntPtr(-1)) continue;
                    string product = "";
                    try
                    {
                        if (!Native.HidD_GetAttributes(probe, ref attr)) continue;
                        var sb = new System.Text.StringBuilder(256);
                        if (Native.HidD_GetProductString(probe, sb, (uint)sb.Capacity * 2)) product = sb.ToString().Trim();
                    }
                    finally { Native.CloseHandle(probe); }

                    Guid id = DevProp.Guid(di, ref dd, Native.PropContainerId) ?? Guid.Empty;
                    string container = id == Guid.Empty ? "" : id.ToString("B");
                    _devices.Add(new Device(i, path, container, attr.VendorID, attr.ProductID));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { continue; }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(di); }
    }
}
