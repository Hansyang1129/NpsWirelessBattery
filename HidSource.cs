using System.Runtime.InteropServices;
using System.Text;

namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// 通道二：标准 HID Battery Strength（usage page 0x06 / usage 0x20）与
/// Battery System（0x85 / 0x65）。大量 2.4GHz 接收器与免驱设备走这条。
/// 只发 HidD_GetFeature / GetInputReport 这类只读查询，绝不写 output report。
/// </summary>
internal static class HidSource
{
    internal static List<BatteryDevice> Poll(HashSet<string> bluetoothContainers)
    {
        var found = new List<BatteryDevice>();
        Guid hidGuid = Native.GuidHidClass; // P/Invoke 要 ref，static readonly 不能取地址
        IntPtr di = Native.SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero,
            Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
        if (di == IntPtr.Zero || di == new IntPtr(-1)) return found;

        try
        {
            var ifd = new Native.SpDeviceInterfaceData
            {
                cbSize = (uint)Marshal.SizeOf<Native.SpDeviceInterfaceData>(),
            };
            for (uint i = 0; Native.SetupDiEnumDeviceInterfaces(di, IntPtr.Zero, ref hidGuid, i, ref ifd); i++)
            {
                Native.SetupDiGetDeviceInterfaceDetail(di, ref ifd, IntPtr.Zero, 0, out uint need, IntPtr.Zero);
                if (need < 8 || need > 4096 || (need & 1) != 0) continue;

                IntPtr detail = Marshal.AllocHGlobal((int)need);
                try
                {
                    // x64 上 cbSize 必须是 8（含对齐），不是 6
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!Native.SetupDiGetDeviceInterfaceDetail(di, ref ifd, detail, need, out _, IntPtr.Zero)) continue;
                    string path = DevProp.InterfacePath(detail, need);
                    if (path.Length == 0) continue;

                    // 同一台蓝牙设备若 Windows 已给出电量，不再用 HID 字段重复读（那里常是 0）
                    string container = DevProp.ContainerOfInterface(path);
                    if (container.Length > 0 && bluetoothContainers.Contains(container)) continue;

                    var dev = ReadOne(path, i);
                    if (dev is not null) found.Add(dev);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { continue; }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(di); }
        return found;
    }

    private static BatteryDevice? ReadOne(string path, uint interfaceIndex)
    {
        IntPtr h = Native.CreateFile(path, 0, 0x01 | 0x02, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h == IntPtr.Zero || h == new IntPtr(-1)) return null;
        try
        {
            var attr = new Native.HiddAttributes { Size = (uint)Marshal.SizeOf<Native.HiddAttributes>() };
            if (!Native.HidD_GetAttributes(h, ref attr)) return null;

            if (!Native.HidD_GetPreparsedData(h, out IntPtr pp) || pp == IntPtr.Zero) return null;
            try
            {
                if (Native.HidP_GetCaps(pp, out Native.HidpCaps caps) != Native.HidP_StatusSuccess) return null;
                // 数位板 / UPS / 电源设备一律不碰：有先例是读一次电池报告把数位板 Y 轴翻了
                if (caps.UsagePage == 0x0D || caps.UsagePage == 0x84 || caps.UsagePage == 0x85) return null;

                string product = "";
                var sb = new StringBuilder(256);
                if (Native.HidD_GetProductString(h, sb, (uint)sb.Capacity * 2)) product = sb.ToString().Trim();
                if (product.Length == 0) product = $"HID {attr.VendorID:X4}:{attr.ProductID:X4}";

                int pct = -1;
                bool charging = false, full = false;
                foreach (int type in new[] { Native.HidP_Feature, Native.HidP_Input })
                {
                    ushort count = type == Native.HidP_Feature ? caps.NumberFeatureValueCaps : caps.NumberInputValueCaps;
                    ushort len = type == Native.HidP_Feature ? caps.FeatureReportByteLength : caps.InputReportByteLength;
                    if (count == 0 || len == 0) continue;

                    int size = Marshal.SizeOf<Native.HidpValueCaps>();
                    IntPtr buf = Marshal.AllocHGlobal(size * count);
                    try
                    {
                        ushort got = count;
                        if (Native.HidP_GetValueCaps(type, buf, ref got, pp) != Native.HidP_StatusSuccess || got > count) continue;
                        for (ushort n = 0; n < got && pct < 0; n++)
                        {
                            var vc = Marshal.PtrToStructure<Native.HidpValueCaps>(buf + n * size);
                            if (!IsBatteryUsage(vc.UsagePage, vc.UsageMin)) continue;

                            var report = new byte[len];
                            report[0] = vc.ReportID;
                            bool ok = type == Native.HidP_Feature
                                ? Native.HidD_GetFeature(h, report, len)
                                : Native.HidD_GetInputReport(h, report, len);
                            if (!ok) continue;

                            if (Native.HidP_GetUsageValue(type, vc.UsagePage, vc.LinkCollection, vc.UsageMin,
                                    out uint raw, pp, report, len) != Native.HidP_StatusSuccess) continue;

                            // Apple 设备声明 0..255 但实际直接报百分比（Linux 的 HID_BATTERY_QUIRK_PERCENT）
                            if (attr.VendorID == 0x05AC && raw <= 100) pct = (int)raw;
                            else if (vc.LogicalMax > vc.LogicalMin)
                                pct = Clamp100((int)(((long)raw - vc.LogicalMin) * 100 / (vc.LogicalMax - vc.LogicalMin)));
                            else if (raw <= 100) pct = (int)raw;

                            if (pct >= 0) ReadCharge(type, pp, report, len, ref charging, ref full);
                        }
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                    if (pct >= 0) break;
                }

                if (pct < 0) return null;
                return new BatteryDevice
                {
                    Key = $"hid:{attr.VendorID:X4}:{attr.ProductID:X4}:{interfaceIndex}",
                    Name = product,
                    Via = "HID",
                    Kind = KindOf(caps.UsagePage, caps.Usage, product),
                    Percent = pct,
                    Charging = charging,
                    Full = full,
                    Connected = true,
                    Source = "HID 电池报告",
                };
            }
            finally { Native.HidD_FreePreparsedData(pp); }
        }
        finally { Native.CloseHandle(h); }
    }

    private static bool IsBatteryUsage(ushort page, ushort usage)
        => (page == 0x06 && usage == 0x20) || (page == 0x85 && usage == 0x65);

    /// <summary>Battery System 页的充电位：0x44 充电中 / 0x45 放电中 / 0x46 已充满 / 0xD0 接电源。</summary>
    private static void ReadCharge(int type, IntPtr pp, byte[] report, uint len, ref bool charging, ref bool full)
    {
        const int MaxCaps = 64;
        ushort count = 0;
        IntPtr arr = Marshal.AllocHGlobal(Marshal.SizeOf<Native.HidpValueCaps>() * MaxCaps);
        try
        {
            count = MaxCaps;
            if (Native.HidP_GetValueCaps(type, arr, ref count, pp) != Native.HidP_StatusSuccess || count > MaxCaps) return;
            int size = Marshal.SizeOf<Native.HidpValueCaps>();
            for (ushort i = 0; i < count; i++)
            {
                var vc = Marshal.PtrToStructure<Native.HidpValueCaps>(arr + i * size);
                if (vc.UsagePage != 0x85) continue;
                ushort u = vc.UsageMin;
                if (u != 0x44 && u != 0x45 && u != 0x46 && u != 0xD0) continue;
                if (Native.HidP_GetUsageValue(type, 0x85, vc.LinkCollection, u, out uint val, pp, report, len) != 0 || val == 0)
                    continue;
                if (u == 0x44 || u == 0xD0) charging = true;
                if (u == 0x46) { charging = true; full = true; }
            }
        }
        finally { Marshal.FreeHGlobal(arr); }
    }

    private static int Clamp100(int v) => v < 0 ? 0 : v > 100 ? 100 : v;

    private static BatteryKind KindOf(ushort page, ushort usage, string name)
    {
        if (page == 0x01)
        {
            if (usage == 0x02) return BatteryKind.Mouse;
            if (usage == 0x06 || usage == 0x07) return BatteryKind.Keyboard;
            if (usage == 0x04 || usage == 0x05) return BatteryKind.Gamepad;
        }
        string s = name.ToLowerInvariant();
        if (s.Contains("mouse") || s.Contains("鼠标")) return BatteryKind.Mouse;
        if (s.Contains("keyboard") || s.Contains("键盘")) return BatteryKind.Keyboard;
        if (s.Contains("headset") || s.Contains("headphone") || s.Contains("buds") || s.Contains("耳机")) return BatteryKind.Headset;
        if (s.Contains("controller") || s.Contains("gamepad") || s.Contains("手柄")) return BatteryKind.Gamepad;
        return BatteryKind.Other;
    }
}
