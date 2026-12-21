using System.Runtime.InteropServices;

namespace Nansai.Nps.WirelessBattery;

/// <summary>
/// 通道一：Windows 自己保存的蓝牙电量（DEVPKEY_Device_BatteryLevel，0..100）。
/// 这是最通用的一条：耳机 / 鼠标 / 键盘 / 手柄只要在「设置 → 蓝牙和设备」里有电量，这里就能读到。
/// 只读属性，不连设备、不发任何命令。
/// </summary>
internal static class BluetoothSource
{
    private sealed class ContainerInfo
    {
        public string Name = "";
        public bool Connected;
        public uint Cod;
        public string Category = "";
        public bool Le;
        public int Percent = -1;
        public bool FromService;
        public BatteryKind Kind => KindOf(Cod, Category, Name);
    }

    internal static List<BatteryDevice> Poll()
    {
        var found = new List<BatteryDevice>();
        var containers = new Dictionary<string, ContainerInfo>(StringComparer.OrdinalIgnoreCase);
        var services = new List<Native.SpDevInfoData>();

        IntPtr di = Native.SetupDiGetClassDevsAll(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
            Native.DIGCF_ALLCLASSES | Native.DIGCF_PRESENT);
        if (di == IntPtr.Zero || di == new IntPtr(-1)) return found;

        try
        {
            var dd = new Native.SpDevInfoData { cbSize = (uint)Marshal.SizeOf<Native.SpDevInfoData>() };
            for (uint i = 0; Native.SetupDiEnumDeviceInfo(di, i, ref dd); i++)
            {
              try
              {
                string inst = DevProp.InstanceId(di, ref dd);
                bool le = inst.StartsWith("BTHLE\\DEV_", StringComparison.OrdinalIgnoreCase);
                if (!le && !inst.StartsWith("BTHENUM\\DEV_", StringComparison.OrdinalIgnoreCase))
                {
                    // 服务可能比主节点先枚举到。先留在本次设备信息集中，不用它判断连接状态。
                    if (inst.StartsWith("BTHENUM\\{", StringComparison.OrdinalIgnoreCase)
                        || inst.StartsWith("BTHHFENUM\\", StringComparison.OrdinalIgnoreCase)
                        || inst.StartsWith("BTHLEDEVICE\\", StringComparison.OrdinalIgnoreCase)
                        || inst.StartsWith("SWD\\MMDEVAPI\\", StringComparison.OrdinalIgnoreCase))
                        services.Add(dd);
                    continue;
                }

                // 有驱动报错的节点（未配对 / 已禁用）不读数
                if (Native.CM_Get_DevNode_Status(out uint status, out _, dd.DevInst, 0) == 0
                    && (status & 0x20) != 0) continue;

                Guid id = DevProp.Guid(di, ref dd, Native.PropContainerId) ?? Guid.Empty;
                string container = id == Guid.Empty ? inst : id.ToString("B").ToUpperInvariant();
                string name = StripServiceSuffix(DevProp.String(di, ref dd, Native.PropFriendlyName) ?? "");
                DevProp.Bool(di, ref dd, Native.PropIsConnected, out bool connected);
                uint cod = DevProp.UInt32(di, ref dd, Native.PropClassOfDevice) ?? 0;
                string cat = DevProp.String(di, ref dd, Native.PropCategory) ?? "";

                if (!containers.TryGetValue(container, out var info))
                    containers[container] = info = new ContainerInfo();
                if (name.Length > info.Name.Length) info.Name = name;
                info.Connected |= connected;
                if (info.Cod == 0) info.Cod = cod;
                if (info.Category.Length < cat.Length) info.Category = cat;
                if (info.Percent < 0)
                {
                    info.Le = le;
                    if (DevProp.Byte(di, ref dd, Native.PropBatteryLevel, out byte pct)) info.Percent = pct;
                }
              }
              catch (Exception ex) when (ex is not OutOfMemoryException) { continue; }
            }

            // 只补查已连接且主节点没有电量的音箱。读取本机已有属性，不发现或连接设备。
            var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, info) in containers)
                if (info.Connected && info.Percent < 0 && info.Kind == BatteryKind.Speaker)
                    missing.Add(key);

            long deadline = Environment.TickCount64 + 250;
            foreach (var service in services)
            {
              try
              {
                if (missing.Count == 0 || Environment.TickCount64 >= deadline) break;
                dd = service;
                string? key = DevProp.Guid(di, ref dd, Native.PropContainerId)?.ToString("B");
                if (key == null || !missing.Contains(key)) continue;
                if (Native.CM_Get_DevNode_Status(out uint status, out _, dd.DevInst, 0) != 0
                    || (status & 0x20) != 0) continue;
                if (!DevProp.Byte(di, ref dd, Native.PropBatteryLevel, out byte pct)) continue;
                containers[key].Percent = pct;
                containers[key].FromService = true;
                missing.Remove(key);
              }
              catch (Exception ex) when (ex is not OutOfMemoryException) { continue; }
            }
        }
        finally { Native.SetupDiDestroyDeviceInfoList(di); }

        // 同一容器只显示一次。音箱由主节点确认连接，其他设备沿用已有的电量要求。
        foreach (var (key, info) in containers)
        {
            var kind = info.Kind;
            if (kind == BatteryKind.Speaker ? !info.Connected : info.Percent < 0) continue;
            found.Add(new BatteryDevice
            {
                Key = "bt:" + key,
                Name = string.IsNullOrEmpty(info.Name) ? "Bluetooth device" : info.Name,
                Via = info.Le ? "Bluetooth LE" : "Bluetooth",
                Kind = kind,
                Percent = info.Percent,
                Connected = info.Connected,
                Source = info.Percent < 0 ? "电量未知" : info.FromService ? "Windows 蓝牙服务属性" : "Windows 蓝牙属性",
            });
        }
        return found;
    }

    private static string StripServiceSuffix(string n)
    {
        foreach (string suf in new[] { " Hands-Free AG", " Hands-Free", " Avrcp Transport", " Stereo", " Audio Gateway" })
            if (n.Length > suf.Length && n.EndsWith(suf, StringComparison.OrdinalIgnoreCase))
                return n[..^suf.Length];
        return n;
    }

    private static BatteryKind KindOf(uint cod, string category, string name)
    {
        uint major = (cod >> 8) & 0x1F, minor = (cod >> 2) & 0x3F;
        if (major == 0x02) return BatteryKind.Phone;
        // Bluetooth Audio/Video：Loudspeaker 与 Headset、Hands-Free、Headphones 分开。
        if (major == 0x04 && minor == 0x05) return BatteryKind.Speaker;
        if (major == 0x04 && minor is 0x01 or 0x02 or 0x06) return BatteryKind.Headset;
        if (major == 0x05)
        {
            if ((minor & 0x0F) == 0x01 || (minor & 0x0F) == 0x02) return BatteryKind.Gamepad;
            if ((minor >> 4) == 1) return BatteryKind.Keyboard;
            if ((minor >> 4) == 2) return BatteryKind.Mouse;
        }
        if (category.StartsWith("Communication.Phone", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Phone;
        if (category.Equals("Input.Keyboard", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Keyboard;
        if (category.Equals("Input.Mouse", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Mouse;
        if (category.Equals("Input.Gaming", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Gamepad;
        if (category.StartsWith("Communication.Headset", StringComparison.OrdinalIgnoreCase)
            || category.Equals("Audio.Headphones", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Headset;
        if (category.Equals("Audio.Speakers", StringComparison.OrdinalIgnoreCase)) return BatteryKind.Speaker;

        string s = name.ToLowerInvariant();
        if (s.Contains("mouse") || s.Contains("鼠标")) return BatteryKind.Mouse;
        if (s.Contains("keyboard") || s.Contains("键盘")) return BatteryKind.Keyboard;
        if (s.Contains("headset") || s.Contains("headphone") || s.Contains("buds") || s.Contains("耳机")) return BatteryKind.Headset;
        if (s.Contains("controller") || s.Contains("gamepad") || s.Contains("手柄")) return BatteryKind.Gamepad;
        if ((major == 0x04 && minor is 0 or 7 or 10 || category.Equals("Audio", StringComparison.OrdinalIgnoreCase))
            && (s.Contains("音箱") || s.Contains("音响") || s.Contains("speaker") && !s.Contains("speakerphone")))
            return BatteryKind.Speaker;
        return BatteryKind.Other;
    }
}
